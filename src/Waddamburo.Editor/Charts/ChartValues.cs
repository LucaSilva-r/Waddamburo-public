using System.Globalization;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

/// <summary>The numbers in an event's text, and back.</summary>
public static class ChartValues
{
    public static string Number(double value) => TjaDocument.Number(Math.Round((decimal)Math.Clamp(value, -1e9, 1e9), 9));

    public static double? Number(string? text) => (double?)ChartEditing.Number(text);

    /// <summary>"1.5", "2i" or "1-0.5i": along the lane and down, or null.</summary>
    public static (double X, double Y)? Complex(string? text)
    {
        text = text?.Replace(" ", "", StringComparison.Ordinal) ?? "";
        if (!text.EndsWith('i') && !text.EndsWith('I')) return Number(text) is { } real ? (real, 0) : null;
        text = text[..^1];
        // The sign the second number starts with, not one of the first or of an exponent.
        var split = text.Length - 1;
        while (split > 0 && !(text[split] is '+' or '-' && text[split - 1] is not ('e' or 'E'))) split--;
        var (first, second) = split > 0 ? (text[..split], text[split..]) : ("0", text);
        if (second is "" or "+" or "-") second += "1";
        return Number(first) is { } x && double.TryParse(second, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && double.IsFinite(y) ? (x, y) : null;
    }

    public static string Complex(double x, double y)
    {
        var (across, down) = (Number(x), Number(y));
        return down == "0" ? across : across == "0" ? down + "i" : $"{across}{(down[0] == '-' ? "" : "+")}{down}i";
    }

    /// <summary>#JPOSSCROLL: how long the judgement circle moves and by how many pixels to the right and down.</summary>
    public static (double Seconds, double X, double Y)? JudgeMove(string? text)
    {
        var parts = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || Number(parts[0]) is not { } seconds || Complex(parts[1]) is not var (x, y)) return null;
        var next = 2;
        if (parts.Length > next && parts[next].EndsWith('i') && Complex(parts[next]) is { } down) (y, next) = (down.Y, next + 1);
        // Direction 0, or none: to the left.
        var sign = parts.Length > next && Number(parts[next]) is not (0 or null) ? 1 : -1;
        return (seconds, x * sign, y * sign);
    }

    public static string JudgeMove(double seconds, double x, double y) => $"{Number(seconds)} {Complex(x, y)} 1";

    /// <summary>#SUDDEN: seconds before its hit a note appears and starts to move.</summary>
    public static (double Appear, double Move)? Sudden(string? text)
    {
        var parts = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && Number(parts[0]) is { } appear && Number(parts[1]) is { } move ? (appear, move) : null;
    }

    public static string Sudden(double appear, double move) => $"{Number(appear)} {Number(move)}";

    public static (int Beats, int Unit) Meter(string? text)
    {
        var parts = (text ?? "4/4").Split('/');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var beats)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var unit) ? (beats, unit) : (4, 4);
    }
}

public enum ChartCurve { Linear, EaseIn, EaseOut, Geometric, Random }

/// <summary>Values between a first and a last one.</summary>
public static class ChartCurves
{
    // The strength. Eases: 0 straight, 1 a square's curve, 2 a step. Geometric: how much later it grows.
    public static double At(ChartCurve curve, double strength, double from, double to, double t)
    {
        if (curve == ChartCurve.Geometric)
        {
            var bend = from <= to ? strength : 1 / strength;
            var at = Math.Pow(t, bend);
            if (from != 0 && to != 0 && from < 0 == to < 0) return from * Math.Pow(to / from, at);
            // Through 0 there is no ratio: along a logarithm that is straight near 0.
            var scale = Math.Max(Math.Max(Math.Abs(from), Math.Abs(to)) * .01, 1e-6);
            double log(double value) => Math.CopySign(Math.Log(1 + Math.Abs(value) / scale), value);
            var between = log(from) + (log(to) - log(from)) * at;
            return Math.CopySign(scale * (Math.Exp(Math.Abs(between)) - 1), between);
        }
        if (curve is ChartCurve.EaseIn or ChartCurve.EaseOut)
        {
            var eased = curve == ChartCurve.EaseIn ? t * t : 1 - (1 - t) * (1 - t);
            t = strength <= 1 ? t + (eased - t) * strength : eased + ((t < .5 ? 0 : 1) - eased) * (strength - 1);
        }
        return from + (to - from) * t;
    }
}
