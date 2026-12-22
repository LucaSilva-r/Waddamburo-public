using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Tja;

public sealed partial class TjaCatalogProvider
{
    // Keep the original file as the asset. Its index selects a chart even when two songs use the same audio.
    private IEnumerable<SongDescriptor> danSongs(TjaDan dan, string path, string relative, string hash,
        List<CatalogDiagnostic> diagnostics, CatalogMetadataScope? cached)
    {
        var index = 0;
        foreach (var song in dan.Songs)
        {
            index++;
            var key = new SongKey(Source, stableSongId($"dan:{relative}:{index}"));
            var audio = resolveAudio(song.Wave, path, relative, diagnostics, cached);
            var asset = TjaChartAssetKeyCodec.Encode(Id, relative, hash, song.Course, "", 1, index);
            var chart = new SongChartDescriptor(new ChartKey(key, $"{hash}:dan:{index}"), song.Course.ToString(),
                asset, song.Course, song.Level) { HasBranches = song.Branches };
            yield return new SongDescriptor(key, new SongTitle(song.Title), null, [chart], audio.Asset,
                subtitle: normalizeSubtitle(song.Subtitle))
            {
                Dan = new DanPart(relative, hash, dan.Title, index, dan.Exams),
            };
        }
    }
}

internal sealed record TjaDan(string Title, ImmutableArray<DanExam> Exams, List<TjaDan.Song> Songs)
{
    internal sealed record Song(string Title, string Subtitle, string Wave, TaikoCourse Course, int Level,
        bool Branches, byte[] Bytes);

    public static TjaDan Read(byte[] bytes, TjaMetadata metadata)
    {
        // Song 0: a header's, for the whole course. After a #NEXTSONG: that song's own.
        var listed = metadata.Headers.Where(pair => pair.Key.StartsWith("EXAM", StringComparison.OrdinalIgnoreCase))
            .Select(pair => (Name: pair.Key.ToUpperInvariant(), Song: 0, Exam: exam(pair.Value))).ToList();
        var title = metadata.Get("TITLEJA") ?? metadata.Get("TITLE") ?? throw new InvalidDataException("Missing Dan title.");
        var balloons = new Queue<string>((metadata.Get("BALLOON") ?? "").Split(',', StringSplitOptions.TrimEntries));
        var songs = new List<Song>();
        var body = new StringBuilder();
        string[]? fields = null;
        var started = false;
        foreach (var raw in TjaMetadataReader.Decode(bytes).ReplaceLineEndings("\n").Split('\n'))
        {
            var line = TjaMetadataReader.StripComment(raw).Trim();
            if (line.Length == 0) continue;
            if (!started)
            {
                started = line.Equals("#START", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (line.Equals("#END", StringComparison.OrdinalIgnoreCase))
            {
                finish();
                if (songs.Count == 0) break;
                return new TjaDan(title, exams(listed, songs.Count), songs);
            }
            if (line.StartsWith("#NEXTSONG", StringComparison.OrdinalIgnoreCase))
            {
                finish();
                fields = line[9..].Split(',', StringSplitOptions.TrimEntries);
                continue;
            }
            if (fields is null)
                throw new InvalidDataException("Expected #NEXTSONG after Dan #START.");
            if (line.StartsWith("EXAM", StringComparison.OrdinalIgnoreCase) && line.IndexOf(':') is > 0 and var colon)
            {
                listed.Add((line[..colon].Trim().ToUpperInvariant(), songs.Count + 1, exam(line[(colon + 1)..])));
                continue;
            }
            if (line.StartsWith("]#", StringComparison.Ordinal)) line = line[1..];
            body.AppendLine(line);
        }
        throw new InvalidDataException("Dan needs #NEXTSONG and #END.");

        void finish()
        {
            if (fields is null) return;
            if (fields.Length != 8 || fields[0].Length == 0 || fields[3].Length == 0 || body.Length == 0
                || !TjaMetadataReader.TryParseCourse(fields[6], out var course)
                || TjaMetadataReader.LeadingLevel(fields[7]) is not { } level)
                throw new InvalidDataException("Invalid Dan #NEXTSONG.");
            var notes = body.ToString();
            body.Clear();
            // The file has one balloon queue across all songs. Commands may also contain digits.
            var hits = new List<string>();
            foreach (var row in notes.Split('\n'))
                if (!row.StartsWith('#'))
                    foreach (var symbol in row)
                        if (symbol is '7' or '9' or 'D' or 'd' && balloons.TryDequeue(out var value))
                            hits.Add(value);
            var header = $"BPM:{metadata.Get("BPM")}\nOFFSET:{(songs.Count == 0 ? metadata.Get("OFFSET") ?? "0" : "0")}\n"
                + $"COURSE:{fields[6]}\nLEVEL:{fields[7]}\nSCOREINIT:{fields[4]}\nSCOREDIFF:{fields[5]}\n"
                + $"BALLOON:{string.Join(',', hits)}\n#START\n";
            songs.Add(new Song(fields[0], fields[1], fields[3], course, Math.Clamp(level, 1, 10),
                notes.Contains("#BRANCHSTART", StringComparison.OrdinalIgnoreCase), Encoding.UTF8.GetBytes(header + notes + "#END\n")));
        }
    }

    // A song's own exam replaces the header's of the same number; a song without one has no such requirement.
    private static ImmutableArray<DanExam> exams(List<(string Name, int Song, (string Type, int Red, int Gold) Exam)> listed, int songs)
    {
        if (listed.Count == 0)
            throw new InvalidDataException("Dan has no exams.");
        var exams = ImmutableArray.CreateBuilder<DanExam>();
        foreach (var number in listed.GroupBy(static entry => entry.Name).OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            var perSong = number.Where(static entry => entry.Song > 0).ToList();
            if (perSong.Count == 0)
                exams.AddRange(number.Select(static entry => new DanExam(entry.Exam.Type, [entry.Exam.Red], [entry.Exam.Gold])));
            foreach (var type in perSong.GroupBy(static entry => entry.Exam.Type))
            {
                var (red, gold) = (new int[songs], new int[songs]);
                foreach (var (_, song, exam) in type)
                    (red[song - 1], gold[song - 1]) = (exam.Red, exam.Gold);
                exams.Add(new DanExam(type.Key, red, gold));
            }
        }
        return exams.ToImmutable();
    }

    private static (string Type, int Red, int Gold) exam(string text)
    {
        var fields = text.ToLowerInvariant().Split(',', StringSplitOptions.TrimEntries);
        if (fields.Length != 4 || !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var red)
            || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var gold))
            throw new InvalidDataException("Invalid Dan exam.");
        var type = (fields[0], fields[3]) switch
        {
            ("g", "m") => "soul_gauge",
            ("jp", "m") => "goods",
            ("jg", "l") => "oks",
            ("jb", "l") => "bads",
            ("r", "m") => "rolls",
            ("h", "m") => "hits",
            ("c", "m") => "combo",
            ("s", "m") => "score",
            _ => throw new InvalidDataException($"Unsupported Dan exam '{text}'."),
        };
        return (type, red, gold);
    }
}
