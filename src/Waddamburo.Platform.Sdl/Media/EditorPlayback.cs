namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// A chart editor's sound: a song from any place at any speed (its pitch kept), and short sounds (notes, a metronome)
/// at exact times over it. It plays on, silent, while stopped; positions are seconds in the song and may be before its
/// start or past its end.
/// </summary>
/// <param name="format">The mixer's.</param>
public sealed class EditorPlayback(SdlAudioFormat format) : IAudioStreamSource
{
    private const int BlockFrames = 256;
    private readonly object _gate = new();
    private readonly List<(AudioClip Clip, int At, float Volume)> _sounding = [];
    // Where the song was from an output frame on: changes are heard a little after they are asked for.
    private readonly List<(long Frame, double Position, double Rate)> _changes = [(0, 0, 0)];
    private float[]? _pcm;
    private ScrubAudioSource? _song;
    private EditorSound[] _sounds = [];
    private double _position, _rate;
    private bool _changed;
    private long _produced;

    public SdlAudioFormat Format => format;
    public bool IsCompleted => false;
    public Exception? Failure => null;

    public float SongVolume { get; set; } = 1;
    public float SoundVolume { get; set; } = 1;

    /// <summary>The whole song in the mixer's format; null: none.</summary>
    public void SetSong(float[]? pcm)
    {
        lock (_gate) (_pcm, _song) = (pcm, cue(pcm));
    }

    /// <summary>A whole song file in a format.</summary>
    public static float[] Decode(string path, SdlAudioFormat format)
    {
        using var stream = File.OpenRead(path);
        using var decoder = NativeAudioDecoder.Open(stream, checked((uint)format.SampleRate), checked((uint)format.Channels));
        var pcm = new List<float>(format.SampleRate * format.Channels * 180);
        var block = new float[8192 * format.Channels];
        for (int read; (read = decoder.Read(block)) > 0;) pcm.AddRange(block.AsSpan(0, read));
        return [.. pcm];
    }

    /// <summary>What sounds over the song, by time.</summary>
    public void SetSounds(EditorSound[] sounds)
    {
        lock (_gate) _sounds = sounds;
    }

    /// <summary>Goes on from a place at a speed; 0 stops there.</summary>
    public void Play(double position, double rate)
    {
        lock (_gate)
        {
            (_position, _rate, _changed) = (position, Math.Clamp(rate, 0, 2), true);
            _sounding.Clear();
            _song = cue(_pcm); // the one that played would only drift to a place near by
        }
    }

    // Its clock stands still: each block says exactly where it starts.
    private ScrubAudioSource? cue(float[]? pcm) => pcm is null ? null : ScrubAudioSource.FromPcm(format, pcm, new FrozenTime());

    /// <summary>The place in the song heard at a place of this stream (<see cref="AudioEngine.GetPosition"/>).</summary>
    public double PositionAt(TimeSpan heard)
    {
        var frame = heard.TotalSeconds * format.SampleRate;
        lock (_gate)
        {
            // Asked for and not heard yet: already there, so that a cursor never jumps back.
            if (_changed) return _position;
            while (_changes.Count > 1 && _changes[1].Frame <= frame) _changes.RemoveAt(0);
            var (from, position, rate) = _changes[^1];
            return position + Math.Max(0, frame - from) / format.SampleRate * rate;
        }
    }

    public int Read(Span<float> interleavedDestination)
    {
        var channels = format.Channels;
        interleavedDestination.Clear();
        lock (_gate)
        {
            if (_changed) _changes.Add((_produced, _position, _rate));
            _changed = false;
            for (var done = 0; done < interleavedDestination.Length;)
            {
                var block = interleavedDestination.Slice(done, Math.Min(BlockFrames * channels, interleavedDestination.Length - done));
                read(block, block.Length / channels);
                done += block.Length;
            }
        }
        return interleavedDestination.Length;
    }

    private void read(Span<float> block, int frames)
    {
        var channels = format.Channels;
        if (_song is { } song)
        {
            song.Follow(TimeSpan.FromSeconds(_position), _rate, keepPitch: true);
            song.Read(block);
            var volume = SongVolume;
            foreach (ref var sample in block) sample *= volume;
        }
        for (var index = _sounding.Count - 1; index >= 0; index--)
        {
            var (clip, at, volume) = _sounding[index];
            _sounding[index] = (clip, mix(block, clip, at, volume), volume);
            if (_sounding[index].At >= clip.FrameCount) _sounding.RemoveAt(index);
        }
        if (_rate > 0)
        {
            var end = _position + frames * _rate / format.SampleRate;
            for (var index = firstFrom(_position); index < _sounds.Length && _sounds[index].Time < end; index++)
            {
                var (time, clip, volume) = _sounds[index];
                var start = Math.Clamp((int)((time - _position) / _rate * format.SampleRate), 0, frames - 1);
                if (mix(block[(start * channels)..], clip, 0, volume) is var at && at < clip.FrameCount) _sounding.Add((clip, at, volume));
            }
            _position = end;
        }
        _produced += frames;
    }

    private int mix(Span<float> block, AudioClip clip, int at, float volume)
    {
        var samples = clip.Samples[(at * format.Channels)..];
        var count = Math.Min(samples.Length, block.Length);
        volume *= SoundVolume;
        for (var index = 0; index < count; index++) block[index] += samples[index] * volume;
        return at + count / format.Channels;
    }

    private int firstFrom(double time)
    {
        var (low, high) = (0, _sounds.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_sounds[middle].Time < time) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    public void Dispose()
    {
    }

    private sealed class FrozenTime : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}

/// <summary>A short sound at a place in the song, in seconds.</summary>
public readonly record struct EditorSound(double Time, AudioClip Clip, float Volume = 1);
