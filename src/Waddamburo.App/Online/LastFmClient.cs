using System.Globalization;
using System.Text.Json;

namespace Waddamburo.App.Online;

internal sealed record LastFmSession(string Name, string Key);

internal sealed class LastFmClient(HttpClient http) : IDisposable
{
    private string? _apiKey;

    public async Task<string> RequestToken(CancellationToken cancellation)
    {
        using var response = await call("start", [], cancellation).ConfigureAwait(false);
        _apiKey = requiredString(response.RootElement, "api_key");
        return requiredString(response.RootElement, "token");
    }

    // Only the public application key and temporary token go to the browser.
    public Uri AuthorizationPage(string token) =>
        new($"https://www.last.fm/api/auth/?api_key={Uri.EscapeDataString(_apiKey!)}&token={Uri.EscapeDataString(token)}");

    public void Dispose() => http.Dispose();

    public async Task<LastFmSession> GetSession(string token, CancellationToken cancellation)
    {
        using var response = await call("finish", [("token", token)], cancellation).ConfigureAwait(false);
        if (!response.RootElement.TryGetProperty("session", out var session) || session.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Missing Last.fm session.");
        return new(requiredString(session, "name"), requiredString(session, "key"));
    }

    public async Task Scrobble(LastFmSession session, string artist, string title, DateTimeOffset started,
        TimeSpan duration, CancellationToken cancellation)
    {
        var parameters = new (string, string)[]
        {
            ("sk", session.Key), ("artist", artist), ("track", title),
            ("timestamp", started.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
            ("duration", Math.Ceiling(duration.TotalSeconds).ToString(CultureInfo.InvariantCulture)),
        };
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await call("scrobble", parameters, cancellation).ConfigureAwait(false);
                var accepted = response.RootElement.GetProperty("scrobbles").GetProperty("@attr").GetProperty("accepted");
                if (!(accepted.ValueKind == JsonValueKind.Number && accepted.TryGetInt32(out var count) && count == 1
                    || accepted.ValueKind == JsonValueKind.String && accepted.GetString() == "1"))
                    throw new InvalidDataException("Last.fm did not accept the scrobble.");
                return;
            }
            catch (LastFmApiException error) when (error.Code is 11 or 16 && attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1)), cancellation).ConfigureAwait(false);
            }
            catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
            {
                throw new InvalidDataException("Invalid Last.fm scrobble response.", error);
            }
        }
    }

    private async Task<JsonDocument> call(string action, (string Name, string Value)[] parameters,
        CancellationToken cancellation)
    {
        using var form = new FormUrlEncodedContent(parameters.Select(static pair => KeyValuePair.Create(pair.Name, pair.Value)));
        using var response = await http.PostAsync($"api/wdb/lastfm/{action}", form, cancellation).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation).ConfigureAwait(false);
        try
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid Last.fm response.");
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Number && error.TryGetInt32(out var code))
                throw new LastFmApiException(code);
            response.EnsureSuccessStatusCode();
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    private static string requiredString(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            && property.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text : throw new InvalidDataException("Incomplete Last.fm response.");
}

internal sealed class LastFmApiException(int code) : Exception
{
    public int Code { get; } = code;
}
