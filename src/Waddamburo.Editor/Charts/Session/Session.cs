using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using ImGuiNET;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Media;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

/// <summary>
/// The chart editor's window: a TJA's timeline over the song's waveform, panels docked around it, and a lane that plays
/// along. Keys, mouse, panels and the order of things are PeepoDrumKit's; the state is <see cref="ChartEditing"/>'s.
/// </summary>
public sealed partial class ChartEditorSession : IDisposable
{
    private const uint DockSpace = 0x57414444;

    private readonly SdlApplication _application;
    private readonly ImGuiLayer _layer;
    private readonly Action<string, ChartTestPlay>? _testPlay;
    private readonly string? _settingsPath;
    private readonly ChartEditorSettings _settings;
    private readonly (string Name, Action Draw)[] _windows;
    private ChartEditing _chart;

    /// <param name="application">The window.</param>
    /// <param name="audio">Null: silent, on the computer's clock.</param>
    /// <param name="sounds">The folder with don.wav, ka.wav and tick.wav.</param>
    /// <param name="path">A TJA to open, a song to chart, or null.</param>
    /// <param name="testPlay">Plays a TJA (its path) in the game.</param>
    /// <param name="settings">Where the editor's settings are kept; null: nowhere.</param>
    public ChartEditorSession(SdlApplication application, AudioEngine? audio, string sounds, string? path = null, Action<string, ChartTestPlay>? testPlay = null, string? settings = null)
    {
        ArgumentNullException.ThrowIfNull(application);
        (_application, _audio, _testPlay, _settingsPath) = (application, audio, testPlay, settings);
        _settings = settings is null ? new() : ChartEditorSettings.Load(settings);
        _written = _settings.Write();
        _chart = editing(TjaDocument.Create("", "", 120));
        _windows =
        [
            ("BPM & Offset", tempoWindow), ("Chart Lyrics", lyricsWindow), ("Chart Events", eventsWindow),
            ("Usage Guide", guideWindow), ("Settings", settingsWindow), ("Game Preview", preview),
            ("Undo History", historyWindow), ("Chart Branches", branchesWindow), ("Chart Properties", properties), ("Stats", statsWindow),
            ("Chart Inspector", inspector), ("Chart Timeline", timeline),
            ("Templates", templatesWindow), ("Comments", commentsWindow), ("Text Editor", textWindow), ("Utilities", utilitiesWindow),
        ];
        addCommands();
        openSounds(sounds);
        _layer = application.AttachImGui(draw);
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        (io.KeyRepeatDelay, io.KeyRepeatRate, io.ConfigWindowsMoveFromTitleBarOnly) = (.45f, .05f, true);
        (_layer.NextLayout, _arrange) = (_settings.Layout ?? defaultLayout(), _settings.Layout is null);
        _layer.CaptureControlShortcuts = true;
        _layer.CaptureKey = static _ => true;
        _layer.FileDropped = path => _requests.Enqueue(path);
        application.ConfirmClose = () => _quitting || !ask(new(PendingKind.Quit));
        if (path is not null) _requests.Enqueue(path);
        updateTitle();
    }

    private ChartEditing editing(TjaDocument document) => new(document)
    {
        Division = _chart?.Division ?? 16, GridFromBar = _settings.GridFromBar, StepAfterNote = _settings.StepAfterNote,
    };

    // Settings

    private string _written;
    private long _writtenAt = Stopwatch.GetTimestamp();

    private void keepSettings(bool now = false)
    {
        if (_settingsPath is null || (!now && Stopwatch.GetElapsedTime(_writtenAt) < TimeSpan.FromSeconds(5))) return;
        _writtenAt = Stopwatch.GetTimestamp();
        // ImGui's own flag waits for its timer; the layout is small enough to compare.
        _settings.Layout = ImGui.SaveIniSettingsToMemory();
        var text = _settings.Write();
        if (text == _written) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            EffectEditorFiles.AtomicWrite(_settingsPath, System.Text.Encoding.UTF8.GetBytes(text));
            _written = text;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { say($"Settings not saved: {error.Message}"); }
    }

    // What is not saved, beside the chart (or in the temporary folder) every few seconds, for when the program dies.
    // Not named .tja: a song library must not find it.
    private long _rescuedAt = Stopwatch.GetTimestamp();
    private TjaDocument? _rescued;
    private string? _rescuePath;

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

    // The window

    private float _styled;
    private int _frame;
    private bool _arrange; // the layout is the default one
    private string? _focused, _toFocus;

