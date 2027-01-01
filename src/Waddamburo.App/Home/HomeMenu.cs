using System.Diagnostics;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl;
using Waddamburo.Providers.Stock;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Home;

internal enum HomeMenuAction
{
    None,
    Resume,
    Restart,
    /// <summary>Review the song played so far (the play is void).</summary>
    InstantReplay,
    /// <summary>Make <see cref="HomeMenu.LayoutName"/> the active layout (null: the stock screen).</summary>
    UseLayout,
    /// <summary>Make <see cref="HomeMenu.LayoutName"/> active and edit it in the layout editor (the play is void).</summary>
    EditLayout,
    /// <summary>A new empty layout, made active and opened in the layout editor.</summary>
    NewLayout,
    /// <summary>Delete <see cref="HomeMenu.LayoutName"/> (the stock screen if it was active).</summary>
    RemoveLayout,
    /// <summary>Report the watched replay's player to the moderators (the replay carries on).</summary>
    Report,
    SongSelect,
    Title,
    /// <summary>Song Select's: back to the player entry (the entry's own menu goes on to the title).</summary>
    Entry,
    /// <summary>Close the game (home menus outside a song, the attract's demo play included).</summary>
    Quit,
    /// <summary>Leave the online room, back to the usual Song Select.</summary>
    LeaveRoom,
    /// <summary>Start upscaling every texture the game uses (the bake page shows it).</summary>
    BakeTextures,
    /// <summary>Close the game and start it again (settings that apply at start, memory after a bake).</summary>
    RestartGame,
    /// <summary>Reopen the audio output with the new settings (back to the attract, every sound stops).</summary>
    SwitchAudio,
    /// <summary>Start the audio calibration (the calibration page shows it).</summary>
    Calibrate,
    /// <summary>The calibration page closed (saved or not): its sound stops.</summary>
    EndCalibration,
    /// <summary>Open the settings overlay (the service menu's home pages) over the pause choices.</summary>
    Settings,
    /// <summary>Start the game again into the benchmark (it starts again as usual after).</summary>
    RunBenchmark,
    /// <summary>Song Select: play the pending rewards' animation.</summary>
    Rewards,
}

/// <summary>
/// Home mode's Escape menu, behind the overlay that draws it (<see cref="OverlayMenu"/>): which choices there are (a
/// song's pause, the entry's and Song Select's, the attract's, online) and what each does (<see cref="Pick"/>,
/// <see cref="Back"/>), the restart and report prompts shown in their place, the texture bake's and the calibration's
/// pages (the settings' options are <see cref="SettingsCatalog"/>'s).
/// </summary>
internal sealed class HomeMenu(Func<ArcadeSettings> get, Action<ArcadeSettings> apply, Action save, Action<bool> drum)
{
    /// <summary>The saved layouts' names (the Layouts page lists them).</summary>
    public static Func<IReadOnlyList<string>> LayoutNames { get; set; } = static () => [];

    /// <summary>The active layout for the song's player count, and whether that count is two (the page's title says so).</summary>
    public static Func<string?> ActiveLayout { get; set; } = static () => null;
    public static Func<string> LayoutFolder { get; set; } = static () => PlayerLayouts.Green;

    /// <summary>Whether they are two players'.</summary>
    public static Func<bool> TwoPlayerLayouts { get; set; } = static () => false;

    /// <summary>The layout the picked layout action is for (null: the stock screen).</summary>
    public string? LayoutName { get; private set; }

    // The Layouts page (stock, each saved layout, new), then a picked layout's actions. Names are shown as they are:
    // a choice starting with '=' is literal text, not a string key.
    private bool _layoutsPage;
    private string? _layoutPick;
    private bool _removePrompt; // "Remove <layout>?" before it's deleted

    /// <summary>The buttons beside the drum's label and hint keys, in ArcadeSettings.Buttons order (the coin switches after).</summary>
    public static IReadOnlyList<(string Label, string Hint)> ButtonLabels => ButtonNames;

    // Label and hint keys, in ArcadeSettings.Buttons order.
    private static readonly (string Label, string Hint)[] ButtonNames =
    [
        ("buttons.back", "buttons.back.hint"), ("buttons.search", "buttons.search.hint"),
        ("buttons.scores", "buttons.scores.hint"), ("buttons.practise", "buttons.practise.hint"),
        ("buttons.notices", "buttons.notices.hint"), ("buttons.restart", "buttons.restart.hint"),
        ("buttons.confirm", "buttons.confirm.hint"), ("buttons.screenshot", "buttons.screenshot.hint"),
    ];

