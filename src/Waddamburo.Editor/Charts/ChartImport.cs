using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

/// <summary>osu!taiko and Malody taiko charts as a TJA to go on with, and the archives and folders charts come in.</summary>
public static partial class ChartImport
{
    /// <summary>What a file has: beats from the chart's first measure.</summary>
    private sealed record Imported(string Title, string Artist, string Creator, string Version, string Song, string Picture, double? Demo, double Offset, Dictionary<(TjaRow, TjaBeat), TjaItem> Items, List<TjaItem> Notes);

    private static readonly string[] Archives = [".osz", ".mcz", ".zip"], Foreign = [".osu", ".mc"];

    public static bool IsArchive(string path) => Archives.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static bool IsForeign(string path) => Foreign.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The charts in a folder and those in it, TJAs first.</summary>
    public static string[] Find(string folder)
    {
        var all = Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
            .Where(static path => IsForeign(path) || Path.GetExtension(path).Equals(".tja", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).Take(1000).ToArray();
        return [.. all.Where(static path => !IsForeign(path)), .. all.Where(IsForeign)];
    }

    /// <summary>Unpacks an archive into a new folder of the computer's temporary one.</summary>
    /// <exception cref="InvalidDataException">Not one, or far larger than a song.</exception>
    public static string Extract(string path)
    {
        const long most = 1 << 30;
        var folder = Directory.CreateTempSubdirectory("waddamburo-import-").FullName;
        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count > 5000 || archive.Entries.Sum(static entry => entry.Length) > most) throw new InvalidDataException("The archive is too large for a song's.");
        foreach (var entry in archive.Entries.Where(static entry => entry.Name.Length > 0))
        {
            var to = Path.GetFullPath(Path.Combine(folder, entry.FullName.Replace('\\', '/')));
            // A name with ".." in it would land elsewhere.
            if (!to.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var from = entry.Open();
            using var file = File.Create(to);
            // The sizes above are what the archive says; it is only believed up to here.
            var buffer = new byte[81920];
            for (long left = entry.Length; from.Read(buffer) is > 0 and var read; file.Write(buffer, 0, read))
                if ((left -= read) < 0) throw new InvalidDataException("The archive is damaged.");
        }
        return folder;
    }

    /// <summary>One TJA of a song's difficulties; the files beside them by their full paths.</summary>
    /// <param name="paths">.osu or .mc files of one song.</param>
    /// <param name="skipped">Those that are not for taiko, cannot be read or found no difficulty free.</param>
    public static TjaDocument Convert(IReadOnlyList<string> paths, out int skipped)
    {
        var charts = new List<(Imported Chart, string Folder)>();
        Exception? problem = null;
        foreach (var path in paths)
            try
            {
                var text = File.ReadAllText(path);
                charts.Add((Path.GetExtension(path).Equals(".mc", StringComparison.OrdinalIgnoreCase) ? malody(text) : osu(text), Path.GetDirectoryName(Path.GetFullPath(path))!));
            }
            catch (Exception error) when (error is InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException) { problem = error; }
        if (charts.Count == 0) throw new InvalidDataException(problem?.Message ?? "There is no taiko chart in it.");

        // The most notes are the hardest; of two with one difficulty's name the easier gets one that is free.
        TjaDocument? document = null;
        var used = new HashSet<int>();
        foreach (var (chart, folder) in charts.OrderByDescending(static item => item.Chart.Notes.Count))
        {
            var wanted = course(chart.Version);
            int[] free = [.. new[] { wanted, wanted - 1, wanted - 2, wanted - 3, wanted - 4, wanted + 1, wanted + 2, wanted + 3, wanted + 4 }.Where(at => at is >= 0 and < 5 && !used.Contains(at))];
            if (free.Length == 0) break;
            used.Add(free[0]);
            var name = ((string[])["Easy", "Normal", "Hard", "Oni", "Edit"])[free[0]];
            var level = Level().Match(chart.Version) is { Success: true } match && int.TryParse(match.Groups[1].Value, out var number) ? Math.Clamp(number, 1, 10) : ((int[])[3, 5, 6, 8, 9])[free[0]];
            var bpm = decimal.Parse(chart.Items[(TjaRow.Tempo, default)].Value, CultureInfo.InvariantCulture);
            if (document is null)
            {
                string file(string of) => of.Length == 0 ? "" : Path.GetFullPath(Path.Combine(folder, of.Replace('\\', '/')));
                document = TjaDocument.Create(chart.Title, file(chart.Song), bpm, 0, name, level).WithHeader(0, "SUBTITLE", chart.Artist.Length > 0 ? "--" + line(chart.Artist) : "");
                if (chart.Creator.Length > 0) document = document.WithHeader(0, "MAKER", line(chart.Creator));
                if (chart.Picture.Length > 0) document = document.WithHeader(0, "PREIMAGE", file(chart.Picture));
                if (chart.Demo is { } demo) document = document.WithHeader(0, "DEMOSTART", ChartValues.Number(Math.Round(Math.Max(0, demo), 3)));
                document = document.WithHeader(0, "OFFSET", ChartValues.Number(Math.Round(chart.Offset, 3)));
            }
            else
            {
                document = document.WithNewChart(name, level);
                foreach (var (header, value) in ((string, string)[])[("BPM", ChartValues.Number((double)bpm)), ("OFFSET", ChartValues.Number(Math.Round(chart.Offset, 3)))])
                    if (document.Header(document.Charts.Length - 1, header) != value) document = ownHeader(document, document.Charts.Length - 1, header, value);
            }
            var timeline = new TjaTimeline(document, document.Charts.Length - 1);
            document = timeline.Edit(timeline.Items, chart.Items.Values.Concat(playable(chart.Notes))).Document;
        }
        skipped = paths.Count - used.Count;
        return document!;
    }

    // Above its own #START, where the file's first one is not changed.
    private static TjaDocument ownHeader(TjaDocument document, int chart, string name, string value)
    {
        var text = document.ToString();
        var at = -1;
        for (var index = 0; index <= chart; index++) at = text.IndexOf("#START", at + 1, StringComparison.Ordinal);
        return document.WithText(text.Insert(at, $"{name}:{value}{(text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n")}"));
    }

    // One note at a time, and a roll over before the next: a TJA has no other.
    private static IEnumerable<TjaItem> playable(List<TjaItem> notes)
    {
        var ordered = notes.GroupBy(static note => note.Start).Select(static group => group.Last()).OrderBy(static note => note.Start).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            var note = ordered[index];
            if (note.IsLong && index + 1 < ordered.Length && note.End >= ordered[index + 1].Start) note = note with { Length = ordered[index + 1].Start - note.Start - new TjaBeat(1, 48) };
            if (!note.IsLong || note.Length > 0) yield return note;
        }
    }

