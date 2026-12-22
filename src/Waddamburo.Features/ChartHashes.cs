using System.Collections.Concurrent;
using System.Diagnostics;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Services.Scores;

namespace Waddamburo.Features;

/// <summary>
/// Chart key -> canonical hash, remembered in the score store (when there is one) so server bests
/// can be matched to the library's charts. Hashing parses the chart, so the whole library is done once
/// in the background and new charts as they are met.
/// </summary>
public sealed class ChartHashes(ScoreStore? store,
    Func<ChartKey, CatalogAssetKey, CancellationToken, ValueTask<PlayableChart>> loadChart)
{
    private readonly ConcurrentDictionary<ChartKey, string> _known = new();

    /// <summary>Where the library hashing shows its progress (the notice sidebar).</summary>
    public JobBoard? Jobs { get; init; }

    /// <summary>The hashing job's name on <see cref="Jobs"/>.</summary>
    public string JobName { get; init; } = "Hashing the library";

    /// <summary>The chart's hash (null: no course, so never played on its own).</summary>
    public async ValueTask<string?> HashAsync(SongChartDescriptor chart, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (chart.Course is not { } course)
            return null;
        if (_known.TryGetValue(chart.Key, out var hash))
            return hash;
        if (store?.ChartHashOf(chart.Key.ToString()) is { } stored)
            return _known[chart.Key] = stored;
        hash = ChartHash.Compute(await loadChart(chart.Key, chart.ChartAsset, cancellationToken).ConfigureAwait(false),
            ChartHash.PlayedCourse(chart.Key, course));
        store?.SaveChartHashes([(chart.Key.ToString(), hash)]);
        return _known[chart.Key] = hash;
    }

    /// <summary>The chart's hash if it is known already.</summary>
    public string? HashOf(ChartKey chart) => _known.TryGetValue(chart, out var hash) ? hash : store?.ChartHashOf(chart.ToString());

    /// <summary>The library's chart keys (as strings) known to have that hash.</summary>
    public IReadOnlyList<string> KeysOf(string sha256) =>
        [.. _known.Where(entry => entry.Value == sha256).Select(static entry => entry.Key.ToString())
            .Union(store?.ChartKeysWithHash(sha256) ?? [])];

    /// <summary>Every chart key (as a string) hashed so far, with its hash.</summary>
    public IReadOnlyDictionary<string, string> Known()
    {
        var known = store?.ChartHashes() ?? new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (chart, hash) in _known)
            known[chart.ToString()] = hash;
        return known;
    }

    /// <summary>The library hashing started last (null: none yet).</summary>
    public Task? Hashing { get; private set; }

    /// <summary>Running: the library is being hashed again (<see cref="Rehash"/>).</summary>
    public bool Rehashing { get; private set; }

    /// <summary>
    /// Forgets every hash and hashes the library again, as the chart reader reads it now (a reader change moves charts'
    /// hashes: dan courses then miss songs the player has). <paramref name="done"/> runs once it has finished.
    /// </summary>
    public void Rehash(IEnumerable<SongDescriptor> songs, Action done)
    {
        if (store is null || Rehashing)
            return;
        Rehashing = true;
        _known.Clear();
        store.ForgetChartHashes();
        HashLibraryInBackground(songs).ContinueWith(_ =>
        {
            Rehashing = false;
            done();
        }, TaskScheduler.Default);
    }

    /// <summary>Hashes every library chart the store does not know yet (unreadable charts are skipped).</summary>
    public Task HashLibraryInBackground(IEnumerable<SongDescriptor> songs)
    {
        if (store is null)
            return Task.CompletedTask;
        var charts = songs.SelectMany(static song => song.Charts).Where(static chart => chart.Course is not null).ToList();
        return Hashing = Task.Run(async () =>
        {
            var known = store.HashedCharts();
            var missing = charts.Where(chart => !known.Contains(chart.Key.ToString())).ToList();
            if (missing.Count == 0)
                return;
            var clock = Stopwatch.StartNew();
            var job = Jobs?.Start(JobName, missing.Count);
            var batch = new List<(string, string)>();
            var done = 0;
            foreach (var chart in missing)
            {
                job?.Report(done++);
                try
                {
                    var hash = ChartHash.Compute(await loadChart(chart.Key, chart.ChartAsset, CancellationToken.None)
                        .ConfigureAwait(false), ChartHash.PlayedCourse(chart.Key, chart.Course!.Value));
                    _known[chart.Key] = hash;
                    batch.Add((chart.Key.ToString(), hash));
                }
                catch (Exception exception) when (exception is InvalidDataException or NotSupportedException
                    or IOException or OverflowException or ArgumentException)
                {
                }
                if (batch.Count >= 200)
                {
                    store.SaveChartHashes(batch);
                    batch.Clear();
                }
            }
            store.SaveChartHashes(batch);
            job?.Complete();
            Console.WriteLine($"Hashed {missing.Count} library charts in {clock.Elapsed.TotalSeconds:0.0} s.");
        });
    }
}
