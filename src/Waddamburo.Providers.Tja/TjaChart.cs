using System.Collections.Immutable;
using System.Text;

namespace Waddamburo.Providers.Tja;

/// <summary>An exact place in a measure, as a fraction of its length: 0 its start, 1 its end. Always in lowest terms.</summary>
public readonly record struct TjaPosition : IComparable<TjaPosition>
{
    private readonly int _others; // Count - 1, so that default is a measure's start

    public TjaPosition(long index, long count)
    {
        if (count <= 0 || index < 0 || index > count)
            throw new ArgumentOutOfRangeException(nameof(index), $"{index}/{count} is not a place in a measure.");
        var divisor = Gcd(index, count);
        Index = checked((int)(index / divisor));
        _others = checked((int)(count / divisor) - 1);
    }

    public int Index { get; }

    public int Count => _others + 1;

    public int CompareTo(TjaPosition other) => ((long)Index * other.Count).CompareTo((long)other.Index * Count);

    public static bool operator <(TjaPosition left, TjaPosition right) => left.CompareTo(right) < 0;
    public static bool operator >(TjaPosition left, TjaPosition right) => left.CompareTo(right) > 0;
    public static bool operator <=(TjaPosition left, TjaPosition right) => left.CompareTo(right) <= 0;
    public static bool operator >=(TjaPosition left, TjaPosition right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Index}/{Count}";

    internal static long Gcd(long a, long b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }
}

/// <summary>One note as its TJA character (rests, '0', are not notes). <see cref="Hits"/>: a balloon's count, from the BALLOON headers.</summary>
public readonly record struct TjaNote(TjaPosition Position, char Symbol, int Hits = 0)
{
    /// <summary>Takes a count from the BALLOON headers (a '9' that ends a kusudama does not).</summary>
    public bool IsBalloon => Symbol is '7' or '9' or 'D' or 'd';
}

/// <summary>A line among the notes, as written: a command with its '#', a comment, or an empty line.</summary>
public readonly record struct TjaLine(TjaPosition Position, string Text)
{
    /// <summary>The command's name in capitals ("#SCROLL"), or empty for a comment or an empty line.</summary>
    public string Command
    {
        get
        {
            var line = TjaMetadataReader.StripComment(Text).Trim();
            if (!line.StartsWith('#')) return "";
            var end = line.AsSpan().IndexOfAny(' ', '\t');
            return (end < 0 ? line : line[..end]).ToUpperInvariant();
        }
    }
}

/// <summary>
/// One measure up to its comma. Measures follow the file: a branch's routes are measures one after the other, their
/// "#N", "#E" and "#M" being lines of the first one. An unedited measure keeps its text; an edited one is written anew.
/// </summary>
public sealed class TjaMeasure
{
    // More than any chart needs; a runaway mix of divisions fails here instead of writing megabytes of zeros.
    private const int MaximumDivision = 40320;

    public static TjaMeasure Empty { get; } = new([], []);

    public ImmutableArray<TjaNote> Notes { get; }
    public ImmutableArray<TjaLine> Lines { get; }

    /// <summary>The comment after the comma, if any.</summary>
    public string Tail { get; }

    // The text it was read from, null once edited.
    internal string? Source { get; }

    // Read from the middle of a line ("1111,2222,").
    internal bool Continues { get; }

