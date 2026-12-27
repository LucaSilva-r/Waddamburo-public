using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Waddamburo.Providers.Tja;

/// <summary>
/// A TJA file for editing. Nothing in it is ever dropped: what was not edited is written back byte for byte, unknown
/// headers, commands and notes included, and what was edited is written the way PeepoDrumKit writes it. Immutable, so an
/// undo step is the document before it.
/// </summary>
public sealed class TjaDocument
{
    private static readonly UTF8Encoding Utf8WithBom = new(true, true);

    // Headers before each chart's #START, then what follows the last #END: whole lines with their line ends.
    private readonly ImmutableArray<ImmutableArray<string>> _headers;
    private readonly Encoding _encoding;
    private readonly string _newLine;
    private readonly byte[] _original;
    private readonly string _originalText;

    private TjaDocument(ImmutableArray<ImmutableArray<string>> headers, ImmutableArray<TjaChart> charts, Encoding encoding, string newLine,
        byte[] original, string originalText) =>
        (_headers, Charts, _encoding, _newLine, _original, _originalText) = (headers, charts, encoding, newLine, original, originalText);

    /// <summary>Every #START in file order.</summary>
    public ImmutableArray<TjaChart> Charts { get; }

    /// <exception cref="DecoderFallbackException">Neither Unicode nor Shift-JIS.</exception>
    public static TjaDocument Read(ReadOnlySpan<byte> bytes)
    {
        var text = TjaMetadataReader.Decode(bytes, out var encoding);
        var headers = ImmutableArray.CreateBuilder<ImmutableArray<string>>();
        var charts = ImmutableArray.CreateBuilder<TjaChart>();
        var block = ImmutableArray.CreateBuilder<string>();
        for (var at = 0; at < text.Length;)
        {
            var line = text[at..lineEnd(text, at).Next];
            at += line.Length;
            if (!TjaMetadataReader.StripComment(line).Trim().StartsWith("#START", StringComparison.OrdinalIgnoreCase))
            {
                block.Add(line);
                continue;
            }
            headers.Add(block.ToImmutable());
            block.Clear();
            charts.Add(readChart(text, line, ref at));
        }
        headers.Add(block.ToImmutable());
        var newLine = lineEnd(text, 0) is var first && first.Next > first.Content ? text[first.Content..first.Next] : "\n";
        var document = new TjaDocument(headers.ToImmutable(), charts.ToImmutable(), encoding, newLine, bytes.ToArray(), text);
        return new(document._headers, [.. document.Charts.Select((chart, index) => document.withHits(chart, index))], encoding, newLine,
            document._original, text);
    }

    /// <summary>A new file with one empty chart, as PeepoDrumKit starts one.</summary>
    public static TjaDocument Create(string title, string wave, decimal bpm, decimal offset = 0, string course = "Oni", int level = 1)
    {
        var document = Read(Utf8WithBom.GetPreamble());
        document = new([["TITLE:\n", "BPM:\n", "WAVE:\n", "OFFSET:\n", "\n", "COURSE:\n", "LEVEL:\n", "\n"], []],
            [new("#START\n", [TjaMeasure.Empty], TjaMeasure.Empty, "#END\n")], document._encoding, "\n", document._original, document._originalText);
        return document.WithHeader(0, "TITLE", title).WithHeader(0, "BPM", Number(bpm)).WithHeader(0, "WAVE", wave)
            .WithHeader(0, "OFFSET", offset.ToString("0.000", CultureInfo.InvariantCulture))
            .WithHeader(0, "COURSE", course).WithHeader(0, "LEVEL", Number(level));
    }

