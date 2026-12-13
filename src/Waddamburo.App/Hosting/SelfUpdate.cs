using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Waddamburo.App.Home;
using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Hosting;

/// <summary>
/// Keeps a release build on the latest GitHub release: at boot it checks, and when a newer
/// release exists it downloads it on an update screen and restarts into it, so nobody stays on
/// an old client. Only release builds (a <c>vX.Y.Z</c> tag stamped by eng/package.sh, run as the
/// single-file exe or the AppImage) update; development builds (version 0.0.0) never do. A nightly
/// (version <c>X.Y.Z-nightly</c>, X.Y.Z the stable release it was built after; a pre-release the Release workflow
/// publishes on demand, tagged with its short commit) follows the newest release of any kind: another commit's
/// nightly, or a stable release newer than X.Y.Z.
/// </summary>
/// <remarks>
/// A running single-file app reopens its own file by path whenever it loads another bundled
/// assembly, so no process may rename or replace the file it runs from. Hence: the download
/// becomes a verified <c>&lt;file&gt;.update</c>; this process hands over to it
/// (<c>--apply-update=&lt;file&gt;</c>) and exits; the update, running from its own file, moves
/// the old one to <c>.old</c>, copies itself into place and launches that (<c>--updated</c>),
/// which removes the leftovers and runs normally.
/// </remarks>
internal static class SelfUpdate
{
    private const string ApplyOption = "--apply-update=";
    private const string UpdatedOption = "--updated";
    // The process's arch, not the OS's: an x64 build under Windows on Arm's emulation updates to the x64 build.
    private static bool Arm64 => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
        == System.Runtime.InteropServices.Architecture.Arm64;
    private static string AppImageArch => Arm64 ? "aarch64" : "x86_64";

    // ponytail: test hook; point it at a local server serving a releases/latest-shaped JSON (an array for nightlies).
    private static string LatestReleaseUrl => DiagnosticSwitches.UpdateUrl
        ?? (nightly
            ? "https://api.github.com/repos/LucaSilva-r/Waddamburo-public/releases?per_page=30"
            : "https://api.github.com/repos/LucaSilva-r/Waddamburo-public/releases/latest");

    /// <summary>
    /// Runs first in Main: finishes or hands over to a pending update. Returns true when this
    /// process must exit now; otherwise <paramref name="args"/> loses the update options.
    /// </summary>
    public static bool HandOff(ref string[] args)
    {
        var apply = args.FirstOrDefault(static argument => argument.StartsWith(ApplyOption, StringComparison.Ordinal));
        var updated = args.Contains(UpdatedOption, StringComparer.Ordinal);
        args = args.Where(static argument => argument != UpdatedOption && !argument.StartsWith(ApplyOption, StringComparison.Ordinal)).ToArray();
        // The Switch swaps its NRO in UpdateNow: no second process to hand over to.
        if (PlatformInfo.IsSwitch)
            return false;
        if (apply is not null)
        {
            // Running from <file>.update: the old instance is exiting; take its place.
            var target = apply[ApplyOption.Length..];
            retry(() => File.Move(target, target + ".old", overwrite: true));
            File.Copy(Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath!, target, overwrite: true);
            launch(target, [.. args, UpdatedOption]);
            return true;
        }

        var installed = installedFile();
        if (installed is null || currentVersion() is null)
            return false;
        if (updated)
        {
            retry(() => File.Delete(installed + ".update"));
            Console.WriteLine($"Updated to {currentVersion()}.");
        }
        try
        {
            File.Delete(installed + ".old");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Still held by an instance that has not exited; next start.
        }
        if (!File.Exists(installed + ".update"))
            return false;
        launch(installed + ".update", [.. args, ApplyOption + installed]);
        return true;
    }

