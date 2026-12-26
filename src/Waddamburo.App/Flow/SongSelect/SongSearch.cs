using Waddamburo.App.Home;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Scenes;
using Waddamburo.Catalog;
using Waddamburo.Game.SongSelect;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Flow.SongSelect;

/// <summary>
/// Song Select's search, a page of the overlay menu (the settings' and online lobby's look): Tab opens it, typed text
/// searches every library (words and filters, see <see cref="SongBrowse.Matches"/>) with a cursor that ←/→ move, ↑/↓ go
/// through the last searches (picking one fills the field), Enter lists the matches in a "Search: …" folder first and
/// Song Select opens it (<see cref="SongSelectFlow.ShowSearch"/>); Escape or Tab again closes it. The footer lists the keys
/// and filters. While it is open the movie gets no input (the drum keys type, so the menu's own input is not used).
/// </summary>
internal sealed class SongSearch(GameShell shell, SongCatalogSnapshot catalog) : IInputOverlay, IDisposable
{
    private const int HistoryLength = 5, ShownCharacters = 60;
    private readonly OverlayMenu _menu = new(shell.Application, shell.Options.ServiceFontPath ?? shell.Options.FontPath);
    private string _query = "";
    private readonly OverlayTextField _field = new();
    private List<string> _history = [];
    // Enter came before the search of what is typed finished: open its results when they arrive.
    private bool _openWhenDone;
    // The newest finished search (its query and songs), written by the background search, read on the game thread.
    private volatile SearchResult _result = new("", []);
    // Bumped by each keystroke (and Close): a search seeing a newer one stops.
    private int _generation;
    // The searching player's best crown per chart key (crown filters), read as the field opens.
    private IReadOnlyDictionary<string, Waddamburo.Game.Scores.TaikoCrown>? _crowns;
    private OverlayPage? _page;

    public bool IsOpen { get; private set; }

    /// <summary>The skin's search movie (indicator/search), null without one: it draws the open search.</summary>
    public SearchMovie? Movie
    {
        get => _movie;
        set
        {
            _movie = value;
            if (value is null)
                return;
            value.Pressed = row => _pressed = row;
            value.Closed = () => _closeAsked = true;
            value.KeyboardToggled = shell.Application.ToggleScreenKeyboard;
        }
    }

    private SearchMovie? _movie;
    private int? _pressed;  // the pointer's row, for the next tick
    private bool _closeAsked;

    /// <summary>The skin's movie draws the open search now.</summary>
    public bool Skinned => IsOpen && Movie is { Failed: false };

    /// <summary>The pointer's search button (Song Select): opens it where Tab would; false when it can't now.</summary>
    public bool OpenByPointer()
    {
        if (IsOpen || !canOpen)
            return false;
        open();
        return true;
    }

    private bool canOpen => shell.Active.Id == FlowScenes.SongSelect
        && shell.Coordinator.Flow.State == Waddamburo.Game.Flow.GameFlowState.Active
        && shell.Hosts.SongSelect is not null && shell.PlayRequests.Pending is null;

    /// <summary>Publishes the open search to the skin's movie and advances it (every tick).</summary>
    public void Feed()
    {
        if (Movie is not { } movie)
            return;
        movie.Hidden = !IsOpen;
        if (IsOpen)
            movie.Show(new SearchMovie.Page(Strings.T("search.title"), Strings.T("search.field"), field(), Strings.T("search.results"), count(),
                Strings.T(_history.Count == 0 ? "search.no_recent" : "search.recent"), [.. _history.Select(shorten)],
                _history.Count == 0 ? null : Strings.T("search.clear_history"), _menu.Selection,
                [.. legend().Select(static line => line.Text)], Strings.T("touch.close"),
                PlatformInfo.IsMobile ? shell.Application.ScreenKeyboardShown ? "up" : "down" : null,
                // ponytail: the window's height is the stage's 720 (no letterbox on a phone).
                shell.Application.ScreenKeyboardShown && PlatformInfo.KeyboardTop is { } top ? top * 720 : null));
        movie.Advance();
    }