    private static string line(string text) => text.ReplaceLineEndings(" ").Trim();

    [GeneratedRegex(@"l(?:v|evel)[ .]*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Level();

    private static int course(string version)
    {
        bool named(params string[] names) => names.Any(name => version.Contains(name, StringComparison.OrdinalIgnoreCase));
        return named("inner", "ura") ? 4 : named("oni") ? 3 : named("muzukashii", "hard") ? 2 : named("futsuu", "normal") ? 1 : named("kantan", "easy") ? 0 : 3;
    }

    // osu!

    private sealed record Section(double Time, double BeatLength, int Meter, bool NoLine) { public TjaBeat Beat { get; set; } }

    private static Imported osu(string text)
    {
        var (section, version, values) = ("", 14, new Dictionary<string, string>());
        var (points, objects) = (new List<(double Time, double Length, int Meter, bool Red, int Effects)>(), new List<string[]>());
        var picture = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\ufeff');
            if (line.StartsWith("osu file format v", StringComparison.Ordinal)) _ = int.TryParse(line["osu file format v".Length..], CultureInfo.InvariantCulture, out version);
            else if (line.StartsWith('[') && line.EndsWith(']')) section = line[1..^1];
            else if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            else if (section is "TimingPoints" or "HitObjects" or "Events")
            {
                var parts = line.Split(',');
                if (section == "HitObjects") { if (parts.Length >= 5) objects.Add(parts); }
                else if (section == "Events") { if (parts.Length >= 3 && parts[0].Trim() == "0" && picture.Length == 0) picture = parts[2].Trim().Trim('"'); }
                else if (parts.Length >= 2) points.Add((number(parts[0]), number(parts[1]), parts.Length > 2 && (int)number(parts[2]) is > 0 and < 100 and var meter ? meter : 4, parts.Length < 7 || parts[6].Trim() != "0", parts.Length > 7 ? (int)number(parts[7]) : 0));
            }
            else if (line.IndexOf(':', StringComparison.Ordinal) is > 0 and var colon) values[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        string value(string name) => values.GetValueOrDefault(name, "");
        if (value("Mode") != "1") throw new InvalidDataException("It is not an osu!taiko map.");
        // Files before v5 are 24 ms early.
        var early = version < 5 ? 24 : 0;
        points = [.. points.Select(point => point with { Time = point.Time + early }).OrderBy(static point => point.Time).ThenBy(static point => !point.Red)];
        Section[] sections = [.. points.Where(static point => point is { Red: true, Length: > 1 and < 1e6 }).Select(static point => new Section(point.Time, point.Length, point.Meter, (point.Effects & 8) != 0))];
        if (sections.Length == 0 || objects.Count == 0) throw new InvalidDataException("The map has no timing or no notes.");

        // The first measure early enough for the first note; from there each section's beats follow the last one's.
        var (first, items) = (sections[0], new Dictionary<(TjaRow, TjaBeat), TjaItem>());
        var measures = (int)Math.Clamp(Math.Ceiling((first.Time - objects.Min(static parts => number(parts[2])) - early) / (first.BeatLength * first.Meter) - .001), 0, 10000);
        first.Beat = measures * first.Meter;
        var start = first.Time - measures * first.Meter * first.BeatLength;
        void add(TjaRow row, TjaBeat beat, string of) => items[(row, beat)] = new(row, beat, of);
        add(TjaRow.Meter, 0, $"{first.Meter}/4");
        for (var index = 0; index < sections.Length; index++)
        {
            var now = sections[index];
            add(TjaRow.Tempo, index == 0 ? 0 : now.Beat, ChartValues.Number(60000 / now.BeatLength));
            if (now.NoLine)
            {
                add(TjaRow.BarLine, now.Beat, "OFF");
                add(TjaRow.BarLine, now.Beat + new TjaBeat(1, 48), "ON");
            }
            if (index == 0) { if (sections.Length == 1) break; }
            else add(TjaRow.Meter, now.Beat, $"{now.Meter}/4");
            if (index + 1 == sections.Length) break;
            var next = sections[index + 1];
            var length = near((next.Time - now.Time) / now.BeatLength, now.BeatLength);
            next.Beat = now.Beat + length;
            // Where a section does not start on a beat that can be written, the rest is a delay.
            var rest = next.Time - now.Time - length.Value * now.BeatLength;
            if (Math.Abs(rest) >= .5) add(TjaRow.Delay, next.Beat, ChartValues.Number(Math.Round((rest / 1000) + (items.TryGetValue((TjaRow.Delay, next.Beat), out var there) ? ChartValues.Number(there.Value) ?? 0 : 0), 6)));
            // Its measures start again, so the one before may be cut short.
            var whole = length.Floor(now.Meter);
            if (whole < length) add(TjaRow.Meter, now.Beat + whole, meter(length - whole));
        }
        TjaBeat beatAt(double time)
        {
            var at = Math.Max(0, Array.FindLastIndex(sections, section => section.Time <= time + 1));
            var beat = sections[at].Beat + near((time - sections[at].Time) / sections[at].BeatLength, sections[at].BeatLength);
            return TjaBeat.Max(0, at + 1 < sections.Length ? TjaBeat.Min(beat, sections[at + 1].Beat) : beat);
        }

        var multiplier = values.TryGetValue("SliderMultiplier", out var set) && number(set) is > 0 and var slider ? slider : 1.4;
        var speeds = new List<(double Time, double Scroll)>();
        TjaBeat? goGo = null;
        var last = "1";
        foreach (var point in points)
        {
            var scroll = point.Red || point.Length >= 0 ? point.Red ? 1 : speeds.Count > 0 ? speeds[^1].Scroll : 1 : Math.Clamp(-100 / point.Length, .1, 10);
            speeds.Add((point.Time, scroll));
            var beat = beatAt(point.Time);
            // 1.4 is what a map's speed usually is.
            var shown = ChartValues.Number(Math.Round(scroll * multiplier / 1.4, 4));
            if (shown != last) add(TjaRow.Scroll, beat, last = shown);
            if ((point.Effects & 1) != 0) goGo ??= beat;
            else endGoGo(beat);
        }
        void endGoGo(TjaBeat beat)
        {
            if (goGo is { } from && beat > from) items[(TjaRow.GoGo, from)] = new(TjaRow.GoGo, from, "", beat - from);
            goGo = null;
        }

        var notes = new List<TjaItem>();
        var difficulty = values.TryGetValue("OverallDifficulty", out var overall) ? number(overall) : 5;
        foreach (var parts in objects)
        {
            var (time, type, sound) = (number(parts[2]) + early, (int)number(parts[3]), (int)number(parts[4]));
            var (beat, big, ka) = (beatAt(time), (sound & 4) != 0, (sound & 10) != 0);
            if ((type & 2) != 0 && parts.Length >= 8)
            {
                var scroll = speeds.LastOrDefault(point => point.Time <= time) is { Scroll: > 0 } speed ? speed.Scroll : 1;
                var length = number(parts[7]) * Math.Max(1, number(parts[6])) / (100 * multiplier * scroll) * sections[Math.Max(0, Array.FindLastIndex(sections, section => section.Time <= time + 1))].BeatLength;
                notes.Add(new(TjaRow.Notes, beat, big ? "6" : "5", TjaBeat.Max(new(1, 48), beatAt(time + length) - beat)));
            }
            else if ((type & 8) != 0 && parts.Length >= 6)
            {
                var length = Math.Max(0, number(parts[5]) + early - time);
                var hits = length / 1000 * (difficulty > 5 ? difficulty / 2 + 2.5 : 3 + difficulty * .4) * 1.65;
                notes.Add(new(TjaRow.Notes, beat, "7", TjaBeat.Max(new(1, 48), beatAt(time + length) - beat), (int)Math.Clamp(hits, 1, 9999)));
            }
            else if ((type & 1) != 0) notes.Add(new(TjaRow.Notes, beat, ka ? big ? "4" : "2" : big ? "3" : "1"));
        }
        if (notes.Count == 0) throw new InvalidDataException("The map has no notes.");
        endGoGo(notes.Max(static note => note.End).Ceiling(4) + 4);
        return new(line(value("TitleUnicode") is { Length: > 0 } title ? title : value("Title")), value("ArtistUnicode") is { Length: > 0 } artist ? artist : value("Artist"), value("Creator"), value("Version"),
            value("AudioFilename"), picture, number(value("PreviewTime")) is > 0 and var preview ? preview / 1000 : null, -start / 1000, items, notes);
    }

    private static double number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && Math.Abs(value) < 1e9 ? value : 0;

    // Times are whole milliseconds: the simplest beat within what that rounds.
    private static TjaBeat near(double beats, double beatLength)
    {
        foreach (var by in (int[])[1, 2, 3, 4, 6, 8, 12, 16, 5, 7, 24, 32, 9])
            if (Math.Abs(Math.Round(beats * by) / by - beats) * beatLength <= 1.6) return new((long)Math.Round(beats * by), by);
        return new((long)Math.Round(beats * 48), 48);
    }

    private static string meter(TjaBeat beats)
    {
        var of = beats / 4;
        return of.Denominator is 1 or 2 ? $"{of.Numerator * 4 / of.Denominator}/4" : $"{of.Numerator}/{of.Denominator}";
    }

    // Malody

    private static Imported malody(string text)
    {
        using var json = JsonDocument.Parse(text.TrimStart('\ufeff'));
        var (root, meta) = (json.RootElement, json.RootElement.GetProperty("meta"));
        if (meta.GetProperty("mode").GetInt32() != 5) throw new InvalidDataException("It is not a Malody taiko chart.");
        (TjaBeat Beat, JsonElement Of)[] list(string name) => root.TryGetProperty(name, out var array) ? [.. array.EnumerateArray().Select(static of => (beat(of.GetProperty("beat")), of)).OrderBy(static item => item.Item1)] : [];
        var (times, effects, all) = (list("time"), list("effect"), list("note"));
        if (times.Length == 0) throw new InvalidDataException("The chart has no tempo.");
        static bool isSong((TjaBeat, JsonElement Of) note) => note.Of.TryGetProperty("type", out var type) && type.GetInt32() == 1;
        var played = all.Where(static note => !isSong(note)).ToArray();
        TjaBeat lengthAt(TjaBeat at) => effects.LastOrDefault(effect => effect.Beat <= at && effect.Of.TryGetProperty("sign", out _)) is { Of.ValueKind: JsonValueKind.Object } sign
            && beat(sign.Of.GetProperty("sign")) is var length && length > 0 && length <= 64 ? length : 4;

        // From the first measure, or whole measures before it when notes are.
        var start = meta.TryGetProperty("mode_ext", out var more) && more.TryGetProperty("bar_begin", out var begin) ? beat(begin) : TjaBeat.Zero;
        for (var count = 0; played.Length > 0 && start > played[0].Beat && count < 10000; count++) start -= lengthAt(start);

        double bpm(JsonElement of) => of.GetProperty("bpm").GetDouble() is > .001 and < 1e6 and var tempo ? tempo : throw new InvalidDataException("A tempo is out of range.");
        double timeAt(TjaBeat at)
        {
            var (seconds, from, tempo) = (0d, times[0].Beat, bpm(times[0].Of));
            foreach (var (place, of) in times.TakeWhile(time => time.Beat <= at)) (seconds, from, tempo) = (seconds + (place - from).Value * 60 / tempo, place, bpm(of));
            return seconds + (at - from).Value * 60 / tempo;
        }
        var items = new Dictionary<(TjaRow, TjaBeat), TjaItem>();
        void add(TjaRow row, TjaBeat at, string of) => items[(row, TjaBeat.Max(0, at - start))] = new(row, TjaBeat.Max(0, at - start), of);
        add(TjaRow.Tempo, start, ChartValues.Number(bpm(times[0].Of)));
        foreach (var (at, of) in times) add(TjaRow.Tempo, at, ChartValues.Number(bpm(of)));
        TjaBeat? goGo = null;
        foreach (var (at, of) in effects)
        {
            if (of.TryGetProperty("hs", out var speed)) add(TjaRow.Scroll, at, ChartValues.Number(speed.GetDouble()));
            if (of.TryGetProperty("showbar", out var bar)) add(TjaRow.BarLine, at, on(bar) ? "ON" : "OFF");
            if (!of.TryGetProperty("ggt", out var go)) continue;
            if (on(go)) goGo ??= TjaBeat.Max(0, at - start);
            else endGoGo(at - start);
        }
        void endGoGo(TjaBeat at)
        {
            if (goGo is { } from && at > from) items[(TjaRow.GoGo, from)] = new(TjaRow.GoGo, from, "", at - from);
            goGo = null;
        }

        var notes = new List<TjaItem>();
        foreach (var (at, of) in played)
        {
            var style = of.GetProperty("style").GetInt32();
            if (style is < 0 or > 8 or 7) continue;
            var symbol = "1324567 9"[style].ToString();
            var length = style >= 4 ? beat(of.GetProperty("endbeat")) - at : TjaBeat.Zero;
            if (length < 0) continue;
            notes.Add(new(TjaRow.Notes, at - start, symbol, length, style >= 6 && of.TryGetProperty("hits", out var hits) ? Math.Clamp(hits.GetInt32(), 1, 9999) : style >= 6 ? 5 : 0));
        }
        if (notes.Count == 0) throw new InvalidDataException("The chart has no notes.");
        var end = notes.Max(static note => note.End);
        endGoGo(end.Ceiling(4) + 4);
        for (var (at, before, count) = (start, TjaBeat.Zero, 0); at - start <= end && count < 20000; at += before, count++)
        {
            if (lengthAt(at) == before) continue;
            before = lengthAt(at);
            add(TjaRow.Meter, at, meter(before));
        }

        // The song is a note too: where in the chart it is, and how far into it.
        var (song, offset) = ("", 0d);
        if (all.FirstOrDefault(isSong) is { Of.ValueKind: JsonValueKind.Object } sample)
            (song, offset) = (sample.Of.TryGetProperty("sound", out var sound) ? sound.GetString() ?? "" : "",
                (sample.Of.TryGetProperty("offset", out var late) ? late.GetDouble() / 1000 : 0) - (timeAt(start) - timeAt(sample.Beat)));
        string said(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        var about = meta.TryGetProperty("song", out var found) ? found : default;
        return new(line(said(about, "title")), said(about, "artist"), said(meta, "creator"), said(meta, "version"), song, said(meta, "background"),
            meta.TryGetProperty("preview", out var preview) && preview.ValueKind == JsonValueKind.Number ? preview.GetDouble() / 1000 : null, offset, items, notes);

        static bool on(JsonElement of) => of.ValueKind == JsonValueKind.True || (of.ValueKind == JsonValueKind.Number && of.GetDouble() != 0);
    }

    // [whole, part, of] or a number.
    private static TjaBeat beat(JsonElement of) => of.ValueKind == JsonValueKind.Number ? TjaBeat.Near(of.GetDouble())
        : of.GetArrayLength() == 3 && of[2].GetInt32() is > 0 and var by ? of[0].GetInt32() + new TjaBeat(of[1].GetInt32(), by) : throw new InvalidDataException("A beat is not one.");
}
