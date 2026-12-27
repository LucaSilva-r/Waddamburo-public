using System.Diagnostics;
using System.Numerics;
using ImGuiNET;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

/// <summary>
/// The chart editor's window: a TJA's timeline over the song's waveform, its properties, and a lane that plays along.
/// Keys, mouse and the order of things are PeepoDrumKit's; the state is <see cref="ChartEditing"/>'s.
/// </summary>
public sealed partial class ChartEditorSession : IDisposable
{
    private readonly SdlApplication _application;
    private readonly ImGuiLayer _layer;
    private readonly Action<string, ChartTestPlay>? _testPlay;
    private ChartEditing _chart;
    private float _split = .42f;

    /// <param name="application">The window.</param>
    /// <param name="audio">Null: silent, on the computer's clock.</param>
    /// <param name="sounds">The folder with don.wav, ka.wav and tick.wav.</param>
    /// <param name="path">A TJA to open, a song to chart, or null.</param>
    /// <param name="testPlay">Plays a TJA (its path) in the game.</param>
    public ChartEditorSession(SdlApplication application, AudioEngine? audio, string sounds, string? path = null, Action<string, ChartTestPlay>? testPlay = null)
    {
        ArgumentNullException.ThrowIfNull(application);
        (_application, _audio, _testPlay) = (application, audio, testPlay);
        _chart = new(TjaDocument.Create("", "", 120));
        openSounds(sounds);
        _layer = application.AttachImGui(draw);
        EditorTheme.ApplyNeutral();
        _layer.CaptureControlShortcuts = true;
        _layer.CaptureKey = static _ => true;
        _layer.FileDropped = path => _requests.Enqueue(path);
        application.ConfirmClose = () => _quitting || !ask(new(PendingKind.Quit));
        if (path is not null) _requests.Enqueue(path);
        updateTitle();
    }

    private long _rescuedAt = Stopwatch.GetTimestamp();
    private TjaDocument? _rescued;
    private string? _rescuePath;

    // What is not saved, beside the chart (or in the temporary folder) every few seconds, for when the program dies.
    // Not named .tja: a song library must not find it.
    private void rescue()
    {
        if (!_chart.IsChanged) forgetRescue();
        else if (!ReferenceEquals(_rescued, _chart.Document) && Stopwatch.GetElapsedTime(_rescuedAt) > TimeSpan.FromSeconds(10))
        {
            (_rescued, _rescuedAt) = (_chart.Document, Stopwatch.GetTimestamp());
            try
            {
                var path = rescuePath(_path);
                File.WriteAllBytes(path, _chart.Document.ToBytes());
                _rescuePath = path;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _message = $"No recovery copy: {error.Message}"; }
        }
    }

    private static string rescuePath(string? chart) => chart is null
        ? Path.Combine(Path.GetTempPath(), $"new-chart-{Environment.ProcessId}.tja.recovered") : chart + ".recovered";

    private void forgetRescue()
    {
        if (_rescuePath is not { } path) return;
        (_rescuePath, _rescued) = (null, null);
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private void draw()
    {
        pollFiles();
        rescue();
        updatePlayback();
        if (!ImGui.IsAnyItemActive() && _gesture == Gesture.None) _chart.EndMerge();
        var io = ImGui.GetIO();
        // The arrows, Space and Tab are the timeline's, but in a menu or a question.
        if (ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)) io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
        else
        {
            io.ConfigFlags &= ~ImGuiConfigFlags.NavEnableKeyboard;
            if (!io.WantTextInput) shortcuts();
        }

        menu();
        var size = io.DisplaySize;
        var top = ImGui.GetFrameHeight();
        if (size.X < 64 || size.Y < 128) return;
        var middle = top + (size.Y - top) * _split;
        var (left, right) = (MathF.Round(size.X * .27f), MathF.Round(size.X * .27f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        if (panel("Chart", 0, top, left, middle - top)) properties();
        ImGui.End();
        if (panel("Preview", left, top, size.X - left - right, middle - top)) preview();
        ImGui.End();
        if (panel("At the cursor", size.X - right, top, right, middle - top)) events();
        ImGui.End();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        if (panel("##timeline", 0, middle, size.X, size.Y - middle, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)) timeline();
        ImGui.End();
        ImGui.PopStyleVar(2);
        dialogs();
        splitter(middle, top, size);
    }

    private static bool panel(string name, float x, float y, float width, float height, ImGuiWindowFlags flags = 0)
    {
        ImGui.SetNextWindowPos(new(x, y));
        ImGui.SetNextWindowSize(new(Math.Max(32, width), Math.Max(32, height)));
        return ImGui.Begin(name, flags | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus);
    }

    private bool _splitting;

    private void splitter(float at, float top, Vector2 size)
    {
        var mouse = ImGui.GetMousePos();
        var over = Math.Abs(mouse.Y - at) < 4 && _gesture == Gesture.None && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        if (over && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) _splitting = true;
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) _splitting = false;
        if (over || _splitting) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNS);
        if (_splitting) _split = Math.Clamp((mouse.Y - top) / (size.Y - top), .1f, .75f);
    }

    public void Dispose()
    {
        if (_quitting || !_chart.IsChanged) forgetRescue();
        _application.ConfirmClose = null;
        _layer.Dispose();
        if (_audio is not null && _transport is not null) _audio.Mixer.Stop(_transport.Handle);
    }
}

/// <summary>How a test play starts.</summary>
/// <param name="Course">The difficulty, as the TJA names it.</param>
/// <param name="Song">The song's file, or null.</param>
/// <param name="From">Seconds from the chart's start.</param>
public sealed record ChartTestPlay(string Course, string? Song, double From);