    /// <param name="notes">Any order; at most one a position.</param>
    /// <param name="lines">Lines at one position keep the order given.</param>
    /// <param name="tail">A comment for the comma's line.</param>
    public TjaMeasure(IEnumerable<TjaNote> notes, IEnumerable<TjaLine> lines, string tail = "")
    {
        Notes = [.. notes.Where(static note => note.Symbol != '0').OrderBy(static note => note.Position)];
        Lines = [.. lines.OrderBy(static line => line.Position)];
        Tail = tail;
        for (var index = 0; index < Notes.Length; index++)
        {
            var note = Notes[index];
            if (note.Symbol is ',' or '#' or '/' || char.IsWhiteSpace(note.Symbol) || char.IsControl(note.Symbol))
                throw new ArgumentException($"'{note.Symbol}' is not a TJA note.", nameof(notes));
            if (note.Position.Index == note.Position.Count)
                throw new ArgumentException("A note at a measure's end belongs to the next one.", nameof(notes));
            if (index > 0 && Notes[index - 1].Position == note.Position)
                throw new ArgumentException($"Two notes at {note.Position}.", nameof(notes));
        }
        foreach (var line in Lines)
        {
            var text = line.Text.Trim();
            if (line.Text.AsSpan().IndexOfAny('\r', '\n') >= 0 || (text.Length > 0 && text[0] != '#' && !text.StartsWith("//", StringComparison.Ordinal)))
                throw new ArgumentException($"\"{line.Text}\" is not a command or a comment.", nameof(lines));
        }
        if (tail.AsSpan().IndexOfAny('\r', '\n') >= 0 || (tail.Trim().Length > 0 && !tail.TrimStart().StartsWith("//", StringComparison.Ordinal)))
            throw new ArgumentException("Only a comment can follow a measure's comma.", nameof(tail));
    }

    internal TjaMeasure(ImmutableArray<TjaNote> notes, ImmutableArray<TjaLine> lines, string tail, string? source, bool continues) =>
        (Notes, Lines, Tail, Source, Continues) = (notes, lines, tail, source, continues);

    public TjaMeasure WithNotes(IEnumerable<TjaNote> notes) => new(notes, Lines, Tail);

    public TjaMeasure WithLines(IEnumerable<TjaLine> lines) => new(Notes, lines, Tail);

    /// <summary>
    /// A command added at its place in the order PeepoDrumKit writes those of one position in (branch markers first, #DELAY
    /// last); those already there stay as they are.
    /// </summary>
    public TjaMeasure WithCommand(TjaLine line)
    {
        var rank = Rank(line.Command);
        var at = 0;
        for (var index = 0; index < Lines.Length; index++)
            if (Lines[index].Position < line.Position || (Lines[index].Position == line.Position && Rank(Lines[index].Command) <= rank
                && !(line.Command == "#GOGOEND" && Lines[index].Command == "#GOGOSTART"))) // one Go-Go ends where the next starts
                at = index + 1;
        return new(Notes, Lines.Insert(at, line), Tail);
    }

    private static int Rank(string command) => command switch
    {
        "#BRANCHSTART" or "#BRANCHEND" or "#N" or "#E" or "#M" or "#LEVELHOLD" => 0,
        "#MEASURE" => 1,
        "#GOGOSTART" or "#GOGOEND" => 2,
        "#SECTION" => 3,
        "#BARLINEON" or "#BARLINEOFF" => 4,
        "#BPMCHANGE" => 5,
        "#SCROLL" => 6,
        "#NMSCROLL" or "#HBSCROLL" or "#BMSCROLL" => 7,
        "#JPOSSCROLL" => 8,
        "#SUDDEN" => 9,
        "#LYRIC" => 10,
        "#DELAY" => 13,
        "" => 11,
        _ => 12,
    };

    /// <summary>
    /// Writes it as PeepoDrumKit does: on one line, in the fewest characters that place everything, broken only by its
    /// commands. <paramref name="text"/> is at the start of a line. Without <paramref name="comma"/> it is what comes before #END.
    /// </summary>
    internal void Write(StringBuilder text, string newLine, bool comma)
    {
        var count = 1L;
        foreach (var position in Notes.Select(static note => note.Position).Concat(Lines.Select(static line => line.Position)))
        {
            count = count / TjaPosition.Gcd(count, position.Count) * position.Count;
            if (count > MaximumDivision)
                throw new InvalidDataException("A measure mixes too many different divisions to be written.");
        }
        // Nothing to place: a bare comma, not "0,".
        if (Notes.IsEmpty && (!comma || Lines.All(static line => string.IsNullOrWhiteSpace(line.Text))))
            count = 0;
        var (nextNote, nextLine, inNotes) = (0, 0, false);
        for (var index = 0; index <= count; index++)
        {
            while (nextLine < Lines.Length && (count == 0 || Lines[nextLine].Position.Index * (count / Lines[nextLine].Position.Count) == index))
            {
                if (inNotes) text.Append(newLine);
                inNotes = false;
                text.Append(Lines[nextLine++].Text).Append(newLine);
            }
            if (index == count) break;
            var here = nextNote < Notes.Length && Notes[nextNote].Position.Index * (count / Notes[nextNote].Position.Count) == index;
            text.Append(here ? Notes[nextNote++].Symbol : '0');
            inNotes = true;
        }
        if (comma)
            text.Append(',').Append(Tail).Append(newLine);
        else if (inNotes)
            text.Append(newLine);
    }
}