    /// <summary>Why a Nijiiro installation can't be read, in the player's language; null when it can.</summary>
    public static string? NijiiroProblemText(NijiiroCatalogProvider installation) =>
        !installation.Exists ? T("library.no_nijiiro")
        : installation.Problem is { } problem ? installation.KeysMissing ? T("library.no_keys") : problem
        : installation.ChartsLocked() ? T("library.no_chart_key") : null;

    private string[] _choices = [];

    public bool IsOpen { get; private set; }

    public int Selection { get; private set; }

    public string Title => T(Bake is not null ? "menu.title.bake" : Calibration is not null ? "menu.title.calibration"
        : _restartPrompt ? "menu.title.restart" : _audioPrompt ? "menu.title.audio" : _reportPrompt ? "menu.title.report"
        : _quitPrompt ? "menu.title.quit" : _layoutsPage ? TwoPlayerLayouts() ? "menu.title.layouts_two" : "menu.title.layouts"
        : "menu.title.paused") is var title
        && _layoutPick is { } pick ? _removePrompt ? T("menu.title.remove_layout", pick) : pick : title;

    /// <summary>The texture bake shown instead of the choices (running or finished).</summary>
    public Presentation.TextureBake? Bake
    {
        get => _bake;
        set
        {
            _bake = value;
            _baked |= value is not null;
        }
    }

    private Presentation.TextureBake? _bake;
    private bool _baked;

    /// <summary>A finished audio calibration, shown instead of the pause choices until saved or discarded.</summary>
    public LatencyCalibration? Calibration
    {
        get;
        set
        {
            field = value;
            _calibrationDoneAt = value is null ? 0 : Stopwatch.GetTimestamp();
        }
    }

    // When the calibration's result showed: a drum hit right after its last one does not save.
    private long _calibrationDoneAt;

    /// <summary>A line above the choices (the restart prompt's reason), or null.</summary>
    public string? Message => _restartPrompt ? T("menu.restart_message") : _audioPrompt ? T("menu.audio_message")
        : !PlatformInfo.HasEditors && _layoutsPage && _layoutPick is null && _layoutsNames.Length == 1
            ? T("layouts.import", LayoutFolder()) : null;

    /// <summary>What the player picked to report the replay for (with <see cref="HomeMenuAction.Report"/>): a server reason.</summary>
    public string ReportReason { get; private set; } = "cheating";

    // The report page: the reasons a replay can be reported for (each choice is "report.{server reason}").
    private bool _reportPrompt;
    private static readonly string[] ReportChoices = ["report.autoplay", "report.macro", "report.cheating", "menu.back"];

    // Quit Game asks first: Yes closes the game, No (the one selected) goes back.
    private bool _quitPrompt;

    // Leaving the settings asks for a restart when a setting that applies at start changed, or after a
    // bake (the memory it used goes back with the restart); "Later" is not asked again for the same state.
    private readonly ArcadeSettings _atStart = get();
    private readonly int _addedAtStart = Cli.SongArchive.Added; // songs from an archive: listed from the next start
    private bool _restartPrompt;
    // Leaving the settings after an audio output change asks to apply it now (back to the attract) or at the next start;
    // "Later" is not asked again for the same settings.
    private bool _audioPrompt;
    private (AudioOutputMode, string?, int, int, string?, int, int)? _audioDeclined;

    /// <summary>The audio output settings the game runs with (set by the host).</summary>
    public static Func<(AudioOutputMode, string?, int, int, string?, int, int)> RunningAudio { get; set; } = static () => default;

    /// <summary>Lets go of the game the hooks above ask (a restart runs the next one in the same process).</summary>
    public static void Forget()
    {
        LayoutNames = static () => [];
        ActiveLayout = static () => null;
        LayoutFolder = static () => PlayerLayouts.Green;
        TwoPlayerLayouts = static () => false;
        RunningAudio = static () => default;
    }
    private string? _declined;
    private string[] _pauseChoices = [];

