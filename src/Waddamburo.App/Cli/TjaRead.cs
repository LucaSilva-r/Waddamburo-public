using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Waddamburo.Catalog;
using Waddamburo.Providers.Tja;

namespace Waddamburo.App.Cli;

/// <summary>
/// --read-tja: how TaikOnline reads the TJA files of a chart repository, with the game's own reader so the hashes
/// are the ones players' games send. Reads JSON lines on stdin, one file each: <c>id</c> and <c>tja</c> (its bytes,
/// base64). Writes one JSON line per file: its id, titles and single-player <c>charts</c> (<c>sha256</c>, <c>notes</c>
/// as a chart import has them, <c>course</c>, <c>level</c>, <c>note_count</c>), or its id and an error. A course that
/// does not read is left out and named in <c>skipped</c>. No game data, window or audio.
/// </summary>
internal static class TjaRead
{
    public static int Run(Stream input, Stream output)
    {
        using var reader = new StreamReader(input);
        for (var line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            using var document = JsonDocument.Parse(line);
            var id = document.RootElement.GetProperty("id").GetString();
            // Written whole or not at all: a file that fails half way must not leave half a line.
            using var result = new MemoryStream();
            using (var writer = new Utf8JsonWriter(result))
            {
                writer.WriteStartObject();
                writer.WriteString("id", id);
                try
                {
                    var file = TjaCatalogProvider.ReadFile(document.RootElement.GetProperty("tja").GetBytesFromBase64());
                    write(writer, file);
                }
                catch (Exception exception) when (IsUnreadable(exception))
                {
                    writer.WriteString("error", exception.Message);
                }
                writer.WriteEndObject();
            }
            output.Write(result.ToArray());
            output.WriteByte((byte)'\n');
        }
        output.Flush();
        return 0;
    }

    private static void write(Utf8JsonWriter writer, TjaFile file)
    {
        writer.WriteString("title", file.Title.Primary);
        writer.WriteString("title_en", file.Title.English);
        writer.WriteString("subtitle", file.Subtitle);
        writer.WriteString("subtitle_en", file.EnglishSubtitle);
        var skipped = new List<string>();
        writer.WriteStartArray("charts");
        foreach (var (course, load) in file.Charts)
        {
            PlayableChart chart;
            byte[] notes;
            string sha;
            try
            {
                chart = load();
                notes = ChartHash.Serialize(chart, course);
                sha = ChartHash.Compute(chart, course);
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                skipped.Add($"{course}: {exception.Message}");
                continue;
            }
            using var packed = new MemoryStream();
            using (var gzip = new GZipStream(packed, CompressionLevel.Optimal))
                gzip.Write(notes);
            writer.WriteStartObject();
            writer.WriteString("sha256", sha);
            writer.WriteBase64String("notes", packed.ToArray());
            writer.WriteNumber("course", (int)course);
            if (chart.Level is { } level)
                writer.WriteNumber("level", level);
            else
                writer.WriteNull("level");
            // A 譜面分岐 chart's combo is its master route's, as the game's own lists count it.
            writer.WriteNumber("note_count", chart.HitObjects.Count(static note => note.Branch is null or ChartBranch.Master));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("skipped");
        foreach (var reason in skipped)
            writer.WriteStringValue(reason);
        writer.WriteEndArray();
    }

    private static bool IsUnreadable(Exception exception) => exception is InvalidDataException or NotSupportedException
        or FormatException or OverflowException or ArgumentException or KeyNotFoundException or DecoderFallbackException;
}
