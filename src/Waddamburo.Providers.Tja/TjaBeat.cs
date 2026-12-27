namespace Waddamburo.Providers.Tja;

/// <summary>An exact number of beats (quarter notes) from a chart's start, always in lowest terms.</summary>
public readonly record struct TjaBeat : IComparable<TjaBeat>
{
    private readonly long _others; // Denominator - 1, so that default is 0

    public TjaBeat(long numerator, long denominator = 1)
    {
        ArgumentOutOfRangeException.ThrowIfZero(denominator);
        var divisor = TjaPosition.Gcd(Math.Abs(numerator), Math.Abs(denominator)) * Math.Sign(denominator);
        Numerator = numerator / divisor;
        _others = denominator / divisor - 1;
    }

    public static TjaBeat Zero => default;

    public long Numerator { get; }

    public long Denominator => _others + 1;

    public double Value => (double)Numerator / Denominator;

    public TjaBeat Abs => new(Math.Abs(Numerator), Denominator);

    /// <summary>The last multiple of <paramref name="step"/> not after this.</summary>
    public TjaBeat Floor(TjaBeat step)
    {
        var count = this / step;
        return step * new TjaBeat(Math.DivRem(count.Numerator, count.Denominator) is var (whole, rest) && rest < 0 ? whole - 1 : whole);
    }

    public TjaBeat Ceiling(TjaBeat step) => Floor(step) is var floor && floor == this ? floor : floor + step;

    /// <summary>The nearest multiple of <paramref name="step"/>, the later one from the middle.</summary>
    public TjaBeat Round(TjaBeat step) => (this + step / 2).Floor(step);

    /// <summary>The closest beat a 64th of a 1/192 grid step can tell: for a place that is about to be put on a grid.</summary>
    public static TjaBeat Near(double beats) => new((long)Math.Round(beats * 3072 * 105), 3072 * 105);

    public int CompareTo(TjaBeat other) => ((Int128)Numerator * other.Denominator).CompareTo((Int128)other.Numerator * Denominator);

    public static implicit operator TjaBeat(int beats) => new(beats);

    public static TjaBeat operator +(TjaBeat left, TjaBeat right) =>
        make((Int128)left.Numerator * right.Denominator + (Int128)right.Numerator * left.Denominator, (Int128)left.Denominator * right.Denominator);
    public static TjaBeat operator -(TjaBeat left, TjaBeat right) => left + new TjaBeat(-right.Numerator, right.Denominator);
    public static TjaBeat operator *(TjaBeat left, TjaBeat right) =>
        make((Int128)left.Numerator * right.Numerator, (Int128)left.Denominator * right.Denominator);
    public static TjaBeat operator /(TjaBeat left, TjaBeat right) =>
        make((Int128)left.Numerator * right.Denominator, (Int128)left.Denominator * right.Numerator);
    public static bool operator <(TjaBeat left, TjaBeat right) => left.CompareTo(right) < 0;
    public static bool operator >(TjaBeat left, TjaBeat right) => left.CompareTo(right) > 0;
    public static bool operator <=(TjaBeat left, TjaBeat right) => left.CompareTo(right) <= 0;
    public static bool operator >=(TjaBeat left, TjaBeat right) => left.CompareTo(right) >= 0;

    public static TjaBeat Min(TjaBeat left, TjaBeat right) => right < left ? right : left;
    public static TjaBeat Max(TjaBeat left, TjaBeat right) => left < right ? right : left;

    public override string ToString() => Denominator == 1 ? $"{Numerator}" : $"{Numerator}/{Denominator}";

    private static TjaBeat make(Int128 numerator, Int128 denominator)
    {
        if (denominator == 0) throw new DivideByZeroException();
        var (a, b) = (Int128.Abs(numerator), Int128.Abs(denominator));
        while (b != 0) (a, b) = (b, a % b);
        return new(checked((long)(numerator / a)), checked((long)(denominator / a)));
    }
}