/// <summary>What is between a #START and its #END.</summary>
public sealed class TjaChart
{
    internal TjaChart(string start, ImmutableArray<TjaMeasure> measures, TjaMeasure closing, string end) =>
        (Start, Measures, Closing, End) = (start, measures, closing, end);

    public ImmutableArray<TjaMeasure> Measures { get; }

    /// <summary>The #START and #END lines with their line ends (End is empty when the file has none).</summary>
    internal string Start { get; }
    internal string End { get; }

    /// <summary>After the last comma: usually nothing, sometimes a #GOGOEND.</summary>
    internal TjaMeasure Closing { get; }

    /// <summary>"P1" or "P2" for a double chart, else empty.</summary>
    public string Player => TjaMetadataReader.StripComment(Start).Trim()[6..].Trim().ToUpperInvariant() switch
    {
        "1P" => "P1",
        "2P" => "P2",
        var player => player,
    };

    internal TjaChart For(string player, string newLine) => new((player.Length > 0 ? "#START " + player : "#START") + newLine, Measures, Closing, End);

    /// <summary>
    /// The chart longer by <paramref name="count"/> empty measures. Commands written before #END stay at the time they were
    /// at: the start of the first new measure.
    /// </summary>
    internal TjaChart Extended(int count)
    {
        if (count <= 0) return this;
        var first = Closing.Notes.IsEmpty && Closing.Lines.IsEmpty ? TjaMeasure.Empty : new TjaMeasure(Closing.Notes, Closing.Lines);
        return new(Start, [.. Measures, first, .. Enumerable.Repeat(TjaMeasure.Empty, count - 1)], TjaMeasure.Empty, End);
    }

    internal TjaChart With(ImmutableArray<TjaMeasure> measures, TjaMeasure? closing = null) => new(Start, measures, closing ?? Closing, End);

    /// <summary>
    /// Every balloon in file order with the route it is on (null: common to all) and its count's place in the measure list;
    /// the last index is <see cref="Closing"/>. Matches the player's reader: a '9' while a kusudama is open ends it.
    /// </summary>
    internal IEnumerable<(int Measure, int Note, string? Route)> Balloons()
    {
        var (open, before, after) = (false, false, false); // a kusudama: now, at the #BRANCHSTART, at the end of #N
        var branch = false;
        string? route = null;
        for (var measure = 0; measure <= Measures.Length; measure++)
        {
            var (notes, lines) = measure < Measures.Length
                ? (Measures[measure].Notes, Measures[measure].Lines) : (Closing.Notes, Closing.Lines);
            var line = 0;
            for (var note = 0; note <= notes.Length; note++)
            {
                for (; line < lines.Length && (note == notes.Length || lines[line].Position <= notes[note].Position); line++)
                    switch (lines[line].Command)
                    {
                        case "#BRANCHSTART":
                            leave();
                            (before, after, branch) = (open, open, true);
                            break;
                        case "#BRANCHEND":
                            leave();
                            break;
                        case "#N" or "#E" or "#M" when branch:
                            if (route == "#N") after = open;
                            (route, open) = (lines[line].Command, before);
                            break;
                    }
                if (note == notes.Length) break;
                switch (notes[note].Symbol)
                {
                    case '9' when open:
                        open = false;
                        break;
                    case '7' or '9' or 'D' or 'd':
                        open = notes[note].Symbol == '9';
                        yield return (measure, note, route);
                        break;
                    case '5' or '6' or '8':
                        open = false;
                        break;
                }
            }
        }

        void leave()
        {
            if (branch) open = route == "#N" ? open : after;
            (branch, route) = (false, null);
        }
    }
}