    /// <summary>A number for a header or a command: no exponent, no trailing zeros, a point whatever the PC's language.</summary>
    public static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    public byte[] ToBytes()
    {
        var text = ToString();
        if (text == _originalText) return _original; // Shift-JIS has characters with two codes: only this keeps the ones used
        var encoding = _encoding;
        try
        {
            // Text beyond ASCII in a file that had none: marked as UTF-8, or players that expect Shift-JIS misread it.
            if (encoding.Preamble.IsEmpty && encoding is UTF8Encoding && Ascii.IsValid(_originalText) && !Ascii.IsValid(text))
                encoding = Utf8WithBom;
            return [.. encoding.Preamble, .. encoding.GetBytes(text)];
        }
        catch (EncoderFallbackException) // a Shift-JIS file given, say, a Korean title
        {
            return [.. Utf8WithBom.Preamble, .. Utf8WithBom.GetBytes(text)];
        }
    }

    /// <summary>The file's text.</summary>
    public override string ToString()
    {
        var text = new StringBuilder(_originalText.Length + 1024);
        for (var index = 0; index < _headers.Length; index++)
        {
            foreach (var line in _headers[index]) appendLine(line);
            if (index == Charts.Length) break;
            var chart = Charts[index];
            appendLine(chart.Start);
            foreach (var measure in chart.Measures) append(measure, comma: true);
            append(chart.Closing, comma: false);
            appendLine(chart.End);
        }
        return text.ToString();

        void appendLine(string line)
        {
            if (line.Length == 0) return;
            startLine();
            text.Append(line);
        }

        void append(TjaMeasure measure, bool comma)
        {
            if (measure.Source is { Length: 0 }) return;
            if (!measure.Continues || measure.Source is null) startLine();
            if (measure.Source is { } source) text.Append(source);
            else measure.Write(text, _newLine, comma);
        }

        void startLine()
        {
            if (text.Length > 0 && text[^1] is not ('\n' or '\r')) text.Append(_newLine);
        }
    }

    /// <summary>A header as the player reads it for a chart: the last one before its #START, a course's own not reaching the next course.</summary>
    public string? Header(int chart, string name) => find(chart, name.ToUpperInvariant()) is { } found ? value(_headers[found.Block][found.Line]) : null;

