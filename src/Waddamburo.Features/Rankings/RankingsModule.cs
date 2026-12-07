using System.Collections.Concurrent;
using Waddamburo.Catalog;
using Waddamburo.Game.Scores;
using Waddamburo.Game.SongSelect;
using Waddamburo.Services.Scores;

namespace Waddamburo.Features.Rankings;

/// <summary>
/// Rankings: the online top players per course of the song under Song Select's cursor, fetched from TaikOnline as the
/// cursor moves and kept for a minute; a play that ranks in shows at once. Chart hashes come from <see cref="ChartHashes"/>.
/// </summary>
/// <remarks><paramref name="client"/>: the server to ask (null: offline).</remarks>
public sealed class RankingsModule(Func<ScoreClient?> client, ChartHashes hashes) : IDisposable
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);
    // Each chart's board and when it was fetched (null board: the server has none for it).
    private readonly ConcurrentDictionary<ChartKey, (DateTime At, IReadOnlyList<RankingEntry>? Top)> _charts = new();
    private CancellationTokenSource? _current;

    /// <summary>The cursor is on a song: fetch its charts' boards unless they are fresh. A newer song cancels the fetch.</summary>
    public void Want(SongSelectSong song)
    {
        var stale = song.Descriptor.Charts.Where(chart => chart.Course is not null
            && !(_charts.TryGetValue(chart.Key, out var known) && DateTime.UtcNow - known.At < Fresh)).ToList();
        if (stale.Count == 0)
            return;
        if (client() is not { } server)
            return;
        _current?.Cancel();
        var work = _current = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                // A cursor scrolling past reads no chart and asks nothing (the preview waits as long).
                await Task.Delay(Settle, work.Token).ConfigureAwait(false);
                var hashed = new List<(ChartKey Chart, string Hash)>();
                foreach (var chart in stale)
                    if (await hashes.HashAsync(chart, work.Token).ConfigureAwait(false) is { } hash)
                        hashed.Add((chart.Key, hash));
                if (hashed.Count == 0)
                    return;
                var rankings = await server.RankingsAsync([.. hashed.Select(static pair => pair.Hash).Distinct()], work.Token).ConfigureAwait(false);
                foreach (var (chart, hash) in hashed)
                    _charts[chart] = (DateTime.UtcNow, rankings.TryGetValue(hash, out var lines) ? lines : null);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException
                or NotSupportedException or System.Text.Json.JsonException)
            {
                // ponytail: an unreachable server or unreadable chart just leaves the windows empty.
            }
        }, work.Token);
    }

    public void Dispose() => _current?.Cancel(); // ponytail: sources are left to the GC; their fetches may still run

    /// <summary>
    /// A play ranked in: its chart's board becomes <paramref name="top"/> and stays fresh, so song select shows it at once
    /// (the upload may not have reached the server yet).
    /// </summary>
    public void Record(ChartKey chart, IReadOnlyList<RankingEntry> top)
    {
        if (_charts.ContainsKey(chart))
            _charts[chart] = (DateTime.UtcNow, top);
    }

    /// <summary>A chart's board as known now: false when it was not fetched yet; a null board: the server has none.</summary>
    public bool TryGet(ChartKey chart, out IReadOnlyList<RankingEntry>? top)
    {
        top = _charts.TryGetValue(chart, out var known) ? known.Top : null;
        return _charts.ContainsKey(chart);
    }

    /// <summary>The song's boards by course (its first chart of each; null: nothing known yet), as Green's song select shows them.</summary>
    public IReadOnlyList<RankingEntry>?[]? For(SongSelectSong song)
    {
        var courses = new IReadOnlyList<RankingEntry>?[5];
        var any = false;
        foreach (var chart in song.Descriptor.Charts)
            if (chart.Course is { } course && (int)course < courses.Length && courses[(int)course] is null && TryGet(chart.Key, out var top))
                (courses[(int)course], any) = (top, true);
        return any ? courses : null;
    }
}
