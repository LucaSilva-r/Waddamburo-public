using Waddamburo.App.Presentation;
using Waddamburo.Features.DonRoom;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Game.Sound;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Services.Scores;
using Waddamburo.Skins.Green.Art;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Flow;

/// <summary>
/// The Don-chan room (the pause menu's, one player signed in to TaikOnline): the costume editor over whatever screen
/// is up. It keeps a <see cref="CostumeEditor"/> and the input (arrows or D-pad, Enter or A, Escape or B, the pointer
/// through the movie) and the skin's indicator/don draws it; there is no built-in look, so it is offered only when the
/// skin has the movie. The worn set is saved to TaikOnline as the room closes.
/// </summary>
internal sealed class DonRoomOverlay(GameShell shell) : IInputOverlay
{
    // The movie's grid width: the arrows move by whole rows. ponytail: Green's 5; a skin could say its own.
    private const int Columns = 5;

    private static readonly string[] PartLabels = [T("don.part.kigurumi"), T("don.part.head"), T("don.part.body"), T("don.part.make"), T("don.part.puchi")];

    private DonRoomMovie? _movie;
    private Task<DonRoomState>? _loading;
    private CostumeEditor? _editor;
    private ScoreProfile? _player;
    private (string Part, int Index)? _pressed;
    private (int First, int Count, int Part)? _filled;

    public bool IsOpen { get; private set; }

    /// <summary>The skin's movie (indicator/don), null without one: then the room is not offered.</summary>
    public DonRoomMovie? Movie
    {
        get => _movie;
        set
        {
            _movie = value;
            if (value is not null)
                value.Pressed = (part, index) => _pressed = (part, index);
        }
    }

    /// <summary>The skin's movie draws the open room now.</summary>
    public bool Skinned => IsOpen && Movie is { Failed: false };

    /// <summary>Whether the pause menu offers the room: the skin draws it and exactly one player in, signed in to a server.</summary>
    public bool Available => Movie is { Failed: false } && signedIn() is not null && Online.UpdateGate.Server(shell.Arcade) is not null;

    private ScoreProfile? signedIn() =>
        shell.Players.JoinedSides.ToArray() is [var side] && TaikoGuest.Profiles[side] is { Token: not null } profile ? profile : null;

    /// <summary>Opens the room for the signed-in player (the pause menu's choice).</summary>
    public void Open()
    {
        if (!Available || Online.UpdateGate.Server(shell.Arcade) is not { } server)
            return;
        _player = signedIn();
        _editor = null;
        _filled = null;
        var client = new DonRoomClient(ScoreClient.CreateHttp(server, shell.Arcade.ServerInsecure, _player!.Token));
        _loading = Task.Run(() => client.GetAsync(Language == "ja"));
        IsOpen = true;
    }

    public bool Tick(SdlKeyboardSnapshot keys, bool escape)
    {
        if (!IsOpen)
            return false;
        if (_editor is null && _loading is { IsCompletedSuccessfully: true } loaded)
            _editor = new CostumeEditor(loaded.Result, Sync.AssetBridge.Parts(shell.Options.DonRoot) is var parts
                ? new Dictionary<string, int[]>(parts) { ["make"] = parts.GetValueOrDefault("face", []) } : []);
        var pressed = _pressed;
        _pressed = null;
        if (escape || pressed is ("close", _))
        {
            close();
            return true;
        }
        if (_editor is not { } editor)
            return true;
        if (pressed is ("tab", var tab))
            editor.PickPart(tab);
        else if (pressed is ("item", var item))
            sound(editor.Choose(item));
        else if (keys.IsDown(SdlKeyboardKey.Enter))
            sound(editor.Choose() || editor.OnTabs);
        else
        {
            var dx = (keys.IsDown(SdlKeyboardKey.Right) ? 1 : 0) - (keys.IsDown(SdlKeyboardKey.Left) ? 1 : 0);
            var dy = (keys.IsDown(SdlKeyboardKey.Down) ? 1 : 0) - (keys.IsDown(SdlKeyboardKey.Up) ? 1 : 0);
            if (dx != 0 || dy != 0)
            {
                editor.Move(dx, dy, Columns);
                play("ui.ka");
            }
        }
        return true;
    }

    private void sound(bool taken) => play(taken ? "ui.don" : "ui.ka");

    private void play(string sound) => shell.Sounds?.Play(new SoundRequest(sound, 0), trace: false);

    // Closing saves a changed set, in the background (the server tells the player's games to read the profile again).
    private void close()
    {
        IsOpen = false;
        if (_editor is { Dirty: true } editor && Online.UpdateGate.Server(shell.Arcade) is { } server && _player?.Token is { } token)
        {
            var client = new DonRoomClient(ScoreClient.CreateHttp(server, shell.Arcade.ServerInsecure, token));
            var colors = _loading!.Result.Colors;
            _ = Task.Run(() => client.SaveAsync(editor.ActivePreset, editor.Presets, colors)).ContinueWith(task =>
            {
                if (!task.IsCompletedSuccessfully || !task.Result)
                    shell.Sync.Notices.AddLocal(T("don.save_failed"), NoticeSeverity.Warning);
            }, TaskScheduler.Default);
        }
        _editor = null;
    }

    /// <summary>Publishes the open room to the skin's movie and advances it (every tick).</summary>
    public void Feed()
    {
        if (Movie is not { } movie)
            return;
        movie.Hidden = !IsOpen;
        if (!IsOpen)
            return;
        var editor = _editor;
        var message = editor is not null ? null : _loading is { IsFaulted: true } ? T("don.offline") : T("don.loading");
        var part = editor?.Category ?? 0;
        var items = editor is null ? [] : editor.Items(part).Select(id =>
            new DonRoomMovie.Item(editor.Name(part, id), editor.State(part, id) switch
            {
                CostumeItemState.Worn => "worn",
                CostumeItemState.Locked => "locked",
                _ => "owned",
            })).ToArray();
        movie.Show(new DonRoomMovie.Page(T("don.title"), message, PartLabels, part, editor?.OnTabs ?? false, editor?.Cursor ?? 0, items,
            _player?.DisplayName ?? "", _player?.Title ?? "",
            [("↑↓←→", T("don.hint.move")), ("Enter / A", T("don.hint.wear")), ("Esc / B", T("don.hint.back"))]));
        movie.Advance();
        fillArt(movie, editor);
    }

    // The cards' pictures, when the movie's window or the part changed: Green's icons for kigurumi, heads and bodies.
    // ponytail: make and puchi show their names only (their pictures are drawn from model files: AssetBridge's).
    private void fillArt(DonRoomMovie movie, CostumeEditor? editor)
    {
        var (first, count) = movie.Window;
        var part = editor?.Category ?? -1;
        if (_filled == (first, count, part) || editor is null)
            return;
        _filled = (first, count, part);
        var items = editor.Items(part);
        for (var card = 0; card < count; card++)
            movie.Art(card, part <= 2 && first + card < items.Count && items[first + card] is var id
                && (part > 0 || id > 0) && id < shell.Art.CostumeCount(part) ? CostumeIconTextures.Centred(part, id) : null);
    }

    public IEnumerable<RenderQuad> Quads() => [];
}
