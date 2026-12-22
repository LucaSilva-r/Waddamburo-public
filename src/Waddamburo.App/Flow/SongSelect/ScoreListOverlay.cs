using System.Globalization;
using Waddamburo.App.Home;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Scenes;
using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Game.SongSelect;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Flow.SongSelect;

/// <summary>
/// Song Select's scores (home, online), as osu! shows them: R on a song (in the list or on its
/// difficulties) opens its leaderboard from TaikOnline, each player's best play, or the player's own
/// plays; picking one lets you watch or challenge its replay. The cursor moves over the lists, the
/// difficulties and the plays (MenuFocus), the centre picks; the other keys are GameActions' (Scores opens and closes it, Leaderboard switches
/// leaderboard/own plays, ShinuchiBoard the normal/真打 leaderboard, Confirm selects; Escape closes).
/// Practice starts from a play's pause menu instead, with its own options. The own plays also list the
/// failed plays and successful plays awaiting upload (in their own colour, replayed from the local store), offline too.
/// </summary>
internal sealed class ScoreListOverlay(GameShell shell, OverlayPainter painter, OptionIcons optionIcons) : IInputOverlay
{
    private const float Left = 170, Top = 70, Width = 940, Height = 580, RowHeight = 40;
    private const int VisibleRows = 10;
    private static readonly string[] CourseNames = ["Easy", "Normal", "Hard", "Oni", "Ura"];

    private SongSelectSong? _song;
    private SongChartDescriptor[] _charts = [];
    private int _chart;
    private bool _mine;
    private bool _shinuchi;
    private MenuFocus.Stop _at;

    private Guid? replayId(ScoreRow play) => ScoreMovie.ReplayId(shell.Arcade.Server, play);
    // The cursor as the skins know it (board.selected, board.linkSelected): -3 Back, -2 the lists, -1 the difficulties, else a play.
    private int _selection => _at.Line switch { TopLine => _at.Index == listCount ? -3 : -2, ChartLine => -1, var line => line - FirstPlay };
    private bool _linkSelected => _at.Line >= FirstPlay && _at.Index == 1;
    private ScoreProfile? _profile;
    private ScoreClient? _client;
    // Per chart and list (leaderboard / own): the request under way or done.
    private readonly Dictionary<(int Chart, bool Mine, bool Shinuchi), Task<List<ScoreRow>>> _lists = [];
    private readonly Dictionary<Guid, TaikoReplay> _localReplays = []; // the local-only plays' replays, by play
    private Task<ReplayDownload>? _watching;
    private string? _error;
    private bool _challenge;

    public bool IsOpen { get; private set; }

    // Closed (every tick of a song): no closure. The open list's lambdas capture keys, which allocates on entry.
    public bool Tick(SdlKeyboardSnapshot keys, bool escape) =>
        !IsOpen ? GameActions.Down(keys, GameAction.Scores) && open() : tickOpen(keys, escape);

