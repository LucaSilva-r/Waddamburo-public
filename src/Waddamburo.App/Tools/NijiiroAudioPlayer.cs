using Waddamburo.Formats.Audio;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Tools;

/// <summary>
/// Plays Nijiiro <c>Data/x64/sound/*.nus3bank</c> cues through Waddamburo's <see cref="AudioEngine"/>
/// and vgmstream decoder. Uses parsed <see cref="Nus3BankTone"/> headers for authored loop flags,
/// loop points, gain, pan, pitch, and song-preview start offsets. Decodes asynchronously on the
/// thread pool so menu rendering never stalls.
/// </summary>
internal sealed class NijiiroAudioPlayer : INijiiroSoundSink, IDisposable
{
    private readonly string _soundRoot;
    private readonly SdlAudioDevice? _device;
    private readonly AudioEngine? _audio;
    private readonly Dictionary<string, Task<Nus3BankIndex?>> _bankIndices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Path, uint Stream), AudioClip> _clips = [];
    private readonly Dictionary<(string Path, uint Stream), Task<AudioClip>> _decoding = [];
    private readonly HashSet<(string Path, uint Stream)> _failed = [];
    private readonly List<PendingPlay> _deferred = [];

    private readonly Dictionary<int, SlotEntry> _slots = [];
    private readonly Dictionary<string, List<AudioPlaybackHandle>> _byBank = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _previewGate = new();
    private readonly HashSet<string> _failedPreviews = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _previewCts;
    private string? _previewBank;
    private bool _previewOpening;
    private bool _musicEnded;
    private AudioPlaybackHandle? _bgmHandle;
    private bool _disposed;
    private readonly bool _ownsAudio = true;

    private sealed record PendingPlay(
        (string Path, uint Stream) Key,
        string Bank,
        Nus3BankTone Tone,
        AudioBus Bus,
        bool Loop,
        int Slot,
        bool IsBgm);

    private sealed class SlotEntry
    {
        public string Bank { get; set; } = "";
        public string Tone { get; set; } = "";
        public AudioPlaybackHandle? Handle { get; set; }
        public bool Muted { get; set; }
    }

    public NijiiroAudioPlayer(string dataRoot, bool headless)
    {
        _soundRoot = Path.Combine(dataRoot, "sound");
        if (headless)
            return;
        try
        {
            _device = new SdlAudioDevice();
            _audio = new AudioEngine(_device);
            Console.WriteLine($"Audio: SDL output ready ({_device.Format.SampleRate} Hz, {_device.Format.Channels} ch).");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Audio: disabled ({ex.Message})");
            _device?.Dispose();
            _device = null;
            _audio = null;
        }
    }

    /// <summary>On the game's mixer (its buses, so the volume settings apply); null: silent.</summary>
    public NijiiroAudioPlayer(string dataRoot, AudioEngine? shared)
    {
        _soundRoot = Path.Combine(dataRoot, "sound");
        _audio = shared;
        _ownsAudio = false;
    }

    internal AudioEngine? Engine => _audio;

    public void LoadBank(string bank)
    {
        if (_audio is not null && !string.IsNullOrWhiteSpace(bank))
            bankIndex(bankPath(bank), background: true);
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<((string Path, uint Stream) Key, AudioClip Clip)> _warmed = new();

    /// <summary>Decodes the banks' short cues in the background: a cue's first play waits for no decode.</summary>
    public void Warm(params string[] banks)
    {
        if (_audio is null)
            return;
        var format = _audio.Mixer.Format;
        _ = Task.Run(() =>
        {
            foreach (var bank in banks)
            {
                var path = bankPath(bank);
                foreach (var tone in readBank(path)?.PlayableTones ?? [])
                    // Don-chan's looping lines (the genres' and modes') are many: on disk only, quick to read from there.
                    if (!_disposed && tone.Loop && bank.StartsWith("voice_", StringComparison.OrdinalIgnoreCase))
                        VgmstreamCli.TryDecode(path, tone.Subsong);
                    else if (!_disposed && !tone.Loop && tone.TotalSamples < 6L * tone.SampleRate)
                        try
                        {
                            _warmed.Enqueue(((path, tone.StreamIndex), DecodeClip(path, tone, format)));
                        }
                        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException)
                        {
                            // Its first play reports it.
                        }
            }
        });
    }

    public bool LoadedBankAll() => _bankIndices.Values.All(static load => load.IsCompleted);

    public void UnloadBank(string bank)
    {
        if (_audio is null || string.IsNullOrWhiteSpace(bank))
            return;
        var path = bankPath(bank);
        _bankIndices.Remove(path);
        StopBank(bank);
        // The script can request a fade before unloading. StopBgm clears this path
        // immediately, so that fade is free to finish on the mixer.
        bool stopPreview;
        lock (_previewGate)
            stopPreview = string.Equals(_previewBank, path, StringComparison.OrdinalIgnoreCase);
        if (stopPreview)
            StopBgm(20);
    }

    public void Pump()
    {
        while (_warmed.TryDequeue(out var warm))
            _clips.TryAdd(warm.Key, warm.Clip);
        if (_audio is null || _decoding.Count == 0)
            return;

        foreach (var (key, task) in _decoding.Where(static kv => kv.Value.IsCompleted).ToArray())
        {
            _decoding.Remove(key);
            if (task.IsCompletedSuccessfully)
            {
                _clips[key] = task.Result;
            }
            else if (_failed.Add(key))
            {
                var msg = task.Exception?.InnerException?.Message ?? "decode failed";
                Console.Error.WriteLine($"[Audio] Failed {Path.GetFileName(key.Path)}#{key.Stream}: {msg}");
            }
        }

        for (var i = 0; i < _deferred.Count;)
        {
            var pending = _deferred[i];
            if (_decoding.ContainsKey(pending.Key))
            {
                i++;
                continue;
            }
            _deferred.RemoveAt(i);
            if (_clips.TryGetValue(pending.Key, out var clip))
                startClip(clip, pending);
        }
    }

    public void PlaySound(string bank, string toneName, int slot)
    {
        if (_audio is null || string.IsNullOrWhiteSpace(bank) || string.IsNullOrWhiteSpace(toneName) || toneName == "0")
            return;
        if (!tryResolve(bank, toneName, out var path, out var tone))
        {
            Console.WriteLine($"[Audio] Unresolved cue: {bank}/{toneName}");
            return;
        }
        var bus = classifyBus(bank, tone.Name);
        // One music channel: the scripts start a tune over another and never stop the first. Not those on a slot: the
        // entry plays two at once and swaps their volumes.
        var music = slot < 0 && bank.StartsWith("bgm_", StringComparison.OrdinalIgnoreCase);
        if (music)
            StopBgm(20);
        enqueue(path, bank, tone, bus, LoopEffect(bank, tone.Loop), slot, isBgm: music);
    }

    // The options script schedules each Don and Ka itself. Drum banks can flag even
    // individual strikes as looping, which would leave the last hit playing on exit.
    internal static bool LoopEffect(string bank, bool loop) =>
        loop && !bank.StartsWith("se_neiro_", StringComparison.OrdinalIgnoreCase);

    public void PlayBgm(string bank, string? toneName)
    {
        if (_audio is null || _musicEnded || string.IsNullOrWhiteSpace(bank))
            return;
        if (bank.StartsWith("song_", StringComparison.OrdinalIgnoreCase))
        {
            PlayBgmSongSelect(bank);
            return;
        }
        StopBgm(0);
        if (!tryResolve(bank, toneName ?? "", out var path, out var tone))
            return;
        enqueue(path, bank, tone, AudioBus.Bgm, loop: true, slot: -1, isBgm: true);
    }

    public void PlayBgmSongSelect(string bank)
    {
        if (_audio is null || _musicEnded || string.IsNullOrWhiteSpace(bank))
            return;
        StopBgm(50);

        var path = bankPath(bank);
        var index = bankIndex(path, background: true);
        CancellationTokenSource cts;
        lock (_previewGate)
        {
            _previewCts = cts = new CancellationTokenSource();
            _previewBank = path;
            _previewOpening = true;
        }

        var cancellation = cts.Token;
        var format = _audio.Mixer.Format;
        _ = Task.Run(async () =>
        {
            BufferedAudioSource? source = null;
            try
            {
                var loaded = await index.ConfigureAwait(false);
                if (cancellation.IsCancellationRequested || loaded?.TryGetTone("", out var tone) != true)
                    return;
                var stream = File.OpenRead(path);
                try
                {
                    source = new BufferedAudioSource(stream, format, tone.PreviewStart ?? TimeSpan.Zero);
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }

                lock (_previewGate)
                {
                    if (cancellation.IsCancellationRequested || _disposed || !ReferenceEquals(_previewCts, cts))
                        return;
                    _audio.Mixer.SetBusVolume(AudioBus.Preview, 0f);
                    _bgmHandle = _audio.Mixer.PlayStream(source, AudioBus.Preview, tone.Gain);
                    _audio.Mixer.FadeBusVolume(AudioBus.Preview, 1f, TimeSpan.FromMilliseconds(250));
                    source = null;
                }
            }
            catch (Exception ex)
            {
                lock (_previewGate)
                    if (!cancellation.IsCancellationRequested && _failedPreviews.Add(path))
                        Console.Error.WriteLine($"[Audio] Failed preview {Path.GetFileName(path)}: {ex.Message}");
            }
            finally
            {
                source?.Dispose();
                lock (_previewGate)
                    if (ReferenceEquals(_previewCts, cts))
                        _previewOpening = false;
            }
        });
    }

    /// <summary>The music stops (a preview still opening too), and none starts until <see cref="StopAll"/>, as the screen goes.</summary>
    public void EndMusic()
    {
        if (_musicEnded)
            return;
        _musicEnded = true;
        StopBgm(20);
    }

    public void StopBgm(int fadeMs)
    {
        if (_audio is null)
            return;
        _deferred.RemoveAll(static p => p.IsBgm);
        lock (_previewGate)
        {
            _previewCts?.Cancel();
            _previewCts?.Dispose();
            _previewCts = null;
            _previewBank = null;
            _previewOpening = false;
            if (_bgmHandle is { } h)
            {
                _audio.Mixer.Stop(h, TimeSpan.FromMilliseconds(Math.Clamp(fadeMs, 0, 2000)));
                _bgmHandle = null;
            }
        }
    }

    public bool IsPlayingBgm()
    {
        if (_audio is null)
            return false;
        lock (_previewGate)
        {
            if (_previewOpening)
                return true;
            if (_bgmHandle is { } h && _audio.Mixer.IsPlaying(h))
                return true;
        }
        return _deferred.Any(static p => p.IsBgm);
    }

    public void StopSlot(int slot)
    {
        if (_audio is null || slot < 0)
            return;
        _deferred.RemoveAll(p => p.Slot == slot);
        if (_slots.TryGetValue(slot, out var entry) && entry.Handle is { } h)
        {
            _audio.Mixer.Stop(h, TimeSpan.FromMilliseconds(20));
            entry.Handle = null;
        }
    }

    public void StopBank(string bank)
    {
        if (_audio is null || string.IsNullOrWhiteSpace(bank))
            return;
        _deferred.RemoveAll(p => p.Bank.Equals(bank, StringComparison.OrdinalIgnoreCase));
        if (_byBank.Remove(bank, out var handles))
        {
            foreach (var h in handles)
                _audio.Mixer.Stop(h, TimeSpan.FromMilliseconds(20));
        }
    }

    public bool IsPlayingSlot(int slot) =>
        _audio is not null && _slots.TryGetValue(slot, out var entry) && entry.Handle is { } h && _audio.Mixer.IsPlaying(h);

    public bool IsPlayingBank(string bank) =>
        _audio is not null
        && _byBank.TryGetValue(bank, out var handles)
        && handles.Any(h => _audio.Mixer.IsPlaying(h));

    public void SetVolumeSlot(int slot, float db, int fadeMs)
    {
        if (_audio is null || slot < 0)
            return;
        if (!_slots.TryGetValue(slot, out var entry))
        {
            entry = new SlotEntry();
            _slots[slot] = entry;
        }
        var shouldMute = db <= -60f;
        if (shouldMute)
        {
            entry.Muted = true;
            _deferred.RemoveAll(p => p.Slot == slot);
            if (entry.Handle is { } h)
            {
                _audio.Mixer.Stop(h, TimeSpan.FromMilliseconds(Math.Clamp(fadeMs, 20, 1000)));
                entry.Handle = null;
            }
        }
        else if (entry.Muted)
        {
            entry.Muted = false;
            if (!string.IsNullOrEmpty(entry.Bank))
                PlaySound(entry.Bank, entry.Tone, slot);
        }
    }

    public void StopAll()
    {
        if (_audio is null)
            return;
        _musicEnded = false;
        _deferred.Clear();
        StopBgm(20);
        foreach (var entry in _slots.Values)
        {
            if (entry.Handle is { } h)
                _audio.Mixer.Stop(h, TimeSpan.FromMilliseconds(20));
            entry.Handle = null;
            entry.Muted = false;
        }
        _slots.Clear();
        foreach (var handles in _byBank.Values)
            foreach (var h in handles)
                _audio.Mixer.Stop(h, TimeSpan.FromMilliseconds(20));
        _byBank.Clear();
    }

    private void enqueue(string path, string bank, Nus3BankTone tone, AudioBus bus, bool loop, int slot, bool isBgm)
    {
        if (slot >= 0)
        {
            if (!_slots.TryGetValue(slot, out var entry))
            {
                entry = new SlotEntry();
                _slots[slot] = entry;
            }
            entry.Bank = bank;
            entry.Tone = tone.Name;
            if (entry.Muted)
                return;
        }

        var key = (path, tone.StreamIndex);
        if (_failed.Contains(key))
            return;

        var pending = new PendingPlay(key, bank, tone, bus, loop, slot, isBgm);
        if (_clips.TryGetValue(key, out var cached))
        {
            startClip(cached, pending);
            return;
        }

        if (!_decoding.ContainsKey(key))
        {
            var format = _audio!.Mixer.Format;
            _decoding[key] = Task.Run(() => DecodeClip(path, tone, format));
        }

        if (isBgm)
            _deferred.RemoveAll(static p => p.IsBgm);
        else if (slot >= 0)
            _deferred.RemoveAll(p => p.Slot == slot);
        _deferred.Add(pending);
    }

    internal static AudioClip DecodeClip(string path, Nus3BankTone tone, SdlAudioFormat format)
    {
        var clip = AudioClip.Load(path, format, TimeSpan.FromMinutes(2), sourceStreamIndex: tone.Subsong);
        if (tone.Loop && clip.LoopRegion is null && tone.LoopEndSample > tone.LoopStartSample && tone.SampleRate > 0)
        {
            var scale = (double)format.SampleRate / tone.SampleRate;
            var start = (int)Math.Round(tone.LoopStartSample * scale);
            var end = Math.Min(clip.FrameCount, (int)Math.Round(tone.LoopEndSample * scale));
            if (start >= 0 && end > start)
                clip = clip.WithLoopRegion(new AudioLoopRegion(start, end));
        }
        // A loop starts late once: only the sound itself comes round again, not the silence before it.
        if (tone.Loop && tone.Delay > TimeSpan.Zero && clip.LoopRegion is null)
            clip = clip.WithLoopRegion(new AudioLoopRegion(0, clip.FrameCount));
        return clip
            .WithPitch((int)MathF.Round(tone.PitchCents))
            .WithPan(tone.PanDegrees)
            .WithLeadingSilence(tone.Delay)
            .WithGain(tone.Gain);
    }

    private void startClip(AudioClip clip, PendingPlay pending)
    {
        if (_audio is null)
            return;
        if (pending.Slot >= 0 && _slots.TryGetValue(pending.Slot, out var slotState))
        {
            if (slotState.Muted)
                return;
            if (slotState.Handle is { } prev)
                _audio.Mixer.Stop(prev, TimeSpan.FromMilliseconds(15));
        }
        if (pending.IsBgm)
        {
            lock (_previewGate)
            {
                if (_bgmHandle is { } prevBgm)
                    _audio.Mixer.Stop(prevBgm, TimeSpan.FromMilliseconds(50));
            }
        }

        var handle = _audio.Mixer.Play(clip, pending.Bus, loop: pending.Loop);
        if (pending.IsBgm)
        {
            lock (_previewGate)
                _bgmHandle = handle;
        }
        if (pending.Slot >= 0)
        {
            if (!_slots.TryGetValue(pending.Slot, out var entry))
            {
                entry = new SlotEntry { Bank = pending.Bank, Tone = pending.Tone.Name };
                _slots[pending.Slot] = entry;
            }
            entry.Handle = handle;
        }
        if (!_byBank.TryGetValue(pending.Bank, out var list))
        {
            list = [];
            _byBank[pending.Bank] = list;
        }
        list.RemoveAll(h => !_audio.Mixer.IsPlaying(h));
        list.Add(handle);
    }

    private bool tryResolve(string bank, string toneName, out string path, out Nus3BankTone tone)
    {
        path = bankPath(bank);
        tone = default;
        var index = bankIndex(path, background: false).GetAwaiter().GetResult();
        if (index is null || index.PlayableStreamCount == 0)
            return false;

        if (index.TryGetTone(toneName, out tone))
            return true;

        if (string.IsNullOrEmpty(toneName) || index.PlayableStreamCount == 1)
            return index.TryGetTone("", out tone);

        return false;
    }

    /// <summary>Other installations' sound folders: the previews of songs only they have.</summary>
    public IReadOnlyList<string> OtherSoundRoots { get; init; } = [];

    private string bankPath(string bank)
    {
        var name = bank.EndsWith(".nus3bank", StringComparison.OrdinalIgnoreCase) ? bank : bank + ".nus3bank";
        var path = Path.Combine(_soundRoot, name);
        return OtherSoundRoots.Count == 0 || !bank.StartsWith("song_", StringComparison.OrdinalIgnoreCase) || File.Exists(path) ? path
            : OtherSoundRoots.Select(root => Path.Combine(root, name)).FirstOrDefault(File.Exists) ?? path;
    }

    private Task<Nus3BankIndex?> bankIndex(string path, bool background)
    {
        if (!_bankIndices.TryGetValue(path, out var index))
            _bankIndices[path] = index = background ? Task.Run(() => readBank(path)) : Task.FromResult(readBank(path));
        return index;
    }

    private static Nus3BankIndex? readBank(string path)
    {
        try { return Nus3BankIndex.Load(path); }
        catch (Exception exception) when (exception is IOException or InvalidDataException
            or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static AudioBus classifyBus(string bank, string tone)
    {
        // Music: bgm_, songs, the attract's demo and movie soundtracks.
        if (bank.StartsWith("bgm_", StringComparison.OrdinalIgnoreCase)
            || bank.StartsWith("song_", StringComparison.OrdinalIgnoreCase)
            || bank.StartsWith("attractdemo", StringComparison.OrdinalIgnoreCase)
            || bank.StartsWith("movie_", StringComparison.OrdinalIgnoreCase))
            return AudioBus.Bgm;
        // The menus' drum feedback keeps the drum volume, as the engine's menus do.
        if (bank.StartsWith("se_common", StringComparison.OrdinalIgnoreCase)
            && (tone.StartsWith("don_", StringComparison.OrdinalIgnoreCase) || tone.StartsWith("katsu_", StringComparison.OrdinalIgnoreCase)
                || tone == "don_big"))
            return AudioBus.DrumHit;
        if (bank.StartsWith("se_system", StringComparison.OrdinalIgnoreCase))
            return AudioBus.Coin;
        if (bank.StartsWith("voice_", StringComparison.OrdinalIgnoreCase))
            return AudioBus.Voice;
        return AudioBus.MenuSound;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        StopAll();
        if (!_ownsAudio)
            return;
        _audio?.Dispose();
        _device?.Dispose();
    }
}