    /// <summary>
    /// Checks for a newer release and, when there is one, downloads it on an update screen and
    /// hands over to it. Returns true when this process must exit (the update is starting, or
    /// the window was closed); false boots normally (up to date, offline, or the download failed).
    /// </summary>
    public static bool UpdateNow(string[] args, int width, int height, bool fullscreen, bool showCursor)
    {
        if (installedFile() is not { } installed || currentVersion() is not { } current)
            return false;
        using var http = new HttpClient(Waddamburo.Services.Online.ServerConnector.Handler(insecure: false)) { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Waddamburo/{current}");
        Release? release;
        try
        {
            release = findNewer(http, current);
        }
        catch (Exception exception) when (isNetworkFailure(exception))
        {
            Console.Error.WriteLine($"Update check failed: {exception.Message}");
            return false;
        }
        if (release is null)
            return false;

        Console.WriteLine($"Updating to {release.Tag}.");
        var percent = 0;
        Exception? failure = null;
        using var cancel = new CancellationTokenSource();
        using var application = new SdlApplication(WindowTitle, width, height, fullscreen: fullscreen, showCursor: showCursor);
        // The service menu's look, in the bundled font: this runs before the game folder is read.
        var fonts = Cli.BundledFonts.Extract(Path.Combine(Path.GetDirectoryName(ReleaseConsole.CrashFolder)!, "fonts"));
        using var menu = new OverlayMenu(application, fonts.Service);
        menu.Open(new OverlayPage(() => Strings.T("service.update.title"), static () => [], Centred: true, Legend: false,
            Body: () =>
            {
                var done = Volatile.Read(ref percent);
                var filled = done * 30 / 100;
                return
                [
                    (Strings.T("service.update.downloading", release.Tag), OverlayMenu.White),
                    ($"[{new string('#', filled)}{new string('-', 30 - filled)}] {done}%", OverlayMenu.Green),
                    (Strings.T(PlatformInfo.IsSwitch ? "service.update.switch_closes" : "service.update.restarts"), OverlayMenu.White),
                ];
            }, Footer: () => [(OverlayMenu.upper(WindowTitle), OverlayMenu.Cyan)]), home: false);
        var download = Task.Run(async () =>
        {
            try
            {
                await downloadAsync(http, release, installed, value => Volatile.Write(ref percent, value), cancel.Token)
                    .ConfigureAwait(false);
                if (PlatformInfo.IsSwitch)
                    swapNro(installed); // in place before the player can close the game
            }
            catch (Exception exception) when (isNetworkFailure(exception) || exception is InvalidDataException)
            {
                failure = exception;
            }
            finally
            {
                application.RequestQuit();
            }
        });
        application.Run(_ => menu.Frame(), static () => { });
        if (!download.IsCompleted)
        {
            // The window was closed: quit.
            cancel.Cancel();
            download.Wait();
            return true;
        }
        if (failure is not null)
        {
            Console.Error.WriteLine($"Update {release.Tag} failed: {failure.Message}");
            return false;
        }
        if (PlatformInfo.IsSwitch)
        {
            // ponytail: the Switch reports an error however the game closes itself (a bare svcExitProcess, or appletExit
            // with exit mode 1, both tried 2026-11-25), and returning to the loader leaves the runtime's threads in an
            // unloaded NRO; so the player is told first. Find a clean exit and drop the warning.
            menu.Open(new OverlayPage(() => Strings.T("service.update.title"), static () => [], Centred: true, Legend: false,
                Body: () =>
                [
                    (Strings.T("service.update.switch_done", release.Tag), OverlayMenu.White),
                    (Strings.T("service.update.switch_error"), OverlayMenu.Yellow),
                    (Strings.T("service.update.switch_close"), OverlayMenu.White),
                ], Footer: () => [(OverlayMenu.upper(WindowTitle), OverlayMenu.Cyan)]), home: false);
            var keys = new List<SdlKeyboardKey>();
            while (application.PumpAndPresent(menu.Frame(), out var escape, keys) && !escape && !keys.Contains(SdlKeyboardKey.Enter))
            {
                keys.Clear();
                Thread.Sleep(15);
            }
            SwitchNro.ExitProcess();
            return true;
        }
        launch(installed + ".update", [.. args, ApplyOption + installed]);
        return true;
    }

    /// <summary>
    /// Switch: the loader read the whole NRO into memory at start, so its file can be replaced while it runs; the next
    /// start (hbmenu or the HOME-menu forwarder, same path) runs the new one. The old file stays as .old until the new
    /// one is in place, so a power cut never leaves no NRO. A failure throws (IOException): the update fails.
    /// </summary>
    private static void swapNro(string installed)
    {
        try
        {
            File.Move(installed, installed + ".old", overwrite: true);
            File.Move(installed + ".update", installed);
            File.Delete(installed + ".old");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!File.Exists(installed) && File.Exists(installed + ".old"))
                File.Move(installed + ".old", installed);
            throw new IOException($"the update could not replace {installed}: {exception.Message}", exception);
        }
        Console.WriteLine($"Updated {installed}: the next start runs it.");
    }

    private sealed record Release(string Tag, Uri Download, long Size, string? Digest, Uri? Page);

