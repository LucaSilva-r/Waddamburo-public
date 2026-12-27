using System.Diagnostics;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// The song, the drum and the metronome. Times are the chart's (0 at its first measure) unless they are named the song's.
public sealed partial class ChartEditorSession
{
    private readonly AudioEngine? _audio;
    private EditorPlayback? _playback;
    private AudioStreamTransport? _transport;
    private AudioClip? _don, _ka, _tick, _accent, _pop;
    private Task<(string Path, float[] Pcm, Waveform Waveform)>? _loading;
    private string? _songPath, _songProblem;
    private Waveform? _waveform;
    private float[]? _pcm; // what the playback has too
    private static readonly SdlAudioFormat SilentFormat = new(48000, 2);

    private bool _playing, _metronome;
    private double _speed = 1, _time;
    private (double Time, long At) _silentClock;
    private TjaTimeline? _sounding;
    private readonly HashSet<TjaBeat> _playedIn = [];

    private double SongStart => (double)(ChartEditing.Number(_chart.Document.Header(_chart.Chart, "OFFSET")) ?? 0);

    private double SongTime(double time) => time - SongStart;

    private void openSounds(string folder)
    {
        if (_audio is null) return;
        var format = _audio.Mixer.Format;
        AudioClip load(string name, double hertz)
        {
            var file = Path.Combine(folder, name);
            return File.Exists(file) ? AudioClip.Load(file, format) : ClickTrack.Tone(format, hertz);
        }
        (_don, _ka, _tick, _accent) = (load("don.wav", 300), load("ka.wav", 900), ClickTrack.Tone(format, 1000), ClickTrack.Tone(format, 2000));
        _pop = Pop(format);
        _playback = new(format);
        _transport = _audio.PlayTransport(new ScheduledAudioSource(_playback, TimeSpan.Zero, TimeSpan.Zero));
    }

    // A burst of noise that falls off fast.
    private static AudioClip Pop(SdlAudioFormat format)
    {
        var random = new Random(1);
        var pcm = new float[format.SampleRate / 8 * format.Channels];
        for (var frame = 0; frame < pcm.Length / format.Channels; frame++)
        {
            var value = (float)((random.NextDouble() * 2 - 1) * .5 * Math.Exp(-frame / (format.SampleRate * .018)));
            for (var channel = 0; channel < format.Channels; channel++) pcm[frame * format.Channels + channel] = value;
        }
        return new(format, pcm);
    }

    /// <summary>Decodes a song in the background; null: none.</summary>
    private void loadSong(string? path)
    {
        if (path == _songPath) return;
        (_songPath, _songProblem, _waveform, _loading, _pcm, _guesses) = (path, null, null, null, null, null);
        _playback?.SetSong(null);
        if (path is null) return;
        if (!File.Exists(path))
        {
            _songProblem = $"{Path.GetFileName(path)} is not there.";
            return;
        }
        var format = _audio?.Mixer.Format ?? SilentFormat;
        _loading = Task.Run(() =>
        {
            var pcm = EditorPlayback.Decode(path, format);
            return (path, pcm, new Waveform(pcm, format.Channels, format.SampleRate));
        });
    }

    private void updatePlayback()
    {
        if (_loading is { IsCompleted: true } loaded)
        {
            _loading = null;
            if (loaded.IsCompletedSuccessfully)
            {
                _playback?.SetSong(loaded.Result.Pcm);
                (_waveform, _pcm) = (loaded.Result.Waveform, loaded.Result.Pcm);
            }
            else _songProblem = loaded.Exception!.GetBaseException().Message;
        }
        updateSounds();
        if (!_playing)
        {
            _time = _chart.Timeline.TimeAt(_chart.Cursor.Value);
            return;
        }
        _time = _playback is not null && _transport is not null && _audio!.Failure is null
            ? _playback.PositionAt(_audio.GetPosition(_transport)) + SongStart
            : _silentClock.Time + Stopwatch.GetElapsedTime(_silentClock.At).TotalSeconds * _speed;
        _chart.Cursor = TjaBeat.Near(Math.Max(0, _chart.Timeline.BeatAt(_time)));
        if (_settings.Loop && _chart.FullRange is var (start, end) && _time >= _chart.Timeline.TimeAt(end.Value)) play(_chart.Timeline.TimeAt(start.Value));
        else if (_time > Math.Max(_chart.Timeline.TimeAt(_chart.Timeline.End.Value), (_waveform?.Duration ?? 0) + SongStart)) stop();
    }

