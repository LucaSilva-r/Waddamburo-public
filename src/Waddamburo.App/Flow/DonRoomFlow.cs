using Waddamburo.App.Home;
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
using Waddamburo.Platform.Sdl.Media;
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
internal partial class DonRoomFlow(GameShell shell) : FlowScene(shell)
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
    private bool _saveFocus;
    private int _presetFocus = -1;
    private (string Part, int Index)? _pendingTap;
    private int? _page; // the keys' cursor on the page strip (SectionLabels.Length: the back button); null: below it
    private LumenNativeSurfaceKey? _fill;
    private bool _fillSet;
    private ScoreProfile? _player;
    private AudioPlaybackHandle? _bgm;
    private (string Part, int Index)? _pressed;
    private (int First, int Count) _window;
    private (int First, int Count, int Part, int Section)? _filled;
    private DonPreset? _dressed;
    private DonColors? _coloured;
    private DonPartIcons? _icons;
    private LoadingIcon? _loadingIcon;
    private LumenPlayer[] _asking = [];
    private string? _boardTitle;
    private int _revision;
    private float _turn;
    private string _shown = "";

    private string? donRoot => Shell.DonRenderer?.AssetRoot ?? Shell.Options.DonRoot;

    private CostumeEditor? _editor => _section == PictureSection ? _picture : _costumes;

    /// <summary>The player the room is for: exactly one in, signed in to a server.</summary>
    private ScoreProfile? signedIn() =>
        Shell.Players.JoinedSides.ToArray() is [var side] && TaikoGuest.Profiles[side] is { Token: not null } profile ? profile : null;

    /// <summary>Whether the room can open: the frontend has its screen, one player signed in, a server.</summary>
    public bool Available => Shell.Catalog.Contains(FlowScenes.DonRoom) && Shell.DonRenderer is not null
        && signedIn() is not null && Online.UpdateGate.Server(Shell.Arcade) is not null;

    /// <summary>Make and puchi pictures (native surfaces "don-part:...").</summary>
    public virtual RenderTextureId? Resolve(LumenNativeSurfaceKey key) => key == PictureSurface ? Shell.DonRenderer?.GetTexture(PictureSlot)
        : key.Value.StartsWith("don-part:", StringComparison.Ordinal) ? icons.Resolve(key) : null;

    protected LoadingIcon loadingIcon => _loadingIcon ??= new(Shell.Application);

    protected DonPartIcons icons => _icons ??= new(Shell.Application, loadingIcon, () => donRoot);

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
        _saveFocus = _locked = false;
        _presetFocus = -1;
        _previewPage = -1;
        _puchiFrame = 0;
        _motions = motions(donRoot) is { Length: > 0 } motionNames ? motionNames : [IdleMotion];
        _pendingTap = null;
        _page = CostumeSection; // the keys start at the top
        _player = signedIn();
        if (_player is not null && Online.UpdateGate.Server(Shell.Arcade) is { } server)
        {
            var client = new DonRoomClient(ScoreClient.SharedHttp(server, Shell.Arcade.ServerInsecure, _player.Token));
            _loading = Task.Run(() => client.GetAsync(Language == "ja"));
        }
        else
            _loading = Task.FromException<DonRoomState>(new InvalidOperationException("not signed in"));
        Shell.DonRenderer?.SetCameraLayout(Slot, DonCameraLayout.Room);
        _turn = 0;
        loadShops();
        music(true);
    }

    /// <summary>The Don's own motions (not the bind pose), named for the pose tab.</summary>
    protected virtual string[] motions(string? root) => motionFiles(root, "ani", ".bin");

    protected static string[] motionFiles(string? root, string folder, string extension) =>
        root is not null && Directory.Exists(Path.Combine(root, folder))
            ? [.. Directory.EnumerateFiles(Path.Combine(root, folder), "don_*" + extension).Select(static file => Path.GetFileNameWithoutExtension(file))
                .Where(static name => name != "don_bind").Order(StringComparer.Ordinal)] : [];

    /// <summary>The costume ids the installation has a model for, by part (<see cref="CostumeEditor.Parts"/>).</summary>
    protected virtual IReadOnlyDictionary<string, int[]> parts(string? root)
    {
        var known = Sync.AssetBridge.Parts(root);
        return new Dictionary<string, int[]>(known) { ["make"] = known.GetValueOrDefault("face", []) };
    }

    /// <summary>A costume part's picture (an index into <see cref="CostumeEditor.Parts"/>; id 0 the plain Don-chan).</summary>
    protected virtual LumenNativeSurfaceKey? partPicture(int part, int id) => id == 0 ? CostumeIconTextures.Centred(1, 0)
        : part <= 2 ? id < Shell.Art.CostumeCount(part) ? CostumeIconTextures.Centred(part, id) : null
        : DonPartIcons.Key(CostumeEditor.Parts[part], id);

    /// <summary>The player's name board, with the title being tried (false: not on stage yet).</summary>
    protected virtual bool showBoard(LumenPlayer[] movies, ScoreProfile profile)
    {
        if (movies.FirstOrDefault(static movie => movie.Name == "player_name/player_name.lm") is not { } board)
            return false;
        Waddamburo.Skins.Green.GuestNameBoard.Show(board, Shell.Credit.PlayerSide, profile: profile);
        return true;
    }

    /// <summary>Another costume is about to show: smoke over it (Green's entry movie reads don.puff itself), and its sound.</summary>
    protected virtual void puff(LumenPlayer[] movies) => play("ui.costume");

    // The reward shop's music on loop (the lobby's entry music comes back with the lobby); it gives way to a song preview.
    protected virtual void music(bool on)
    {
        if (on && _bgm is null && Shell.Audio is { } audio && Shell.FindJingle("JINGLE_GOHOBI.nub") is { } jingle)
            _bgm = audio.PlayLoop(jingle, AudioBus.Bgm);
        else if (!on && _bgm is { } playing)
        {
            Shell.Audio?.Mixer.Stop(playing, TimeSpan.FromMilliseconds(20));
            _bgm = null;
        }
    }

    // The way out saves a changed set, in the background (the server tells the player's games to read the profile again).
    public override void Exit(SceneId scene)
    {
        if (_costumes is { Dirty: true } editor && Online.UpdateGate.Server(Shell.Arcade) is { } server && _player?.Token is { } token)
        {
            var client = new DonRoomClient(ScoreClient.SharedHttp(server, Shell.Arcade.ServerInsecure, token));
            _ = Task.Run(() => client.SaveAsync(editor.ActivePreset, editor.Presets, editor.Colors)).ContinueWith(task =>
            {
                if (!task.IsCompletedSuccessfully || !task.Result)
                    Shell.Sync.Notices.AddLocal(T("don.save_failed"), NoticeSeverity.Warning);
            }, TaskScheduler.Default);
            showSaved(editor);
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
        music(false);
    }

    /// <summary>Back to the online lobby (Escape, B, the close button).</summary>
    public string? Leave()
    {
        if (shopBack())
            return null;
        if (Shell.Reload.Busy || Shell.Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        feedback("back");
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
            _boardTitle = null;
            _filled = null;
            _fillSet = false;
        }
        var title = _section == TitleSection && _titles?.Current is { Kind: not "banner" } piece
            ? compose(replaced(piece)) : _player?.Title ?? "";
        if (_boardTitle != title && _player is { } profile && showBoard(movies, profile with { Title = title }))
            _boardTitle = title;
        // The left panel: Don-chan, the picture, or a shop's good under the cursor.
        var fill = _section == PictureSection ? PictureSurface
            : !shopShown || _section == TitleSection || tryOn(_shop?.Current) is not null ? DonSurface : goodArt(_shop?.Current);
        previewSong(_shop?.Current);
        var costume = _section == PictureSection ? (_saveFocus ? _picture?.Worn : _picture?.Preview)
            : _section == CostumeSection ? (_presetFocus >= 0 ? _costumes?.Worn : _costumes?.Preview) : _section == KatsuSection ? tryOn(_shop?.Current) : null;
        var waiting = settle(costume);
        foreach (var movie in movies)
            if (movie.UsesProvider)
            {
                if (movie.Name == "entry/entry.lm")
                {
                    movie.Publish("don.puff", LumenHostValue.FromNumber(_puff));
                    movie.Publish("don.section", LumenHostValue.FromNumber(_section));
                    continue;
                }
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
        if (!waiting)
        {
            dress();
            pose();
        }
        base.Advance(input); // the movies, and Don-chan
    }

    public override void Tick(FlowInput input)
    {
        var pressed = _pressed;
        _pressed = null;
        if (pressed is ("close", _))
        {
            Leave();
            return;
        }
        var keys = input.Keys;
        if (pressed is ("section", var section) && _shop?.Asking is null)
        {
            // Page capsules act at once (don), like every tab: no select-first tap.
            feedback("section");
            _pendingTap = null;
            showSection(section);
            _page = focusTabs() ? null : section;
            return;
        }
        if (pressed is not null)
            _page = null; // the pointer took the cursor somewhere below the strip
        if ((keys.IsDown(SdlKeyboardKey.Q) || keys.IsDown(SdlKeyboardKey.E)) && _shop?.Asking is null)
        {
            feedback("section");
            showSection((_section + (keys.IsDown(SdlKeyboardKey.Q) ? SectionLabels.Length - 1 : 1)) % SectionLabels.Length);
            if (_page is not null)
                _page = _section;
            return;
        }
        if (pressed is null && navigate(keys))
            return;
        if (shopShown)
        {
            shopTick(pressed, keys);
            return;
        }
        if (_editor is not { } editor)
            return;
        var settings = _section == PictureSection && editor.Category == CostumeEditor.PoseTab;
        if (editorInput(pressed, keys, editor, settings))
            return;
        if (!settings || editor.OnTabs)
            _locked = false;
        if (settings && settingKeys(pressed, keys, editor))
            return;
        if (_section == CostumeSection && presetKey(keys, editor.Presets.Count) is { } keyed)
        {
            _pendingTap = null;
            feedback("preset");
            _presetFocus = -1;
            editor.PickPreset(keyed);
        }
        else if (pressed is ("item", var item))
            editor.Choose(item);
        // navigate moved the cursor already. Every key and drum hit sounds as the drum's (menuDrumHits): none of our own here.
        else if (MenuFocus.Picks(keys))
            editor.Choose();
    }

    // The screen's lines, top to bottom (MenuFocus): the page strip (the pages, then the back button), the page's
    // categories, its action row (the sets, or the picture's Save), the colour slots, its grid. One a page has not is empty.
    private const int StripLine = 0, TabLine = 1, ActionLine = 2, SlotLine = 3, GridLine = 4;

    private MenuFocus.Line[] lines()
    {
        MenuFocus.Line strip = new(SectionLabels.Length + 1, _section);
        if (shopShown)
            return _shop is not { } shop ? [strip]
                : [strip, new(shop.Tabs.Count, shop.Category, Keeps: true), default, default,
                    new(shop.Goods.Count, shop.Cursor, _section == TitleSection ? 3 : Columns, Keeps: true)];
        if (_editor is not { } editor)
            return [strip];
        var colours = editor.Category == CostumeEditor.ColoursTab;
        return [strip, new(editor.TabCount, editor.Category, Keeps: true), editor.Picture ? new(1) : new(editor.Presets.Count, editor.ActivePreset),
            colours ? new(SlotLabels.Length, editor.ColourSlot) : default,
            new(editor.Items(editor.Category).Count, editor.Cursor,
                colours ? PaletteColumns : editor.Category == CostumeEditor.PoseTab ? 1 : Columns, Keeps: true)];
    }

    private MenuFocus.Stop focus() => _page is { } page ? new(StripLine, page)
        : _saveFocus ? new(ActionLine, 0)
        : _presetFocus >= 0 ? new(ActionLine, _presetFocus)
        : shopShown ? _shop is not { } shop ? new(StripLine, _section) : shop.OnTabs ? new(TabLine, shop.Category) : new(GridLine, shop.Cursor)
        : _editor is not { } editor ? new(StripLine, _section)
        : editor.OnTabs ? new(TabLine, editor.Category)
        : editor.OnSlots ? new(SlotLine, editor.ColourSlot) : new(GridLine, editor.Cursor);

    private void setFocus(MenuFocus.Stop stop)
    {
        (_page, _saveFocus, _presetFocus, _locked) = (null, false, -1, false);
        switch (stop.Line)
        {
            case StripLine:
                focusTabs();
                _page = stop.Index;
                break;
            case TabLine when shopShown: _shop?.PickTab(stop.Index); break;
            case TabLine: _editor?.PickPart(stop.Index); break;
            case ActionLine:
                focusTabs(); // the worn set shows, not the item the cursor left
                (_saveFocus, _presetFocus) = _editor?.Picture == true ? (true, -1) : (false, stop.Index);
                break;
            case SlotLine: _editor?.PickSlot(stop.Index); break;
            case GridLine when shopShown: _shop?.FocusGood(stop.Index); break;
            case GridLine: _editor?.FocusItem(stop.Index); break;
        }
    }

    // The keys and the drum: steps move the cursor (MenuFocus), the centre presses the strip and the action row. False
    // leaves the press to the page: its tabs, slots and items, a question's answer, a pose row being changed.
    private bool navigate(SdlKeyboardSnapshot keys)
    {
        var picks = MenuFocus.Picks(keys);
        var move = picks ? FocusMove.None : MenuFocus.Read(keys);
        if (!picks && move == FocusMove.None || _buying && _page is null)
            return false;
        _pendingTap = null;
        if (_shop is { Asking: { } asking } asked)
        {
            if (!picks)
                asked.FocusAnswer(MenuFocus.Move([new(2)], new(0, asking.Answer), move).Index);
            return !picks;
        }
        var at = focus();
        if (!picks)
        {
            if (_locked)
                return false;
            if (MenuFocus.Move(lines(), at, move) is var to && to != at)
                setFocus(to);
            return true;
        }
        switch (at.Line)
        {
            case StripLine when at.Index == SectionLabels.Length:
                Leave();
                return true;
            case StripLine:
                showSection(at.Index);
                // ponytail: a page still loading keeps the strip; the next press goes down.
                _page = focusTabs() ? null : at.Index;
                return true;
            case ActionLine when _saveFocus:
                savePicture();
                return true;
            case ActionLine when _editor is { } editor:
                // A set picked: down to its parts.
                editor.PickPreset(at.Index);
                focusTabs();
                editor.Choose();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Backspace, B or the drum's back trill (as every screen's back): up one row of the screen, from the grid to the
    /// action row, the categories, the page strip; from the strip out. A question being asked closes.
    /// </summary>
    public void StepBack()
    {
        if (shopBack())
            return;
        if (_page is not null)
        {
            Leave();
            return;
        }
        feedback("cancel");
        (_pendingTap, _locked) = (null, false);
        if (_saveFocus || _presetFocus >= 0)
            focusTabs();
        else if (shopShown ? _shop?.OnTabs != false : _editor?.OnTabs != false)
            _page = _section;
        else if (!shopShown && _editor is { } editor && (editor.Picture || editor.Presets.Count > 0))
            (_saveFocus, _presetFocus) = (editor.Picture, editor.Picture ? -1 : editor.ActivePreset);
        else
            focusTabs();
    }

    /// <summary>The keyboard focus on the back button (the page strip's last stop).</summary>
    public bool BackFocused => _page == SectionLabels.Length;

    // The page's category tabs take the cursor (false: the page is still loading).
    private bool focusTabs()
    {
        _saveFocus = false;
        _presetFocus = -1;
        if (shopShown)
        {
            if (_shop is not { } shop)
                return false;
            shop.PickTab(shop.Category);
            return true;
        }
        if (_editor is not { } editor)
            return false;
        editor.PickPart(editor.Category);
        return true;
    }

    private bool editorInput((string Part, int Index)? pressed, SdlKeyboardSnapshot keys, CostumeEditor editor, bool settings)
    {
        if (pressed is { } tap)
        {
            _presetFocus = -1;
            feedback(tap.Part, _pendingTap == tap);
            if (tap.Part == "preset" && !editor.Picture)
            {
                _pendingTap = null;
                editor.PickPreset(tap.Index);
                return true;
            }
            _saveFocus = tap.Part == "save";
            if (_pendingTap != tap)
            {
                _pendingTap = tap;
                if (tap.Part != "item" || editor.Cursor != tap.Index)
                    _locked = false;
                switch (tap.Part)
                {
                    case "tab": editor.PickPart(tap.Index); break;
                    case "slot": editor.PickSlot(tap.Index); break;
                    case "item" or "less" or "more": editor.FocusItem(tap.Index); break;
                }
                return true;
            }
            _pendingTap = null;
            if (tap.Part == "save")
                savePicture();
            else if (tap.Part is "tab" or "slot")
                editor.Choose();
            else if (settings && tap.Part == "item")
                _locked = !_locked;
            else
                return false;
            return true;
        }

        if (!editor.Picture || !keys.IsDown(SdlKeyboardKey.S))
            return false;
        (_pendingTap, _locked) = (null, false);
        feedback("save");
        savePicture();
        return true;
    }

    private void showSection(int section)
    {
        if (section < 0 || section >= SectionLabels.Length || section == _section)
            return;
        _pendingTap = null;
        _saveFocus = _locked = false;
        _presetFocus = -1;
        if (!shopShown && _editor is { } editor && (editor.Preview != editor.Worn || editor.PreviewColors != editor.Colors))
            editor.PickPart(editor.Category);
        _section = section;
        if (Shell.DonRenderer is { } renderer)
            renderer.PreviewShown = section == PictureSection;
    }

    // The pose tab's rows, as the game's settings: a face (Enter) locks onto the row, then the rims (left, right) change
    // its value and a face lets go; unlocked, the rims move between rows. The second tap on an arrow changes the value.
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
        if (MenuFocus.Picks(keys))
        {
            _locked = !_locked;
            return true;
        }
        if (!_locked)
            return false;
        if (MenuFocus.Read(keys) is not (FocusMove.None or FocusMove.Up or FocusMove.Down) and var step)
            adjust(editor.Cursor, step is FocusMove.Left or FocusMove.Previous ? -1 : 1);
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
        var available = parts(donRoot);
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
        var worn = _saveFocus ? picture.Worn : picture.Preview;
        var colors = _saveFocus ? picture.Colors : picture.PreviewColors;
        var look = (worn, colors, _motion, _hold, _expression, _yaw, _pitch, _puchi, _puchiFrame);
        if (Equals(look, _posed))
            return;
        var last = _posed as (DonPreset, DonColors, int, double?, int?, float, float, (float, float, float), int)?;
        renderer.SetCostume(PictureSlot, worn.Kigurumi > 0 ? worn.Kigurumi : null, worn.Head, worn.Body, worn.Make, danModel(worn.Kigurumi),
            paintOverWhole: true);
        renderer.SetAccessory(PictureSlot, worn.Puchi);
        renderer.SetColors(PictureSlot, colours(colors));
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
        // A first tap can be trying a different part. Capture only the confirmed set.
        _saveFocus = true;
        _locked = false;
        _previewPage = -1;
        pose();
        _saving = true;
        var worn = picture.Worn;
        var avatar = new DonAvatar(null, worn.Kigurumi, worn.Head, worn.Body, worn.Make, worn.Puchi, picture.Colors,
            _motion < _motions.Length ? _motions[_motion] : null, _hold ?? renderer.PreviewPosition, _expression,
            Math.IEEERemainder(_yaw, 360), Math.Clamp(_pitch, -60, 60), PuchiX: _puchi.X, PuchiY: _puchi.Y, PuchiScale: _puchi.Scale, PuchiFrame: _puchiFrame);
        var client = new DonRoomClient(ScoreClient.SharedHttp(server, Shell.Arcade.ServerInsecure, token));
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

    public void NoticesPressed() => feedback("notices");

    // Pointer presses and shortcuts only. GameShell.menuDrumHits already sounds faces and rims.
    private void feedback(string part, bool confirming = false)
    {
        var move = part is "less" or "more" or "cancel" || (part is "item" or "answer") && !confirming;
        play(move ? "ui.ka" : "ui.don");
    }

    private void play(string sound) => Shell.Sounds?.Play(new SoundRequest(sound, 0), trace: false);

    private WdRequests requests() => new WdRequests("don")
        .Handle("don.press", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } part, ..]
                || part.AsString() is not ("close" or "tab" or "item" or "slot" or "preset" or "section" or "less" or "more" or "save" or "buy" or "answer"))
                return "don.press takes close, tab, item, slot, preset, section, less, more, save, buy or answer (and an index)";
            if ((_shop?.Asking is not null) != (part.AsString() == "answer"))
                return null;
            _pressed = (part.AsString(), arguments is [_, { Kind: LumenHostValueKind.Number } index] ? (int)index.AsNumber() : 0);
            return null;
        })
        .Handle("don.window", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } first, { Kind: LumenHostValueKind.Number } count] || count.AsNumber() is < 0 or > 64)
                return "don.window takes the first item shown and how many cards show (up to 64)";
            _window = (Math.Max(0, (int)first.AsNumber()), (int)count.AsNumber());
            // The skin may scroll during Advance. Bind the new window before this frame is drawn.
            if (_asking.FirstOrDefault(m => m.Name == "don/don.lm") is { } movie)
            {
                if (shopShown) fillShopArt(movie);
                else fillArt(movie);
            }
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
        var editingPose = picture && part == CostumeEditor.PoseTab && editor?.OnTabs == false && !_saveFocus;
        var confirm = _saveFocus ? "don.hint.save" : !editingPose ? "don.hint.choose" : _locked ? "don.hint.unlock" : "don.hint.lock";
        (string Key, string Text)[] hints = picture
            ? [(editingPose && _locked ? "←→" : "↑↓←→", T(editingPose && _locked ? "don.hint.change" : "don.hint.move")), ("Enter / A", T(confirm)), ("S", T("don.hint.save")),
                ("Q E", T("don.hint.section")), ("Esc / B", T("don.hint.back"))]
            : [("↑↓←→", T("don.hint.move")), ("Enter / A", T(_presetFocus >= 0 ? "don.hint.preset" : "don.hint.wear")), ("1 2 3", T("don.hint.preset")),
                ("Q E", T("don.hint.section")), ("Esc / B", T("don.hint.back"))];
        var colours = part == CostumeEditor.ColoursTab;
        var settings = picture && part == CostumeEditor.PoseTab;
        var rows = settings ? poseRows() : [];
        var palette = _loading is { IsCompletedSuccessfully: true } loaded ? loaded.Result.Palette : [];
        string hex(int index) => index >= 0 && index < palette.Count ? palette[index] : "#ffffff";
        var shown = $"{message}|{_section}|{_pendingTap}|{_page}|{_saveFocus}|{_presetFocus}|{string.Join('/', rows)}|{_locked}|{_saving}|{part}|{editor?.OnTabs}|{editor?.OnSlots}|{editor?.ColourSlot}|{editor?.Colors}|{editor?.ActivePreset}|{editor?.Cursor}|{items.Length}|{_player?.Title}|{string.Join('|', items.Select(static item => item.State))}";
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
        movie.Publish("don.pageFocus", LumenHostValue.FromNumber(_page ?? -1));
        movie.Publish("don.presetFocus", LumenHostValue.FromNumber(_presetFocus));
        movie.Publish("don.saveFocus", LumenHostValue.FromBoolean(_saveFocus));
        movie.Publish("don.saveLabel", LumenHostValue.FromString(T(_saving ? "don.saving" : "don.save")));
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

    // The cards' pictures, when the movie's window or the part changed.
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
            LumenNativeSurfaceKey? art = id < 0 ? null : partPicture(part, id);
            if (art is { } surface)
                movie.SetNativeFill($"c{card}/art", surface);
            else
                movie.RemoveNativeFill($"c{card}/art");
        }
    }

    private const int SettleTicks = 15; // 250 ms at 60 Hz
    private const int CoverTicks = 12; // entry setup swaps on the same frame
    private int _previewPage = -1, _stableTicks, _puff, _sequence;
    private DonPreset? _candidate, _displayed;

    // Delay only the renderer. Selection, confirmation and saving use the current editor state.
    private bool settle(DonPreset? costume)
    {
        if (!shopShown && (_editor?.OnTabs == true || _saveFocus) || _previewPage != _section || costume is null || _displayed is null || _shop?.Asking is not null)
        {
            _previewPage = _section;
            _displayed = _candidate = costume;
            _puff = _stableTicks = 0;
            return false;
        }
        if (_candidate != costume)
        {
            _candidate = costume;
            _stableTicks = 0;
        }
        if (costume == _displayed)
            return false;
        // The smoke waits for his files, so it covers the change however slow the disk is.
        if (_stableTicks == SettleTicks - 1 && !ready(costume))
            return true;
        if (++_stableTicks == SettleTicks)
        {
            _puff = ++_sequence;
            puff(_asking);
        }
        if (_stableTicks < SettleTicks + CoverTicks)
            return true;
        _displayed = costume;
        return false;
    }

    private bool ready(DonPreset worn) => Shell.DonRenderer?.CostumeReady(worn.Kigurumi > 0 ? worn.Kigurumi : null, worn.Head, worn.Body, worn.Make,
        danModel(worn.Kigurumi)) != false;

    // Don-chan in the worn set, in the player's colours, dancing his song select loop.
    // In a shop, a costume good on a plain Don-chan in his own colours (tryOn).
    private void dress()
    {
        if (Shell.DonRenderer is not { } renderer || _costumes is not { } editor)
            return;
        var (worn, colors) = _section == CostumeSection ? (editor.Preview, editor.PreviewColors)
            : tryOn(_shop?.Current) is { } trying ? (trying, PlainColours) : (editor.Worn, editor.Colors);
        if (worn == _dressed && colors == _coloured)
            return;
        renderer.SetCostume(Slot, worn.Kigurumi > 0 ? worn.Kigurumi : null, worn.Head, worn.Body, worn.Make, danModel(worn.Kigurumi));
        renderer.SetAccessory(Slot, worn.Puchi);
        renderer.SetColors(Slot, colours(colors));
        if (_dressed is null)
        {
            renderer.SetMotion(Slot, null, "don_select_loop");
            renderer.SetModelRotation(Slot, _turn, 0, 0);
        }
        (_dressed, _coloured) = (worn, colors);
    }

    // The dan kigurumi has a model per rank: the player's displayed one (the plain model without a rank).
    private int danModel(int kigurumi) => kigurumi == CostumeEditor.DanCostume ? _player?.DisplayDanRank ?? 0 : 0;

    // The lobby draws the profile's look: the saved set now, not when the server's push about the save comes back.
    private void showSaved(CostumeEditor editor)
    {
        if (_player is not { } player || _loading is not { IsCompletedSuccessfully: true } loaded)
            return;
        var palette = loaded.Result.Palette;
        string? hex(int index) => index >= 0 && index < palette.Count ? palette[index] : null;
        var worn = editor.Worn;
        for (var side = 0; side < TaikoGuest.Profiles.Length; side++)
            if (TaikoGuest.Profiles[side] is { Look: { } look } joined && joined.Baid == player.Baid)
                TaikoGuest.Profiles[side] = joined with
                {
                    Look = look with
                    {
                        Costume = [worn.Kigurumi, worn.Head, worn.Body, worn.Make, worn.Puchi],
                        Face = hex(editor.Colors.Face) ?? look.Face,
                        Body = hex(editor.Colors.Body) ?? look.Body,
                        Limb = hex(editor.Colors.Limb) ?? look.Limb,
                        Presets = [.. editor.Presets.Select(static preset => new[] { preset.Kigurumi, preset.Head, preset.Body, preset.Puchi })],
                    },
                };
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
