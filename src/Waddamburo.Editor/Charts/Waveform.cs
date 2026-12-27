namespace Waddamburo.Editor;

/// <summary>A song's loudness for drawing, at any zoom.</summary>
public sealed class Waveform
{
    private const int FramesPerPeak = 128;
    private readonly List<float[]> _levels = [];
    private readonly double _peaksPerSecond;

    public Waveform(ReadOnlySpan<float> pcm, int channels, int sampleRate)
    {
        _peaksPerSecond = (double)sampleRate / FramesPerPeak;
        Duration = (double)pcm.Length / channels / sampleRate;
        var size = FramesPerPeak * channels;
        var peaks = new float[(pcm.Length + size - 1) / size];
        for (var index = 0; index < peaks.Length; index++)
        {
            var most = 0f;
            foreach (var sample in pcm.Slice(index * size, Math.Min(size, pcm.Length - index * size))) most = Math.Max(most, Math.Abs(sample));
            peaks[index] = Math.Min(1, most);
        }
        _levels.Add(peaks);
        while (peaks.Length > 1)
        {
            var half = new float[(peaks.Length + 1) / 2];
            for (var index = 0; index < peaks.Length; index++) half[index / 2] = Math.Max(half[index / 2], peaks[index]);
            _levels.Add(peaks = half);
        }
    }

    public double Duration { get; }

    /// <summary>The loudest it is between two times, 0 to 1; 0 outside the song.</summary>
    public float Peak(double from, double to)
    {
        var span = (to - from) * _peaksPerSecond;
        var level = Math.Clamp((int)Math.Log2(Math.Max(1, span)), 0, _levels.Count - 1);
        var peaks = _levels[level];
        var scale = _peaksPerSecond / (1 << level);
        var most = 0f;
        for (var index = Math.Max(0, (int)Math.Floor(from * scale)); index < peaks.Length && index <= to * scale; index++) most = Math.Max(most, peaks[index]);
        return most;
    }
}
