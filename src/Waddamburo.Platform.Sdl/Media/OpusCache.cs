using System.Security.Cryptography;
using System.Text;

namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// Game sounds as Opus files, made when one is first asked for and kept: what a phone is sent of a Nijiiro installation's
/// songs (~1.2 MB a minute). Playing needs none of it (<see cref="NativeAudioDecoder.GameSounds"/>).
/// </summary>
public static class OpusCache
{
    // Before the game folder held it (USRDIR/waddamburo/cache/vgmstream): the user cache folder.
    private static readonly string UserCache = Path.Combine(OperatingSystem.IsWindows()
        ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        : Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg ? xdg
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"),
        "Waddamburo", "vgmstream");

    private static string? _cacheDirectory;

    /// <summary>
    /// Where decoded audio is kept (set to USRDIR/waddamburo/cache/vgmstream by a normal boot; the
    /// user cache folder otherwise). A cache in the old user-cache location moves here once.
    /// </summary>
    public static string CacheDirectory
    {
        get => _cacheDirectory ?? UserCache;
        set
        {
            _cacheDirectory = value;
            if (value != UserCache && Directory.Exists(UserCache) && !Directory.Exists(value))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(value)!);
                try
                {
                    Directory.Move(UserCache, value);
                }
                catch (IOException)
                {
                    // Another drive: copy the files over instead.
                    Directory.CreateDirectory(value);
                    foreach (var file in Directory.GetFiles(UserCache))
                        File.Move(file, Path.Combine(value, Path.GetFileName(file)));
                }
            }
        }
    }

    /// <summary>A game sound's Opus file; null: it can't be read or made.</summary>
    public static string? Prepare(string path)
    {
        var source = new FileInfo(path);
        if (!source.Exists)
            return null;
        // ponytail: never pruned (Opus keeps it small); cap it if the folder still grows too much.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{source.FullName}|{source.Length}|{source.LastWriteTimeUtc.Ticks}|0")))[..32];
        var opus = Path.Combine(CacheDirectory, key + ".ogg");
        if (File.Exists(opus))
            return opus;
        var wav = Path.Combine(CacheDirectory, $"{key}.{Guid.NewGuid():N}.part");
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            using (var sound = NativeAudioDecoder.GameSounds?.Invoke(path, 0))
            {
                if (sound is null)
                    return null;
                using var file = File.Create(wav);
                sound.CopyTo(file);
            }
            return compress(wav, opus) ? opus : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine($"Could not decode {path}: {exception.Message}");
            return null;
        }
        finally
        {
            tryDelete(wav);
        }
    }

    private static bool compress(string wav, string opus)
    {
        if (File.Exists(opus))
            return true;
        var partial = $"{opus}.{Guid.NewGuid():N}.part";
        try
        {
            var error = new MediaError { StructSize = (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<MediaError>() };
            var result = NativeMediaMethods.TranscodeOpus(wav, partial, 160_000, ref error);
            if (result != MediaResult.Ok)
            {
                Console.Error.WriteLine($"Could not compress the decoded audio {wav}: {result} {error.Text}.");
                return false;
            }
            File.Move(partial, opus, overwrite: true);
            return true;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Could not compress the decoded audio {wav}: {exception.Message}");
            return false;
        }
        finally
        {
            tryDelete(partial);
        }
    }

    private static void tryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
