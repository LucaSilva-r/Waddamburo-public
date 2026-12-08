using System.Globalization;
using System.Text;

namespace Waddamburo.Lumen.Runtime;

/// <summary>
/// A bound field's "format": its text with each {…} replaced by the value: {} as it is, {,} a whole number grouped in
/// thousands (1,004,280), {%} a 0..1 value as a whole percent, {.1} with that many decimals ({%.1}: a percent with one).
/// No format: the value as a script would see it.
/// </summary>
public static class LumenFormat
{
    public static string Apply(string? format, LumenHostValue value, string plain)
    {
        if (format is null)
            return plain;
        var text = new StringBuilder();
        for (var i = 0; i < format.Length; i++)
        {
            var close = format[i] == '{' ? format.IndexOf('}', i) : -1;
            if (close < 0)
            {
                text.Append(format[i]);
                continue;
            }
            text.Append(one(format[(i + 1)..close], value, plain));
            i = close;
        }
        return text.ToString();
    }

    private static string one(string spec, LumenHostValue value, string plain)
    {
        if (spec.Length == 0 || value.Kind != LumenHostValueKind.Number)
            return plain;
        var number = value.AsNumber();
        var percent = spec.StartsWith('%');
        if (percent)
        {
            number *= 100;
            spec = spec[1..];
        }
        var decimals = spec.StartsWith('.') && int.TryParse(spec.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var places)
            ? Math.Clamp(places, 0, 6) : 0;
        var grouped = spec == ",";
        var shown = Math.Round(number, decimals, MidpointRounding.AwayFromZero)
            .ToString((grouped ? "#,0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : ""), CultureInfo.InvariantCulture);
        return percent ? shown + "%" : shown;
    }
}