    private bool tickOpen(SdlKeyboardSnapshot keys, bool escape)
    {
        if (_watching is { } watching)
        {
            if (watching.IsCompleted)
                watch(watching);
            return true;
        }
        if (escape || GameActions.Down(keys, GameAction.Scores))
        {
            IsOpen = false;
            return true;
        }
        // The pointer: the part pressed is selected and pressed (a play: selected, then watched on a second press).
        var pointerCentre = false;
        if (_pressed is { } pressed)
        {
            _pressed = null;
            // A first press on a play only points at it, as the wheel does.
            shell.Sounds?.Menu(don: pressed.Part != "move" && (pressed.Part != "play" || _at == new MenuFocus.Stop(FirstPlay + pressed.Index, 0)));
            switch (pressed.Part)
            {
                case "close":
                    IsOpen = false;
                    return true;
                // A list's own button (1 leaderboard, 2 真打, 3 own plays); 0 the next list.
                case "kind" when listCount > 0:
                    showList(pressed.Index is >= 1 and <= 3 ? pressed.Index - 1 : (currentList + 1) % listCount);
                    _at = new(TopLine, currentList);
                    break;
                case "tab" when pressed.Index >= 0 && pressed.Index < _charts.Length:
                    _chart = pressed.Index;
                    _at = new(ChartLine, _chart);
                    break;
                case "play" when pressed.Index >= 0 && pressed.Index < Rows().Count:
                    var pressedPlay = new MenuFocus.Stop(FirstPlay + pressed.Index, 0);
                    pointerCentre = _at == pressedPlay;
                    _at = pressedPlay;
                    break;
                case "move":
                    _at = MenuFocus.Move(lines(), _at, pressed.Index < 0 ? FocusMove.Up : FocusMove.Down);
                    break;
            }
        }
        // The shortcuts change the list wherever the cursor is; from a play it goes to the new list's first.
        if (listCount > 0 && (GameActions.Down(keys, GameAction.Leaderboard) || GameActions.Down(keys, GameAction.ShinuchiBoard) && !_mine))
        {
            shell.Sounds?.Menu(don: true);
            if (GameActions.Down(keys, GameAction.Leaderboard))
                _mine = !_mine;
            else
                _shinuchi = !_shinuchi;
            _at = _at.Line >= FirstPlay ? new(FirstPlay, 0) : _at.Line == TopLine ? new(TopLine, currentList) : _at;
        }
        if (MenuFocus.Read(keys) is not FocusMove.None and var move)
            _at = MenuFocus.Move(lines(), _at, move);
        var rows = Rows();
        var picked = pointerCentre || MenuFocus.Picks(keys);
        if (_linkSelected)
        {
            var link = (uint)_selection < (uint)rows.Count && message() is null ? replayId(rows[_selection]) : null;
            if (link is null)
                _at = _at with { Index = 0 };
            else if (picked)
                ScoreMovie.OpenReplay(shell.Arcade.Server, link.Value);
            return true;
        }
        if (picked)
            switch (_at.Line)
            {
                case TopLine when _at.Index == listCount:
                    IsOpen = false;
                    return true;
                case TopLine:
                    showList(_at.Index);
                    return true;
                case ChartLine:
                    _chart = _at.Index;
                    return true;
            }
        // AI battle: the leaderboard only (its gameplay is AI-don's two lanes, a replay is one player's).
        if (picked && _selection >= 0 && _selection < rows.Count && !shell.Credit.AiBattle)
        {
            var play = rows[_selection];
            if (shell.Autoplay || shell.DevAutoplay || shell.Credit.PartnerSide is not null)
                load(play, false);
            else
                shell.Modal.Open(T("score_list.replay"), T("score_list.challenge_hint"),
                    (T("score_list.watch"), () => load(play, false)),
                    (T("score_list.challenge"), () => load(play, true)),
                    (T("menu.cancel"), static () => { }));
        }
        return true;
    }

    private void load(ScoreRow play, bool challenge)
    {
        _challenge = challenge;
        TaikoReplay? local;
        lock (_localReplays)
            _localReplays.TryGetValue(play.PlayId, out local);
        if (play.LocalOnly && local is not null)
            _watching = Task.FromResult(new ReplayDownload(play with { Name = _profile?.DisplayName ?? "" }, "", local, _profile));
        else if (_client is { } client)
        {
            var chart = _charts[_chart];
            _watching = Task.Run(async () =>
            {
                var replay = await client.ReplayAsync(play.PlayId).ConfigureAwait(false);
                // A board can hold plays of the chart's earlier versions (community charts get edited): those inputs would be
                // judged on other notes here.
                return replay.ChartSha256.Length == 0 || replay.ChartSha256 == await shell.ChartHashes.HashAsync(chart).ConfigureAwait(false)
                    ? replay : throw new InvalidDataException(T("score_list.other_version"));
            });
        }
    }

