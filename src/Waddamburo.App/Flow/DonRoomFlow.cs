using Waddamburo.App.Presentation;
using Waddamburo.Features.DonRoom;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Scores;
using Waddamburo.Game.Sound;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Services.Scores;
using Waddamburo.Skins.Green.Art;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Flow;

/// <summary>
/// The Don-chan room, a screen of its own (the online lobby's TaikOnline button, one player signed in to TaikOnline):
/// the costume editor. It keeps a <see cref="CostumeEditor"/> and the input (arrows or D-pad, Enter or A, the pointer
/// through the movie; Escape or B goes back to the lobby) and owns Don-chan while it is up: slot 0, the game's own
/// camera, dressed in the worn set. The skin's movie draws the page (scope don). The worn set is saved to TaikOnline on
/// the way out.
/// </summary>
internal sealed class DonRoomFlow(GameShell shell) : FlowScene(shell)
{
    // The movie's grid width: the arrows move by whole rows. ponytail: Green's 5; a skin could say its own.
    private const int Columns = 5;
    private const int PaletteColumns = 13;
    private const int Slot = 0;

    /// <summary>Don-chan's surface: the movie's fill slot "preview" shows it.</summary>
    private static readonly LumenNativeSurfaceKey DonSurface = new("don:0");

    private static readonly string[] PartLabels = [T("don.part.kigurumi"), T("don.part.head"), T("don.part.body"), T("don.part.make"), T("don.part.puchi"), T("don.part.colours")];
    private static readonly string[] SlotLabels = [T("don.slot.face"), T("don.slot.body"), T("don.slot.limb")];

    private Task<DonRoomState>? _loading;
    private CostumeEditor? _editor;
    private ScoreProfile? _player;
    private (string Part, int Index)? _pressed;
    private (int First, int Count) _window;
    private (int First, int Count, int Part)? _filled;
    private DonPreset? _dressed;
    private DonColors? _coloured;
    private DonPartIcons? _icons;
    private LumenPlayer[] _asking = [];
    private int _revision;
    private float _turn;
    private string _shown = "";

    private string? donRoot => Shell.DonRenderer?.AssetRoot ?? Shell.Options.DonRoot;

    /// <summary>The player the room is for: exactly one in, signed in to a server.</summary>
    private ScoreProfile? signedIn() =>
        Shell.Players.JoinedSides.ToArray() is [var side] && TaikoGuest.Profiles[side] is { Token: not null } profile ? profile : null;

    /// <summary>Whether the room can open: the skin has its screen, one player signed in, a server.</summary>
    public bool Available => Shell.Screens is Waddamburo.Skins.Green.GreenScreens && Shell.DonRenderer is not null
        && signedIn() is not null && Online.UpdateGate.Server(Shell.Arcade) is not null;

    /// <summary>Make and puchi pictures (native surfaces "don-part:...").</summary>
    public RenderTextureId? Resolve(LumenNativeSurfaceKey key) => key.Value.StartsWith("don-part:", StringComparison.Ordinal)
        ? (_icons ??= new DonPartIcons(Shell.Application, () => donRoot)).Resolve(key) : null;

    public override ScreenKind ScreenFor(SceneId scene) => ScreenKind.Online;

    public override void Prepare(SceneId scene, LumenPlayer movie)
    {
        movie.SetNativeFill("preview", DonSurface);
        publish(movie);
    }

    public override void Enter(SceneId scene)
    {
        (_editor, _dressed, _coloured, _filled, _pressed, _asking, _window) = (null, null, null, null, null, [], default);
        _player = signedIn();
        if (_player is not null && Online.UpdateGate.Server(Shell.Arcade) is { } server)
        {
            var client = new DonRoomClient(ScoreClient.CreateHttp(server, Shell.Arcade.ServerInsecure, _player.Token));
            _loading = Task.Run(() => client.GetAsync(Language == "ja"));
        }
        else
            _loading = Task.FromException<DonRoomState>(new InvalidOperationException("not signed in"));
        Shell.DonRenderer?.SetCameraLayout(Slot, DonCameraLayout.Room);
        _turn = 0;
    }

