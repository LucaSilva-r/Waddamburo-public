using System.Text.Json;
using System.Text.Json.Serialization;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;

namespace Waddamburo.App.Online;

/// <summary>One opt-in Last.fm account for this home installation. Menu and gameplay methods run on the game thread.</summary>
internal sealed class LastFm : IDisposable
{
    private long _pollAt;
    private long _pollUntil;
    private readonly string _sessionPath;
    private readonly LastFmClient? _client;
    private readonly Dictionary<string, LastFmTrack>? _tracks;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _submissions;
    private Task<string>? _requestToken;
    private Task<LastFmSession>? _requestSession;
    private LastFmSession? _session;
    private LastFmSession? _invalidSession;
    private string? _token;

    public LastFm(string folder, LastFmClient? client, long baid)
    {
        Baid = baid;
        _sessionPath = Path.Combine(folder, $"lastfm-session-{baid}.json");
        _client = client;
        try
        {
            _session = read(_sessionPath, LastFmJson.Default.LastFmSession);
            if (_session is { } session && !string.IsNullOrWhiteSpace(session.Name) && !string.IsNullOrWhiteSpace(session.Key))
                _submissions = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            else
                _session = null;
            _tracks = read(Path.Combine(folder, "lastfm-tracks.json"), LastFmJson.Default.DictionaryStringLastFmTrack);
        }
        catch (Exception error) when (recoverable(error))
        {
            Status = "lastfm.read_failed";
        }
    }

    public long Baid { get; }
    public bool Configured => _client is not null;
    public string? Account => _session?.Name;
    public bool Busy => _requestToken is not null || _requestSession is not null;
    public bool AwaitingApproval => _token is not null;
    public string? Status { get; private set; }

    public void BeginLink()
    {
        if (_client is null || Busy || _session is not null)
            return;
        _token = null;
        Status = "lastfm.working";
        _requestToken = _client.RequestToken(_lifetime.Token);
    }

    public void FinishLink()
    {
        if (_client is null || Busy || _token is not { } token)
            return;
        Status = "lastfm.working";
        _requestSession = _client.GetSession(token, _lifetime.Token);
    }

    public void Update(Func<Uri, bool> openBrowser)
    {
        // A late response from a previous account must never unlink a new session.
        if (Interlocked.Exchange(ref _invalidSession, null) is { } invalid && ReferenceEquals(invalid, _session))
        {
            Unlink();
            if (_session is null)
                Status = "lastfm.expired";
        }
        try
        {
            if (_requestToken is { IsCompleted: true } pendingToken)
            {
                _requestToken = null;
                _token = pendingToken.GetAwaiter().GetResult();
                ReopenBrowser(openBrowser);
            }
            if (_requestSession is { IsCompleted: true } pendingSession)
            {
                _requestSession = null;
                var session = pendingSession.GetAwaiter().GetResult();
                _token = null;
                save(session);
                _session = session;
                _submissions = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                Status = null;
            }
            if (_token is not null && !Busy && Environment.TickCount64 >= _pollAt && Environment.TickCount64 < _pollUntil)
                FinishLink();
        }
        catch (LastFmApiException error) when (error.Code == 14)
        {
            _pollAt = Environment.TickCount64 + 5000;
            Status = "lastfm.awaiting";
        }
        catch (Exception error) when (recoverable(error))
        {
            _pollUntil = 0;
            Status = "lastfm.link_failed";
        }
    }

    public void ReopenBrowser(Func<Uri, bool> openBrowser)
    {
        if (_client is not null && _token is { } token)
        {
            var opened = openBrowser(_client.AuthorizationPage(token));
            _pollAt = Environment.TickCount64 + 5000;
            _pollUntil = opened ? Environment.TickCount64 + 180000 : 0;
            Status = opened ? "lastfm.awaiting" : "lastfm.browser_failed";
        }
    }

    public void Unlink()
    {
        try
        {
            File.Delete(_sessionPath);
        }
        catch (Exception error) when (recoverable(error))
        {
            Status = "lastfm.unlink_failed";
            return;
        }
        _submissions?.Cancel();
        _submissions?.Dispose();
        _submissions = null;
        _session = null;
        Status = null;
    }

    public sealed record Play(LastFmSession Session, LastFmTrack Track, DateTimeOffset Started);

    public Play? BeginPlay(SongDescriptor song, DateTimeOffset started)
    {
        if (_client is null || _session is not { } session || ReferenceEquals(session, Volatile.Read(ref _invalidSession)))
            return null;
        var local = _tracks?.GetValueOrDefault(song.Key.ToString());
        var artist = local?.Artist ?? song.Artist;
        var title = local?.Title ?? song.Title.Primary;
        return string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title)
            ? null : new(session, new(title.Trim(), artist.Trim()), started);
    }

    public void FinishPlay(Play play, LastFmScrobbleMode mode, bool cleared, TimeSpan? duration, TimeSpan listened)
    {
        if (_client is null || _submissions is null || !ReferenceEquals(_session, play.Session)
            || duration is not { } length || !Qualifies(mode, cleared, length, listened))
            return;
        _ = submit(play, length, _submissions.Token);
    }

    internal static bool Qualifies(LastFmScrobbleMode mode, bool cleared, TimeSpan duration, TimeSpan listened) =>
        (mode == LastFmScrobbleMode.Results || mode == LastFmScrobbleMode.Clears && cleared)
        && duration > TimeSpan.FromSeconds(30)
        && listened >= TimeSpan.FromTicks((Math.Min(duration.Ticks, TimeSpan.FromMinutes(8).Ticks) + 1) / 2);

    private async Task submit(Play play, TimeSpan duration, CancellationToken cancellation)
    {
        try
        {
            await _client!.Scrobble(play.Session, play.Track.Artist, play.Track.Title, play.Started, duration, cancellation)
                .ConfigureAwait(false);
        }
        catch (LastFmApiException error) when (error.Code == 9)
        {
            if (!cancellation.IsCancellationRequested)
                Interlocked.Exchange(ref _invalidSession, play.Session);
        }
        catch (Exception error) when (recoverable(error))
        {
            if (!cancellation.IsCancellationRequested)
                Console.Error.WriteLine(error is LastFmApiException api
                    ? $"Last.fm rejected the scrobble (code {api.Code})." : "Last.fm could not submit the scrobble.");
        }
    }

    private static T? read<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        if (!File.Exists(path))
            return default;
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, type);
    }

    private void save(LastFmSession session)
    {
        var temporary = $"{_sessionPath}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var stream = new FileStream(temporary, options);
        try
        {
            using (stream)
                JsonSerializer.Serialize(stream, session, LastFmJson.Default.LastFmSession);
            File.Move(temporary, _sessionPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static bool recoverable(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or HttpRequestException or JsonException
            or OperationCanceledException or LastFmApiException;

    public void Dispose()
    {
        _lifetime.Cancel();
        _submissions?.Dispose();
        _lifetime.Dispose();
        _client?.Dispose();
    }
}

internal sealed record LastFmTrack(string Title, string Artist);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LastFmSession))]
[JsonSerializable(typeof(Dictionary<string, LastFmTrack>))]
internal sealed partial class LastFmJson : JsonSerializerContext;