    // The cursor's lines, from the top: the lists and Back, the difficulties, then a line a play (the play, its link).
    private const int TopLine = 0, ChartLine = 1, FirstPlay = 2;
    // The lists an account has: leaderboard, 真打 leaderboard, own plays. A guest has only the own plays: no choice.
    private int listCount => _client is null ? 0 : 3;
    private int currentList => _mine ? 2 : _shinuchi ? 1 : 0;

    private MenuFocus.Line[] lines() =>
    [
        new(listCount + 1, listCount > 0 ? currentList : 0), new(_charts.Length, _chart),
        .. Rows().Select(play => new MenuFocus.Line(replayId(play) is null ? 1 : 2)),
    ];

    private void showList(int list)
    {
        if (_client is not null)
            (_mine, _shinuchi) = (list == 2, list == 1);
    }

    private Guid? _linkDown;
    private float? _dragFrom;
    private bool _dragged;

    /// <summary>The built-in look's pointer (the skin's movie takes it otherwise): a tap presses the part under it as the
    /// movie's would; a drag over the plays moves the cursor a row per row dragged, and its release presses nothing.</summary>
    public void Pointer(IReadOnlyList<Waddamburo.Lumen.Runtime.LumenPointerEvent> events)
    {
        if (!IsOpen || _song is null || Skinned)
            return;
        foreach (var input in events)
            switch (input.Kind)
            {
                case Waddamburo.Lumen.Runtime.LumenPointerKind.Down:
                    (_dragFrom, _dragged) = (input.Y, false);
                    _linkDown = linkAt(input.X, input.Y);
                    break;
                case Waddamburo.Lumen.Runtime.LumenPointerKind.Move when _dragFrom is { } from && (int)((input.Y - from) / RowHeight) is var steps and not 0:
                    _at = new(FirstPlay + Math.Clamp(Math.Max(0, _selection) - steps, 0, Math.Max(0, Rows().Count - 1)), 0);
                    (_dragFrom, _dragged) = (from + steps * RowHeight, true);
                    break;
                case Waddamburo.Lumen.Runtime.LumenPointerKind.Up:
                    if (!_dragged && _dragFrom is not null)
                    {
                        var link = linkAt(input.X, input.Y);
                        if (_linkDown is { } id && link == id)
                        {
                            shell.Sounds?.Menu(don: true);
                            ScoreMovie.OpenReplay(shell.Arcade.Server, id);
                        }
                        else if (_linkDown is null && link is null && partAt(input.X, input.Y) is { } part)
                            _pressed = part;
                    }
                    _dragFrom = null;
                    _linkDown = null;
                    break;
            }
    }

    private Guid? linkAt(float x, float y) =>
        x >= Left + Width - 62 && x < Left + Width - 20 && partAt(x, y) is ("play", var index)
            ? replayId(Rows()[index]) : null;

    // What the built-in look draws at a point (Quads' places): outside the panel closes it.
    private (string Part, int Index)? partAt(float x, float y)
    {
        if (x < Left || x >= Left + Width || y < Top || y >= Top + Height)
            return ("close", 0);
        if (x >= Left + Width - 150 && y < Top + 56)
            return ("close", 0);
        if (y >= Top + 60 && y < Top + 100 && x < Left + 460)
            return ("kind", 0);
        if (y >= Top + 102 && y < Top + 146 && _charts.Length > 0)
            return ("tab", Math.Clamp((int)((x - Left - 30) / ((Width - 60) / _charts.Length)), 0, _charts.Length - 1));
        var listTop = Top + 150;
        var rows = Rows();
        var first = Math.Clamp(_selection - VisibleRows / 2, 0, Math.Max(0, rows.Count - VisibleRows));
        var index = first + (int)Math.Floor((y - listTop) / RowHeight);
        return y >= listTop && index < Math.Min(rows.Count, first + VisibleRows) && message() is null ? ("play", index) : null;
    }

    /// <summary>Opens the board on the song under the cursor (the song select's leaderboard crest); false when it can't.</summary>
    public bool Open() => !IsOpen && open();