    private string restartState()
    {
        var now = get();
        var changed = now.TjaFolder != _atStart.TjaFolder || now.NijiiroFolder != _atStart.NijiiroFolder || now.OsuFolder != _atStart.OsuFolder || now.OsuStableFolder != _atStart.OsuStableFolder
            || now.StockFolders != _atStart.StockFolders || now.NijiiroSongs != _atStart.NijiiroSongs || now.GreenSongs != _atStart.GreenSongs || Cli.SongArchive.Added != _addedAtStart
            || now.CacheFolder != _atStart.CacheFolder
            || now.Language != _atStart.Language || now.EnglishTitles != _atStart.EnglishTitles;
        return changed || _baked
            ? $"{now.TjaFolder}|{now.NijiiroFolder}|{now.StockFolders}|{now.OsuFolder}|{now.OsuStableFolder}|{now.CacheFolder}|{now.Language}|{now.EnglishTitles}|{now.NijiiroSongs}|{now.GreenSongs}|{Cli.SongArchive.Added}|{_baked}" : "";
    }

    /// <summary>The choices shown (the pause choices, or a prompt's).</summary>
    internal object PageIdentity => _choices;

    // Green's centred prompt has no scrolling. Longer layout collections need the settings list.
    internal bool ScrollLayouts => _layoutsPage && _layoutPick is null && _choices.Length > 6;

    public string[] Rows => [.. _choices.Select(static choice => choice.StartsWith('=') ? choice[1..] : T(choice))];

    // The calibration runs on the gameplay lane and ends in Song Select: offered from there only.
    private bool _calibrationOffered;

    /// <remarks>
    /// <paramref name="replayable"/>: a song's pause menu offers the instant replay of what was played.
    /// <paramref name="reviewing"/>: a replay or practice is on: restarting plays the song for real.
    /// <paramref name="reportable"/>: another player's downloaded replay: its player can be reported.
    /// <paramref name="noResume"/>: a dan course: its pause can't be resumed, only restarted or left.
    /// <paramref name="quit"/>: desktop home mode can close the game outside a song (including the attract demo).
    /// <paramref name="layout"/>: the song can open the layout editor (a local single-player song).
    /// </remarks>
    public void Open(bool gameplay, bool attract = false, bool songSelect = false, bool replayable = false, bool reviewing = false,
        bool reportable = false, bool noResume = false, bool inRoom = false, bool quit = false, bool layout = false, bool rewards = false, bool danSelect = false)
    {
        _noResume = noResume;
        _calibrationOffered = songSelect;
        var restart = reviewing ? "menu.play_song" : "menu.restart_song";
        _choices = gameplay ? replayable
                ? ["menu.resume", restart, "menu.instant_replay", "menu.settings", "menu.song_select"]
                : ["menu.resume", restart, "menu.settings", "menu.song_select"]
            : attract ? ["menu.resume", "menu.settings"] : ["menu.resume", "menu.settings", "menu.return_to_title"];
        if (gameplay && layout)
            _choices = [.. _choices[..^2], "menu.layouts", .. _choices[^2..]];
        if (reportable)
            _choices = [.. _choices[..^1], "menu.report_player", _choices[^1]];
        if (noResume)
            _choices = [restart, "menu.settings", "menu.song_select"];
        // In an online room: a way out of it, back to the usual Song Select. A song with the other player can't be
        // restarted or replayed alone, so that's all its menu offers besides the settings.
        if (inRoom && !gameplay)
            _choices = [.. _choices[..^1], "online.leave", _choices[^1]];
        else if (inRoom)
            _choices = ["menu.resume", "menu.settings", "online.leave"];
        if (songSelect && !gameplay)
            _choices = [.. _choices.Select(static choice => choice == "menu.return_to_title" ? "menu.return_to_entry" : choice)];
        if (danSelect)
            _choices[^1] = "menu.song_select";
        if (quit && !gameplay && !PlatformInfo.IsMobile)
            _choices = [.. _choices, "menu.quit_game"];
        // Only while there are rewards to show (Song Select).
        if (rewards && songSelect && !inRoom)
            _choices = [_choices[0], "menu.new_rewards", .. _choices[1..]];
        IsOpen = true;
        Selection = 0;
        _restartPrompt = _audioPrompt = _reportPrompt = _quitPrompt = _layoutsPage = _removePrompt = false;
        _layoutPick = null;
    }

    private bool _noResume;

    /// <summary>The calibration can start from here (Song Select's menu: it runs on its own lane and ends there).</summary>
    public bool CalibrationOffered => _calibrationOffered;

