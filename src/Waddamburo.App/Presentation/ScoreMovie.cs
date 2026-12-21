using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The skin's leaderboard movie (indicator/scores): <see cref="Flow.SongSelect.ScoreListOverlay"/> keeps the board,
/// its cursor and the input; this publishes what it shows (scope board) and the movie draws it, answering each
/// board.revision with board.drawn.
/// </summary>
internal sealed class ScoreMovie : SkinOverlayMovie
{
    /// <summary>board.press(part[, index]) from the pointer: the board's input takes it at its next tick.</summary>
    public Action<string, int>? Pressed { get; set; }

    /// <summary>A play's web page was opened by the pointer.</summary>
    public Action? ReplayOpened { get; set; }

    public ScoreMovie(LumenGameSceneInstance scene, Uri? server, Action<LumenRenderSnapshot, List<RenderQuad>> compose)
        : base(scene, compose, "board", "board.revision", "board.drawn", "leaderboard")
    {
        Requests.Handle("board.press", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } part, ..] || part.AsString() is not ("close" or "kind" or "tab" or "play" or "move"))
                return "board.press takes close, kind, tab, play or move (and an index or step)";
            Pressed?.Invoke(part.AsString(), arguments is [_, { Kind: LumenHostValueKind.Number } index] ? (int)index.AsNumber() : 0);
            return null;
        });
        Requests.Handle("board.openReplay", arguments =>
        {
            if (!_release || Hidden || Failed)
                return "board.openReplay requires a button release";
            if (ReplayPage(server, arguments, _plays) is not { } page)
                return "board.openReplay takes one listed online replay UUID";
            _release = false;
            ReplayOpened?.Invoke();
            return SdlApplication.OpenUrl(page) ? null : "Could not open the replay page";
        });
        Requests.Install([Player]);
    }

    /// <summary>The pointer is over one of the board's buttons.</summary>
    public bool PointerOverButton => Scene.Player.PointerOverButton;

    public void SendPointer(IEnumerable<LumenPointerEvent> events)
    {
        foreach (var input in events)
        {
            // At most one browser launch per real pointer release, never from a frame script.
            _release = input.Kind == LumenPointerKind.Up;
            try { Scene.Player.SendPointer(input); }
            finally { _release = false; }
        }
    }

    private bool _release;
    private IReadOnlyList<Play> _plays = [];

    internal static Uri? ReplayPage(Uri? server, LumenHostValue[] arguments, IReadOnlyList<Play> plays)
    {
        if (arguments is not [{ Kind: LumenHostValueKind.Text } value] || value.AsString().Length != 36
            || !Guid.TryParseExact(value.AsString(), "D", out var id) || id == Guid.Empty
            || !plays.Any(play => play.ReplayId == id))
            return null;
        return ReplayPage(server, id);
    }

    private static bool validServer(Uri? server) =>
        server is { IsAbsoluteUri: true, Scheme: "http" or "https", UserInfo.Length: 0 };

    internal static Guid? ReplayId(Uri? server, ScoreRow play) =>
        play.LocalOnly || play.PlayId == Guid.Empty || !validServer(server) ? null : play.PlayId;

    private static Uri? ReplayPage(Uri? server, Guid id) =>
        validServer(server) ? new Uri(server!, $"waddamburo/plays/{id:D}") : null;

    internal static bool OpenReplay(Uri? server, Guid id) =>
        ReplayPage(server, id) is { } page && SdlApplication.OpenUrl(page);

    public sealed record Tab(string Name, string Course, int? Level);

    public sealed record Play(int? Rank, string Name, long Score, string Crown, string CrownText, string Judges, TaikoPlayOptions Options, Guid? ReplayId);

    public sealed record Board(string Title, string List, string ListName, string Keys, string Close, string? Message, int Selected, int Focus, bool LinkSelected,
        IReadOnlyList<string> Lists,
        IReadOnlyList<Tab> Tabs, int Tab, IReadOnlyList<Play> Plays, bool Replays);

    public void Show(Board board)
    {
        var previousCount = _plays.Count;
        _plays = board.Message is null ? board.Plays : [];
        for (var index = _plays.Count; index < previousCount; index++)
            Player.PublishItem("board.replayId", index, LumenHostValue.Undefined);
        Changed($"{board.Title}|{board.List}|{board.Message}|{board.Selected}|{board.Focus}|{board.Lists.Count}|{board.LinkSelected}|{board.Tab}|{board.Plays.Count}|"
            + string.Join('|', board.Plays.Take(3).Select(static play => play.Name + play.Score + play.ReplayId)));
        Player.Publish("board.title", LumenHostValue.FromString(board.Title));
        Player.Publish("board.list", LumenHostValue.FromString(board.List));
        Player.Publish("board.listName", LumenHostValue.FromString(board.ListName));
        Player.Publish("board.keys", LumenHostValue.FromString(board.Keys));
        Player.Publish("board.close", LumenHostValue.FromString(board.Close));
        Player.Publish("board.message", board.Message is { } message ? LumenHostValue.FromString(message) : LumenHostValue.Undefined);
        Player.Publish("board.linkSelected", LumenHostValue.FromBoolean(board.LinkSelected));
        Player.Publish("board.selected", LumenHostValue.FromNumber(board.Selected));
        Player.Publish("board.focus", LumenHostValue.FromNumber(board.Focus));
        Player.Publish("board.kindCount", LumenHostValue.FromNumber(board.Lists.Count));
        for (var index = 0; index < board.Lists.Count; index++)
            Player.PublishItem("board.kindName", index, LumenHostValue.FromString(board.Lists[index]));
        Player.Publish("board.replays", LumenHostValue.FromBoolean(board.Replays));
        Player.Publish("board.tab", LumenHostValue.FromNumber(board.Tab));
        Player.Publish("board.tabCount", LumenHostValue.FromNumber(board.Tabs.Count));
        for (var index = 0; index < board.Tabs.Count; index++)
        {
            Player.PublishItem("board.tabName", index, LumenHostValue.FromString(board.Tabs[index].Name));
            Player.PublishItem("board.tabCourse", index, LumenHostValue.FromString(board.Tabs[index].Course));
            Player.PublishItem("board.tabLevel", index, board.Tabs[index].Level is { } level ? LumenHostValue.FromNumber(level) : LumenHostValue.Undefined);
        }
        Player.Publish("board.count", LumenHostValue.FromNumber(_plays.Count));
        for (var index = 0; index < _plays.Count; index++)
        {
            var play = _plays[index];
            Player.PublishItem("board.replayId", index, play.ReplayId is { } id ? LumenHostValue.FromString(id.ToString("D")) : LumenHostValue.Undefined);
            Player.PublishItem("board.rank", index, play.Rank is { } rank ? LumenHostValue.FromNumber(rank) : LumenHostValue.Undefined);
            Player.PublishItem("board.name", index, LumenHostValue.FromString(play.Name));
            Player.PublishItem("board.score", index, LumenHostValue.FromNumber(play.Score));
            Player.PublishItem("board.crown", index, LumenHostValue.FromString(play.Crown));
            Player.PublishItem("board.crownText", index, LumenHostValue.FromString(play.CrownText));
            Player.PublishItem("board.judges", index, LumenHostValue.FromString(play.Judges));
            Player.PublishItem("board.speed", index, LumenHostValue.FromNumber(play.Options.ScrollSpeed));
            Player.PublishItem("board.doron", index, LumenHostValue.FromBoolean(play.Options.Doron));
            Player.PublishItem("board.abekobe", index, LumenHostValue.FromBoolean(play.Options.Abekobe));
            Player.PublishItem("board.random", index, LumenHostValue.FromNumber((int)play.Options.Random));
            Player.PublishItem("board.shinuchi", index, LumenHostValue.FromBoolean(play.Options.Shinuchi));
        }
    }
}