    // R on a song: its playable difficulties, starting on the highest the player has a crown on (else Oni).
    private bool open()
    {
        // Replays are one player's, at home and off line (GameShell.ScoresAllowed).
        if (!shell.ScoresAllowed || shell.Active.Id != FlowScenes.SongSelect || shell.PlayRequests.Pending is not null
            || shell.ScoreCursor() is not { } cursor)
            return false;
        var (song, shownChart) = cursor;
        _song = song;
        _charts = [.. song.Descriptor.Charts.Where(static chart => chart.Course is not null).OrderBy(static chart => chart.Course)];
        if (_charts.Length == 0)
            return false;
        _profile = TaikoGuest.Profiles[shell.Credit.PlayerSide] ?? ScoreProfile.LocalGuest;
        _client = _profile?.Token is { } token ? shell.Sync.ClientFor(token) : null;
        var crowns = _profile is { } profile && shell.Sync.Scores is { } scores ? scores.Crowns(profile.Baid) : [];
        var played = Array.FindLastIndex(_charts, chart => crowns.ContainsKey(chart.Key.ToString()));
        // The course the song select shows, else the highest with a crown, else Oni.
        var shown = (uint)shownChart < (uint)song.Descriptor.Charts.Length ? Array.IndexOf(_charts, song.Descriptor.Charts[shownChart]) : -1;
        _chart = shown >= 0 ? shown : played >= 0 ? played : Math.Max(0, Array.FindIndex(_charts, static chart => chart.Course == TaikoCourse.Oni));
        _linkDown = null;
        _lists.Clear();
        _localReplays.Clear();
        // The cursor starts on the difficulty: an empty list has no play to be on.
        (_mine, _shinuchi, _at, _watching, _error) = (_client is null, false, new(ChartLine, _chart), null, null);
        IsOpen = true;
        return true;
    }

    /// <summary>The rows of the list on show (empty while loading or failed).</summary>
    private List<ScoreRow> Rows() => list() is { IsCompletedSuccessfully: true } task ? task.Result : [];

