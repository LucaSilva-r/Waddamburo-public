using System.Globalization;
using System.Text;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

/// <summary>
/// Chart items as the text PeepoDrumKit copies, so that they paste from one program into the other: a line an item,
/// places in ticks (10080 a beat) from the first one.
/// </summary>
public static class ChartClipboard
{
    private const string Header = "// PeepoDrumKit Clipboard";
    private const int Ticks = 10080;
    // By PeepoDrumKit's number for each kind.
    private const string Symbols = "13245679";
    private static readonly string[] ScrollTypes = ["NM", "HB", "BM"];

    public static string Write(IEnumerable<TjaItem> items)
    {
        var ordered = items.OrderBy(static item => item.Start).ThenBy(static item => item.Row).ToArray();
        if (ordered.Length == 0) return "";
        var text = new StringBuilder(Header).Append('\n');
        foreach (var item in ordered)
        {
            var at = ticks(item.Start - ordered[0].Start);
            var line = item.Row switch
            {
                TjaRow.Notes when Symbols.IndexOf(item.Value[0], StringComparison.Ordinal) is >= 0 and var kind =>
                    $"Note {{ {at}, {ticks(item.Length)}, {kind}, {item.Hits}, 0 }};",
                TjaRow.Tempo => $"Tempo {{ {at}, {item.Value} }};",
                TjaRow.Meter => $"TimeSignature {{ {at}, {item.Value.Replace("/", ", ", StringComparison.Ordinal)} }};",
                TjaRow.Scroll => $"ScrollSpeed {{ {at}, {item.Value} }};",
                TjaRow.BarLine => $"BarLine {{ {at}, {(item.Value == "ON" ? 1 : 0)} }};",
                TjaRow.GoGo => $"GoGo {{ {at}, {ticks(item.Length)} }};",
                TjaRow.Lyric => $"Lyric {{ {at}, {item.Value} }};",
                TjaRow.Comment => $"Comment {{ {at}, {item.Value} }};",
                TjaRow.ScrollType => $"ScrollType {{ {at}, {Array.IndexOf(ScrollTypes, item.Value)} }};",
                // Ours alone: PeepoDrumKit skips a line it does not know.
                _ => $"Tja.{item.Row} {{ {at}, {item.Value} }};",
            };
            text.Append(line).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>The items, from place 0; null when the text is no copy. Lines that cannot be read are left out.</summary>
    public static IReadOnlyList<TjaItem>? Read(string text)
    {
        if (!text.StartsWith(Header, StringComparison.Ordinal)) return null;
        var items = new List<TjaItem>();
        foreach (var line in text.Split('\n').Select(static line => line.Trim()))
        {
            var (open, close) = (line.IndexOf('{', StringComparison.Ordinal), line.LastIndexOf('}'));
            if (open < 0 || close < open) continue;
            var name = line[..open].Trim();
            var body = line[(open + 1)..close].Trim();
            var comma = body.IndexOf(',', StringComparison.Ordinal);
            if (comma < 0 || beat(body[..comma]) is not { } at) continue;
            var rest = body[(comma + 1)..].Trim();
            var parts = rest.Split(',', StringSplitOptions.TrimEntries);
            var item = name switch
            {
                "Note" when parts.Length >= 3 && beat(parts[0]) is { } length && int.TryParse(parts[1], out var kind) && kind >= 0 && kind < Symbols.Length
                    && int.TryParse(parts[2], out var hits) => new TjaItem(TjaRow.Notes, at, Symbols[kind].ToString(), length, hits),
                "Tempo" => new(TjaRow.Tempo, at, rest),
                "TimeSignature" when parts.Length == 2 => new(TjaRow.Meter, at, $"{parts[0]}/{parts[1]}"),
                "ScrollSpeed" => new(TjaRow.Scroll, at, rest),
                "BarLine" => new(TjaRow.BarLine, at, rest is "0" ? "OFF" : "ON"),
                "GoGo" when beat(parts[0]) is { } length => new(TjaRow.GoGo, at, "", length),
                "Lyric" => new(TjaRow.Lyric, at, rest),
                "Comment" => new(TjaRow.Comment, at, rest),
                "ScrollType" when int.TryParse(rest, out var type) && type >= 0 && type < ScrollTypes.Length => new(TjaRow.ScrollType, at, ScrollTypes[type]),
                _ when name.StartsWith("Tja.", StringComparison.Ordinal) && Enum.TryParse<TjaRow>(name[4..], out var row) && Enum.IsDefined(row) => new(row, at, rest),
                _ => (TjaItem?)null,
            };
            if (item is { IsValid: true }) items.Add(item);
        }
        return items;
    }

    private static long ticks(TjaBeat beat) => (long)Math.Round(beat.Value * Ticks);

    private static TjaBeat? beat(string text) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks) && ticks >= 0 ? new(ticks, Ticks) : null;
}
