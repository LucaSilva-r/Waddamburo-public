using Waddamburo.App.Presentation;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Flow;

// The skin's overlay movies (settings, scores, search, card, notices) and the entry's tools.
internal sealed partial class GameShell
{
    /// <summary>The skin's settings movie (Waddamburo's frontend, home), null without one.</summary>
    public Presentation.SettingsMovie? SettingsMovie { get; private set; }

    /// <summary>A question outside the home menu (sign-in, the custom songs' upload) the skin's settings movie draws; null without one.</summary>
    internal Home.OverlayMenu? PromptMenu => SettingsMovie is not { Failed: false } || _home.MenuOpen ? null
        : CustomUploadPrompt.IsOpen ? CustomUploadPrompt.Menu
        : _playerSetup is { SignInOpen: true } setup ? setup.SignInMenu : null;

    // Green's round back button on an overlay's empty clip, as its song select and entry have.
    private void addBack(Game.Scenes.LumenGameSceneInstance scene, string clip)
    {
        if (Frontend.GameMovies)
            scene.Player.Layers[0].Player.SetInstanceOverlay(clip, new("songTool_app.back"), new(-33, -33, 70, 70));
    }

    // The skin's settings movie: none, or one that does not load, leaves the built-in settings.
    private void loadSettingsMovie()
    {
        if (!Arcade.Home || Service is null || Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "settings") is not { } scene)
            return;
        addBack(scene, "board/back");
        var textures = SceneTextures.Upload(Application, scene);
        SettingsMovie = new Presentation.SettingsMovie(scene, (snapshot, into) => SceneTextures.ComposeInto(snapshot, into, textures, "Settings", ResolveSurfaceFunc))
        {
            OnFailed = () => Sync.Notices.AddLocal(Strings.T("notices.skin_settings_failed"), NoticeSeverity.Warning),
        };
    }

    // The skin's leaderboard movie (Waddamburo's frontend, home): none, or one that does not load, leaves the built-in board.
    private void loadScoreMovie()
    {
        if (!Arcade.Home || Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "scores") is not { } scene)
            return;
        addBack(scene, "back");
        var textures = SceneTextures.Upload(Application, scene);
        _scores.Movie = new Presentation.ScoreMovie(scene, Arcade.Server, (snapshot, into) => SceneTextures.ComposeInto(snapshot, into, textures, "Scores", ResolveSurfaceFunc))
        {
            OnFailed = () => Sync.Notices.AddLocal(Strings.T("notices.skin_scores_failed"), NoticeSeverity.Warning),
        };
    }

    /// <summary>Opens the song search (the song select's search button); false when it can't.</summary>
    public bool OpenSearch() => _search.OpenByPointer();

    /// <summary>The Don-chan room (the online lobby's TaikOnline button): Green's costume editor screen.</summary>
    internal DonRoomFlow DonRoom { get; private set; }

    // The skin's search movie (Waddamburo's frontend): none, or one that does not load, leaves the built-in search.
    private void loadSearchMovie()
    {
        if (Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "search") is not { } scene)
            return;
        addBack(scene, "back");
        var textures = SceneTextures.Upload(Application, scene);
        _search.Movie = new Presentation.SearchMovie(scene, (snapshot, into) => SceneTextures.ComposeInto(snapshot, into, textures, "Search", ResolveSurfaceFunc))
        {
            OnFailed = () => Sync.Notices.AddLocal(Strings.T("notices.skin_search_failed"), NoticeSeverity.Warning),
        };
    }

    /// <summary>Opens the leaderboard on the song under the cursor (the song select's crest); false when it can't.</summary>
    public bool OpenScores() => _scores.Open();

    /// <summary>
    /// The scores and replays may open (allow.scores): at home, one player, not in Waiwai or an online room (a replay
    /// there would leave the partner waiting). Their button, shortcut and requests all ask this.
    /// </summary>
    public bool ScoresAllowed => Arcade.Home && !Credit.TwoPlayers && !Credit.Waiwai && Room.Session is null;

    /// <summary>The leaderboard's song: our song select's cursor row (and its shown chart), else the host's song.</summary>
    internal (SongSelectSong Song, int Chart)? ScoreCursor() => greenListActive() && !SongSelectFlow.GreenSongFocused
        ? null : flowOf(Active.Id) is SongSelect.SongSelectFlow select && select.Cursor() is { } cursor
        ? cursor : Hosts.SongSelect?.SongUnderCursor is { } song ? (song, -1) : null;

    // The skin's card prompt (a cabinet's): none, or one that does not load, leaves the built-in pairing pill.
    private Presentation.CardMovie? _cardMovie;

    private void loadCardMovie()
    {
        if (Sync.Pairing is null || Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "card") is not { } scene)
            return;
        var textures = SceneTextures.Upload(Application, scene);
        _cardMovie = new Presentation.CardMovie(scene, (snapshot, into) => SceneTextures.ComposeInto(snapshot, into, textures, "Card", ResolveSurfaceFunc));
    }

    // The skin's notices movie (Waddamburo's frontend): none, or one that does not load, leaves the built-in notices.
    private void loadNoticeMovie()
    {
        if (_notices is null || Presentation.SkinOverlayMovie.Load(_overlayLoader, _overlayContent, "notices") is not { } scene)
            return;
        addBack(scene, "back");
        var textures = SceneTextures.Upload(Application, scene);
        _notices.Movie = new Presentation.NoticeMovie(scene, (snapshot, into) => SceneTextures.ComposeInto(snapshot, into, textures, "Notices", ResolveSurfaceFunc))
        {
            OnFailed = () => Sync.Notices.AddLocal(Strings.T("notices.skin_failed"), NoticeSeverity.Warning),
        };
    }

    // Green's entry draws the top-right buttons in its movie, as its song select does (the same songTool_ surfaces).
    private LumenPlayer? _entryTools;

    private void publishEntryTools(LumenPlayer movie)
    {
        if (movie != _entryTools)
        {
            _entryTools = movie;
            foreach (var action in new[] { "notices.open", "app.back" })
                movie.SetInstanceOverlay("songTool_" + action, new("songTool_" + action), new(-33, -33, 70, 70));
        }
        movie.Publish("entry.toolbar", LumenHostValue.FromNumber(toolbarEdge(Arcade.Home)));
    }

    // Green's top-right buttons (song select, entry): the stage x their row ends at (left of the FPS box when it shows),
    // 0 when they're hidden. They show on touch, on mobile and with green_mouse_buttons.
    private int toolbarEdge(bool allowed) =>
        allowed && (PlatformInfo.IsMobile || Application.TouchActive || Arcade.GreenMouseButtons) ? _performance.Visible ? 1152 : 1280 : 0;
}