    // The last searches, beside the settings file (memory only without one).
    private string? historyPath => shell.Options.ArcadePath is { } settings
        ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settings))!, "search_history.txt") : null;

    /// <summary>Takes the tick's input while open (or as Tab opens it); false leaves it to the scene.</summary>
    public bool Tick(SdlKeyboardSnapshot keys, bool escape)
    {
        if (!IsOpen)
        {
            // Not during a scene switch (entry -> Song Select): the reload's restart needs an active scene.
            if (!GameActions.Down(keys, GameAction.Search) || !canOpen)
                return false;
            open();
            return true;
        }
        _menu.Tick(SdlKeyboardSnapshot.Empty, SdlKeyboardSnapshot.Empty, false); // the selection's blink only
        if (escape || GameActions.Down(keys, GameAction.Search) || _closeAsked)
        {
            Close();
            return true;
        }
        // The skin's pointer: the field shows the results, a past search is searched again, past them Clear.
        if (_pressed is { } pressed)
        {
            _pressed = null;
            if (pressed <= _history.Count)
                sound(don: true); // (Clear plays its own)
            if (pressed == 0)
                _openWhenDone = true;
            else if (pressed <= _history.Count)
            {
                _menu.Selection = pressed;
                _field.Set(_history[pressed - 1]);
                search(_field.Text);
                _openWhenDone = true;
            }
            else if (pressed == _history.Count + 1 && _history.Count > 0)
                clearHistory();
        }
        if (_field.Edit(shell.Application.TakeTypedText(), keys))
        {
            _menu.Selection = 0; // typing is in the field
            search(_field.Text);
        }
        // On the field, Enter opens the console's keyboard (the Switch); confirming it searches, as Enter does.
        else if (_menu.Selection == 0 && _field.OpenSystemKeyboard(shell.Application, Strings.T("search.title"), keys))
        {
        }
        else if (keys.IsDown(SdlKeyboardKey.Up) || keys.IsDown(SdlKeyboardKey.Down))
            recall(keys.IsDown(SdlKeyboardKey.Up) ? -1 : 1);
        else if (keys.IsDown(SdlKeyboardKey.Enter) && onClear)
            clearHistory();
        else if (keys.IsDown(SdlKeyboardKey.Enter))
        {
            _openWhenDone = true;
            sound(don: true);
        }
        if (_openWhenDone && _result is var done && done.Query == _query)
        {
            _openWhenDone = false;
            if (done.Songs.Length > 0)
                openResults(done);
        }
        return true;
    }

    private void open()
    {
        IsOpen = true;
        (_query, _openWhenDone, _pressed, _closeAsked) = ("", false, null, false);
        _field.Set("");
        _result = new("", []);
        _crowns = shell.Crowns(shell.Credit.PlayerSide);
        _history = loadHistory();
        _page ??= new(static () => Strings.T("search.title"), rows, Footer: legend);
        _menu.Open(_page, home: true);
        shell.Application.TakeTypedText(); // the Tab that opened it isn't text
        shell.Application.StartTextInput();
    }

    // The field, the count, then the last searches; the field is row 0 of the selectable ones, the searches 1 on, then
    // (with any) Clear history (#44).
    private OverlayRow[] rows() =>
    [
        // A click (the pointer): the field shows the results, a past search is searched again, Clear clears.
        new(OverlayMenu.upper(Strings.T("search.field")), 400, field, 560, Enter: () => _openWhenDone = true),
        new(OverlayMenu.upper(Strings.T("search.results")), 400, count, 560, Cyan: true),
        new(OverlayMenu.upper(Strings.T(_history.Count == 0 ? "search.no_recent" : "search.recent")), 400, Gap: true, Cyan: true),
        .. _history.Select(entry => new OverlayRow(shorten(entry), 430, Enter: () =>
        {
            _field.Set(entry);
            search(_field.Text);
            _openWhenDone = true;
        })),
        .. _history.Count == 0 ? (OverlayRow[])[] : [new(OverlayMenu.upper(Strings.T("search.clear_history")), 400, Gap: true, Enter: clearHistory)],
    ];

    private bool onClear => _history.Count > 0 && _menu.Selection == _history.Count + 1;

    // The text with its cursor, which blinks (and shows at once after a key).
    private string field() => _field.Shown(typing: true);

    private string count()
    {
        if (_query.Trim().Length == 0) return Strings.T("search.type");
        var result = _result;
        return result.Query != _query ? Strings.T("search.searching") : Strings.T("search.count", result.Songs.Length);
    }

    private static string shorten(string text) => text.Length <= ShownCharacters ? text : text[..(ShownCharacters - 1)] + "…";

    // The keys and the filters, at the bottom of the page.
    private static (string Text, RenderColor Colour)[] legend() =>
    [
        (Strings.T("search.legend.keys"), OverlayMenu.White),
        (Strings.T("search.legend.filters"), OverlayMenu.Cyan),
        (Strings.T("search.legend.crowns"), OverlayMenu.Cyan),
    ];

    // ↑/↓: through the field and the last searches; a search reached fills the field (Enter opens it).
    private void recall(int step)
    {
        var selection = Math.Clamp(_menu.Selection + step, 0, _history.Count + (_history.Count > 0 ? 1 : 0));
        if (selection == _menu.Selection)
            return;
        sound(don: false);
        _menu.Selection = selection;
        if (selection > 0 && selection <= _history.Count)
        {
            _field.Set(_history[selection - 1]);
            search(_field.Text);
        }
    }

    private void openResults(SearchResult done)
    {
        var results = new SongSearchResults(done.Query.Trim(), done.Songs);
        Console.WriteLine($"Search '{results.Query}': {results.Songs.Count} songs.");
        remember(results.Query);
        Close();
        shell.SongSelectFlow.ShowSearch(results);
    }

    // The search goes first in the history, once (a search picked again moves up); the last five are kept.
    private void remember(string query)
    {
        _history = [query, .. _history.Where(entry => !string.Equals(entry, query, StringComparison.OrdinalIgnoreCase)).Take(HistoryLength - 1)];
        if (historyPath is not { } path)
            return;
        try
        {
            File.WriteAllLines(path, _history);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Warning SEARCH_HISTORY: not saved ({exception.Message}).");
        }
    }

    private void clearHistory()
    {
        sound(don: true);
        _history = [];
        _menu.Selection = 0;
        try
        {
            if (historyPath is { } path)
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Warning SEARCH_HISTORY: not cleared ({exception.Message}).");
        }
    }

    private List<string> loadHistory()
    {
        try
        {
            return historyPath is { } path && File.Exists(path)
                ? [.. File.ReadAllLines(path).Where(static line => line.Trim().Length > 0).Take(HistoryLength)] : _history;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return _history;
        }
    }

    private void sound(bool don) => shell.Sounds?.Menu(don);

    private sealed record SearchResult(string Query, SongKey[] Songs);

    // A scan of every song per keystroke, off the game thread (a big library took long enough to drop frames); a newer
    // keystroke cancels the one before.
    private void search(string query)
    {
        _query = query;
        var generation = Interlocked.Increment(ref _generation);
        bool stale() => Volatile.Read(ref _generation) != generation;
        var crowns = _crowns;
        // Waiwai's folder lists only songs it has a composition for (SongSelectCatalogView): the count says the same.
        var waiwai = shell.Credit.Waiwai;
        // Green's song select lists up to 999 songs a folder; ours all of them.
        var most = shell.Frontend.GameMovies ? Waddamburo.Skins.Green.Screens.SongSelectLimits.MaxFolderSongs : int.MaxValue;
        _ = Task.Run(() =>
        {
            try
            {
                var songs = catalog.Songs.Values.Where(song =>
                    {
                        if (stale()) throw new OperationCanceledException();
                        return song.Dan is null && (!waiwai || song.WaiwaiComposition is not null) && SongBrowse.Matches(song, query, crowns is null ? null : chart => crowns.GetValueOrDefault(chart.Key.ToString()));
                    })
                    .OrderBy(static song => song.Title.English ?? song.Title.Primary, StringComparer.OrdinalIgnoreCase)
                    .Take(most)
                    .Select(static song => song.Key).ToArray();
                if (!stale())
                    _result = new(query, songs);
            }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>Closes the field (also when the service menu resets the game).</summary>
    public void Close()
    {
        Interlocked.Increment(ref _generation);
        _openWhenDone = false;
        IsOpen = false;
        _menu.Close();
        shell.Application.StopTextInput();
    }

    public IEnumerable<RenderQuad> Quads() => IsOpen && !Skinned ? _menu.Quads() : [];

    public void Dispose() => _menu.Dispose();
}