    private void draw()
    {
        if (_styled != _settings.Zoom)
        {
            // The whole style again: sizes scaled twice would drift.
            _styled = _ui = _settings.Zoom;
            EditorTheme.ApplyNeutral();
            ImGui.GetStyle().WindowMenuButtonPosition = ImGuiDir.None;
            ImGui.GetStyle().ScaleAllSizes(_ui);
            _layer.Zoom = _ui;
        }
        pollFiles();
        rescue();
        keepSettings();
        updatePlayback();
        if (!ImGui.IsAnyItemActive() && _gesture == Gesture.None) _chart.EndMerge();
        var io = ImGui.GetIO();
        var asking = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        // The arrows, Space and Tab are the timeline's, but in a menu or a question.
        if (asking) io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
        else
        {
            io.ConfigFlags &= ~ImGuiConfigFlags.NavEnableKeyboard;
            if (_binding is not null) readBinding();
            else if (!io.WantTextInput) shortcuts();
        }
        endLong();

        menu();
        if (io.DisplaySize.X < 64 || io.DisplaySize.Y < 128) return;
        ImGui.DockSpaceOverViewport(DockSpace, ImGui.GetMainViewport());
        _focused = null;
        foreach (var (name, draw) in _windows)
        {
            if (_settings.Closed.Contains(name)) continue;
            var open = true;
            var timeline = name == "Chart Timeline";
            if (timeline) ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8) * _ui);
            // One that was never placed floats in the middle.
            ImGui.SetNextWindowSize(new Vector2(520, 420) * _ui, ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowPos(io.DisplaySize / 2, ImGuiCond.FirstUseEver, new(.5f));
            var flags = timeline ? ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None;
            var shown = timeline ? ImGui.Begin(name, flags) : ImGui.Begin(name, ref open, flags);
            if (timeline) ImGui.PopStyleVar();
            if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)) _focused = name;
            if (shown) draw();
            ImGui.End();
            if (!open) _settings.Closed.Add(name);
        }
        // Of each new pile of tabs the one PeepoDrumKit shows.
        if (_frame < 10 && _frame++ - 3 is >= 0 and < 4 and var tab && _arrange) ImGui.SetWindowFocus(((string[])["Chart Events", "Game Preview", "Chart Properties", "Chart Timeline"])[tab]);
        if (_toFocus is { } focus)
        {
            ImGui.SetWindowFocus(focus);
            _toFocus = null;
        }
        dialogs();
        drawProblem();
        drawStatus();
    }

    /// <summary>Opens a panel, or brings it to the front.</summary>
    private void show(string window)
    {
        _settings.Closed.Remove(window);
        _toFocus = window;
    }

    private string? _dismissed;

    // What went wrong, over the timeline's lower edge until it is right again or sent away.
    private void drawProblem()
    {
        if ((_chart.Problem ?? _message ?? _readProblem) is not { } problem) _dismissed = null;
        else if (problem != _dismissed)
        {
            var display = ImGui.GetIO().DisplaySize;
            ImGui.SetNextWindowPos(new(display.X / 2, display.Y - 60 * _ui), ImGuiCond.Always, new(.5f, 1));
            ImGui.SetNextWindowSizeConstraints(default, new(display.X * .7f, display.Y));
            if (ImGui.Begin("##problem", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav))
            {
                if (ImGui.SmallButton("x")) _dismissed = problem;
                ImGui.SameLine();
                ImGui.PushTextWrapPos(display.X * .66f);
                ImGui.TextColored(new Vector4(1, .75f, .4f, 1), problem);
                ImGui.PopTextWrapPos();
            }
            ImGui.End();
        }
    }

    private void drawStatus()
    {
        if (_status is not var (text, at)) return;
        var age = Stopwatch.GetElapsedTime(at).TotalSeconds;
        if (age > 2) _status = null;
        var draw = ImGui.GetForegroundDrawList();
        var size = ImGui.CalcTextSize(text);
        var place = new Vector2(ImGui.GetIO().DisplaySize.X / 2 - size.X / 2, ImGui.GetIO().DisplaySize.Y - size.Y - 28 * _ui);
        var alpha = (float)Math.Clamp((2 - age) * 3, 0, 1);
        draw.AddRectFilled(place - new Vector2(12, 7) * _ui, place + size + new Vector2(12, 7) * _ui, rgb(0x1e1e1e, .92f * alpha), 5 * _ui);
        draw.AddText(place, rgb(0xdedede, alpha), text);
    }

    // PeepoDrumKit's arrangement, for a window of 1280x720; docks keep their shares in any other.
    private static string defaultLayout()
    {
        var text = new System.Text.StringBuilder();
        void window(uint dock, params string[] names)
        {
            for (var index = 0; index < names.Length; index++) text.Append(CultureInfo.InvariantCulture, $"[Window][{names[index]}]\nCollapsed=0\nDockId=0x{dock:X8},{index}\n\n");
        }
        window(1, "BPM & Offset", "Chart Lyrics", "Chart Events");
        window(2, "Usage Guide", "Settings", "Game Preview", "Templates", "Comments", "Text Editor", "Utilities");
        window(3, "Undo History", "Chart Branches", "Chart Properties", "Stats");
        window(4, "Chart Inspector");
        window(5, "Chart Timeline");
        // The host's own id: ImGui's hash of the name it gives the window over the whole viewport.
        text.Append(CultureInfo.InvariantCulture, $"[Docking][Data]\nDockSpace     ID=0x{DockSpace:X8} Window=0x1BBC0F80 Pos=0,22 Size=1280,718 Split=Y\n");
        text.Append("  DockNode    ID=0x00000010 Parent=0x57414444 SizeRef=1280,323 Split=X\n");
        text.Append("    DockNode  ID=0x00000001 Parent=0x00000010 SizeRef=383,323\n");
        text.Append("    DockNode  ID=0x00000011 Parent=0x00000010 SizeRef=895,323 Split=X\n");
        text.Append("      DockNode ID=0x00000002 Parent=0x00000011 SizeRef=535,323\n");
        text.Append("      DockNode ID=0x00000012 Parent=0x00000011 SizeRef=358,323 Split=Y\n");
        text.Append("        DockNode ID=0x00000003 Parent=0x00000012 SizeRef=358,192\n");
        text.Append("        DockNode ID=0x00000004 Parent=0x00000012 SizeRef=358,129\n");
        text.Append("  DockNode    ID=0x00000005 Parent=0x57414444 SizeRef=1280,393\n");
        return text.ToString();
    }

    private void resetLayout()
    {
        _layer.NextLayout = defaultLayout();
        _settings.Closed = new ChartEditorSettings().Closed;
        (_arrange, _frame) = (true, 0);
    }

    public void Dispose()
    {
        if (_quitting || !_chart.IsChanged) forgetRescue();
        if (_frame > 3) keepSettings(now: true);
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
