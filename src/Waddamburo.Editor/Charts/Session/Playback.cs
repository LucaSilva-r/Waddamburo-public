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
    private AudioClip? _don, _ka, _tick, _accent;
    private Task<(string Path, float[] Pcm, Waveform Waveform)>? _loading;
    private string? _songPath, _songProblem;
    private Waveform? _waveform;

    private bool _playing, _metronome, _loopRange;
    private double _speed = 1, _time;
    private float _songVolume = .8f, _drumVolume = .8f;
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
        _playback = new(format);
        _transport = _audio.PlayTransport(new ScheduledAudioSource(_playback, TimeSpan.Zero, TimeSpan.Zero));
    }

    /// <summary>Decodes a song in the background; null: none.</summary>
    private void loadSong(string? path)
    {
        if (path == _songPath) return;
        (_songPath, _songProblem, _waveform, _loading) = (path, null, null, null);
        _playback?.SetSong(null);
        if (path is null) return;
        if (!File.Exists(path))
        {
            _songProblem = $"{Path.GetFileName(path)} is not there.";
            return;
        }
        var format = _audio?.Mixer.Format ?? new SdlAudioFormat(48000, 2);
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
                _waveform = loaded.Result.Waveform;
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
        if (_loopRange && _chart.FullRange is var (start, end) && _time >= _chart.Timeline.TimeAt(end.Value)) play(_chart.Timeline.TimeAt(start.Value));
        else if (_time > Math.Max(_chart.Timeline.TimeAt(_chart.Timeline.End.Value), (_waveform?.Duration ?? 0) + SongStart)) stop();
    }

    private void togglePlay()
    {
        if (_playing) stop();
        else play(_loopRange && _chart.FullRange is var (start, end) && (_chart.Cursor < start || _chart.Cursor >= end)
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

    private void drum(bool ka)
    {
        if ((ka ? _ka : _don) is { } clip) _audio?.Mixer.Play(clip, AudioBus.MenuSound, _drumVolume);
    }

    private void updateSounds()
    {
        if (_playback is null) return;
        (_playback.SongVolume, _playback.SoundVolume) = (_songVolume * _songVolume, _drumVolume * _drumVolume);
        if (ReferenceEquals(_sounding, _chart.Timeline)) return;
        var timeline = _sounding = _chart.Timeline;
        var sounds = new List<(double Time, AudioClip Clip)>();
        void add(double beat, AudioClip clip) => sounds.Add((SongTime(timeline.TimeAt(beat)), clip));
        foreach (var item in timeline.Items)
        {
            // Heard when it was played in just now.
            if (item.Row != TjaRow.Notes || _playedIn.Contains(item.Start)) continue;
            if (!item.IsLong) add(item.Start.Value, item.Value[0] is '2' or '4' or 'B' or 'b' ? _ka! : _don!);
            else if (item.Hits > 0)
                for (var hit = 0; hit < Math.Min(item.Hits, 1000); hit++) add(item.Start.Value + item.Length.Value * hit / item.Hits, _don!);
            else
                for (var beat = item.Start.Value; beat < item.End.Value; beat += .25) add(beat, _don!);
        }
        if (_metronome)
            foreach (var bar in timeline.Bars)
                for (var beat = bar.Start; beat < bar.End; beat += 1) add(beat.Value, beat == bar.Start ? _accent! : _tick!);
        _playback.SetSounds([.. sounds.OrderBy(static sound => sound.Time)]);
    }
}