    /// <summary>Changes the header the chart reads, in place, or adds it where PeepoDrumKit would write it.</summary>
    /// <param name="chart">Of the file.</param>
    /// <param name="name">Without its colon.</param>
    /// <param name="value">One line.</param>
    /// <param name="course">Where a header of a name not known here is added: with the course's own.</param>
    public TjaDocument WithHeader(int chart, string name, string value, bool course = false)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)chart, (uint)Charts.Length, nameof(chart));
        name = name.ToUpperInvariant();
        if (name.Length == 0 || name.AsSpan().IndexOfAny(":#/\r\n") >= 0 || value.AsSpan().IndexOfAny('\r', '\n') >= 0)
            throw new ArgumentException($"\"{name}:{value}\" does not fit a TJA header.", nameof(value));
        if (find(chart, name) is not null && Header(chart, name) == value.Trim()) return this;
        if (find(chart, name) is { } found)
        {
            var line = _headers[found.Block][found.Line];
            var content = lineEnd(line, 0).Content;
            var comment = line.AsSpan(0, content).IndexOf("//", StringComparison.Ordinal) is >= 0 and var at ? " " + line[at..content] : "";
            return withBlock(found.Block, _headers[found.Block].SetItem(found.Line, line[..(line.IndexOf(':', StringComparison.Ordinal) + 1)] + value + comment + line[content..]));
        }

        var scoped = course || isCourseHeader(name);
        var block = scoped && find(chart, "COURSE") is { } own ? own.Block : scoped ? chart : 0;
        return insert(block, name, value, scoped);
    }

    /// <summary>The headers of a chart's course, or with null the file's, in their order.</summary>
    public IEnumerable<(string Name, string Value)> Headers(int? chart) =>
        region(chart) is var (block, from, to) ? _headers[block].Take(from..to).Where(static line => key(line).Length > 0).Select(static line => (key(line), value(line))) : [];

    /// <summary>The comment lines among a chart's course's headers, or with null the file's, without their "//".</summary>
    public IEnumerable<string> Comments(int? chart) =>
        region(chart) is var (block, from, to) ? _headers[block].Take(from..to).Where(isComment).Select(static line => line.TrimStart()[2..].TrimEnd('\r', '\n')) : [];

    public TjaDocument WithComments(int? chart, IReadOnlyList<string> comments)
    {
        if (comments.Any(static line => line.AsSpan().IndexOfAny('\r', '\n') >= 0)) throw new ArgumentException("A comment is one line.", nameof(comments));
        if (comments.SequenceEqual(Comments(chart))) return this;
        var (block, from, to) = region(chart);
        var lines = _headers[block][from..to].ToList();
        // Where the first was; new ones above the file's headers, and below a course's.
        var at = lines.FindIndex(isComment);
        if (at < 0 && chart is not null)
            for (at = lines.Count; at > 0 && string.IsNullOrWhiteSpace(lines[at - 1]);) at--;
        lines.RemoveAll(isComment);
        lines.InsertRange(Math.Max(0, at), comments.Select(line => $"//{line}{_newLine}"));
        return withBlock(block, [.. _headers[block].Take(from), .. lines, .. _headers[block].Skip(to)]);
    }

    private static bool isComment(string line) => line.AsSpan().TrimStart().StartsWith("//");

    // The lines of the file's headers, or of a chart's course.
    private (int Block, int From, int To) region(int? chart)
    {
        var block = chart ?? 0;
        var course = _headers[block].ToList().FindLastIndex(static line => key(line) == "COURSE");
        if (chart is null) return (0, 0, course < 0 ? _headers[0].Length : course);
        return (block, course < 0 ? block == 0 ? _headers[0].Length : 0 : course, _headers[block].Length);
    }

    /// <summary>The chart as one player's half of a double ("P1", "P2"), or with "" as everyone's.</summary>
    public TjaDocument WithPlayer(int chart, string player) => Charts[chart].Player == player ? this
        : new(_headers, Charts.SetItem(chart, Charts[chart].For(player, _newLine)), _encoding, _newLine, _original, _originalText);

    /// <summary>
    /// The chart with other measures. Balloon counts go with their notes: when they changed, the chart's BALLOON headers
    /// are written again.
    /// </summary>
    public TjaDocument WithMeasures(int chart, IEnumerable<TjaMeasure> measures) => WithMeasures(chart, measures, null);

    internal TjaDocument WithMeasures(int chart, IEnumerable<TjaMeasure> measures, TjaMeasure? closing) => withChart(chart, Charts[chart].With([.. measures], closing));

    public TjaDocument WithMeasure(int chart, int measure, TjaMeasure edited) => WithMeasures(chart, Charts[chart].Measures.SetItem(measure, edited));

    /// <summary>The chart longer by some empty measures.</summary>
    public TjaDocument Extended(int chart, int count) => withChart(chart, Charts[chart].Extended(count));

    /// <summary>Another chart at the file's end, empty or with the measures of one that is there.</summary>
    public TjaDocument WithNewChart(string course, int level, int? copied = null)
    {
        var index = Charts.Length;
        string[] headers = ["", $"COURSE:{course}", $"LEVEL:{Number(level)}", ""];
        var added = new TjaDocument(_headers.Insert(index, [.. headers.Select(line => line + _newLine)]),
            Charts.Add(new("#START" + _newLine, [TjaMeasure.Empty], TjaMeasure.Empty, "#END" + _newLine)), _encoding, _newLine, _original, _originalText);
        return copied is { } from ? added.WithMeasures(index, Charts[from].Measures) : added;
    }

    /// <summary>Without a chart and its own headers; the file keeps at least one.</summary>
    public TjaDocument WithoutChart(int index)
    {
        if (Charts.Length < 2) throw new InvalidOperationException("The last chart of a file cannot be removed.");
        // P2's half of a double chart may read its headers off P1's.
        var needed = index + 1 < Charts.Length && !_headers[index + 1].Any(static line => key(line) == "COURSE");
        var kept = _headers[index].Where(line => needed || (index == 0 && key(line).Length > 0 && !isCourseHeader(key(line))));
        return new(_headers.RemoveAt(index).SetItem(index, [.. kept, .. _headers[index + 1]]), Charts.RemoveAt(index), _encoding, _newLine, _original, _originalText);
    }

    /// <summary>The file with another text, in the encoding it had.</summary>
    public TjaDocument WithText(string text)
    {
        var read = Read([.. Utf8WithBom.Preamble, .. Utf8WithBom.GetBytes(text)]);
        return new(read._headers, read.Charts, _encoding, _newLine, _original, _originalText);
    }

    /// <summary>With two charts, each with its own headers, in each other's place.</summary>
    public TjaDocument WithSwapped(int one, int other)
    {
        // What they read from a header above another chart would change: each needs its own COURSE.
        if (one == other || Enumerable.Range(0, Charts.Length).Any(chart => !_headers[chart].Any(static line => key(line) == "COURSE"))) return this;
        var file = _headers[0].TakeWhile(static line => key(line) != "COURSE").ToImmutableArray();
        var blocks = _headers.SetItem(0, _headers[0][file.Length..]).ToArray();
        // The empty lines between two charts stay between them.
        int blank(int block) => blocks[block].TakeWhile(static line => string.IsNullOrWhiteSpace(line)).Count();
        (blocks[one], blocks[other]) = ([.. blocks[one][..blank(one)], .. blocks[other][blank(other)..]], [.. blocks[other][..blank(other)], .. blocks[one][blank(one)..]]);
        blocks[0] = [.. file, .. blocks[0]];
        return new([.. blocks], Charts.SetItem(one, Charts[other]).SetItem(other, Charts[one]), _encoding, _newLine, _original, _originalText);
    }

    private TjaDocument withChart(int index, TjaChart chart)
    {
        var edited = new TjaDocument(_headers, Charts.SetItem(index, chart), _encoding, _newLine, _original, _originalText);
        var counts = balloons(chart);
        if (counts.SequenceEqual(balloons(Charts[index]))) return edited;

        // A double chart's P2 may read the counts written before P1's #START: it gets its own copy first.
        for (var later = index + 1; later < Charts.Length; later++)
            foreach (var name in (string[])["BALLOON", "BALLOONNOR", "BALLOONEXP", "BALLOONMAS"])
                if (find(later, name) is { } shared && shared.Block <= index)
                    edited = edited.insert(later, name, value(_headers[shared.Block][shared.Line]), true);
        // ponytail: the counts are laid out as this file's were and as our player reads them: one list in file order, or
        // BALLOON for the notes outside branches and one list a route. PeepoDrumKit repeats the common ones in all four.
        var routes = hasRouteCounts(index);
        edited = edited.withBalloons(index, "BALLOON", counts.Where(count => !routes || count.Route is null));
        if (routes)
            foreach (var (name, route) in ((string, string)[])[("BALLOONNOR", "#N"), ("BALLOONEXP", "#E"), ("BALLOONMAS", "#M")])
                edited = edited.withBalloons(index, name, counts.Where(count => count.Route == route));
        return edited;
    }

    private static List<(string? Route, int Hits)> balloons(TjaChart chart) =>
        [.. chart.Balloons().Select(balloon => (balloon.Route,
            Math.Max(1, (balloon.Measure < chart.Measures.Length ? chart.Measures[balloon.Measure] : chart.Closing).Notes[balloon.Note].Hits)))];

    private TjaDocument withBalloons(int chart, string name, IEnumerable<(string? Route, int Hits)> counts)
    {
        var list = string.Join(',', counts.Select(static count => count.Hits.ToString(CultureInfo.InvariantCulture)));
        // Written before an earlier #START, it is that chart's too (P1's): this one gets its own.
        return find(chart, name) is { } found && found.Block == chart ? WithHeader(chart, name, list) : insert(chart, name, list, true);
    }

    private bool hasRouteCounts(int chart) =>
        find(chart, "BALLOONNOR") is not null || find(chart, "BALLOONEXP") is not null || find(chart, "BALLOONMAS") is not null;

    // The counts the headers give the chart's balloons, 1 where they run out.
    private TjaChart withHits(TjaChart chart, int index)
    {
        var balloons = chart.Balloons().ToList();
        if (balloons.Count == 0) return chart;
        var routes = hasRouteCounts(index);
        var lists = new Dictionary<string, Queue<int>>();
        var measures = chart.Measures.ToBuilder();
        var closing = chart.Closing;
        foreach (var balloon in balloons)
        {
            var name = routes ? balloon.Route switch { "#N" => "BALLOONNOR", "#E" => "BALLOONEXP", "#M" => "BALLOONMAS", _ => "BALLOON" } : "BALLOON";
            if (!lists.TryGetValue(name, out var list))
                lists[name] = list = new((Header(index, name) ?? "").Split(',').Select(static item =>
                    int.TryParse(item.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hits) && hits > 0 ? hits : 1));
            var old = balloon.Measure < measures.Count ? measures[balloon.Measure] : closing;
            var read = new TjaMeasure(old.Notes.SetItem(balloon.Note, old.Notes[balloon.Note] with { Hits = list.TryDequeue(out var count) ? count : 1 }),
                old.Lines, old.Tail, old.Source, old.Continues);
            if (balloon.Measure < measures.Count) measures[balloon.Measure] = read;
            else closing = read;
        }
        return chart.With(measures.ToImmutable(), closing);
    }

    private TjaDocument withBlock(int block, ImmutableArray<string> lines) =>
        new(_headers.SetItem(block, lines), Charts, _encoding, _newLine, _original, _originalText);

    private TjaDocument insert(int block, string name, string value, bool scoped)
    {
        var lines = _headers[block];
        var course = lines.ToList().FindLastIndex(static line => key(line) == "COURSE");
        // File headers go above the first course; a course's own below its COURSE, or below what this block starts with.
        var (from, to) = scoped ? (course + 1, lines.Length) : (0, lines.ToList().FindIndex(static line => isCourseHeader(key(line))) is >= 0 and var first ? first : lines.Length);
        var at = -1;
        for (var index = from; index < to; index++)
            if (key(lines[index]) is { Length: > 0 } other && isCourseHeader(other) == scoped && rank(other) <= rank(name))
                at = index + 1;
        if (at < 0)
        {
            at = scoped && course < 0 ? to : from;
            // Above the empty lines before #START, and below the file's own comments.
            while (at > from && string.IsNullOrWhiteSpace(lines[at - 1])) at--;
            while (!scoped && at < to && key(lines[at]).Length == 0) at++;
        }
        return withBlock(block, lines.Insert(at, $"{name}:{value}{_newLine}"));
    }

    private (int Block, int Line)? find(int chart, string name)
    {
        var scoped = isCourseHeader(name) && name != "COURSE";
        (int, int)? found = null;
        var passed = false; // a COURSE line: what is above it counts only if it is the file's first
        for (var block = chart; block >= 0; block--)
            for (var line = _headers[block].Length - 1; line >= 0; line--)
            {
                var other = key(_headers[block][line]);
                if (scoped && other == "COURSE")
                {
                    if (passed) return null;
                    passed = true;
                }
                if (other != name) continue;
                found ??= (block, line);
                if (!passed) return found;
            }
        return found;
    }

    private static string key(string line)
    {
        var text = TjaMetadataReader.StripComment(line);
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        return colon <= 0 ? "" : text[..colon].Trim().ToUpperInvariant();
    }

    private static string value(string line)
    {
        var text = TjaMetadataReader.StripComment(line);
        return text[(text.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
    }

    private static bool isCourseHeader(string name) =>
        name is "COURSE" or "LEVEL" or "STYLE" or "LIFE" or "SIDE" or "SCOREINIT" or "SCOREDIFF" or "EXPLICIT" or "GAUGEINCR" or "TOTAL" or "HIDDENBRANCH"
        || name.StartsWith("BALLOON", StringComparison.Ordinal) || name.StartsWith("EXAM", StringComparison.Ordinal)
        || name.StartsWith("NOTESDESIGNER", StringComparison.Ordinal);

    // PeepoDrumKit's order of headers; the localised TITLE and SUBTITLE follow the plain ones.
    private static int rank(string name) => name switch
    {
        "TITLE" => 0,
        "SUBTITLE" => 2,
        "BPM" => 4,
        "WAVE" => 5,
        "PREIMAGE" => 6,
        "OFFSET" => 7,
        "DEMOSTART" => 8,
        "MAKER" => 9,
        "SONGVOL" => 10,
        "SEVOL" => 11,
        "COURSE" => 0,
        "STYLE" => 1,
        "LEVEL" => 2,
        "LIFE" => 3,
        "SIDE" => 4,
        "BALLOON" => 5,
        "BALLOONNOR" => 6,
        "BALLOONEXP" => 7,
        "BALLOONMAS" => 8,
        _ when name.StartsWith("TITLE", StringComparison.Ordinal) => 1,
        _ when name.StartsWith("SUBTITLE", StringComparison.Ordinal) => 3,
        _ when name.StartsWith("NOTESDESIGNER", StringComparison.Ordinal) => 9,
        _ => 12,
    };

    // The chart after a #START line, up to and with its #END line; the measures together are exactly the text between.
    private static TjaChart readChart(string text, string start, ref int at)
    {
        var measures = ImmutableArray.CreateBuilder<TjaMeasure>();
        var symbols = new List<char>();
        var lines = new List<(int Index, string Text)>();
        var (from, continues) = (at, false);
        while (at < text.Length)
        {
            var (contentEnd, next) = lineEnd(text, at);
            var content = text[at..contentEnd];
            var notes = TjaMetadataReader.StripComment(content);
            var trimmed = notes.Trim();
            if (trimmed.Equals("#END", StringComparison.OrdinalIgnoreCase))
            {
                var closing = measure(at, "");
                var end = text[at..next];
                at = next;
                return new(start, measures.ToImmutable(), closing, end);
            }
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                lines.Add((symbols.Count, content));
                at = next;
                continue;
            }
            var closed = false; // the line ends with a comma, whose measure took the comment
            for (var index = 0; index < notes.Length; index++)
            {
                if (char.IsWhiteSpace(notes[index])) continue;
                if (notes[index] != ',')
                {
                    symbols.Add(notes[index]);
                    continue;
                }
                closed = string.IsNullOrWhiteSpace(notes[(index + 1)..]);
                var end = closed ? next : at + index + 1;
                measures.Add(measure(end, closed ? content[(index + 1)..].TrimEnd() : ""));
                (from, continues) = (end, !closed);
                if (closed) break;
            }
            if (!closed && notes.Length < content.Length)
                lines.Add((symbols.Count, content[notes.Length..]));
            at = next;
        }
        return new(start, measures.ToImmutable(), measure(text.Length, ""), "");

        TjaMeasure measure(int end, string tail)
        {
            var count = Math.Max(1, symbols.Count);
            var read = new TjaMeasure(
                [.. symbols.Select((symbol, index) => (symbol, index)).Where(static note => note.symbol != '0')
                    .Select(note => new TjaNote(new(note.index, count), note.symbol))],
                [.. lines.Select(line => new TjaLine(new(line.Index, count), line.Text))], tail, text[from..end], continues);
            symbols.Clear();
            lines.Clear();
            return read;
        }
    }

    // Where a line's text ends and the next line begins.
    private static (int Content, int Next) lineEnd(string text, int at)
    {
        var length = text.AsSpan(at).IndexOfAny('\r', '\n');
        if (length < 0) return (text.Length, text.Length);
        var end = at + length;
        return (end, end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1));
    }
}
