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

    /// <summary>Dimensions of the GPU <c>s_audio</c> texture (row 0 = log-frequency spectrum, row 1 = PCM waveform).</summary>
    public const int TextureWidth = 256;
    public const int TextureHeight = 2;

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
    private readonly int[] _specStart = new int[TextureWidth];
    private readonly int[] _specEnd = new int[TextureWidth];
    private readonly float[] _spectrum = new float[TextureWidth];
    private readonly float[] _waveform = new float[TextureWidth];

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
        for (var i = 0; i < TextureWidth; i++)
        {
            var f0 = fMin * MathF.Pow(ratio, (float)i / TextureWidth);
            var f1 = fMin * MathF.Pow(ratio, (float)(i + 1) / TextureWidth);
            var start = Math.Clamp((int)MathF.Floor(f0 * FftSize / sampleRate), 1, halfBins - 1);
            var end = Math.Clamp((int)MathF.Ceiling(f1 * FftSize / sampleRate), start, halfBins - 1);
            _specStart[i] = start;
            _specEnd[i] = end;
            _waveform[i] = 0.5f;
        }
    }

    /// <summary>
    /// Also analyse the 256-bin <see cref="Spectrum"/> and <see cref="Waveform"/> (only while a skin shader reads them).
    /// Turned off, they fall back to silence, so a shader shown again doesn't start from an old song's spectrum.
    /// </summary>
    public bool HighResolution
    {
        get;
        set
        {
            if (field && !value)
            {
                Array.Clear(_spectrum);
                Array.Fill(_waveform, 0.5f);
            }
            field = value;
        }
    }

    /// <summary>Levels for skin shaders' <c>u_skin_audio</c>: smoothed bass, mid, high and overall energy (0..1).</summary>
    public System.Numerics.Vector4 Levels
    {
        get
        {
            static float average(ReadOnlySpan<float> bands)
            {
                var sum = 0f;
                foreach (var band in bands)
                    sum += band;
                return sum / bands.Length;
            }
            return new(Bass, average(_bands.AsSpan(4, 5)), average(_bands.AsSpan(9, 6)), Energy);
        }
    }

    /// <summary>Smoothed perceptual magnitudes (0..1) from lowest bass (0) to highest treble (BandCount - 1).</summary>
    public ReadOnlySpan<float> Bands => _bands;

    /// <summary>High-resolution (256-bin) smoothed log-frequency spectrum (0..1) for GPU shaders (<c>s_audio</c> row 0).</summary>
    public ReadOnlySpan<float> Spectrum => _spectrum;

    /// <summary>256-sample mono PCM waveform (0..1, 0.5 = silence) for GPU shaders (<c>s_audio</c> row 1).</summary>
    public ReadOnlySpan<float> Waveform => _waveform;

    /// <summary>Packs <see cref="Spectrum"/> (row 0) and <see cref="Waveform"/> (row 1) into a 256×2 R8 buffer (512 bytes).</summary>
    public void CopyAudioTextureR8(Span<byte> destination)
    {
        const int required = TextureWidth * TextureHeight;
        if (destination.Length < required)
            throw new ArgumentException($"Expected at least {required} bytes.", nameof(destination));
        for (var i = 0; i < TextureWidth; i++)
        {
            destination[i] = (byte)Math.Clamp((int)MathF.Round(_spectrum[i] * 255f), 0, 255);
            destination[TextureWidth + i] = (byte)Math.Clamp((int)MathF.Round(_waveform[i] * 255f), 0, 255);
        }
    }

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

        // High-resolution 256-bin log-frequency spectrum + 256-sample waveform for GPU shaders (s_audio).
        const int waveStep = FftSize / TextureWidth;
        // The low log bins share the same few FFT bins: their level is measured once.
        int lastStart = -1, lastEnd = -1;
        var levelDb = 0f;
        for (var i = 0; HighResolution && i < TextureWidth; i++)
        {
            var start = _specStart[i];
            var end = _specEnd[i];
            if (start != lastStart || end != lastEnd)
            {
                var sumSq = 0f;
                for (var k = start; k <= end; k++)
                {
                    var re = _real[k] * scale;
                    var im = _imag[k] * scale;
                    sumSq += re * re + im * im;
                }
                levelDb = 20f * MathF.Log10(MathF.Sqrt(sumSq / (end - start + 1)) + 1e-6f);
                (lastStart, lastEnd) = (start, end);
            }
            var db = levelDb + 6f * i / (TextureWidth - 1);
            var norm = Math.Clamp((db - FloorDb) / (CeilingDb - FloorDb), 0f, 1f);
            var target = norm * MathF.Sqrt(norm);
            var current = _spectrum[i];
            var next = current + (target - current) * (target > current ? 0.50f : 0.18f);
            _spectrum[i] = next < 0.002f ? 0f : next;
            _waveform[i] = Math.Clamp(monoSamples[i * waveStep] * 0.5f + 0.5f, 0f, 1f);
        }
    }

    /// <summary>Smoothly decays all bands and energy toward zero when no music is playing.</summary>
    public void Decay()
    {
        for (var b = 0; b < BandCount; b++)
        {
            var next = _bands[b] * 0.84f;
            _bands[b] = next < 0.002f ? 0f : next;
        }
        for (var i = 0; HighResolution && i < TextureWidth; i++)
        {
            var next = _spectrum[i] * 0.84f;
            _spectrum[i] = next < 0.002f ? 0f : next;
            _waveform[i] += (0.5f - _waveform[i]) * 0.25f;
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
