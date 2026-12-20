using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Waddamburo.Game.Scores;
using Waddamburo.Services.Scores;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Players' avatar pictures on disk: the stored accounts' and an online partner's, each downloaded once into the avatars
/// folder (the same file names as the home player setup keeps).
/// </summary>
internal sealed class AvatarCache(AccountBook? book, string avatarDirectory, HttpClient? avatars)
{
    private readonly ConcurrentDictionary<string, bool> _asked = new();
    private readonly ConcurrentDictionary<string, string> _files = new();

    /// <summary>Downloads the stored accounts' avatars (AvatarFile has them once they arrive).</summary>
    public void Preload()
    {
        foreach (var account in book?.Accounts ?? [])
            if (account.Avatar is { } url)
                load(url);
    }

    /// <summary>The avatar picture of <paramref name="profile"/> on disk, once it has been loaded; null for none (a guest).</summary>
    public string? AvatarFile(ScoreProfile? profile)
    {
        if (profile?.Avatar is not { } url)
            return null;
        if (_files.TryGetValue(url, out var file))
            return file;
        load(url); // another player's (the online partner's): fetched once, cached in the avatars folder
        return null;
    }

    private void load(string url)
    {
        if (!_asked.TryAdd(url, true))
            return;
        var file = Path.Combine(avatarDirectory, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16] + ".png");
        _ = Task.Run(async () =>
        {
            try
            {
                if (!File.Exists(file))
                {
                    if (avatars is null)
                        return;
                    var bytes = await avatars.GetByteArrayAsync(url).ConfigureAwait(false);
                    Directory.CreateDirectory(avatarDirectory);
                    await File.WriteAllBytesAsync(file, bytes).ConfigureAwait(false);
                }
                _files[url] = file;
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or TaskCanceledException)
            {
                Console.Error.WriteLine($"Warning ACCOUNT: avatar not loaded ({exception.Message}).");
            }
        });
    }
}
