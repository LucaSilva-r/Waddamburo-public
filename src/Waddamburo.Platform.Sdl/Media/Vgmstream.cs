using System.Security.Cryptography;
using System.Text;

namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// Decodes files the bundled decoder rejects (G.719 in Nijiiro banks, which Waddamburo cannot redistribute) with the
/// player's own vgmstream: <c>vgmstream-wasm.zip</c> of an official release, the same file on every system, run inside
/// the game (<see cref="VgmstreamModule"/>). The WAV plays at once and is re-encoded in the background as Opus
/// (~1.2 MB a minute instead of ~10), which later plays use. The zip (or a <c>vgmstream</c> folder with its files) lies
/// next to the executable or in the game folder (USRDIR).
/// </summary>
public static class Vgmstream
{
    // Before the game folder held it (USRDIR/waddamburo/cache/vgmstream): the user cache folder.
    private static readonly string UserCache = Path.Combine(OperatingSystem.IsWindows()
        ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        : Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg ? xdg
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"),
        "Waddamburo", "vgmstream");

    private static string? _cacheDirectory;

    /// <summary>The game folder (USRDIR), also searched for vgmstream: a release sits in it, a development
    /// build does not.</summary>
    public static string? GameFolder { get; set; }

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
    private static bool _reportedMissing;

    /// <summary>The decoded WAV for <paramref name="path"/>, or null when vgmstream is missing or fails.</summary>
    public static string? TryDecode(string path, uint sourceStreamIndex) => decode(path, sourceStreamIndex, requireOpus: false);

    /// <summary>Returns a persistent, cached Opus file suitable for transfer, or null on conversion failure.</summary>
    public static string? TryPrepareOpus(string path, uint sourceStreamIndex = 0, Action<double>? progress = null) =>
        decode(path, sourceStreamIndex, requireOpus: true, progress);

    /// <summary>
    /// The Opus file beside a bank whose sounds an import converted for good (<see cref="ConvertInPlace"/>); null: not such a
    /// bank. Stream 0, the default one, is the first.
    /// </summary>
    public static string? Converted(string path, uint sourceStreamIndex) =>
        path.EndsWith(".nus3bank", StringComparison.OrdinalIgnoreCase) && besideName(path, Math.Max(1, sourceStreamIndex)) is var opus && File.Exists(opus)
            ? opus : null;

