namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// Fast, allocation-free music spectrum analyzer for skins (<c>music.fft</c>, <c>music.energy</c>, <c>music.bass</c>).
/// Runs a 1024-point Hann-windowed radix-2 FFT over the mixer's current music output and bins it into logarithmically
/// spaced perceptual bands (0..1) with smooth attack/release envelope following.
/// </summary>
public sealed class AudioSpectrum
{
    public const int FftSize = 1024;
    public const int BandCount = 16;

    private const float MinFrequencyHz = 40f;
    private const float MaxFrequencyHz = 14_000f;
    private const float FloorDb = -52f;
    private const float CeilingDb = -6f;

    private readonly int _sampleRate;
    private readonly float[] _window = new float[FftSize];
    private readonly float[] _samples = new float[FftSize];
    private readonly float[] _real = new float[FftSize];
    private readonly float[] _imag = new float[FftSize];
    private readonly int[] _bandStart = new int[BandCount];
    private readonly int[] _bandEnd = new int[BandCount];
    private readonly float[] _bands = new float[BandCount];

    public AudioSpectrum(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        _sampleRate = sampleRate;
        for (var i = 0; i < FftSize; i++)
            _window[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1)));

        var nyquist = sampleRate * 0.48f;
        var fMin = MathF.Min(MinFrequencyHz, nyquist * 0.1f);
        var fMax = MathF.Max(fMin * 2f, MathF.Min(MaxFrequencyHz, nyquist));
        var ratio = fMax / fMin;
        var halfBins = FftSize / 2;
        for (var b = 0; b < BandCount; b++)
        {
            var f0 = fMin * MathF.Pow(ratio, (float)b / BandCount);
            var f1 = fMin * MathF.Pow(ratio, (float)(b + 1) / BandCount);
            var start = Math.Clamp((int)MathF.Floor(f0 * FftSize / sampleRate), 1, halfBins - 1);
            var end = Math.Clamp((int)MathF.Ceiling(f1 * FftSize / sampleRate), start, halfBins - 1);
            _bandStart[b] = start;
            _bandEnd[b] = end;
        }
    }

    /// <summary>Smoothed perceptual magnitudes (0..1) from lowest bass (0) to highest treble (BandCount - 1).</summary>
    public ReadOnlySpan<float> Bands => _bands;

    /// <summary>Overall smoothed music energy (0..1).</summary>
    public float Energy { get; private set; }

    /// <summary>Smoothed low-frequency (bass) energy (0..1).</summary>
    public float Bass { get; private set; }

    /// <summary>Samples the mixer's current music output and updates <see cref="Bands"/>, <see cref="Energy"/> and <see cref="Bass"/>.</summary>
    public void Update(AudioMixer mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        if (mixer.SampleMusic(_samples))
            Update(_samples);
        else
            Decay();
    }

    /// <summary>Analyzes <see cref="FftSize"/> mono PCM samples (-1..1) and updates the smoothed bands.</summary>
    public void Update(ReadOnlySpan<float> monoSamples)
    {
        if (monoSamples.Length < FftSize)
            throw new ArgumentException($"Expected at least {FftSize} samples.", nameof(monoSamples));

        // Windowed copy into bit-reversed order for in-place Cooley-Tukey radix-2 FFT.
        var peak = 0f;
        for (var i = 0; i < FftSize; i++)
        {
            var s = monoSamples[i];
            var abs = MathF.Abs(s);
            if (abs > peak)
                peak = abs;
            var rev = bitReverse10(i);
            _real[rev] = s * _window[i];
            _imag[rev] = 0f;
        }

        if (peak < 1e-5f)
        {
            Decay();
            return;
        }

        fft(_real, _imag);

        // Normalize FFT magnitudes (Hann window coherent gain is 0.5, so scale by 4 / N).
        const float scale = 4f / FftSize;
        var bassSum = 0f;
        var energySum = 0f;
        var weightSum = 0f;
        for (var b = 0; b < BandCount; b++)
        {
            var start = _bandStart[b];
            var end = _bandEnd[b];
            var sumSq = 0f;
            var count = end - start + 1;
            for (var k = start; k <= end; k++)
            {
                var re = _real[k] * scale;
                var im = _imag[k] * scale;
                sumSq += re * re + im * im;
            }
            var rms = MathF.Sqrt(sumSq / count);
            // Mild high-frequency tilt (+6 dB across the spectrum) and power curve so transients stand out on loud mixes.
            var db = 20f * MathF.Log10(rms + 1e-6f) + 6f * b / (BandCount - 1);
            var norm = Math.Clamp((db - FloorDb) / (CeilingDb - FloorDb), 0f, 1f);
            var target = MathF.Pow(norm, 1.35f);
            var current = _bands[b];
            var next = current + (target - current) * (target > current ? 0.45f : 0.16f);
            _bands[b] = next < 0.002f ? 0f : next;

            if (b < 4)
                bassSum += _bands[b];
            var w = b < 6 ? 1.3f : 0.8f;
            energySum += _bands[b] * w;
            weightSum += w;
        }

        var bassTarget = bassSum / 4f;
        var energyTarget = energySum / weightSum;
        Bass = smooth(Bass, bassTarget, 0.30f, 0.12f);
        Energy = smooth(Energy, energyTarget, 0.26f, 0.10f);
    }

    /// <summary>Smoothly decays all bands and energy toward zero when no music is playing.</summary>
    public void Decay()
    {
        for (var b = 0; b < BandCount; b++)
        {
            var next = _bands[b] * 0.84f;
            _bands[b] = next < 0.002f ? 0f : next;
        }
        Bass = smooth(Bass, 0f, 0.30f, 0.14f);
        Energy = smooth(Energy, 0f, 0.26f, 0.12f);
    }

    private static float smooth(float current, float target, float attack, float release)
    {
        var next = current + (target - current) * (target > current ? attack : release);
        return next < 0.002f ? 0f : next;
    }

    private static int bitReverse10(int value)
    {
        var reversed = 0;
        for (var bit = 0; bit < 10; bit++)
        {
            reversed = (reversed << 1) | (value & 1);
            value >>= 1;
        }
        return reversed;
    }

    private static void fft(float[] real, float[] imag)
    {
        for (var size = 2; size <= FftSize; size <<= 1)
        {
            var half = size >> 1;
            var angleStep = -2f * MathF.PI / size;
            var wStepRe = MathF.Cos(angleStep);
            var wStepIm = MathF.Sin(angleStep);
            for (var start = 0; start < FftSize; start += size)
            {
                var wRe = 1f;
                var wIm = 0f;
                for (var k = 0; k < half; k++)
                {
                    var even = start + k;
                    var odd = even + half;
                    var tRe = wRe * real[odd] - wIm * imag[odd];
                    var tIm = wRe * imag[odd] + wIm * real[odd];
                    real[odd] = real[even] - tRe;
                    imag[odd] = imag[even] - tIm;
                    real[even] += tRe;
                    imag[even] += tIm;
                    var nextRe = wRe * wStepRe - wIm * wStepIm;
                    wIm = wRe * wStepIm + wIm * wStepRe;
                    wRe = nextRe;
                }
            }
        }
    }
}
