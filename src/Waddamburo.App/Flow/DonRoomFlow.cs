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
using Waddamburo.Skins.Green.Art;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Flow;

/// <summary>
/// TaikOnline's screen (the online lobby's TaikOnline button, one player signed in to TaikOnline), in sections: the
/// Don-chan room's costume editor, and the profile picture. Each keeps a <see cref="CostumeEditor"/>; this takes the
/// input (arrows or D-pad, Enter or A, the pointer through the movie; Escape or B goes back to the lobby) and owns
/// Don-chan while it is up: slot 0 for the costumes (the room camera, dressed in the worn set), the preview slot for the
/// picture (drawn on screen as it will be saved, any parts). The skin's movie draws the page (scope don). The worn
/// sets are saved to TaikOnline on the way out; the picture when the player saves it.
/// </summary>
internal sealed partial class DonRoomFlow(GameShell shell) : FlowScene(shell)
{
    // The movie's grid width: the arrows move by whole rows. ponytail: Green's 5; a skin could say its own.
    private const int Columns = 5;
    private const int PaletteColumns = 13;
    private const int Slot = 0;
    private const int PictureSlot = SdlDonRenderer.PreviewSlot;
    private const int CostumeSection = 0, PictureSection = 1;
    private const string IdleMotion = "don_select_loop";

    /// <summary>Don-chan's surface: the movie's fill slot "preview" shows it (the picture's: the preview slot's).</summary>
    private static readonly LumenNativeSurfaceKey DonSurface = new("don:0"), PictureSurface = new("don-room:picture");

    private static readonly string[] PartLabels = [T("don.part.kigurumi"), T("don.part.head"), T("don.part.body"), T("don.part.make"), T("don.part.puchi"), T("don.part.colours"), T("don.part.pose")];
    private static readonly string[] SlotLabels = [T("don.slot.face"), T("don.slot.body"), T("don.slot.limb")];
    private static readonly string[] SectionLabels = [T("don.section.costume"), T("don.section.picture"), T("don.section.katsu"), T("don.section.event"), T("don.section.titles")];

    private Task<DonRoomState>? _loading;
    private CostumeEditor? _costumes, _picture;
    private int _section;
    private string[] _motions = [];
    private int _motion; // the picture's: an index into _motions
    private (float X, float Y, float Scale) _puchi = (0, 0, 1); // the picture's puchi, moved and sized
    private int _puchiFrame; // the picture's puchi: which of its two pictures
    private bool _locked; // the pose tab: a row taken by a face, its value changed by the rims
    private double? _hold; // the picture's motion frozen at this point (0-1); null: playing
    private int? _expression; // the picture's face frame; null: the motion's
    private float _yaw, _pitch;
    private object? _posed; // the picture's look last given the renderer
    private bool _saving;
    private LumenNativeSurfaceKey? _fill;
    private bool _fillSet;
    private ScoreProfile? _player;
    private (string Part, int Index)? _pressed;
    private (int First, int Count) _window;
    private (int First, int Count, int Part, int Section)? _filled;
    private DonPreset? _dressed;
    private DonColors? _coloured;
    private DonPartIcons? _icons;
    private LumenPlayer[] _asking = [];
    private int _revision;
    private float _turn;
    private string _shown = "";

    private string? donRoot => Shell.DonRenderer?.AssetRoot ?? Shell.Options.DonRoot;

    private CostumeEditor? _editor => _section == PictureSection ? _picture : _costumes;

    /// <summary>The player the room is for: exactly one in, signed in to a server.</summary>
    private ScoreProfile? signedIn() =>
        Shell.Players.JoinedSides.ToArray() is [var side] && TaikoGuest.Profiles[side] is { Token: not null } profile ? profile : null;

    /// <summary>Whether the room can open: the skin has its screen, one player signed in, a server.</summary>
    public bool Available => Shell.Screens is Waddamburo.Skins.Green.GreenScreens && Shell.DonRenderer is not null
        && signedIn() is not null && Online.UpdateGate.Server(Shell.Arcade) is not null;