    private Task<List<ScoreRow>>? list()
    {
        var client = _client;
        // Offline, only the own plays kept on this PC.
        if (client is null && (!_mine || _profile is null || shell.Sync.Scores is null))
            return null;
        var key = (_chart, _mine, _mine ? false : _shinuchi);
        if (!_lists.TryGetValue(key, out var task))
        {
            var chart = _charts[_chart];
            var mine = _mine;
            var shinuchi = _shinuchi;
            _lists[key] = task = Task.Run(async () =>
            {
                // The server knows charts by their notes' hash.
                var sha = await shell.ChartHashes.HashAsync(chart).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The chart has no course.");
                if (!mine)
                    return (await client!.LeaderboardAsync(sha, shinuchi: shinuchi).ConfigureAwait(false)).Scores;
                var local = _profile is { } profile && shell.Sync.Scores is { } scores ? scores.LocalPlays(profile.Baid, sha) : [];
                lock (_localReplays)
                    foreach (var (row, replay) in local)
                        _localReplays[row.PlayId] = replay;
                List<ScoreRow> online = [];
                try
                {
                    if (client is not null)
                        online = await client.MyScoresAsync(sha).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
                {
                    // Saved replays remain watchable when the score server is unreachable.
                }
                var onlineIds = online.Select(static row => row.PlayId).ToHashSet();
                return [.. online.Concat(local.Where(entry => !onlineIds.Contains(entry.Row.PlayId)).Select(static entry => entry.Row))
                    .OrderByDescending(static play => play.PlayedAt ?? DateTimeOffset.MinValue)];
            });
        }
        return task;
    }

    // The replay is here: the song starts as its review (Song Select's rainbow and handoff, as for a pick).
    private void watch(Task<ReplayDownload> download)
    {
        _watching = null;
        if (!download.IsCompletedSuccessfully)
        {
            _error = T("score_list.replay_failed", download.Exception?.GetBaseException().Message ?? "");
            return;
        }
        var replay = download.Result;
        var chart = _charts[_chart];
        var side = shell.Credit.PlayerSide;
        var options = TaikoPlayOptions.FromBits(replay.Play.Options);
        PlayerChartRequest lane(LocalPlayerSlot slot, TaikoPlayOptions settings) =>
            new(slot, chart.Key, chart.ChartAsset, chart.Course!.Value) { Options = settings };
        var recording = new ReviewRequest(replay.Replay.Inputs, TimeSpan.FromMilliseconds(replay.Play.InputOffsetMs ?? 0),
            replay.Player ?? (_challenge ? new ScoreProfile(replay.Play.Baid, replay.Play.Name) : null))
        {
            PlayId = replay.Play.LocalOnly ? null : replay.Play.PlayId,
        };
        var challenge = _challenge ? new GhostChallenge(side, recording) : null;
        var request = new PlayRequest(shell.Hosts.SongSelect!.CatalogRevision, _song!.Descriptor.Key, _song.Descriptor.AudioAsset,
            challenge is not null
                ? [lane(LocalPlayerSlot.PlayerOne, challenge.OptionsFor(0, TaikoGuest.Options[side], options)),
                   lane(LocalPlayerSlot.PlayerTwo, challenge.OptionsFor(1, TaikoGuest.Options[side], options))]
                : [lane((LocalPlayerSlot)side, options)])
        {
            Seed = replay.Play.Seed,
            Review = _challenge ? null : recording,
            Ghost = challenge,
        };
        shell.Hosts.SongSelect!.KeepOptions(); // your options, for when Song Select comes back
        if (!shell.PlayRequests.TryRequestPlay(request))
        {
            _error = T("score_list.replay_failed", "busy");
            return;
        }
        // Back from the replay, Song Select opens on this song again (as after a play).
        shell.Hosts.SongSelect!.RememberCurrentSong();
        Console.WriteLine($"{(_challenge ? "Challenging" : "Watching")} {replay.Play.Name}'s {replay.Play.Score} on {chart.Key}.");
        IsOpen = false;
    }

    /// <summary>The skin's leaderboard movie, while it works: it draws the board instead (the built-in look once it fails).</summary>
    public ScoreMovie? Movie
    {
        get => _movie;
        set
        {
            _movie = value;
            if (value is not null)
                (value.Pressed, value.ReplayOpened) = ((part, index) => _pressed = (part, index), () => shell.Sounds?.Menu(don: true));
        }
    }

    private ScoreMovie? _movie;
    private (string Part, int Index)? _pressed; // the pointer's press, for the next tick

    /// <summary>The skin's movie draws the open board now.</summary>
    public bool Skinned => IsOpen && _song is not null && Movie is { Failed: false };

    private string title() => (shell.Arcade.EnglishTitles ? _song!.Descriptor.Title.English : _song!.Descriptor.Title.Japanese) ?? _song.Descriptor.Title.Primary;

    private string listName() => T(_mine ? "score_list.mine" : _shinuchi ? "score_list.leaderboard_shinuchi" : "score_list.leaderboard");

    private static string keysHint() => T("score_list.keys", GameActions.Name(GameAction.Confirm), GameActions.Name(GameAction.Scores));

    // What the board says in place of its plays (offline, loading, empty, failed), or null over the plays.
    private string? message() => list() is null ? T("score_list.offline")
        : _watching is not null ? T("score_list.loading_replay")
        : _error ?? (list() switch
        {
            { IsCompletedSuccessfully: true, Result.Count: 0 } => T("score_list.empty"),
            { IsCompletedSuccessfully: true } => null,
            { IsCompleted: true } failed => T("score_list.failed", failed.Exception?.GetBaseException().Message ?? ""),
            _ => T("score_list.loading"),
        });

    private static readonly string[] CourseIds = ["easy", "normal", "hard", "oni", "ura"];

    /// <summary>One tick of the skin's movie: what the board shows, published (hidden while it is closed).</summary>
    public void Feed()
    {
        if (Movie is not { } movie)
            return;
        movie.Hidden = !IsOpen || _song is null;
        if (!movie.Hidden)
            movie.Show(new ScoreMovie.Board(title(), _mine ? "mine" : _shinuchi ? "shinuchi" : "leaderboard", listName(), keysHint(),
                T("touch.close"), message(), _selection, _at.Index, _linkSelected,
                listCount == 0 ? [] : [T("score_list.leaderboard"), T("score_list.shinuchi"), T("score_list.mine")],
                [.. _charts.Select(static chart => new ScoreMovie.Tab(CourseNames[(int)chart.Course!.Value], CourseIds[(int)chart.Course!.Value], chart.Level))],
                _chart,
                [.. Rows().Select(play => new ScoreMovie.Play(play.Rank, _mine ? when(play) : play.Name, play.Score,
                    play.LocalOnly ? "local" : play.Crown switch { 3 => "allGreat", 2 => "fullCombo", 1 => "clear", _ => "none" }, crownText(play),
                    $"{play.Great} / {play.Good} / {play.Miss}", TaikoPlayOptions.FromBits(play.Options),
                    replayId(play)))],
                !shell.Credit.AiBattle));
        movie.Advance();
    }

    private static string when(ScoreRow play) => play.PlayedAt?.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) ?? "";

