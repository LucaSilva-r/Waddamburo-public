using Waddamburo.App.Home;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Flow;

/// <summary>
/// The fatal error screen, as a cabinet's (22-2 USBドングルエラー2 ...): whatever was going on stops and this takes the
/// window: the error's code and name, the red "an error has occurred", what went wrong and where the crash log is, the
/// version at the bottom; until the window is closed or Escape pressed. For a failure while the game loads
/// (<see cref="BootChecks"/>), one while it runs (<see cref="GameShell"/>), or one before its window opened (the game
/// folder or its settings): that opens a window of its own, drawn with the bundled font alone.
/// </summary>
internal static class CrashScreen
{
    /// <summary>--no-crash-screen: a crash ends the game at once (it is on the console and in the crash file), for runs nobody watches.</summary>
    public static bool Off { get; set; }

    /// <summary>
    /// Shows the screen in <paramref name="application"/>'s window until it is closed or Escape is pressed.
    /// <paramref name="code"/> and <paramref name="name"/>: the error's ("10-1", "MOVIES"); <paramref name="log"/>: the
    /// crash file written for it.
    /// </summary>
    /// <remarks><paramref name="body"/> replaces the message lines; <paramref name="rows"/> are commands (one picked closes it).</remarks>
    public static void Show(SdlApplication application, string fontPath, string code, string name, Exception exception,
        string? log, (string Text, RenderColor Colour)[]? footer = null, (string Text, RenderColor Colour)[]? body = null,
        OverlayRow[]? rows = null)
    {
        if (Off) return;
        using var menu = new OverlayMenu(application, fontPath);
        var picked = false;
        OverlayRow[] commands = [.. (rows ?? []).Select(row => row with { Enter = () => { row.Enter?.Invoke(); picked = true; } })];
        menu.Open(new OverlayPage(() => Strings.T("service.crash.title", code, name), () => commands, Centred: true, Legend: false,
            Body: () =>
            [
                (Strings.T("service.crash.occurred"), OverlayMenu.Red),
                .. body ?? [(exception.Message, OverlayMenu.White)],
                (log is null ? "" : Strings.T("service.crash.log", log), OverlayMenu.White),
                (Strings.T("service.crash.quit"), OverlayMenu.White),
            ], Footer: () => footer ?? [(OverlayMenu.upper(Hosting.SelfUpdate.WindowTitle), OverlayMenu.Cyan)]), home: false);
        if (commands.Length == 0)
        {
            while (application.PumpAndPresent(menu.Frame(), out var escape) && !escape)
                Thread.Sleep(15);
            return;
        }
        // Its commands take the arrows and Enter (a pad's d-pad and A) and the pointer, as the boot screen's questions.
        application.PointerInput = application.OverlayPointer = true;
        var keys = new List<Waddamburo.Platform.Sdl.SdlKeyboardKey>();
        while (!picked)
        {
            keys.Clear();
            if (!application.PumpAndPresent(menu.Frame(), out var escape, keys) || escape)
                break;
            application.TakePointerEvents();
            application.SetCursor(true, false);
            var pulses = new SdlKeyboardSnapshot(keys);
            menu.Tick(pulses, pulses, escape: false);
            Thread.Sleep(15);
        }
    }

    /// <summary>
    /// A failure before the game's window opened: a window of its own shows the screen, with the bundled service font
    /// (written to the user's app data, as the game folder may be what's wrong). False when even that can't be shown
    /// (no display, no GPU): the caller falls back to the console or a message box.
    /// </summary>
    public static bool ShowAlone(Exception exception, string? log)
    {
        try
        {
            var fonts = Cli.BundledFonts.Extract(Path.Combine(Path.GetDirectoryName(ReleaseConsole.CrashFolder)!, "fonts"));
            using var application = new SdlApplication(Hosting.SelfUpdate.WindowTitle, 1280, 720);
            Show(application, fonts.Service, "00-1", BootChecks.Shown("STARTUP"), exception, log);
            return true;
        }
        catch (Exception other) when (other is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"The error screen could not be shown: {other.Message}");
            return false;
        }
    }
}
