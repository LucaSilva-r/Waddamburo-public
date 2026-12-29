using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static SDL.SDL3;

namespace Waddamburo.iOS;

/// <summary>
/// The game on iOS: SDL owns the app (UIApplicationMain), then calls <see cref="run"/> on the main thread, which boots the
/// game exactly as the desktop executable does (Waddamburo.App.Boot). Its files live in the app's Documents folder, which
/// the Files app shows (On My iPhone › Waddamburo) and a Mac or PC reaches over USB.
/// </summary>
public static unsafe class Program
{
    public static int Main(string[] args)
    {
        Platform.Sdl.IosFrameworks.Register();
        return SDL_RunApp(0, null, &run, IntPtr.Zero);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int run(int argc, byte** argv)
    {
        try
        {
            start();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Waddamburo stopped: {exception}");
        }
        return 0;
    }

    private static void start()
    {
        var library = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Environment.CurrentDirectory = library;
        // The caches (catalog, decoded audio, upscaled textures) in Library/Caches: the desktop default (~/.cache) is the
        // container's root, which iOS doesn't let the app write.
        Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Environment.GetFolderPath(Environment.SpecialFolder.InternetCache));
        var folder = new GameFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        App.Boot.AppHome = Path.Combine(library, "waddamburo");
        App.Boot.DeviceName = GameFolder.DeviceName;
        Platform.Sdl.ReleaseConsole.CrashFolder = Path.Combine(folder.Root, "Waddamburo", "logs");
        if (folder.Resolve() is not { } game)
            return;
        App.Boot.ImportGreen = folder.Import;
        App.Boot.ImportFolder = folder.Root;
        App.Boot.PickArchive = ArchivePicker.Pick;
        App.Boot.TjaFolder = Path.Combine(folder.Root, GameFolder.CustomSongs);
        App.Boot.UserHome = Path.Combine(folder.Root, "Waddamburo");
        // Where the screen keyboard starts (SDL does not say): its frame with each show, move and hide, as a share of the
        // screen's height, for the game's text fields (PlatformInfo.KeyboardTop; the Android app does the same).
        NSNotificationCenter.DefaultCenter.AddObserver(UIKeyboard.WillChangeFrameNotification, notification =>
        {
            // A docked keyboard ends at the screen's bottom: the screen is as tall as its top plus its height.
            var frame = UIKeyboard.FrameEndFromNotification(notification);
            var (top, height) = ((double)frame.Y, (double)frame.Height);
            Platform.Sdl.PlatformInfo.KeyboardTop = height > 1 && top > 0 ? (float)(top / (top + height)) : null;
        });
        NSNotificationCenter.DefaultCenter.AddObserver(UIKeyboard.WillHideNotification, _ => Platform.Sdl.PlatformInfo.KeyboardTop = null);
        string[] args = [$"--game-data={game}"];
        // Read again on a restart: a release imported since joins.
        do
            App.Boot.StockFolders = folder.ReleaseFolders();
        while (App.Boot.Run(args) == App.Boot.RestartExitCode && (args = App.Boot.RestartArguments) is not null);
    }
}