    private static string crownText(ScoreRow play) => play.LocalOnly ? T("score_list.local_only")
        : play.Crown switch { 3 => T("score_list.crown.all_great"), 2 => T("score_list.crown.full_combo"), 1 => T("score_list.crown.clear"), _ => "" };

    public IEnumerable<RenderQuad> Quads()
    {
        if (!IsOpen || _song is null || Skinned)
            return [];
        List<RenderQuad> quads =
        [
            painter.Rect(0, 0, OverlayPainter.StageWidth, OverlayPainter.StageHeight, new RenderColor(0, 0, 0, 0.55f)),
            .. painter.Panel(Left, Top, Width, Height, (30, 31, 38), (90, 92, 104), radius: 16),
            painter.Text(title(), Left + 30, Top + 34, Width - 260, 36, anchor: 0),
        ];
        // The drum's rows above the plays: close, the difficulty, the list's kind.
        if (_selection == -3)
            quads.Add(painter.Rect(Left + Width - 150, Top + 18, 120, 34, new RenderColor(1, 1, 1, 0.14f)));
        quads.Add(painter.Text(T("touch.close"), Left + Width - 90, Top + 35, 110, 24));
        if (_selection == -2)
            quads.Add(painter.Rect(Left + 26, Top + 64, 420, 32, new RenderColor(1, 1, 1, 0.14f)));
        // Difficulties, then leaderboard / own plays.
        var tabWidth = (Width - 60) / _charts.Length;
        for (var index = 0; index < _charts.Length; index++)
        {
            var chart = _charts[index];
            var x = Left + 30 + index * tabWidth;
            var name = $"{CourseNames[(int)chart.Course!.Value]}{(chart.Level is { } level ? $" ★{level}" : "")}";
            if (index == _chart)
                quads.Add(painter.Rect(x + 4, Top + 106, tabWidth - 8, 34, new RenderColor(1, 0.75f, 0.2f, 0.9f)));
            if (_at == new MenuFocus.Stop(ChartLine, index))
                quads.Add(painter.Rect(x + 1, Top + 103, tabWidth - 2, 40, new RenderColor(1, 1, 1, 0.25f)));
            quads.Add(painter.Text(name, x + tabWidth / 2, Top + 123, tabWidth - 16, 26));
        }
        // The list under the cursor while it is on them (in grey until picked), else the one shown.
        var pointed = _selection == -2 ? _at.Index : currentList;
        quads.Add(painter.Text(pointed == currentList ? listName() : T(pointed == 0 ? "score_list.leaderboard" : pointed == 1 ? "score_list.leaderboard_shinuchi" : "score_list.mine"), Left + 30, Top + 80, 400, 26, anchor: 0,
            tint: pointed == currentList ? ((byte)255, (byte)205, (byte)80) : ((byte)170, (byte)175, (byte)190)));
        quads.Add(painter.Text(T("score_list.switch", GameActions.Name(GameAction.Leaderboard), GameActions.Name(GameAction.ShinuchiBoard)), Left + Width - 30, Top + 80, 420, 22, anchor: 1, tint: (170, 175, 190)));

        var listTop = Top + 150;
        var shown = message();
        if (shown is not null)
            quads.Add(painter.Text(shown, Left + Width / 2, listTop + 120, Width - 80, 30));
        else
        {
            var rows = Rows();
            var first = Math.Clamp(_selection - VisibleRows / 2, 0, Math.Max(0, rows.Count - VisibleRows));
            for (var index = first; index < Math.Min(rows.Count, first + VisibleRows); index++)
            {
                var y = listTop + (index - first) * RowHeight;
                if (index == _selection && _linkSelected)
                    quads.Add(painter.Rect(Left + Width - 62, y, 42, RowHeight - 4, new RenderColor(0.13f, 0.36f, 0.7f, 1)));
                else if (index == _selection)
                    quads.Add(painter.Rect(Left + 20, y, Width - 40, RowHeight - 4, new RenderColor(1, 1, 1, 0.14f)));
                quads.AddRange(row(rows[index], y + (RowHeight - 4) / 2));
            }
        }
        quads.Add(painter.Text(keysHint(), Left + Width / 2, Top + Height - 26, Width - 60, 22, tint: (170, 175, 190)));
        return quads;
    }

