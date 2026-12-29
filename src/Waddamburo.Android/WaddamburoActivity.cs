using Android.Content;
using Android.Content.PM;
using Android.Views;
using Org.Libsdl.App;

namespace Waddamburo.Android;

/// <summary>
/// The game on Android: SDL's activity owns the window and the input; <see cref="Main"/> runs on SDL's thread and
/// boots the game exactly as the desktop executable does (Waddamburo.App.Boot), with the app's private storage
/// as its home.
/// </summary>
[Activity(MainLauncher = true, Exported = true, Theme = "@android:style/Theme.NoTitleBar.Fullscreen",
    ScreenOrientation = ScreenOrientation.SensorLandscape, LaunchMode = LaunchMode.SingleInstance,
    ConfigurationChanges = ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation
        | ConfigChanges.Orientation | ConfigChanges.ScreenLayout | ConfigChanges.ScreenSize
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Touchscreen | ConfigChanges.UiMode)]
public sealed class WaddamburoActivity : SDLActivity
{
    private GameFolder? _gameFolder;

    protected override string[] GetLibraries() => ["SDL3"];

    protected override SDLSurface CreateSDLSurface(Context? p0) => new GameSurface(p0);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // The default current directory is '/', which differs between devices: use the app's own.
        System.Environment.CurrentDirectory = FilesDir!.AbsolutePath;
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        _gameFolder = new GameFolder(this);
        base.OnCreate(savedInstanceState);
        // Where the screen keyboard starts (SDL does not say): the IME insets (Android 11+), else what the window
        // still shows. As a share of the window's height, for the game's text fields (PlatformInfo.KeyboardTop).
        if (Window?.DecorView is { } decor)
            decor.ViewTreeObserver!.GlobalLayout += (_, _) =>
            {
                var height = decor.RootView?.Height ?? 0;
                if (height <= 0)
                    return;
                int covered;
                if (OperatingSystem.IsAndroidVersionAtLeast(30) && decor.RootWindowInsets is { } insets)
                    covered = insets.GetInsets(WindowInsets.Type.Ime()).Bottom;
                else
                {
                    var visible = new global::Android.Graphics.Rect();
                    decor.GetWindowVisibleDisplayFrame(visible);
                    covered = height - visible.Bottom;
                }
                Waddamburo.Platform.Sdl.PlatformInfo.KeyboardTop = covered > height * 0.15f ? 1 - covered / (float)height : null;
            };
    }

    // The bundled skins (assets/content: movies/, skins/starter/) as files the engine reads, in the app's private storage;
    // copied again only when the app was installed or updated since (its install time is the marker).
    private string extractContent()
    {
        var target = Path.Combine(FilesDir!.AbsolutePath, "content");
        var marker = Path.Combine(target, ".installed");
        var installed = PackageManager!.GetPackageInfo(PackageName!, 0)!.LastUpdateTime.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (File.Exists(marker) && File.ReadAllText(marker) == installed)
            return target;
        if (Directory.Exists(target))
            Directory.Delete(target, recursive: true);
        copyAssets(Assets!, "content", target);
        File.WriteAllText(marker, installed);
        return target;
    }

    // An asset folder's files, recursively (a name that lists nothing is a file).
    private static void copyAssets(global::Android.Content.Res.AssetManager assets, string from, string to)
    {
        var names = assets.List(from) ?? [];
        if (names.Length == 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var input = assets.Open(from);
            using var output = File.Create(to);
            input.CopyTo(output);
            return;
        }
        foreach (var name in names)
            copyAssets(assets, from + "/" + name, Path.Combine(to, name));
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        _gameFolder?.Picked(requestCode, resultCode, data);
    }

    protected override void Main()
    {
        // Diagnostics: the desktop's WADDAMBURO_* environment variables, as `adb shell am start ... --es env "K=V;K=V"`.
        foreach (var pair in (Intent?.GetStringExtra("env") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (pair.Split('=', 2) is [var key, var value] && key.StartsWith("WADDAMBURO_", StringComparison.Ordinal))
                System.Environment.SetEnvironmentVariable(key, value);
        // The output's burst: audio_buffer_frames snaps to whole bursts (256 crackles on a 240-frame device).
        if (GetSystemService(AudioService) is global::Android.Media.AudioManager audio
            && int.TryParse(audio.GetProperty(global::Android.Media.AudioManager.PropertyOutputFramesPerBuffer), out var burst))
            Waddamburo.Platform.Sdl.PlatformInfo.AudioBurstFrames = burst;
        // Diagnostic WADDAMBURO_LOW_LATENCY=0|1 stands in for the probe (to see the warning on a phone that has the fast path).
        Waddamburo.Platform.Sdl.PlatformInfo.LowLatencyAudio = System.Environment.GetEnvironmentVariable("WADDAMBURO_LOW_LATENCY") switch
        {
            "0" => false,
            "1" => true,
            _ => probeLowLatency(),
        };
        Waddamburo.App.Boot.AppHome = Path.Combine(FilesDir!.AbsolutePath, "waddamburo");
        Waddamburo.Game.Scenes.InstalledSkins.ContentOverride = extractContent();
        Waddamburo.App.Boot.DeviceName = GameFolder.DeviceName; // the setup's pairing and import report too
        Waddamburo.App.Boot.OpenGameFiles = () => RunOnUiThread(() =>
        {
            try
            {
                StartActivity(new Intent(Intent.ActionView).SetDataAndType(GameFilesProvider.RootUri(this), "vnd.android.document/root"));
            }
            catch (ActivityNotFoundException exception)
            {
                Console.Error.WriteLine($"No file screen for the game's files: {exception.Message}");
            }
        });
        // Crash files from the first moment (the setup screen too) where the player can reach them; Boot keeps it.
        Waddamburo.Platform.Sdl.ReleaseConsole.CrashFolder = Path.Combine(_gameFolder!.Root, "Waddamburo", "logs");
        if (_gameFolder!.Resolve() is not { } game)
            return;
        Waddamburo.App.Boot.ImportGreen = _gameFolder.Import;
        Waddamburo.App.Boot.ImportFolder = _gameFolder.Root;
        Waddamburo.App.Boot.PickArchive = _gameFolder.Pick;
        Waddamburo.App.Boot.TjaFolder = Path.Combine(_gameFolder.Root, GameFolder.CustomSongs);
        // config.cfg (arcade mode and the rest), crash logs and screenshots: where a file manager or a PC reaches them.
        Waddamburo.App.Boot.UserHome = Path.Combine(_gameFolder.Root, "Waddamburo");
        string[] args = [$"--game-data={game}"];
        // Read again on a restart: a release imported since joins.
        do
            Waddamburo.App.Boot.StockFolders = _gameFolder.ReleaseFolders();
        while (Waddamburo.App.Boot.Run(args) == Waddamburo.App.Boot.RestartExitCode && (args = Waddamburo.App.Boot.RestartArguments) is not null);
    }

    // Would a stream like the game's (48 kHz float stereo, a game's) get the fast path? A silent track asks for low
    // latency and reads back what it got: a system-wide effect (a ROM's Dirac, say) makes the system refuse every app
    // without a word. Null when it can't tell.
    private static bool? probeLowLatency()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return null;
        try
        {
            using var track = new global::Android.Media.AudioTrack.Builder()
                .SetAudioAttributes(new global::Android.Media.AudioAttributes.Builder()
                    .SetUsage(global::Android.Media.AudioUsageKind.Game)!.Build()!)!
                .SetAudioFormat(new global::Android.Media.AudioFormat.Builder()
                    .SetEncoding(global::Android.Media.Encoding.PcmFloat)!.SetSampleRate(48000)!
                    .SetChannelMask(global::Android.Media.ChannelOut.Stereo)!.Build()!)!
                .SetPerformanceMode(global::Android.Media.AudioTrackPerformanceMode.LowLatency)!
                .SetTransferMode(global::Android.Media.AudioTrackMode.Stream)!
                .Build();
            var granted = track.PerformanceMode == global::Android.Media.AudioTrackPerformanceMode.LowLatency;
            track.Release();
            return granted;
        }
        catch (Exception exception) when (exception is Java.Lang.Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
