namespace Waddamburo.Editor;

/// <summary>
/// A song's tempo and the time of a beat, from its sound: how strongly the attacks of the whole song keep to one pulse.
/// For songs of a constant tempo.
/// </summary>
public static class TempoGuess
{
    private const double FrameRate = 200;

    /// <param name="pcm">Interleaved.</param>
    /// <param name="channels">Of them.</param>
    /// <param name="sampleRate">Of them.</param>
    /// <param name="fixedTempo">Only where its beats are, or null.</param>
    /// <returns>The likeliest first: the tempo and the seconds from the song's start to its first beat.</returns>
    public static (double Tempo, double FirstBeat)[] Analyze(float[] pcm, int channels, int sampleRate, double? fixedTempo = null)
    {
        var (attacks, start) = attacksOf(pcm, channels, sampleRate);
        if (attacks.Length < FrameRate || attacks.Max() <= 0) return [];
        if (fixedTempo is { } tempo) return [(tempo, firstBeat(attacks, tempo, start))];

        // A peak is as wide as one beat over the song: finer steps than that, or it falls between two.
        var step = Math.Clamp(15 / (attacks.Length / FrameRate), .01, .25);
        var scores = new double[(int)((300 - 60) / step) + 1];
        Parallel.For(0, scores.Length, index => scores[index] = score(attacks, 60 + index * step));
        var found = new List<(double Tempo, double FirstBeat)>();
        foreach (var index in Enumerable.Range(1, scores.Length - 2).Where(at => scores[at] >= scores[at - 1] && scores[at] > scores[at + 1]).OrderByDescending(at => scores[at]))
        {
            var best = 60 + index * step;
            for (var by = step / 2; by > .0005; by /= 2)
                best = new[] { best - by, best, best + by }.MaxBy(candidate => score(attacks, candidate));
            // Almost every song has a whole tempo, and nearly as good a score is not evidence for another.
            foreach (var round in new[] { Math.Round(best), Math.Round(best * 2) / 2 })
                if (Math.Abs(round - best) < .06 && score(attacks, round) > score(attacks, best) * .97) { best = round; break; }
            best = Math.Round(best, 3);
            if (found.Any(other => Math.Abs(other.Tempo - best) < 1)) continue;
            found.Add((best, firstBeat(attacks, best, start)));
            if (found.Count == 4) break;
        }
        return [.. found];
    }

    // How much louder it gets, 200 times a second, low and high apart so that a bass drum counts under a loud song.
    private static (float[] Attacks, double Start) attacksOf(float[] pcm, int channels, int sampleRate)
    {
        var hop = (int)(sampleRate / FrameRate);
        var frames = pcm.Length / channels / hop;
        var attacks = new float[frames];
        double low = 0, previousLow = 0, previousHigh = 0;
        var smoothing = 1 - Math.Exp(-2 * Math.PI * 150 / sampleRate);
        var start = -1d;
        for (var frame = 0; frame < frames; frame++)
        {
            double lows = 0, highs = 0;
            for (var index = frame * hop; index < (frame + 1) * hop; index++)
            {
                double sample = 0;
                for (var channel = 0; channel < channels; channel++) sample += pcm[index * channels + channel];
                sample /= channels;
                low += (sample - low) * smoothing;
                lows += low * low;
                highs += (sample - low) * (sample - low);
            }
            var (lowLevel, highLevel) = (Math.Log(1 + 1000 * lows / hop), Math.Log(1 + 1000 * highs / hop));
            attacks[frame] = (float)(Math.Max(0, lowLevel - previousLow) + Math.Max(0, highLevel - previousHigh));
            (previousLow, previousHigh) = (lowLevel, highLevel);
            if (start < 0 && lowLevel + highLevel > .5) start = frame / FrameRate;
        }
        return (attacks, Math.Max(0, start));
    }

    // The pulse and its halves; a slow tempo's are strong whatever the song, so the usual ones weigh more.
    private static double score(float[] attacks, double tempo)
    {
        var usual = Math.Exp(-.5 * Math.Pow(Math.Log2(tempo / 150) / .8, 2));
        return (abs(pulse(attacks, tempo / 60)) + .6 * abs(pulse(attacks, tempo / 30)) + .3 * abs(pulse(attacks, tempo / 15))) * usual;

        static double abs((double Real, double Imaginary) value) => Math.Sqrt(value.Real * value.Real + value.Imaginary * value.Imaginary);
    }

    private static (double Real, double Imaginary) pulse(float[] attacks, double hertz)
    {
        // One turning number instead of a sine a frame.
        var (sine, cosine) = Math.SinCos(-2 * Math.PI * hertz / FrameRate);
        double real = 0, imaginary = 0, x = 1, y = 0;
        foreach (var attack in attacks)
        {
            real += attack * x;
            imaginary += attack * y;
            (x, y) = (x * cosine - y * sine, x * sine + y * cosine);
        }
        return (real, imaginary);
    }

    private static double firstBeat(float[] attacks, double tempo, double start)
    {
        var beat = 60 / tempo;
        // Where the most attacks fall within a beat.
        var bins = new double[Math.Max(8, (int)(beat * FrameRate))];
        for (var frame = 0; frame < attacks.Length; frame++) bins[(int)(frame / FrameRate / beat % 1 * bins.Length)] += attacks[frame];
        double at(int index) => bins[(index + bins.Length) % bins.Length];
        var best = Enumerable.Range(0, bins.Length).MaxBy(index => at(index - 1) * .5 + at(index) + at(index + 1) * .5);
        var weight = at(best - 1) + at(best) + at(best + 1);
        var center = best + (weight > 0 ? (at(best + 1) - at(best - 1)) / weight : 0);
        var phase = center / bins.Length * beat;
        // The one the song starts at.
        return phase + Math.Ceiling((start - phase) / beat - .25) * beat;
    }
}