    /// <summary>
    /// A phone's release build: the newer release on GitHub (its tag and page, where the APK is downloaded and installed
    /// by hand), or null (up to date, a development build, or no answer within a few seconds). Android has no updates in
    /// place: the game says so instead (<see cref="Online.UpdateGate"/>).
    /// </summary>
    public static (string Tag, Uri Page)? NewerForPhone()
    {
        if (currentVersion() is not { } current)
            return null;
        using var http = new HttpClient(Waddamburo.Services.Online.ServerConnector.Handler(insecure: false)) { Timeout = TimeSpan.FromSeconds(4) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Waddamburo/{current}");
        try
        {
            return findNewer(http, current) is { Page: { } page } release ? (release.Tag, page) : null;
        }
        catch (Exception exception) when (isNetworkFailure(exception))
        {
            Console.Error.WriteLine($"Update check failed: {exception.Message}");
            return null;
        }
    }

    private static Release? findNewer(HttpClient http, Version current)
    {
        using var json = JsonDocument.Parse(http.GetStringAsync(new Uri(LatestReleaseUrl)).GetAwaiter().GetResult());
        // A nightly reads the release list, its most recently published one the newest (the list's own order is not
        // by date: it gave an older nightly first); a stable build only the latest stable release.
        var newest = json.RootElement.ValueKind == JsonValueKind.Array
            ? json.RootElement.EnumerateArray()
                .Where(static release => !(release.TryGetProperty("draft", out var draft) && draft.GetBoolean()))
                .MaxBy(static release => release.TryGetProperty("published_at", out var published)
                    && published.TryGetDateTimeOffset(out var at) ? at : DateTimeOffset.MinValue)
            : json.RootElement;
        if (newest.ValueKind != JsonValueKind.Object)
            return null;
        var tag = newest.GetProperty("tag_name").GetString() ?? "";
        var newer = Version.TryParse(tag.TrimStart('v'), out var latest)
            ? latest > current
            // A nightly's tag: its short commit.
            : nightly && tag.Length >= 7 && !commit.StartsWith(tag, StringComparison.OrdinalIgnoreCase);
        if (!newer)
            return null;
        // A nightly's files are named apart, to sit beside the stable ones.
        var assetName = OperatingSystem.IsAndroid() ? nightly ? "Waddamburo-nightly.apk" : "Waddamburo.apk"
            : PlatformInfo.IsSwitch ? nightly ? "Waddamburo-nightly.nro" : "Waddamburo.nro"
            : (OperatingSystem.IsWindows(), nightly) switch
        {
            (true, false) => Arm64 ? "Waddamburo-arm64.exe" : "Waddamburo.exe",
            (true, true) => Arm64 ? "Waddamburo-nightly-arm64.exe" : "Waddamburo-nightly.exe",
            (false, false) => $"Waddamburo-{AppImageArch}.AppImage",
            (false, true) => $"Waddamburo-nightly-{AppImageArch}.AppImage",
        };
        var asset = newest.GetProperty("assets").EnumerateArray()
            .FirstOrDefault(candidate => candidate.GetProperty("name").GetString() == assetName);
        if (asset.ValueKind != JsonValueKind.Object)
            return null;
        return new Release(tag, new Uri(asset.GetProperty("browser_download_url").GetString()!),
            asset.TryGetProperty("size", out var size) ? size.GetInt64() : 0,
            asset.TryGetProperty("digest", out var digest) ? digest.GetString() : null,
            newest.TryGetProperty("html_url", out var page) && Uri.TryCreate(page.GetString(), UriKind.Absolute, out var pageUri) ? pageUri : null);
    }

    private static async Task downloadAsync(HttpClient http, Release release, string installed, Action<int> progress, CancellationToken cancel)
    {
        var partial = installed + ".part";
        await using (var output = File.Create(partial))
        {
            await using var input = await http.GetStreamAsync(release.Download, cancel).ConfigureAwait(false);
            var buffer = new byte[1 << 16];
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                total += read;
                if (release.Size > 0)
                    progress((int)Math.Min(100, total * 100 / release.Size));
            }
        }
        if (release.Digest is { } expected
            && !expected.Equals("sha256:" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(partial))), StringComparison.Ordinal))
        {
            File.Delete(partial);
            throw new InvalidDataException("the download does not match its checksum");
        }
        if (!OperatingSystem.IsWindows() && !PlatformInfo.IsSwitch)
            File.SetUnixFileMode(partial, File.GetUnixFileMode(installed));
        File.Move(partial, installed + ".update", overwrite: true);
    }

    private static bool isNetworkFailure(Exception exception) => exception is HttpRequestException or IOException
        or JsonException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException
        or TaskCanceledException;

    private static void launch(string file, string[] args)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var argument in args)
            start.ArgumentList.Add(argument);
        Process.Start(start)?.Dispose();
    }

    /// <summary>Retries a file operation while the other instance still holds the file (up to 10 s).</summary>
    private static void retry(Action operation)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception exception) when (attempt < 50 && exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }

    /// <summary>The file a release runs from: the AppImage, the single-file exe on Windows, or the Switch's NRO.</summary>
    private static string? installedFile() =>
        Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } appImage ? appImage
        : OperatingSystem.IsWindows() ? Environment.ProcessPath
        : PlatformInfo.IsSwitch ? SwitchNro.Path
        : null;

    /// <summary>The window title: the release version (and a nightly's commit), or "dev" and the commit for other builds.</summary>
    public static string WindowTitle
    {
        get
        {
            return currentVersion() is { } version
                ? $"Waddamburo v{version}{(nightly && commit.Length >= 7 ? $" nightly ({commit[..7]})" : "")}"
                : $"Waddamburo dev{(commit.Length >= 7 ? $" ({commit[..7]})" : "")}";
        }
    }

    private static Version? currentVersion() =>
        Version.TryParse(informational.Split('+')[0].Replace(NightlySuffix, "", StringComparison.Ordinal), out var version)
            && version > new Version(0, 0, 0) ? version : null;

    private const string NightlySuffix = "-nightly";

    private static bool nightly => BuildInfo.Nightly;

    // The commit this was built from (the informational version's +hash).
    private static string commit => informational.Contains('+', StringComparison.Ordinal) ? informational.Split('+')[1] : "";

    private static string informational =>
        typeof(SelfUpdate).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
}
