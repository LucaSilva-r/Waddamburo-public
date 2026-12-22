using System.Buffers.Binary;
using System.Globalization;

namespace Waddamburo.Services.Scores;

/// <summary>
/// The custom charts TaikOnline ranks as the official songs', by the first 8 bytes of their hashes: scores on them upload
/// even with custom uploads off. The server gives the whole list and the game looks in it here, so nothing is asked about
/// a player's own charts. Kept in a file for offline play: a play saved as private stays private.
/// </summary>
public sealed class RankedCharts
{
    public const string FileName = "ranked-charts.bin";

    private readonly string? _path;
    private volatile HashSet<ulong> _charts = [];

    public RankedCharts(string? path)
    {
        _path = path;
        try
        {
            if (path is not null && File.Exists(path))
                _charts = Read(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine($"Warning RANKED_CHARTS: the kept list was not read ({exception.Message}).");
        }
    }

    public bool Contains(string sha256)
    {
        ArgumentNullException.ThrowIfNull(sha256);
        return sha256.Length == 64
            && ulong.TryParse(sha256.AsSpan(0, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var start) && _charts.Contains(start);
    }

    /// <summary>Takes the server's list now; an older server has none, and the kept one stays.</summary>
    public async Task RefreshAsync(HttpClient http, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        try
        {
            using var response = await http.GetAsync("api/wdb/ranked-charts", cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return;
            response.EnsureSuccessStatusCode();
            var hashes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            _charts = Read(hashes);
            if (_path is not null)
                await File.WriteAllBytesAsync(_path, hashes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or IOException
            or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine($"Warning RANKED_CHARTS: the ranked charts were not loaded ({exception.Message}).");
        }
    }

    private static HashSet<ulong> Read(byte[] hashes)
    {
        if (hashes.Length % 8 != 0)
            throw new InvalidDataException("The ranked charts' list is cut short.");
        var charts = new HashSet<ulong>(hashes.Length / 8);
        for (var at = 0; at < hashes.Length; at += 8)
            charts.Add(BinaryPrimitives.ReadUInt64BigEndian(hashes.AsSpan(at)));
        return charts;
    }
}