    private static string besideName(string bank, uint stream) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bank}.{stream}.ogg");

    /// <summary>
    /// Turns a bank's <paramref name="streams"/> sounds into Opus files beside it and cuts it down to its header (names, loop
    /// points, volumes): a phone's copy, which then plays without vgmstream. False when one can't be decoded: the bank is
    /// still whole then. <paramref name="progress"/> is told how far into the bank the decoding is (0 to 1).
    /// </summary>
    public static bool ConvertInPlace(string bank, int streams, Action<double>? progress = null)
    {
        for (var stream = 1u; stream <= streams; stream++)
            if (Converted(bank, stream) is null)
            {
                if (TryPrepareOpus(bank, stream, progress) is not { } opus)
                    return false;
                File.Move(opus, besideName(bank, stream), overwrite: true);
            }
        var header = Formats.Audio.Nus3BankIndex.ReadHeader(bank);
        File.WriteAllBytes(bank + ".part", header);
        File.Move(bank + ".part", bank, overwrite: true);
        return true;
    }

    private static string? decode(string path, uint sourceStreamIndex, bool requireOpus, Action<double>? progress = null)
    {
        if (Converted(path, sourceStreamIndex) is { } converted)
            return converted;
        var source = new FileInfo(path);
        if (!source.Exists)
            return null;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            sourceStreamIndex == 0
                ? $"{source.FullName}|{source.Length}|{source.LastWriteTimeUtc.Ticks}|0"
                : $"{source.FullName}|{source.Length}|{source.LastWriteTimeUtc.Ticks}|s{sourceStreamIndex}")))[..32];
        // Decoded once per bank: kept across restarts (the temp folder may be wiped on boot).
        // ponytail: never pruned (Opus keeps it small); cap it if the folder still grows too much.
        // Loop points are dropped with the WAV: the banks decoded this way are songs, played once.
        var cache = CacheDirectory;
        var wav = Path.Combine(cache, key + ".wav");
        var opus = Path.Combine(cache, key + ".ogg");
        if (File.Exists(opus))
        {
            tryDelete(wav); // left over when it was still open at the end of its re-encode
            return opus;
        }
        if (File.Exists(wav))
        {
            return output(wav, opus, requireOpus);
        }

        Directory.CreateDirectory(cache);
        // Unique per decode: the preview and the song start may decode the same bank at once.
        var partial = $"{wav}.{Guid.NewGuid():N}.part";
        if (load() is not { } vgmstream)
            return null;
        try
        {
            if (vgmstream.Decode(source.FullName, sourceStreamIndex, partial, progress) is { } problem)
            {
                Console.Error.WriteLine($"vgmstream could not decode {path}: {problem}");
                File.Delete(partial);
                return null;
            }
            try
            {
                File.Move(partial, wav, overwrite: true);
            }
            catch (IOException) when (File.Exists(wav))
            {
                File.Delete(partial); // a parallel decode finished first (and its file may be open)
            }
            return output(wav, opus, requireOpus);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"vgmstream could not decode {path}: {exception.Message}");
            tryDelete(partial);
            return null;
        }
        catch (OperationCanceledException) // thrown by the caller's progress: how it stops a decode
        {
            tryDelete(partial);
            throw;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<bool>>> Compressing = new();

    private static string? output(string wav, string opus, bool requireOpus)
    {
        if (File.Exists(opus))
            return opus;
        var operation = Compressing.GetOrAdd(opus, _ => new Lazy<Task<bool>>(() => Task.Run(() => compress(wav, opus))));
        var task = operation.Value;
        _ = task.ContinueWith(_ => Compressing.TryRemove(new KeyValuePair<string, Lazy<Task<bool>>>(opus, operation)),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return requireOpus ? task.GetAwaiter().GetResult() ? opus : null : File.Exists(opus) ? opus : wav;
    }

    // The WAV is kept if compression fails and can still be used for desktop playback.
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
            tryDelete(wav);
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

    // Windows refuses while the file is open (still playing): the next lookup retries.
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

    private static readonly Lock Loading = new();
    private static (string Path, DateTime Written, VgmstreamModule? Module, string? Problem)? _loaded;

    /// <summary>Why it cannot be used: null when it can, empty when there is none. The first look reads it (a second).</summary>
    public static string? Problem => load() is not null ? null : _loaded?.Problem ?? "";

    /// <summary>Whether a vgmstream is there (<see cref="Problem"/> tells whether it works).</summary>
    public static bool IsInstalled => find() is not null;

    // Looked for each time: the player may put it there while the game runs.
    private static VgmstreamModule? load()
    {
        lock (Loading)
        {
            if (find() is not { } path)
            {
                _loaded = null;
                if (!_reportedMissing)
                    Console.Error.WriteLine("Some audio needs vgmstream: put vgmstream-wasm.zip from "
                        + "https://github.com/vgmstream/vgmstream/releases next to Waddamburo.");
                _reportedMissing = true;
                return null;
            }
            var written = File.GetLastWriteTimeUtc(path);
            if (_loaded is { } known && known.Path == path && known.Written == written)
                return known.Module;
            try
            {
                _loaded = (path, written, VgmstreamModule.Load(path), null);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                Console.Error.WriteLine($"{path}: {exception.Message}");
                _loaded = (path, written, null, exception.Message);
            }
            return _loaded?.Module;
        }
    }

    private static string? find()
    {
        // (a phone's executable is the system's, in a folder nobody may list)
        var executable = PlatformInfo.IsMobile ? null : Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath;
        foreach (var directory in new[] { Path.GetDirectoryName(executable), GameFolder })
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                continue;
            // (a browser may have named it "vgmstream-wasm (1).zip", or unpacked it)
            if (Directory.EnumerateFiles(directory, "vgmstream-wasm*.zip").Order(StringComparer.Ordinal).FirstOrDefault() is { } zip)
                return zip;
            foreach (var folder in (ReadOnlySpan<string>)["", "vgmstream", "vgmstream-wasm"])
                if (Path.Combine(directory, folder) is var unpacked && File.Exists(Path.Combine(unpacked, VgmstreamModule.ProgramName))
                    && File.Exists(Path.Combine(unpacked, VgmstreamModule.ScriptName)))
                    return unpacked;
        }
        return null;
    }
}