    // A failed play kept on this PC only: its text in violet, "offline only" in the crown's place.
    private static readonly (byte R, byte G, byte B) LocalTint = (190, 150, 255);

    private IEnumerable<RenderQuad> row(ScoreRow play, float centreY)
    {
        var crown = crownText(play);
        (byte, byte, byte)? text = play.LocalOnly ? LocalTint : null;
        yield return painter.Text(play.Rank is { } rank ? $"#{rank}" : "", Left + 40, centreY, 70, 26, anchor: 0, tint: (170, 175, 190));
        yield return painter.Text(_mine ? when(play) : play.Name, Left + 115, centreY, 300, 26, anchor: 0, tint: text);
        // The play's options as the lane's icons, right-aligned before the score.
        var x = Left + 414f;
        foreach (var icon in optionIcons.Of(TaikoPlayOptions.FromBits(play.Options)).Reverse())
            yield return OverlayPainter.Quad(icon, x -= 36, centreY - 17, 34, 34);
        yield return painter.Text(play.Score.ToString("N0", CultureInfo.InvariantCulture), Left + 560, centreY, 140, 26, anchor: 1, tint: text);
        yield return painter.Text(crown, Left + 570, centreY, 110, 22, anchor: 0, tint: text ?? (play.Crown >= 2 ? ((byte)255, (byte)205, (byte)80) : ((byte)150, (byte)200, (byte)255)));
        var counts = text ?? ((byte)200, (byte)205, (byte)215);
        if (replayId(play) is not null)
            yield return painter.Canvas("score-link", Left + Width - 53, centreY - 12, 24, 24, static canvas =>
            {
                (byte, byte, byte) colour = (170, 210, 255);
                canvas.Stroke([(10, 5), (3, 5), (3, 21), (19, 21), (19, 14)], 2, colour);
                canvas.Stroke([(10, 14), (21, 3)], 2, colour);
                canvas.Stroke([(13, 3), (21, 3), (21, 11)], 2, colour);
            });
        var right = Left + Width - 68;
        yield return painter.Text($"{play.Great}", right - 132, centreY, 54, 24, anchor: 1, tint: counts);
        yield return painter.Text("/", right - 126, centreY, 12, 24, tint: counts);
        yield return painter.Text($"{play.Good}", right - 66, centreY, 54, 24, anchor: 1, tint: counts);
        yield return painter.Text("/", right - 60, centreY, 12, 24, tint: counts);
        yield return painter.Text($"{play.Miss}", right, centreY, 54, 24, anchor: 1, tint: counts);
    }
}