    // The way out saves a changed set, in the background (the server tells the player's games to read the profile again).
    public override void Exit(SceneId scene)
    {
        if (_editor is { Dirty: true } editor && Online.UpdateGate.Server(Shell.Arcade) is { } server && _player?.Token is { } token)
        {
            var client = new DonRoomClient(ScoreClient.CreateHttp(server, Shell.Arcade.ServerInsecure, token));
            _ = Task.Run(() => client.SaveAsync(editor.ActivePreset, editor.Presets, editor.Colors)).ContinueWith(task =>
            {
                if (!task.IsCompletedSuccessfully || !task.Result)
                    Shell.Sync.Notices.AddLocal(T("don.save_failed"), NoticeSeverity.Warning);
            }, TaskScheduler.Default);
        }
        _editor = null;
        Shell.DonRenderer?.SetModelRotation(Slot, 0, 0, 0);
    }

    /// <summary>Back to the online lobby (Escape, B, the close button).</summary>
    public string? Back()
    {
        if (Shell.Reload.Busy || Shell.Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        Shell.Reload.Start(static () => { }, FlowScenes.Online, Shell.Screens.Fade);
        return null;
    }

    public override void Advance(LumenInputSnapshot input)
    {
        if (_editor is null && _loading is { IsCompletedSuccessfully: true } loaded)
            _editor = new CostumeEditor(loaded.Result, Sync.AssetBridge.Parts(donRoot) is var parts
                ? new Dictionary<string, int[]>(parts) { ["make"] = parts.GetValueOrDefault("face", []) } : []);
        var movies = Shell.Active.Player.Layers.Select(static layer => layer.Player).ToArray();
        if (!movies.SequenceEqual(_asking))
        {
            requests().Install(movies);
            _asking = movies;
        }
        foreach (var movie in movies)
            if (movie.UsesProvider)
            {
                publish(movie);
                fillArt(movie);
            }
        dress();
        base.Advance(input); // the movies, and Don-chan
    }

    public override void Tick(FlowInput input)
    {
        var pressed = _pressed;
        _pressed = null;
        if (pressed is ("close", _))
        {
            Back();
            return;
        }
        if (_editor is not { } editor)
            return;
        var keys = input.Keys;
        var columns = editor.Category == CostumeEditor.ColoursTab ? PaletteColumns : Columns;
        if (pressed is ("tab", var tab))
            editor.PickPart(tab);
        else if (pressed is ("slot", var slot))
            editor.PickSlot(slot);
        else if (pressed is ("preset", var preset))
            sound(editor.PickPreset(preset));
        else if (presetKey(keys, editor.Presets.Count) is { } keyed)
            sound(editor.PickPreset(keyed));
        else if (pressed is ("item", var item))
            sound(editor.Choose(item));
        // The menus' keys are drum hits too (GameShell.menuKeys: arrows rims, Enter a face), and every hit already
        // sounds as the drum's (menuDrumHits): no sound of our own here. The arrows move in two directions; a drum
        // alone steps through the items, a rim each way (left from the first item goes up to the tabs), a face wears.
        else if (keys.IsDown(SdlKeyboardKey.Enter))
            editor.Choose();
        else if ((keys.IsDown(SdlKeyboardKey.Right) ? 1 : 0) - (keys.IsDown(SdlKeyboardKey.Left) ? 1 : 0) is var dx
            && (keys.IsDown(SdlKeyboardKey.Down) ? 1 : 0) - (keys.IsDown(SdlKeyboardKey.Up) ? 1 : 0) is var dy && (dx != 0 || dy != 0))
            editor.Move(dx, dy, columns);
        else if (drum(keys) is { } hit)
        {
            if (hit == 0)
                editor.Choose();
            else if (hit < 0 && !editor.OnTabs && !editor.OnSlots && editor.Cursor == 0)
                editor.Move(0, -1, columns);
            else
                editor.Move(hit, 0, columns);
        }
    }

    // The number keys pick a set (1 the first).
    private static int? presetKey(SdlKeyboardSnapshot keys, int count)
    {
        for (var index = 0; index < count && index < 9; index++)
            if (keys.IsDown(SdlKeyboardKey.Digit1 + index))
                return index;
        return null;
    }

    // A drum's hit this tick, either drum: -1 the left rim, 1 the right rim, 0 a face.
    private static int? drum(SdlKeyboardSnapshot keys)
    {
        for (var pad = 0; pad < SdlInputBindings.Pads.Length; pad++)
            if (keys.IsDown(SdlInputBindings.Pads[pad]))
                return (pad % 4) switch { 0 => -1, 3 => 1, _ => 0 };
        return null;
    }

    private void sound(bool taken) => play(taken ? "ui.don" : "ui.ka");

    private void play(string sound) => Shell.Sounds?.Play(new SoundRequest(sound, 0), trace: false);

    private WdRequests requests() => new WdRequests("don")
        .Handle("don.press", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } part, ..] || part.AsString() is not ("close" or "tab" or "item" or "slot" or "preset"))
                return "don.press takes close, tab, item, slot or preset (and an index)";
            _pressed = (part.AsString(), arguments is [_, { Kind: LumenHostValueKind.Number } index] ? (int)index.AsNumber() : 0);
            return null;
        })
        .Handle("don.window", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } first, { Kind: LumenHostValueKind.Number } count] || count.AsNumber() is < 0 or > 64)
                return "don.window takes the first item shown and how many cards show (up to 64)";
            _window = ((int)first.AsNumber(), (int)count.AsNumber());
            return null;
        })
        .Handle("don.turn", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } degrees] || !double.IsFinite(degrees.AsNumber()))
                return "don.turn takes Don-chan's turn in degrees";
            _turn = (float)degrees.AsNumber();
            Shell.DonRenderer?.SetModelRotation(Slot, _turn, 0, 0);
            return null;
        })
        .Handle("don.drawn", _ => null); // a screen of its own: nothing waits for the drawing

    // What shows, published when it changed (don.revision bumped with it).
    private void publish(LumenPlayer movie)
    {
        var editor = _editor;
        var message = editor is not null ? null : _loading is { IsFaulted: true } ? T("don.offline") : T("don.loading");
        var part = editor?.Category ?? 0;
        var items = editor is null ? [] : editor.Items(part).Select(id => (Name: editor.Name(part, id), State: editor.State(part, id) switch
        {
            CostumeItemState.Worn => "worn",
            CostumeItemState.Locked => "locked",
            _ => "owned",
        })).ToArray();
        (string Key, string Text)[] hints = [("↑↓←→", T("don.hint.move")), ("Enter / A", T("don.hint.wear")),
            ("1 2 3", T("don.hint.preset")), ("Esc / B", T("don.hint.back"))];
        var colours = part == CostumeEditor.ColoursTab;
        var palette = _loading is { IsCompletedSuccessfully: true } loaded ? loaded.Result.Palette : [];
        string hex(int index) => index >= 0 && index < palette.Count ? palette[index] : "#ffffff";
        var shown = $"{message}|{part}|{editor?.OnTabs}|{editor?.OnSlots}|{editor?.ColourSlot}|{editor?.Colors}|{editor?.ActivePreset}|{editor?.Cursor}|{items.Length}|{_player?.Title}|{string.Join('|', items.Select(static item => item.State))}";
        if (shown != _shown)
            (_shown, _revision) = (shown, _revision + 1);
        movie.Publish("don.revision", LumenHostValue.FromNumber(_revision));
        movie.Publish("don.title", LumenHostValue.FromString(T("don.title")));
        movie.Publish("don.message", message is null ? LumenHostValue.Undefined : LumenHostValue.FromString(message));
        movie.Publish("don.playerName", LumenHostValue.FromString(_player?.DisplayName ?? ""));
        movie.Publish("don.playerTitle", LumenHostValue.FromString(_player?.Title ?? ""));
        movie.Publish("don.partCount", LumenHostValue.FromNumber(PartLabels.Length));
        for (var index = 0; index < PartLabels.Length; index++)
            movie.PublishItem("don.partName", index, LumenHostValue.FromString(PartLabels[index]));
        movie.Publish("don.part", LumenHostValue.FromNumber(part));
        movie.Publish("don.onTabs", LumenHostValue.FromBoolean(editor?.OnTabs ?? false));
        movie.Publish("don.cursor", LumenHostValue.FromNumber(editor?.Cursor ?? 0));
        movie.Publish("don.itemCount", LumenHostValue.FromNumber(items.Length));
        for (var index = 0; index < items.Length; index++)
        {
            movie.PublishItem("don.itemName", index, LumenHostValue.FromString(items[index].Name));
            movie.PublishItem("don.itemState", index, LumenHostValue.FromString(items[index].State));
        }
        movie.Publish("don.colours", LumenHostValue.FromBoolean(colours));
        if (colours)
            for (var index = 0; index < items.Length; index++)
                movie.PublishItem("don.itemColour", index, LumenHostValue.FromString(hex(index)));
        movie.Publish("don.onSlots", LumenHostValue.FromBoolean(editor?.OnSlots ?? false));
        movie.Publish("don.slot", LumenHostValue.FromNumber(editor?.ColourSlot ?? 0));
        movie.Publish("don.slotCount", LumenHostValue.FromNumber(SlotLabels.Length));
        for (var index = 0; index < SlotLabels.Length; index++)
        {
            movie.PublishItem("don.slotName", index, LumenHostValue.FromString(SlotLabels[index]));
            movie.PublishItem("don.slotColour", index, LumenHostValue.FromString(hex(editor?.ColourOf(index) ?? -1)));
        }
        movie.Publish("don.presetCount", LumenHostValue.FromNumber(editor?.Presets.Count ?? 0));
        movie.Publish("don.preset", LumenHostValue.FromNumber(editor?.ActivePreset ?? 0));
        movie.Publish("don.hintCount", LumenHostValue.FromNumber(hints.Length));
        for (var index = 0; index < hints.Length; index++)
        {
            movie.PublishItem("don.hintKey", index, LumenHostValue.FromString(hints[index].Key));
            movie.PublishItem("don.hintText", index, LumenHostValue.FromString(hints[index].Text));
        }
    }

    // The cards' pictures, when the movie's window or the part changed: Green's icons for kigurumi, heads and bodies,
    // pictures drawn from don3d for make and puchi.
    private void fillArt(LumenPlayer movie)
    {
        var (first, count) = _window;
        if (_editor is not { } editor || _filled == (first, count, editor.Category))
            return;
        var part = editor.Category;
        _filled = (first, count, part);
        var items = editor.Items(part);
        for (var card = 0; card < count; card++)
        {
            var id = part == CostumeEditor.ColoursTab || first + card >= items.Count ? -1 : items[first + card];
            LumenNativeSurfaceKey? art = id < 0 ? null
                : part <= 2 ? (part > 0 || id > 0) && id < Shell.Art.CostumeCount(part) ? CostumeIconTextures.Centred(part, id) : null
                : id > 0 ? DonPartIcons.Key(part == 3 ? "make" : "puchi", id) : null;
            if (art is { } surface)
                movie.SetNativeFill($"c{card}/art", surface);
            else
                movie.RemoveNativeFill($"c{card}/art");
        }
    }

    // Don-chan in the worn set, in the player's colours, dancing his song select loop.
    private void dress()
    {
        if (Shell.DonRenderer is not { } renderer || _editor is not { } editor || editor.Worn == _dressed && editor.Colors == _coloured)
            return;
        var worn = editor.Worn;
        renderer.SetCostume(Slot, worn.Kigurumi > 0 ? worn.Kigurumi : null, worn.Head, worn.Body, worn.Make);
        renderer.SetAccessory(Slot, worn.Puchi);
        var palette = _loading!.Result.Palette;
        uint? colour(int index) => index >= 0 && index < palette.Count && palette[index] is ['#', .. var hex]
            && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value) ? value : null;
        var colors = editor.Colors;
        renderer.SetColors(Slot, (colour(colors.Face), colour(colors.Body), colour(colors.Limb)) is ({ } face, { } body, { } limb)
            ? (face, body, limb) : null);
        if (_dressed is null)
        {
            renderer.SetMotion(Slot, null, "don_select_loop");
            renderer.SetModelRotation(Slot, _turn, 0, 0);
        }
        (_dressed, _coloured) = (worn, colors);
    }
}
