using System.Diagnostics;
using System.Globalization;
using Waddamburo.App.Cli;
using Waddamburo.Editor;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tools;

/// <summary>--chart: the TJA chart editor in a window of its own; a test play is the game started on the chart.</summary>
internal static class ChartEditor
{
    public static int Run(BootArguments arguments)
    {
        using var application = new SdlApplication("Waddamburo chart editor", arguments.WindowSize.Width, arguments.WindowSize.Height, debugGpu: false,
            resizable: arguments.ScreenshotPath is null, highPixelDensity: arguments.ScreenshotPath is null);
        ImGuiLayer.JapaneseFontPath = BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "Waddamburo", "fonts")).Service;
        using var audio = openAudio();
        Process? played = null;
        using var session = new ChartEditorSession(application, audio, Path.Combine(Waddamburo.Game.Scenes.InstalledSkins.Bundled, "sounds"),
            arguments.ChartPath is { Length: > 0 } path ? Path.GetFullPath(path) : null, testPlay,
            // One started for a screenshot leaves nobody's settings changed.
            arguments.ScreenshotPath is null ? ChartEditorSettings.DefaultPath : null);
        try
        {
            var empty = new RenderFrame(new RenderColor(.1f, .1f, .1f, 1), []);
            application.Run(_ => empty, static () => { }, arguments.FrameLimit, arguments.TickLimit,
                arguments.ScreenshotPath is { } screenshot ? capture => ScreenshotWriter.Write(screenshot, capture) : null);
        }
        finally { stop(); }
        return 0;

        void testPlay(string chart, ChartTestPlay test)
        {
            stop();
            // The editor's --data=, as with the other tools; the game takes it bare.
            string[] game = [.. arguments.Option("--data=") is { } data ? new[] { Path.GetFullPath(data) } : [],
                $"--play={chart}", $"--play-course={test.Course}", "--play-test", $"--play-from={test.From.ToString("0.######", CultureInfo.InvariantCulture)}", "--no-crash-screen",
                .. test.Song is { } song ? new[] { $"--play-song={song}" } : []];
            played = Process.Start(GameChild.Command(game));
        }

        // The last test play, when it still runs.
        void stop()
        {
            if (played is null) return;
            try { if (!played.HasExited) played.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            played.Dispose();
            played = null;
        }
    }

    // Without a sound card a chart can still be edited.
    private static AudioEngine? openAudio()
    {
        try { return new AudioEngine(new SdlAudioDevice()); }
        catch (Exception error) when (error is InvalidOperationException or IOException)
        {
            Console.Error.WriteLine($"No sound: {error.Message}");
            return null;
        }
    }
}