    /// <summary>The texture bake's page shows (started from the settings overlay).</summary>
    public void ShowBake(Presentation.TextureBake bake) => Bake = bake;

    /// <summary>
    /// The settings overlay closed: its settings are saved and, when one that applies at start changed, the restart
    /// prompt shows as after the settings page.
    /// </summary>
    public void SettingsOverlayClosed()
    {
        Selection = Array.IndexOf(_choices, "menu.settings");
        save();
        // A restart reopens the audio too, so the prompt comes first.
        if (restartState() is { Length: > 0 } state && state != _declined)
        {
            _restartPrompt = true;
            _pauseChoices = _choices;
            _choices = ["menu.restart_now", "menu.later"];
            Selection = 0;
            return;
        }
        if (get().AudioOutputSettings is var audio && audio != RunningAudio() && audio != _audioDeclined)
        {
            _audioPrompt = true;
            _pauseChoices = _choices;
            _choices = ["menu.apply_now", "menu.later"];
            Selection = 0;
        }
    }

    /// <summary>
    /// The choice at <paramref name="index"/> of the pause choices (or of the restart or report prompt shown in their
    /// place) is picked: what the shell should do, or None when the menu itself goes on (a prompt opening or closing).
    /// </summary>
    public HomeMenuAction Pick(int index)
    {
        Selection = Math.Clamp(index, 0, _choices.Length - 1);
        if (_restartPrompt)
        {
            if (Selection == 0)
                return close(HomeMenuAction.RestartGame);
            return Back();
        }
        if (_audioPrompt)
        {
            if (Selection == 0)
                return close(HomeMenuAction.SwitchAudio);
            return Back();
        }
        if (_reportPrompt)
        {
            if (_choices[Selection] is var reason && reason != "menu.back")
            {
                ReportReason = reason["report.".Length..];
                return close(HomeMenuAction.Report);
            }
            return Back();
        }
        if (_quitPrompt)
            return Selection == 0 ? close(HomeMenuAction.Quit) : Back();
        if (_removePrompt)
            return Selection == 0 ? close(HomeMenuAction.RemoveLayout) : Back();
        if (_layoutPick is { } layout)
        {
            LayoutName = layout;
            if (_choices[Selection] == "layouts.remove")
            {
                _removePrompt = true;
                _choices = ["menu.yes", "menu.no"];
                Selection = 1;
                return HomeMenuAction.None;
            }
            return _choices[Selection] switch
            {
                "layouts.use" => close(HomeMenuAction.UseLayout),
                "layouts.edit" => close(HomeMenuAction.EditLayout),
                _ => Back(),
            };
        }
        if (_layoutsPage)
        {
            switch (_choices[Selection])
            {
                case "layouts.stock": LayoutName = null; return close(HomeMenuAction.UseLayout);
                case "layouts.new": return close(HomeMenuAction.NewLayout);
                case "menu.back": return Back();
            }
            LayoutName = _layoutsNames[Selection - 1];
            if (LayoutName == PlayerLayouts.FourThree || SyncedLayouts.IsSynced(LayoutName)) return close(HomeMenuAction.UseLayout);
            _layoutPick = LayoutName;
            _choices = PlatformInfo.HasEditors ? ["layouts.use", "layouts.edit", "layouts.remove", "menu.back"] : ["layouts.use", "layouts.remove", "menu.back"];
            Selection = 0;
            return HomeMenuAction.None;
        }
        switch (_choices[Selection])
        {
            case "menu.settings":
                return HomeMenuAction.Settings;
            case "menu.restart_song" or "menu.play_song": return close(HomeMenuAction.Restart);
            case "menu.instant_replay": return close(HomeMenuAction.InstantReplay);
            case "menu.layouts":
                _layoutsPage = true;
                _pauseChoices = _choices;
                showLayouts();
                return HomeMenuAction.None;
            case "menu.report_player":
                _reportPrompt = true;
                _pauseChoices = _choices;
                _choices = ReportChoices;
                Selection = 0;
                return HomeMenuAction.None;
            case "menu.song_select": return close(HomeMenuAction.SongSelect);
            case "menu.new_rewards": return close(HomeMenuAction.Rewards);
            case "menu.return_to_title": return close(HomeMenuAction.Title);
            case "menu.return_to_entry": return close(HomeMenuAction.Entry);
            case "menu.quit_game":
                _quitPrompt = true;
                _pauseChoices = _choices;
                _choices = ["menu.yes", "menu.no"];
                Selection = 1;
                return HomeMenuAction.None;
            case "online.leave": return close(HomeMenuAction.LeaveRoom);
            default: return close(HomeMenuAction.Resume);
        }
    }