    /// <summary>Make and puchi pictures (native surfaces "don-part:...").</summary>
    public RenderTextureId? Resolve(LumenNativeSurfaceKey key) => key == PictureSurface ? Shell.DonRenderer?.GetTexture(PictureSlot)
        : key.Value.StartsWith("don-part:", StringComparison.Ordinal) ? (_icons ??= new DonPartIcons(Shell.Application, () => donRoot)).Resolve(key) : null;

    public override ScreenKind ScreenFor(SceneId scene) => ScreenKind.Online;

    public override void Prepare(SceneId scene, LumenPlayer movie)
    {
        movie.SetNativeFill("preview", DonSurface);
        (_fill, _fillSet) = (DonSurface, true);
        publish(movie);
    }

    public override void Enter(SceneId scene)
    {
        (_costumes, _picture, _dressed, _coloured, _filled, _pressed, _asking, _window) = (null, null, null, null, null, null, [], default);
        (_section, _posed, _saving, _hold, _expression, _yaw, _pitch, _motion, _puchi) = (CostumeSection, null, false, null, null, 0, 0, 0, (0, 0, 1));
        _puchiFrame = 0;
        // The Don's own motions (not the bind pose), named for the pose tab.
        _motions = donRoot is { } root && Directory.Exists(Path.Combine(root, "ani"))
            ? [.. Directory.EnumerateFiles(Path.Combine(root, "ani"), "don_*.bin").Select(static file => Path.GetFileNameWithoutExtension(file))
                .Where(static name => name != "don_bind").Order(StringComparer.Ordinal)]
            : [IdleMotion];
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
        loadShops();
    }

    // The way out saves a changed set, in the background (the server tells the player's games to read the profile again).
    public override void Exit(SceneId scene)
    {
        if (_costumes is { Dirty: true } editor && Online.UpdateGate.Server(Shell.Arcade) is { } server && _player?.Token is { } token)
        {
            var client = new DonRoomClient(ScoreClient.CreateHttp(server, Shell.Arcade.ServerInsecure, token));
            _ = Task.Run(() => client.SaveAsync(editor.ActivePreset, editor.Presets, editor.Colors)).ContinueWith(task =>
            {
                if (!task.IsCompletedSuccessfully || !task.Result)
                    Shell.Sync.Notices.AddLocal(T("don.save_failed"), NoticeSeverity.Warning);
            }, TaskScheduler.Default);
        }
        (_costumes, _picture) = (null, null);
        previewSong(null);
        if (Shell.DonRenderer is { } renderer)
        {
            renderer.SetModelRotation(Slot, 0, 0, 0);
            // The preview slot as TaikOnline's bridge expects it: off screen, playing, no turn.
            renderer.PreviewShown = false;
            renderer.HoldPreview(null);
            renderer.PreviewExpression = null;
            renderer.SetModelRotation(PictureSlot, 0, 0, 0);
        }
    }