    private void togglePlay()
    {
        if (_playing) stop();
        else play(_settings.Loop && _chart.FullRange is var (start, end) && (_chart.Cursor < start || _chart.Cursor >= end)
            ? _chart.Timeline.TimeAt(start.Value) : _chart.Timeline.TimeAt(_chart.Cursor.Value));
    }

    private void play(double from)
    {
        _playing = true;
        _playedIn.Clear();
        _sounding = null;
        updateSounds();
        _silentClock = (from, Stopwatch.GetTimestamp());
        _time = from;
        _playback?.Play(SongTime(from), _speed);
    }

    private void stop()
    {
        _playing = false;
        _playback?.Play(SongTime(_time), 0);
    }

    /// <summary>Puts the cursor somewhere; the song goes on from there.</summary>
    private void seek(TjaBeat beat)
    {
        _chart.Cursor = beat;
        if (_playing) play(_chart.Timeline.TimeAt(_chart.Cursor.Value));
    }

    private void setSpeed(double speed)
    {
        _speed = Math.Clamp(Math.Round(speed, 2), .1, 2);
        if (_playing) play(_time);
    }

    // Heard as it is placed, or when the cursor comes to it.
    private void drum(char symbol)
    {
        if ((symbol is '2' or '4' or 'B' or 'b' ? _ka : _don) is { } clip) _audio?.Mixer.Play(clip, AudioBus.MenuSound, gain("SEVOL"));
        if (symbol is 'G' or 'g' && _ka is { } other) _audio?.Mixer.Play(other, AudioBus.MenuSound, gain("SEVOL"));
    }

    private float gain(string header) => (float)Math.Clamp((ChartValues.Number(_chart.Document.Header(_chart.Chart, header)) ?? 100) / 100, 0, 2) * _settings.Master * _settings.Master;

    private void updateSounds()
    {
        if (_playback is null) return;
        (_playback.SongVolume, _playback.SoundVolume) = (gain("SONGVOL"), gain("SEVOL"));
        if (ReferenceEquals(_sounding, _chart.Timeline)) return;
        var timeline = _sounding = _chart.Timeline;
        var sounds = new List<EditorSound>();
        void add(double beat, AudioClip clip, float volume = 1) => sounds.Add(new(SongTime(timeline.TimeAt(beat)), clip, volume));
        foreach (var item in timeline.Items)
        {
            // Heard when it was played in just now.
            if (item.Row != TjaRow.Notes || item.Value is "C" or "c" or "F" or "f" || _playedIn.Contains(item.Start)) continue;
            if (!item.IsLong)
            {
                var symbol = char.ToUpperInvariant(item.Value[0]);
                add(item.Start.Value, symbol is '2' or '4' or 'B' ? _ka! : _don!);
                if (symbol == 'G') add(item.Start.Value, _ka!);
                continue;
            }
            var (start, end) = (timeline.TimeAt(item.Start.Value), timeline.TimeAt(item.End.Value));
            // A balloon is hit as often as it asks for, the last one bursting it; a roll at the speed that was set.
            var hits = Math.Min(item.Hits > 0 ? item.Hits : (int)Math.Max(1, (end - start) * _settings.RollHits), 2000);
            for (var hit = 0; hit < hits; hit++)
            {
                var last = item.Hits > 0 && hit == hits - 1;
                sounds.Add(new(SongTime(item.Hits > 1 ? start + (end - start) * hit / (hits - 1) : start + hit / (double)_settings.RollHits), last ? _pop! : _don!, last ? _settings.BalloonVolume : 1));
            }
        }
        if (_metronome)
            foreach (var bar in timeline.Bars)
                for (var beat = bar.Start; beat < bar.End; beat += 1) add(beat.Value, beat == bar.Start ? _accent! : _tick!, _settings.MetronomeVolume);
        _playback.SetSounds([.. sounds.OrderBy(static sound => sound.Time)]);
    }
}