    /// <summary>Escape (or the back button) on the pause choices: a prompt goes back to them, else the menu resumes.</summary>
    // The Layouts page: the stock screen, each saved layout (the active one marked), a new one, back.
    private string[] _layoutsNames = [];
    private void showLayouts()
    {
        var active = ActiveLayout();
        _layoutsNames = [PlayerLayouts.FourThree, .. LayoutNames()];
        _choices = ["layouts.stock", .. _layoutsNames.Select(name => "=" + (name == active ? "● " : "") + (name == PlayerLayouts.FourThree ? T("layouts.four_three") : SyncedLayouts.Display(name))),
            .. PlatformInfo.HasEditors ? (string[])["layouts.new"] : [], "menu.back"]; // the layout editor is desktop-only (ImGui)
        Selection = active is null ? 0 : Math.Max(0, Array.IndexOf(_layoutsNames, active) + 1);
    }

    public HomeMenuAction Back()
    {
        if (_removePrompt)
        {
            _removePrompt = false;
            _choices = PlatformInfo.HasEditors ? ["layouts.use", "layouts.edit", "layouts.remove", "menu.back"] : ["layouts.use", "layouts.remove", "menu.back"];
            Selection = Array.IndexOf(_choices, "layouts.remove");
            return HomeMenuAction.None;
        }
        if (_layoutPick is { } picked)
        {
            _layoutPick = null;
            showLayouts();
            Selection = Array.IndexOf(_layoutsNames, picked) + 1;
            return HomeMenuAction.None;
        }
        if (_layoutsPage)
        {
            _layoutsPage = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.layouts");
            return HomeMenuAction.None;
        }
        if (_restartPrompt)
        {
            _declined = restartState();
            _restartPrompt = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.settings");
            return HomeMenuAction.None;
        }
        if (_audioPrompt)
        {
            _audioDeclined = get().AudioOutputSettings;
            _audioPrompt = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.settings");
            return HomeMenuAction.None;
        }
        if (_reportPrompt)
        {
            _reportPrompt = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.report_player");
            return HomeMenuAction.None;
        }
        if (_quitPrompt)
        {
            _quitPrompt = false;
            _choices = _pauseChoices;
            Selection = Array.IndexOf(_choices, "menu.quit_game");
            return HomeMenuAction.None;
        }
        return _noResume ? HomeMenuAction.None : close(HomeMenuAction.Resume);
    }

    /// <summary>
    /// The texture bake's page: its one choice stops a running bake, or leaves a finished one (back to the settings
    /// overlay when it was started there).
    /// </summary>
    public HomeMenuAction BakeChoice()
    {
        if (Bake is not { } bake)
            return HomeMenuAction.None;
        drum(true);
        if (bake.Running)
        {
            bake.Stop();
            return HomeMenuAction.None;
        }
        Bake = null;
        return HomeMenuAction.Settings; // back to the settings it was started from
    }

    /// <summary>
    /// The calibration's result: saved (<paramref name="save"/>) or not, and the menu closes. A pick in the first half
    /// second after it ends is ignored (a last drum hit of the calibration).
    /// </summary>
    public HomeMenuAction FinishCalibration(bool save)
    {
        if (Calibration is not { } calibration)
            return HomeMenuAction.None;
        if (save && Stopwatch.GetElapsedTime(_calibrationDoneAt) < TimeSpan.FromSeconds(0.5))
            return HomeMenuAction.None;
        if (save)
            apply(get() with { AudioOffsetMs = calibration.AudioOffsetMs });
        Calibration = null;
        return close(HomeMenuAction.EndCalibration);
    }

    /// <summary>The pause choices (or a prompt in their place) are showing, not one of the menu's own pages.</summary>
    public bool ShowsChoices => IsOpen && Bake is null && Calibration is null;

    /// <summary>Closed from outside (the service menu resets the game).</summary>
    public void Close() => IsOpen = false;

    private HomeMenuAction close(HomeMenuAction action)
    {
        IsOpen = false;
        return action;
    }

}