    /// <summary>Back to the online lobby (Escape, B, the close button).</summary>
    public string? Back()
    {
        if (shopBack())
            return null;
        if (Shell.Reload.Busy || Shell.Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        Shell.Reload.Start(static () => { }, FlowScenes.Online, Shell.Screens.Fade);
        return null;
    }

    public override void Advance(LumenInputSnapshot input)
    {
        if (_costumes is null && _loading is { IsCompletedSuccessfully: true } loaded)
            start(loaded.Result);
        while (_answers.TryDequeue(out var answer))
            answer();
        startShops();
        var movies = Shell.Active.Player.Layers.Select(static layer => layer.Player).ToArray();
        if (!movies.SequenceEqual(_asking))
        {
            requests().Install(movies);
            _asking = movies;
        }
        // The left panel: Don-chan, the picture, or a shop's good under the cursor.
        var fill = _section == PictureSection ? PictureSurface
            : !shopShown || _section == TitleSection || tryOn(_shop?.Current) is not null ? DonSurface : goodArt(_shop?.Current);
        previewSong(_shop?.Current);
        foreach (var movie in movies)
            if (movie.UsesProvider)
            {
                if (fill != _fill || !_fillSet)
                {
                    if (fill is { } surface)
                        movie.SetNativeFill("preview", surface);
                    else
                        movie.RemoveNativeFill("preview");
                }
                publish(movie);
                if (shopShown)
                    fillShopArt(movie);
                else
                    fillArt(movie);
            }
        (_fill, _fillSet) = (fill, true);
        dress();
        pose();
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
        var keys = input.Keys;
        if (pressed is ("section", var section))
        {
            showSection(section);
            return;
        }
        if ((keys.IsDown(SdlKeyboardKey.Q) || keys.IsDown(SdlKeyboardKey.E)) && _shop?.Asking is null)
        {
            showSection((_section + (keys.IsDown(SdlKeyboardKey.Q) ? SectionLabels.Length - 1 : 1)) % SectionLabels.Length);
            return;
        }
        if (shopShown)
        {
            shopTick(pressed, keys);
            return;
        }
        if (_editor is not { } editor)
            return;
        if (_section == PictureSection && (pressed is ("save", _) || keys.IsDown(SdlKeyboardKey.S)))
        {
            savePicture();
            return;
        }
        var settings = _section == PictureSection && editor.Category == CostumeEditor.PoseTab;
        if (!settings || editor.OnTabs)
            _locked = false;
        if (settings && settingKeys(pressed, keys, editor))
            return;
        var columns = editor.Category == CostumeEditor.ColoursTab ? PaletteColumns : settings ? 1 : Columns;
        if (pressed is ("tab", var tab))
            editor.PickPart(tab);
        else if (pressed is ("slot", var slot))
            editor.PickSlot(slot);
        else if (pressed is ("preset", var preset))
            sound(editor.PickPreset(preset));
        else if (_section == CostumeSection && presetKey(keys, editor.Presets.Count) is { } keyed)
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

    private void showSection(int section)
    {
        if (section < 0 || section >= SectionLabels.Length || section == _section)
            return;
        _section = section;
        if (Shell.DonRenderer is { } renderer)
            renderer.PreviewShown = section == PictureSection;
        play("ui.don");
    }

    // The pose tab's rows, as the game's settings: a face (Enter) locks onto the row, then the rims (left, right) change
    // its value and a face lets go; unlocked, the rims move between rows. The pointer's < > change a row at once.
    private bool settingKeys((string Part, int Index)? pressed, SdlKeyboardSnapshot keys, CostumeEditor editor)
    {
        if (pressed is ("less" or "more", var index))
        {
            editor.Choose(index);
            _locked = false;
            adjust(index, pressed.Value.Part == "more" ? 1 : -1);
            return true;
        }
        if (pressed is not null || editor.OnTabs)
            return false;
        if (keys.IsDown(SdlKeyboardKey.Enter) || drum(keys) == 0)
        {
            _locked = !_locked;
            return true;
        }
        if (!_locked)
            return false;
        var step = (keys.IsDown(SdlKeyboardKey.Right) ? 1 : 0) - (keys.IsDown(SdlKeyboardKey.Left) ? 1 : 0);
        if (step == 0 && !keys.IsDown(SdlKeyboardKey.Up) && !keys.IsDown(SdlKeyboardKey.Down))
            step = drum(keys) ?? 0;
        if (step != 0)
            adjust(editor.Cursor, step);
        return true; // locked: up and down stay on the row
    }

    // A pose row's value, a step either way.
    private void adjust(int row, int step)
    {
        var renderer = Shell.DonRenderer;
        switch (row)
        {
            case 0:
                (_motion, _hold) = ((_motion + step + _motions.Length) % _motions.Length, null);
                break;
            case 1:
                _hold = _hold is null ? renderer?.PreviewPosition ?? 0 : null;
                break;
            case 2: // a frame at 60 a second, pausing it first
                _hold = Math.Clamp((_hold ?? renderer?.PreviewPosition ?? 0) + step / 60.0, 0, 1);
                break;
            case 3: // Auto (the motion's), then the face atlas' 12 frames
                _expression = ((_expression ?? -1) + 1 + step + 13) % 13 - 1 is var next && next < 0 ? null : next;
                break;
            case 4: // 5 degrees a step, either way round
                _yaw = (float)Math.IEEERemainder(_yaw + step * 5, 360);
                break;
            case 5:
                _pitch = Math.Clamp(_pitch + step * 5, -60, 60);
                break;
            case 6:
                _puchi.X = Math.Clamp(_puchi.X + step, -30, 30);
                break;
            case 7:
                _puchi.Y = Math.Clamp(_puchi.Y + step, -30, 30);
                break;
            case 8:
                _puchi.Scale = MathF.Round(Math.Clamp(_puchi.Scale + step * 0.1f, 0.5f, 2), 1);
                break;
            case 9:
                _puchiFrame = 1 - _puchiFrame;
                break;
        }
    }

    // The pose rows' labels and values.
    private (string Label, string Value)[] poseRows()
    {
        var motion = _motion < _motions.Length ? _motions[_motion]["don_".Length..].Replace('_', ' ') : "";
        var frames = Shell.DonRenderer?.PreviewPosition is { } at ? (int)Math.Round((_hold ?? at) * 100) : 0;
        return
        [
            (T("don.pose.motion"), motion),
            (T("don.pose.play"), T(_hold is null ? "don.pose.playing" : "don.pose.paused")),
            (T("don.pose.frame"), _hold is null ? "-" : $"{frames}%"),
            (T("don.pose.face"), _expression is { } face ? $"{face + 1}" : T("don.face.auto")),
            (T("don.pose.turn"), $"{Math.IEEERemainder(_yaw, 360):0}°"),
            (T("don.pose.tilt"), $"{_pitch:0}°"),
            (T("don.pose.puchi_x"), $"{_puchi.X:0}"),
            (T("don.pose.puchi_y"), $"{_puchi.Y:0}"),
            (T("don.pose.puchi_size"), $"{_puchi.Scale:0.0}x"),
            (T("don.pose.puchi_frame"), $"{_puchiFrame + 1}"),
        ];
    }

    // The editors, once TaikOnline answered: the costumes as they are worn, the picture as it was last made (else as the
    // worn set looks).
    private void start(DonRoomState state)
    {
        var available = Sync.AssetBridge.Parts(donRoot) is var parts
            ? new Dictionary<string, int[]>(parts) { ["make"] = parts.GetValueOrDefault("face", []) } : [];
        _costumes = new CostumeEditor(state, available);
        var worn = _costumes.Worn;
        var made = state.Avatar is { Colors: not null } avatar ? avatar : null;
        var look = made is null ? worn : new DonPreset(made.Kigurumi, made.Head, made.Body, made.Make, made.Puchi);
        _picture = new CostumeEditor(state with { ActivePreset = 0, Presets = [look], Colors = made?.Colors ?? state.Colors, Locked = [], DanCostumeLocked = false },
            available, picture: true);
        _motion = Math.Max(0, Array.IndexOf(_motions, made?.Motion ?? IdleMotion));
        if (made is not null)
            (_hold, _expression, _yaw, _pitch, _puchi) = (made.Position, made.Expression, (float)made.Yaw, (float)made.Pitch,
                ((float)made.PuchiX, (float)made.PuchiY, (float)made.PuchiScale));
        if (made is not null)
            _puchiFrame = Math.Clamp(made.PuchiFrame, 0, 1);
    }

    // The picture as the editor has it, given the preview slot when it changed.
    private void pose()
    {
        if (Shell.DonRenderer is not { } renderer || _picture is not { } picture || _section != PictureSection)
            return;
        var look = (picture.Worn, picture.Colors, _motion, _hold, _expression, _yaw, _pitch, _puchi, _puchiFrame);
        if (Equals(look, _posed))
            return;
        var last = _posed as (DonPreset, DonColors, int, double?, int?, float, float, (float, float, float), int)?;
        var worn = picture.Worn;
        renderer.SetCostume(PictureSlot, worn.Kigurumi > 0 ? worn.Kigurumi : null, worn.Head, worn.Body, worn.Make, paintOverWhole: true);
        renderer.SetAccessory(PictureSlot, worn.Puchi);
        renderer.SetColors(PictureSlot, colours(picture.Colors));
        if (last?.Item3 != _motion && _motion < _motions.Length)
            try
            {
                renderer.SetMotion(PictureSlot, null, _motions[_motion]);
            }
            catch (Exception exception) when (exception is FileNotFoundException or InvalidDataException or ArgumentException)
            {
            }
        renderer.HoldPreview(_hold);
        renderer.PreviewExpression = _expression;
        renderer.PreviewPuchi = _puchi;
        renderer.PreviewPuchiFrame = _puchiFrame;
        renderer.SetModelRotation(PictureSlot, _yaw, _pitch, 0);
        renderer.PreviewShown = true;
        _posed = look;
    }

    // Saves the picture: the preview's next frame, to TaikOnline with what it was made of.
    private void savePicture()
    {
        if (_saving || Shell.DonRenderer is not { } renderer || _picture is not { } picture || _player?.Token is not { } token
            || Online.UpdateGate.Server(Shell.Arcade) is not { } server)
            return;
        _saving = true;
        var worn = picture.Worn;
        var avatar = new DonAvatar(null, worn.Kigurumi, worn.Head, worn.Body, worn.Make, worn.Puchi, picture.Colors,
            _motion < _motions.Length ? _motions[_motion] : null, _hold ?? renderer.PreviewPosition, _expression,
            Math.IEEERemainder(_yaw, 360), Math.Clamp(_pitch, -60, 60), PuchiX: _puchi.X, PuchiY: _puchi.Y, PuchiScale: _puchi.Scale, PuchiFrame: _puchiFrame);
        var client = new DonRoomClient(ScoreClient.CreateHttp(server, Shell.Arcade.ServerInsecure, token));
        renderer.CapturePreview((rgba, width, height) => _ = Task.Run(async () =>
        {
            var saved = false;
            try
            {
                using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul));
                System.Runtime.InteropServices.Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
                using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                saved = await client.SaveAvatarAsync(avatar with { Image = "data:image/png;base64," + Convert.ToBase64String(png.ToArray()) }).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
            }
            Shell.Sync.Notices.AddLocal(T(saved ? "don.picture_saved" : "don.picture_failed"), saved ? NoticeSeverity.Info : NoticeSeverity.Warning);
            _saving = false;
        }));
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
            if (arguments is not [{ Kind: LumenHostValueKind.Text } part, ..]
                || part.AsString() is not ("close" or "tab" or "item" or "slot" or "preset" or "section" or "less" or "more" or "save" or "buy" or "answer"))
                return "don.press takes close, tab, item, slot, preset, section, less, more, save, buy or answer (and an index)";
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
            if (arguments is not [{ Kind: LumenHostValueKind.Number } across, ..] || !double.IsFinite(across.AsNumber())
                || arguments is [_, var down, ..] && (down.Kind != LumenHostValueKind.Number || !double.IsFinite(down.AsNumber())))
                return "don.turn takes how far to turn Don-chan, and to tilt him, in degrees";
            var tilt = arguments is [_, var by, ..] ? (float)by.AsNumber() : 0;
            if (_section == PictureSection)
                (_yaw, _pitch) = ((_yaw + (float)across.AsNumber()) % 360, Math.Clamp(_pitch + tilt, -60, 60));
            else
            {
                _turn = (_turn + (float)across.AsNumber()) % 360;
                Shell.DonRenderer?.SetModelRotation(Slot, _turn, 0, 0);
            }
            return null;
        })
        .Handle("don.puchi", arguments =>
        {
            // A drag of the picture's puchi: how far, in shares of the picture's width and height (it is square).
            if (arguments is not [{ Kind: LumenHostValueKind.Number } across, { Kind: LumenHostValueKind.Number } down]
                || !double.IsFinite(across.AsNumber()) || !double.IsFinite(down.AsNumber()))
                return "don.puchi takes how far the puchi moved, across and down, in shares of the picture";
            if (_section == PictureSection && Shell.DonRenderer?.PreviewPuchiArea.UnitsPerShare is > 0 and var units)
            {
                _puchi.X = Math.Clamp(_puchi.X + (float)across.AsNumber() * units, -30, 30);
                _puchi.Y = Math.Clamp(_puchi.Y - (float)down.AsNumber() * units, -30, 30);
            }
            return null;
        })
        .Handle("don.drawn", _ => null); // a screen of its own: nothing waits for the drawing

    // What shows, published when it changed (don.revision bumped with it).
    private void publish(LumenPlayer movie)
    {
        if (shopShown)
        {
            publishShop(movie, _shop is not null ? null : shopLoading is { IsFaulted: true } ? T("don.offline") : T("don.loading"));
            return;
        }
        var editor = _editor;
        var message = editor is not null ? null : _loading is { IsFaulted: true } ? T("don.offline") : T("don.loading");
        var part = editor?.Category ?? 0;
        var items = editor is null ? [] : editor.Items(part).Select(id => (Name: editor.Name(part, id), State: editor.State(part, id) switch
        {
            CostumeItemState.Worn => "worn",
            CostumeItemState.Locked => "locked",
            _ => "owned",
        })).ToArray();
        var picture = _section == PictureSection;
        (string Key, string Text)[] hints = picture
            ? [("↑↓←→", T("don.hint.move")), ("Enter / A", T("don.hint.choose")), ("S", T("don.hint.save")),
                ("Q E", T("don.hint.section")), ("Esc / B", T("don.hint.back"))]
            : [("↑↓←→", T("don.hint.move")), ("Enter / A", T("don.hint.wear")), ("1 2 3", T("don.hint.preset")),
                ("Q E", T("don.hint.section")), ("Esc / B", T("don.hint.back"))];
        var colours = part == CostumeEditor.ColoursTab;
        var settings = picture && part == CostumeEditor.PoseTab;
        var rows = settings ? poseRows() : [];
        var palette = _loading is { IsCompletedSuccessfully: true } loaded ? loaded.Result.Palette : [];
        string hex(int index) => index >= 0 && index < palette.Count ? palette[index] : "#ffffff";
        var shown = $"{message}|{_section}|{string.Join('/', rows)}|{_locked}|{_saving}|{part}|{editor?.OnTabs}|{editor?.OnSlots}|{editor?.ColourSlot}|{editor?.Colors}|{editor?.ActivePreset}|{editor?.Cursor}|{items.Length}|{_player?.Title}|{string.Join('|', items.Select(static item => item.State))}";
        if (shown != _shown)
            (_shown, _revision) = (shown, _revision + 1);
        publishCommon(movie, message, hints);
        movie.Publish("don.shop", LumenHostValue.FromBoolean(false));
        movie.Publish("don.asking", LumenHostValue.FromBoolean(false));
        movie.Publish("don.picture", LumenHostValue.FromBoolean(picture));
        movie.Publish("don.settings", LumenHostValue.FromBoolean(settings));
        movie.Publish("don.locked", LumenHostValue.FromBoolean(settings && _locked));
        var area = picture ? Shell.DonRenderer?.PreviewPuchiArea ?? default : default;
        movie.PublishItem("don.puchiArea", 0, LumenHostValue.FromNumber(area.X));
        movie.PublishItem("don.puchiArea", 1, LumenHostValue.FromNumber(area.Y));
        movie.PublishItem("don.puchiArea", 2, LumenHostValue.FromNumber(area.Width));
        movie.PublishItem("don.puchiArea", 3, LumenHostValue.FromNumber(area.Height));
        for (var index = 0; index < rows.Length; index++)
            movie.PublishItem("don.itemValue", index, LumenHostValue.FromString(rows[index].Value));
        movie.Publish("don.saving", LumenHostValue.FromBoolean(_saving));
        movie.Publish("don.partCount", LumenHostValue.FromNumber(editor?.TabCount ?? CostumeEditor.Parts.Length + 1));
        for (var index = 0; index < PartLabels.Length; index++)
            movie.PublishItem("don.partName", index, LumenHostValue.FromString(PartLabels[index]));
        movie.Publish("don.part", LumenHostValue.FromNumber(part));
        movie.Publish("don.onTabs", LumenHostValue.FromBoolean(editor?.OnTabs ?? false));
        movie.Publish("don.cursor", LumenHostValue.FromNumber(editor?.Cursor ?? 0));
        movie.Publish("don.itemCount", LumenHostValue.FromNumber(items.Length));
        for (var index = 0; index < items.Length; index++)
        {
            movie.PublishItem("don.itemName", index, LumenHostValue.FromString(settings ? rows[index].Label : items[index].Name));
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
        movie.Publish("don.presetCount", LumenHostValue.FromNumber(picture ? 0 : editor?.Presets.Count ?? 0));
        movie.Publish("don.preset", LumenHostValue.FromNumber(editor?.ActivePreset ?? 0));
    }

    // What every section shows: the heading, the sections, the player, the message, the hints.
    private void publishCommon(LumenPlayer movie, string? message, (string Key, string Text)[] hints)
    {
        movie.Publish("don.revision", LumenHostValue.FromNumber(_revision));
        movie.Publish("don.title", LumenHostValue.FromString(T("don.title")));
        movie.Publish("don.message", message is null ? LumenHostValue.Undefined : LumenHostValue.FromString(message));
        movie.Publish("don.playerName", LumenHostValue.FromString(_player?.DisplayName ?? ""));
        movie.Publish("don.playerTitle", LumenHostValue.FromString(_player?.Title ?? ""));
        movie.Publish("don.sectionCount", LumenHostValue.FromNumber(SectionLabels.Length));
        for (var index = 0; index < SectionLabels.Length; index++)
            movie.PublishItem("don.sectionName", index, LumenHostValue.FromString(SectionLabels[index]));
        movie.Publish("don.section", LumenHostValue.FromNumber(_section));
        if (shopShown)
        {
            movie.Publish("don.picture", LumenHostValue.FromBoolean(false));
            movie.Publish("don.settings", LumenHostValue.FromBoolean(false));
            movie.Publish("don.locked", LumenHostValue.FromBoolean(false));
            movie.Publish("don.colours", LumenHostValue.FromBoolean(false));
            movie.Publish("don.onSlots", LumenHostValue.FromBoolean(false));
            movie.Publish("don.presetCount", LumenHostValue.FromNumber(0));
        }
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
        if (_editor is not { } editor || _filled == (first, count, editor.Category, _section))
            return;
        var part = editor.Category;
        _filled = (first, count, part, _section);
        var items = editor.Items(part);
        for (var card = 0; card < count; card++)
        {
            var id = part >= CostumeEditor.ColoursTab || first + card >= items.Count ? -1 : items[first + card];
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
    // In a shop, a costume good on a plain Don-chan in his own colours (tryOn).
    private void dress()
    {
        if (Shell.DonRenderer is not { } renderer || _costumes is not { } editor)
            return;
        var (worn, colors) = tryOn(_shop?.Current) is { } trying && shopShown ? (trying, PlainColours) : (editor.Worn, editor.Colors);
        if (worn == _dressed && colors == _coloured)
            return;
        renderer.SetCostume(Slot, worn.Kigurumi > 0 ? worn.Kigurumi : null, worn.Head, worn.Body, worn.Make);
        renderer.SetAccessory(Slot, worn.Puchi);
        renderer.SetColors(Slot, colours(colors));
        if (_dressed is null)
        {
            renderer.SetMotion(Slot, null, "don_select_loop");
            renderer.SetModelRotation(Slot, _turn, 0, 0);
        }
        (_dressed, _coloured) = (worn, colors);
    }

    // Palette ids as 0xRRGGBB (null: one is not in the palette, Don-chan's own).
    private (uint Face, uint Body, uint Limb)? colours(DonColors colors)
    {
        var palette = _loading!.Result.Palette;
        uint? colour(int index) => index >= 0 && index < palette.Count && palette[index] is ['#', .. var hex]
            && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value) ? value : null;
        return (colour(colors.Face), colour(colors.Body), colour(colors.Limb)) is ({ } face, { } body, { } limb) ? (face, body, limb) : null;
    }
}
