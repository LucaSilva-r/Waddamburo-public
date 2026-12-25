using Waddamburo.Game.Dan;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Lumen.Lua;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro.Screens;

namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>
/// Runs one Nijiiro scene script (<c>Data/x64/script/&lt;scene&gt;.tlb</c>) on the C# LuaJIT 2.0
/// interpreter against Waddamburo's Lumen players. The script names its master movie in
/// <c>UseLumenFile</c>, then the host calls <c>Init()</c> once and <c>Proc()</c> every tick.
/// </summary>
/// <remarks>
/// The host API (Lumen, Sound, Input, Common, PlayDataManager, ...) is ours: the scripts only see
/// names, so enum values are our own numbering. Unknown functions on the stub tables are logged once
/// and answer a neutral value, so a scene runs as far as it can and the log lists what is missing.
/// </remarks>
public sealed partial class NijiiroLuaScreen : INijiiroScreen
{
    /// <summary>The app's Don-chan, drawn into the movies' don1p / don2p clips; null: none (no Don data).</summary>
    public static NijiiroDon? Don { get; set; }

    /// <summary>datatable/don3d_anim: the scripts' motion names -> animation files; empty: the names with don_ before them.</summary>
    public static IReadOnlyDictionary<string, string> DonMotions { get; set; } = new Dictionary<string, string>();

    private static string donMotion(string name) => DonMotions.TryGetValue(name, out var file) ? file
        : name.StartsWith("don_", StringComparison.Ordinal) ? name : "don_" + name;

    /// <summary>A side's Don-chan by the game's motion names, for a screen on our own script.</summary>
    public static void MoveDon(int side, string? motion, string? loop) =>
        Don?.Motion(side, motion is null ? null : donMotion(motion), loop is null ? null : donMotion(loop));

    private readonly HashSet<int> _availableTones = [];
    private readonly DonMotionTick[] _donMotions = [new(), new()];

    private readonly NijiiroMovieBuilder _builder;
    private readonly INijiiroSoundSink? _sound;
    private readonly NijiiroCatalogData _catalog;
    private readonly INijiiroPlayerData? _players;
    private readonly Dictionary<int, NijiiroSongEntry> _songsByUniqueId = [];
    private bool _glitchSound;

    /// <summary>The genre folders' ids by musicinfo genre number.</summary>
    private static readonly string[] Genres = ["pops", "anime", "kids", "vocaloid", "game", "namco", "variety", "classic"];
    private readonly LuaState _lua = new();
    private readonly List<LumenPlayer> _movies = [];
    /// <summary>(movie, clip path inside it) → the movie mounted there.</summary>
    private readonly Dictionary<(int Movie, string Path), int> _mounted = [];
    private readonly HashSet<int> _triggeredInputs = [];
    private readonly HashSet<string> _loggedMissing = new(StringComparer.Ordinal);
    private readonly LuaTable _movieClipMethods = new();
    private readonly LuaTable[] _entryPlayers;
    private bool _initCalled;
    private bool _lumenPlaying;
    private bool _failed;
    private readonly DanCourseResult? _danResult;
    private bool _entryOver;
    private readonly bool _aiBattle; // AI battle's Song Select: the same data and outputs, its own script

    public NijiiroLuaScreen(
        NijiiroScreenId id,
        string scriptRelativePath,
        NijiiroMovieSource source,
        NijiiroMovieBuilder builder,
        INijiiroSoundSink? sound = null,
        NijiiroCatalogData? catalog = null,
        NijiiroEnsoResult? ensoResult = null,
        INijiiroPlayerData? players = null,
        IReadOnlyList<DanCourseStatus>? courses = null,
        IReadOnlyDictionary<string, int>? medals = null, DanCourseResult? danResult = null,
        IReadOnlyList<NijiiroEnsoResult>? aiPlays = null)
    {
        _courses = courses;
        _players = players;
        _aiBattle = scriptRelativePath.StartsWith("ai_", StringComparison.Ordinal);
        Id = id;
        _builder = builder;
        _sound = sound;
        _catalog = catalog ?? NijiiroCatalogData.Empty;
        foreach (var song in _catalog.Songs)
            _songsByUniqueId.TryAdd(song.UniqueId, song);
        if (id is NijiiroScreenId.SongSelect or NijiiroScreenId.DaniSelect)
            for (var tone = 0; tone < 20; tone++)
                if (File.Exists(Path.Combine(source.DataRoot, "sound", $"se_neiro_{tone:00}_v12a.nus3bank")))
                    _availableTones.Add(tone);
        _lua.Print = message => Console.WriteLine($"[Lua] {message}");
        _lua.ModuleLoader = name => source.Script(name.Replace('.', '/'));
        // These scripts never ask (LuaPrepareFinish) for their movie to start.
        _lumenPlaying = scriptRelativePath is "attract/notice" or "attract/copyright" or "attract/caution" or "ai_tutorial/ai_tutorial";
        _entryPlayers = [makePlayData(), makePlayData()];
        // A solo drum occupies script slot zero. A second guest has a seat even without a profile.
        if (id is not (NijiiroScreenId.Title or NijiiroScreenId.Entry))
            for (var side = 0; side < 2; side++)
                if (side == 0 || _players?.TwoPlayers == true)
                    seat(side);
        // Whoever was playing keeps the seat on their own drum; the script seats (and charges) the other.
        if (id == NijiiroScreenId.Entry)
            for (var side = 0; side < 2; side++)
                if (_players?.JoinedBefore(side) == true)
                    seat(side);

        void seat(int side)
        {
            _entryPlayers[side]["user_type"] = 1; // UserType.kCoin
            _entryPlayers[side]["is_use_credit"] = true;
            seatAccount(side);
        }

        installHostApi();
        if (courses is not null)
            InstallDan(_lua.Globals, _entryPlayers[0]["user_data"].Table!["daniRecordInfo"].Table!, courses, _catalog, medals);
        _danResult = danResult;
        if (danResult is not null)
            InstallDanResult(_lua.Globals, danResult);
        else if (id == NijiiroScreenId.Result)
            InstallResultGlobals(_lua.Globals, _players, ensoResult ?? new NijiiroEnsoResult("10tai", 3, 500_000, 200, 20, 5, 120, 15, 42, true));

        var scriptName = scriptRelativePath.EndsWith(".tlb", StringComparison.OrdinalIgnoreCase) ? scriptRelativePath[..^4] : scriptRelativePath;
        _lua.Call(LuaState.Load(source.Script(scriptName) ?? throw new FileNotFoundException($"No script '{scriptName}'."), scriptRelativePath));
        // These scripts declare what the game sets with values of their own.
        if (aiPlays is { Count: > 0 })
            InstallAiResultGlobals(_lua.Globals, _players, aiPlays);

        var lumenFile = _lua.Globals["UseLumenFile"].String
            ?? throw new InvalidDataException($"Script '{scriptRelativePath}' did not define UseLumenFile.");
        var rootLayer = _builder.CreateLayer(stripLumenPrefix(lumenFile));
        _movies.Add(rootLayer.Player);
        if (Don is { } don)
        {
            don.Reset();
            BindDon(rootLayer.Player);
        }
        var layers = new List<LumenSceneLayer> { rootLayer };
        if (id == NijiiroScreenId.Entry && _players?.Card is not null && source.Exists(CardWindowMovie))
        {
            layers.Add(_builder.CreateLayer(CardWindowMovie));
            _cardWindow = layers[^1].Player;
        }
        Scene = new LumenScenePlayer(NijiiroMovieSource.StageWidth, NijiiroMovieSource.StageHeight, [.. layers]);
        if (id == NijiiroScreenId.Entry)
            BindGuestAiBattle(_lua.Globals, () => _players?.GuestAiBattle == true && !BothEntered);
        Console.WriteLine($"[LuaHost] Loaded '{scriptRelativePath}' -> '{lumenFile}'");
    }

    public NijiiroScreenId Id { get; }

    public LumenScenePlayer Scene { get; }

    public NijiiroScreenId? PendingTransition { get; private set; }

    /// <summary>The results are done (their WaitNextScene): the game decides when to leave.</summary>
    public bool AwaitingNextScene { get; private set; }

    /// <summary>The results' own time to leave: its script takes a decide only after a while, and leaves by itself after a minute.</summary>
    public bool ResultsOver => _lua.Globals["g_isFinishAllEffect"].IsTruthy;

    /// <summary>The credit's last results show the end screen (おしまい) over themselves; <see cref="GameOverShown"/> once done.</summary>
    public void ShowGameOver() => _lua.Globals["g_isGameOver"] = true;

    public bool GameOverShown => _lua.Globals["g_isFinishGameOver"].IsTruthy || _aiBattle && PendingTransition is not null;

    private bool _fadeAsked;
    private bool _fadeFinished = true;

    /// <summary>
    /// The script has set its screen up. Entry loads, hides what it does not show yet and then waits for the game's fade
    /// (reads FadeFlag): until then the fade covers the movies' first frames (every clip placed). The other screens show
    /// at once.
    /// </summary>
    public bool Ready => Id != NijiiroScreenId.Entry || _fadeAsked;

    public string? FocusedSong => Id == NijiiroScreenId.SongSelect && _lua.Globals["songId"] is { IsNumber: true } id
        && _songsByUniqueId.TryGetValue((int)id.Number, out var focused) ? focused.Id : null;

    public NijiiroSongSelection? SelectedSong { get; private set; }

    /// <summary>The physical drum of a solo entry, even when the script moves it to the 1P panel.</summary>
    public int? SoloEntrySide { get; private set; }

    /// <summary>The entry's mode select picked AI battle.</summary>
    public bool AiBattlePicked { get; private set; }

    public bool BothEntered => _entryPlayers.All(static player => player["is_use_credit"].IsTruthy);

    public void HandleInput(NijiiroInputAction action) => HandleInput(action, 0);

    // The codes are ours (see Input in installHostApi): PLAYER1_* 1-4, PLAYER2_* 5-8.
    public void HandleInput(NijiiroInputAction action, int side)
    {
        var code = action switch
        {
            NijiiroInputAction.Left => 1,
            NijiiroInputAction.Right => 2,
            NijiiroInputAction.Confirm => 3,
            _ => 4,
        };
        _triggeredInputs.Add(code + (side == 1 ? 4 : 0)); // PLAYER1_* / PLAYER2_*
        _triggeredInputs.Add(code + 10); // ALLPLAYER_*
        _triggeredInputs.Add(code + 20); // AVAILABLE_*
    }

    public void Advance(LumenInputSnapshot input) => Advance(input, fadeFinished: true);

    public void Advance(LumenInputSnapshot input, bool fadeFinished)
    {
        _fadeFinished = fadeFinished;
        _tickCues.Clear();
        if (!_initCalled)
        {
            _initCalled = true;
            // Frame 0 first, so the root clips exist when Init() looks them up.
            Scene.Advance(input);
            callGlobal("Init");
            if (Id == NijiiroScreenId.SongSelect)
                BindFolderOpen(_lua.Globals, fillFolder);
        }
        if (Id == NijiiroScreenId.Result)
        {
            _lua.Globals["g_isFadefinish"] = fadeFinished;
            AwaitingNextScene |= IsWaitingForNextScene(_lua.Globals);
        }
        for (var proc = 0; proc < ProcsPerTick; proc++)
        {
            callGlobal("Proc");
            _triggeredInputs.Clear(); // a press is seen once
        }
        if (_courses is not null) updateDan();
        // Entry can set the price labels just once, before the next coin arrives.
        if (_shownBalance != _players?.Coins?.Credits)
        {
            _shownBalance = _players?.Coins?.Credits;
            foreach (var ((player, path), count) in _creditRows)
                player.SetInstanceText(path, creditText(count));
        }
        if (Don is { } don)
            for (var side = 0; side < _donMotions.Length; side++)
                _donMotions[side].Apply(side, don.Motion);
        if (_lumenPlaying)
            Scene.Advance(input);
    }

    internal static bool IsWaitingForNextScene(LuaTable globals) =>
        globals["Main"].Table?["m_State"].Table?["state_"].String == "WaitNextScene";

    // The scene consumes the list inside OpenGenreFolder, before Proc returns.
    internal static void BindFolderOpen(LuaTable globals, Action<string> populate)
    {
        if ((globals["SongSelectAllMain"].Table ?? globals["AISongSelectAllMain"].Table) is not { } main
            || main["OpenGenreFolder"] is not { Type: LuaType.Function } open)
            return;
        main["OpenGenreFolder"] = fn("OpenGenreFolder", c =>
        {
            populate(globals["genreIdStr"].ToString());
            foreach (var result in c.State.Call(open, c.Args))
                c.Return(result);
        });
    }

    // The mode select offers AI battle to card players only. At home a guest's wins are kept too.
    internal static void BindGuestAiBattle(LuaTable globals, Func<bool> available)
    {
        if (globals["ModeSelect"].Table is not { } menu || menu["CreateBoardList"] is not { Type: LuaType.Function } create)
            return;
        var ai = globals["GameMode"].Table!["kAI"].Number;
        menu["CreateBoardList"] = fn("CreateBoardList", c =>
        {
            var made = c.State.Call(create, c.Args);
            var modes = made[0].Table!;
            if (!available() || Enumerable.Range(1, modes.Length).Any(at => modes[at].Number == ai))
            {
                foreach (var value in made) c.Return(value);
                return;
            }
            c.Return(list([ai, .. Enumerable.Range(1, modes.Length).Select(at => modes[at])]));
            c.Return(made[1].Number + 1);
        });
    }

    // The cabinet updates its scripts 120 times a second and some count their waits in updates; ours tick 60 times.
    private const int ProcsPerTick = 2;

    private readonly HashSet<(string Bank, string Tone, int Slot)> _tickCues = [];

    private void callGlobal(string name)
    {
        if (_failed || _lua.Globals[name] is not { Type: LuaType.Function } function) return;
        try
        {
            _lua.Call(function);
        }
        catch (LuaException e)
        {
            // A broken scene stops its script and keeps showing what it had (the log says why).
            _failed = true;
            Console.Error.WriteLine($"[LuaHost] {name}(): {e.Message}");
        }
    }

    // ---- host API --------------------------------------------------------------------------------

    private void installHostApi()
    {
        var g = _lua.Globals;
        installMovieClip();

        g["Lumen"] = table(
            ("LoadMovie", fn("LoadMovie", c => loadMovieAt(0, c[1].IsNil ? "" : c.String(1), c.String(0)))),
            ("IsLoadMovieFinish", fn("IsLoadMovieFinish", c => c.Return(true))),
            ("GetMovieClip", fn("GetMovieClip", c =>
            {
                var (movie, path) = resolveMounted(0, c[0].IsNil ? "" : c.String(0));
                c.Return(movieClip(movie, path));
            })),
            ("Play", fn("Play", _ => _lumenPlaying = true)));

        // The scripts trace every update of some screens (1400 lines a credit): for the developer only.
        void print(LuaCall c)
        {
            if (traceCalls && !AwaitingNextScene) Console.WriteLine($"[Lua] {c[0]}");
        }
        g["Debug"] = stub("Debug", LuaValue.Nil, ("PrintString", fn("PrintString", print)), ("TraceString", fn("TraceString", print)));
        // FadeFlag (true while the scene fades in) is left unset: its first read tells entry's setup is done.
        g.MissingIndex = (_, key) =>
        {
            if (key.ToString() != "FadeFlag") return LuaValue.Nil;
            _fadeAsked = true;
            return !_fadeFinished;
        };

        g["IsFromMenuTest"] = false;
        g["SceneType"] = enumeration("kNone", "kAttract", "kEntry", "kSongSelect", "kDaniSelect", "kAISelect", "kResult",
            "kCollabo024Select", "kCollabo025Select", "kCollabo026Select", "kAprilfool001CharaSelect");
        g["GameMode"] = enumeration("kEnso", "kDani", "kAI", "kCollabo024", "kCollabo025", "kCollabo026", "kAprilFool001");
        g["AICondition"] = enumeration("kNone", "kWorst", "kBad", "kNormal", "kGood", "kBest");
        g["UserType"] = enumeration("kNone", "kCoin", "kCard");
        g["GameConnectStatus"] = enumeration("kNone", "kWait", "kDoing", "kSuccess", "kError"); // NijiiroConnectStatus
        g["CardTouchError"] = enumeration("kNone", "kServerAccess", "kClosing", "kClosed", "kBeforeMaintenance", "kUnderMaintenance",
            "kOther", "kSameCard", "kReadError", "kCardFail", "kDataFail", "kCardError");
        var genre = enumeration("kPops", "kAnime", "kKids", "kVocalo", "kGame", "kNamco", "kVariety", "kClassic");
        genre["kVocaloid"] = 3;
        g["SongGenre"] = genre;
        g["EnsoLevelType"] = enumeration("kEasy", "kNormal", "kHard", "kMania", "kUra");
        g["UseRandomFunction"] = enumeration("kNo", "kYes");
        g["DaniClearRank"] = enumeration("kNoPlay", "kRedClear", "kGoldClear", "kRedFullCombo", "kGoldFullCombo", "kRedAllGood", "kGoldAllGood");
        g["DaniClearRank"].Table!["kNone"] = 0;
        g["BanapassCardType"] = enumeration("kCard", "kPhone");
        g["CrownType"] = enumeration("kNone", "kSilver", "kGold", "kPerfect");
        g["IconDispStatus"] = enumeration("kNone");
        g["QRCodeType"] = enumeration("kNone", "kCustomFolder", "kDaniGaiden", "kPresentQR", "kSongGet", "kSongSelect",
            "kTitleGet", "kTitleTrial", "kTournamentEntry");
        g["QRCostumeType"] = enumeration("kNone");
        g["QRTaikoSelectType"] = enumeration("kSelectPlayer", "kTime");
        g["ScoreRank"] = enumeration("kNone", "kIkiWhite", "kIkiSilver", "kIkiGold", "kMiyabiWhite", "kMiyabiSilver", "kMiyabiGold", "kKiwami");
        g["UserDataStatus"] = enumeration("kNone", "kAvailable", "kError");
        g["OptionOnOff"] = enumeration("kOff", "kOn");

        g["Common"] = table(
            ("FPS", 60 * ProcsPerTick),
            ("LuaPrepareFinish", fn("LuaPrepareFinish", _ => _lumenPlaying = true)),
            ("LuaFinish", fn("LuaFinish", c => luaFinish(c[0].IsNil ? 0 : c.Int(0)))),
            ("Random", fn("Random", c => c.Return(Random.Shared.Next((int)c.OptNumber(0, 0), (int)c.OptNumber(1, 100) + 1)))),
            ("CheckNUAssetUnload", fn("CheckNUAssetUnload", c => c.Return(true))));

        var english = _players?.English == true;
        var language = english ? "en_us" : "jpn";
        g["Cabinet"] = stub("Cabinet", false,
            ("IsTimerNoMove", fn("IsTimerNoMove", c => c.Return(_players?.TimerFrozen == true))),
            ("IsTournamentMode", constant(false)),
            ("GetRegionLanguage", constant(language)),
            ("GetCabinetLanguage", constant(language)),
            ("GetLanguage", constant(language)),
            ("GetLanguageType", constant(english ? 1 : 0)),
            ("DaniDojoAvailable", fn("DaniDojoAvailable", c => c.Return(_players?.DanAvailable == true && !BothEntered))),
            ("DaniDojoFolderAvailable", constant(false)),
            ("AIBattleAvailable", fn("AIBattleAvailable", c => c.Return(_players?.AiBattleAvailable == true && !BothEntered))),
            ("AttractBanner", constant("")),
            ("ModeSelectBanner", constant("")));

        g["Input"] = table(
            ("PLAYER1_LEFT", 1), ("PLAYER1_RIGHT", 2), ("PLAYER1_OK", 3), ("PLAYER1_CANCEL", 4),
            ("PLAYER2_LEFT", 5), ("PLAYER2_RIGHT", 6), ("PLAYER2_OK", 7), ("PLAYER2_CANCEL", 8),
            ("ALLPLAYER_LEFT", 11), ("ALLPLAYER_RIGHT", 12), ("ALLPLAYER_OK", 13), ("ALLPLAYER_CANCEL", 14), ("ALLPLAYER_UP", 15),
            ("AVAILABLE_LEFT", 21), ("AVAILABLE_RIGHT", 22), ("AVAILABLE_OK", 23), ("AVAILABLE_CANCEL", 24),
            ("GetTrigger", fn("GetTrigger", c => c.Return(_triggeredInputs.Contains((int)c.OptNumber(0, 0))))),
            ("IsTriggered", fn("IsTriggered", c => c.Return(_triggeredInputs.Contains((int)c.OptNumber(0, 0))))));

        installSound(g);

        installCards(g);
        g["QR"] = stub("QR", false,
            ("GetQRTouchStatus", constant(0)),
            ("CheckQRDataAvailable", constant(0)),
            ("GetSongSelectBGFla", constant("")),
            ("GetTrialSongUID", constant(-1)));
        g["Don"] = stub("Don", LuaValue.Nil,
            ("kType_Don", 0), ("kType_Katsu", 1), ("kType_AI", 2), ("kType_Dondi", 3), ("kType_Yomogi", 4),
            ("kPreset_Default", 0), ("kPreset_Cool", 1), ("kPreset_Cute", 2), ("kPreset_Joke", 3), ("kPreset_Coice", 4),
            ("IsLoadedDon", constant(true)),
            ("SetLoopAnimation", fn("SetLoopAnimation", donLoop)),
            ("SetNonLoopAnimation", fn("SetNonLoopAnimation", donOneShot)),
            ("CameraReverse", fn("CameraReverse", c => { if (donPlayer(c) is { } p) Don!.Reverse(p, c[1].IsTruthy); })),
            ("PauseAnimation", fn("PauseAnimation", c => { if (donPlayer(c) is { } p) Don!.Pause(p, c[1].IsTruthy); })),
            ("ChangeDonForPlayData", fn("ChangeDonForPlayData", c =>
            {
                for (var side = 0; side < 2; side++)
                    if (Don is not null && (c[0].IsNil || donPlayer(c) == side)) Don.Appearance?.Invoke(side, _players?.Look(side));
            })),
            ("ChangeDonForPlayDataOnly", fn("ChangeDonForPlayDataOnly", c =>
            {
                if (donPlayer(c) is { } side) Don!.Appearance?.Invoke(side, _players?.Look(side));
            })),
            ("ChangeDonForCardReadData", fn("ChangeDonForCardReadData", c =>
            {
                if (donPlayer(c) is { } side) Don!.Appearance?.Invoke(side, _players?.Card?.Card?.Look);
            })),
            // A reward tried on, before the player says yes (SetCostume) or no (ChangeDonForPlayDataOnly).
            ("ChangeCostume", fn("ChangeCostume", c =>
            {
                if (donPlayer(c) is { } side && c[1].Table is { } costume)
                    Don!.Appearance?.Invoke(side, (_players?.Look(side) ?? DefaultLook) with { Costume = costumeParts(costume) });
            })),
            ("ChangePresetDon", fn("ChangePresetDon", c =>
            {
                if (donPlayer(c) is { } side)
                    Don!.Appearance?.Invoke(side, Preset(_players?.Look(side), (int)c.OptNumber(1, 0)));
            })),
            ("ChangeDefaultDon", fn("ChangeDefaultDon", donKind)),
            ("IsLoadedDonAll", constant(true)));
        g["QRAccessWindow"] = stub("QRAccessWindow", LuaValue.Nil, ("IsPlay", constant(false)));
        g["TEntryNumber"] = stub("TEntryNumber", LuaValue.Nil);
        g["StartModeSelect"] = Id == NijiiroScreenId.Entry && _entryPlayers.Any(static player => player["is_use_credit"].IsTruthy);

        installPlayData(g);
        installSongSelectData(g);
    }

    private void installSound(LuaTable g)
    {
        static string bank(LuaCall c, int i) => c[i].IsNil ? ""
            : c[i].ToString() is "se_common" ? "se_common_v12a" : c[i].ToString();
        // The banks carry centre/left/right variants where the scripts name 1P/2P.
        static string tone(string tone, string suffix) =>
            tone.EndsWith("_1P", StringComparison.Ordinal) || tone.EndsWith("_2P", StringComparison.Ordinal) ? tone[..^3] + suffix : tone;

        // "The movie stands on frame 32: play" is true for both updates of a tick: the cue sounds once.
        void play(string bank, string tone, int slot)
        {
            if (_glitchSound && tone == "appear_ura")
                (_glitchSound, tone) = (false, "appear_ura_ymkk");
            if (_tickCues.Add((bank, tone, slot)))
                _sound?.PlaySound(bank, tone, slot);
        }

        g["Sound"] = stub("Sound", LuaValue.Nil,
            ("LoadBank", fn("LoadBank", c => _sound?.LoadBank(bank(c, 0)))),
            ("UnloadBank", fn("UnloadBank", c => _sound?.UnloadBank(bank(c, 0)))),
            ("LoadedBankAll", fn("LoadedBankAll", c => c.Return(_sound?.LoadedBankAll() != false))),
            ("PlaySound", fn("PlaySound", c =>
            {
                var name = c[1].IsNil ? "" : c[1].ToString();
                play(bank(c, 0), tone(name, name.EndsWith("_2P", StringComparison.Ordinal) ? "_r" : "_c"), (int)c.OptNumber(2, -1));
            })),
            ("PlaySoundMulti", fn("PlaySoundMulti", c =>
            {
                var suffix = c.OptNumber(0, 1) == 2 ? (c.OptNumber(1, 0) == 0 ? "_l" : "_r") : "_c";
                play(bank(c, 2), tone(c[3].IsNil ? "" : c[3].ToString(), suffix), (int)c.OptNumber(4, -1));
            })),
            ("PlayBGM", fn("PlayBGM", c => _sound?.PlayBgm(c[0].ToString(), c[1].IsNil ? null : c[1].ToString()))),
            ("PlayBGMSongSelect", fn("PlayBGMSongSelect", c => _sound?.PlayBgmSongSelect(c[0].ToString()))),
            ("StopBGM", fn("StopBGM", c => _sound?.StopBgm((int)c.OptNumber(0, 0)))),
            ("IsPlayingBGM", fn("IsPlayingBGM", c => c.Return(_sound?.IsPlayingBgm() == true))),
            ("StopSoundSlot", fn("StopSoundSlot", c => _sound?.StopSlot((int)c.OptNumber(0, -1)))),
            ("StopSoundBank", fn("StopSoundBank", c => _sound?.StopBank(c[0].ToString()))),
            ("IsPlayingSoundSlot", fn("IsPlayingSoundSlot", c => c.Return(_sound?.IsPlayingSlot((int)c.OptNumber(0, -1)) == true))),
            ("IsPlayingSoundBank", fn("IsPlayingSoundBank", c => c.Return(_sound?.IsPlayingBank(c[0].ToString()) == true))),
            ("SetVolumeSoundSlot", fn("SetVolumeSoundSlot", c =>
                _sound?.SetVolumeSlot((int)c.OptNumber(0, -1), (float)c.OptNumber(1, 0), (int)c.OptNumber(2, 0)))));
    }

    private void installPlayData(LuaTable g)
    {
        // (player from 0): the player's settings, its play options from the engine.
        LuaTable ensoSetting(int side)
        {
            var options = _players?.Options(side) ?? default;
            var last = _players?.LastSelection;
            var song = last is null ? null : _catalog.Songs.FirstOrDefault(entry => entry.Id == last.SongId);
            return table(
                ("genreFolderStr", Genres.ElementAtOrDefault(song?.GenreNo ?? 0) ?? "pops"),
                ("songUniqueId", song?.UniqueId ?? 1), ("level", (side == 1 ? last?.SecondCourse : last?.CourseIndex) ?? 1),
                ("speed", options.Speed), ("dron", options.Doron ? 1 : 0), ("reverse", options.Reverse ? 1 : 0), ("randomlv", options.Random),
                ("ensoSkip", options.EnsoSkip), ("noteDrawAdjust", options.NoteDrawAdjust), ("voiceSkip", options.VoiceSkip), ("neiro", options.Tone));
        }
        var ensoSettingFn = fn("GetEnsoModeSetting", c => c.Return(ensoSetting((int)c.OptNumber(0, 0) is 1 ? 1 : 0)));
        LuaTable player(LuaCall c) => _entryPlayers[(int)c.OptNumber(0, 0) is 1 ? 1 : 0];
        void wearTitle(LuaCall c, string title, int id = 0)
        {
            var plate = (int)c.OptNumber(2, 0);
            var data = player(c)["user_data"].Table!;
            data["title"] = title;
            data["title_base_id"] = plate;
            _players?.Wear((int)c[0].Number, id, title, plate);
        }
        int entered() => _entryPlayers.Count(p => p["user_type"].Number != 0);

        g["PlayDataManager"] = stub("PlayDataManager", 0,
            // Entry's last check lets only a card player go to AI battle (see BindGuestAiBattle).
            ("GetUserType", fn("GetUserType", c => c.Return(_entryOver && player(c)["user_type"].Number == 1
                && _players?.GuestAiBattle == true ? 2 : player(c)["user_type"]))),
            ("HasTone", fn("HasTone", c =>
            {
                var tone = (int)c.OptNumber(1, -1);
                c.Return(_availableTones.Contains(tone) && _players?.ToneAllowed((int)c.OptNumber(0, 0), tone) != false);
            })),
            ("GetUserClothes", fn("GetUserClothes", c =>
            {
                var look = _players?.Look((int)c.OptNumber(0, 0));
                var parts = look?.Costume ?? [];
                c.Return(table(("head", parts.ElementAtOrDefault(1)), ("body", parts.ElementAtOrDefault(2)),
                    ("face", parts.ElementAtOrDefault(3)), ("puchi", look?.Puchi ?? 0), ("kigurumi", parts.ElementAtOrDefault(0)),
                    ("faceColor", look?.Colors.Face ?? 0), ("bodyColor", look?.Colors.Body ?? 0), ("legsColor", look?.Colors.Limb ?? 0)));
            })),
            // The accounts' data is here already (the game loads a card's from the server).
            ("GetUserDataStatus", constant(1)), // UserDataStatus.kAvailable
            // (course, stars - 1), from 0: the sort window's song count (its folder holds those songs).
            ("GetDiffcultySongNum", fn("GetDiffcultySongNum", c =>
            {
                var (course, stars) = ((int)c.OptNumber(0, 0), (int)c.OptNumber(1, 0) + 1);
                c.Return(_catalog.Songs.Count(song => course >= 0 && course < song.Stars.Length && song.Stars[course] == stars));
            })),
            ("GetEntryUserCount", fn("GetEntryUserCount", c => c.Return(entered()))),
            ("GetCardEntryUserCount", fn("GetCardEntryUserCount", c => c.Return(_entryPlayers.Count(p => p["user_type"].Number == 2)))),
            ("GetEntryPlayData", fn("GetEntryPlayData", c => c.Return(player(c)))),
            ("GetCardReadData", fn("GetCardReadData", c => c.Return(cardReadData()))),
            ("CheckCardEntry", fn("CheckCardEntry", c => c.Return(_players?.CardPlaying == true))),
            ("GetAIDonPlayData", fn("GetAIDonPlayData", c => c.Return(makePlayData()))),
            ("GetUserStandCharaFla", constant("")),
            ("GetUserTitle", fn("GetUserTitle", c => c.Return(player(c)["user_data"].Table!["title"]))),
            ("SetUserTitleStr", fn("SetUserTitleStr", c =>
            {
                if (c.OptNumber(0, -1) is not (0 or 1) || c[1].String is not { Length: > 0 } title) return;
                wearTitle(c, title);
            })),
            ("GetUserTitleBaseId", fn("GetUserTitleBaseId", c => c.Return(player(c)["user_data"].Table!["title_base_id"]))),
            ("SetUserTitle", fn("SetUserTitle", c =>
            {
                if (c.OptNumber(0, -1) is 0 or 1 && _catalog.Wordlist.GetValueOrDefault($"syougou_{(int)c.OptNumber(1, -1)}") is { Length: > 0 } title)
                    wearTitle(c, title, (int)c.OptNumber(1, 0));
            })),
            ("SetCostume", fn("SetCostume", c =>
            {
                if (c.OptNumber(0, -1) is 0 or 1 && c[1].Table is { } costume)
                    _players?.Wear((int)c[0].Number, costumeParts(costume));
            })),
            ("DecideCostumeSelect", fn("DecideCostumeSelect", c =>
            {
                if (c.OptNumber(0, -1) is 0 or 1 && c.OptNumber(1, -1) is >= 0 and <= 4)
                    _players?.DecideCostume((int)c[0].Number, (int)c[1].Number);
            })),
            ("GetNamePlateTitleLabel", fn("GetNamePlateTitleLabel", c => c.Return(NijiiroLaneMovies.TitleLabel((int)c.OptNumber(0, 0))))),
            ("GetNamePlateDaniLabel", constant("")),
            ("CheckAprilFoolMode", constant(false)),
            ("CheckCollabo024Mode", constant(false)),
            ("CheckCollabo025Mode", constant(false)),
            ("CheckCollabo026Mode", constant(false)),
            ("UserDataRequestAvailable", constant(false)),
            ("UserDataRequestRequestWait", constant(false)),
            ("EnableModeSelectDecide", constant(true)),
            ("GetPlayMode", constant(g["GameMode"].Table![_aiBattle ? "kAI" : "kEnso"])),
            ("IsSongEnableSongSelect", constant(true)),
            ("GetUserSettingData", ensoSettingFn),
            ("GetEnsoModeSetting", ensoSettingFn),
            ("GetOriginalEnsoModeSetting", ensoSettingFn),
            ("SetSongSelectData", fn("SetSongSelectData", c =>
            {
                if (c.OptNumber(0, -1) is 0 or 1 && c[1].Table is { } settings)
                    storeSettings((int)c[0].Number, settings);
            })),
            ("GetSongSelectOption", fn("GetSongSelectOption", c =>
            {
                var side = (int)c.OptNumber(0, 0) == 1 ? 1 : 0;
                var settings = ensoSetting(side);
                if (c[1].String is { } key && !settings[key].IsNil) c.Return(settings[key]);
                else c.Return(0);
            })));
        var manager = g["PlayDataManager"].Table!;
        BindCredits(manager, _entryPlayers, _players?.Coins, seatAccount, side => _players?.ClaimCard(side));
        BindEntryFinalization(manager, _entryPlayers, side =>
        {
            SoloEntrySide ??= side;
            _entryOver = true;
        });
        BindSongAvailability(manager, _songsByUniqueId, (side, songId) => _players?.SongAvailable(side, songId) != false);
        BindRecords(manager, (side, uid, course) =>
            _songsByUniqueId.TryGetValue(uid, out var song) ? _players?.Best(side, song.Id, course) : null,
            (side, uid, course) => _songsByUniqueId.TryGetValue(uid, out var song) && _players?.SectionCrowns(side, song.Id, course) is { } crowns
                // Crowns from before a short song had 3 sections are not these sections'.
                && crowns.Count == song.AiSections.ElementAtOrDefault(course) ? crowns : null);
    }

    internal static void BindEntryFinalization(LuaTable manager, LuaTable[] players, Action<int> setSoloSide)
    {
        static bool entered(LuaTable player) => player["user_type"].Number != 0;
        manager["ClearNoCreditEntry"] = fn("ClearNoCreditEntry", _ =>
        {
            for (var side = 0; side < players.Length; side++)
                if (entered(players[side]) && !players[side]["is_use_credit"].IsTruthy)
                    players[side] = makePlayData();
        });
        manager["CopySingle2PTo1P"] = fn("CopySingle2PTo1P", _ =>
        {
            var (left, right) = (entered(players[0]), entered(players[1]));
            if (left == right)
                return;
            setSoloSide(left ? 0 : 1);
            if (right)
            {
                players[0] = players[1];
                players[1] = makePlayData();
            }
        });
    }

    internal static void BindSongAvailability(LuaTable manager, IReadOnlyDictionary<int, NijiiroSongEntry> songs,
        Func<int, string, bool> available)
    {
        NijiiroSongEntry? availableSong(LuaCall c)
        {
            var side = c[0];
            var uid = c[1];
            return side.IsNumber && side.Number is 0 or 1
                && uid.IsNumber && uid.Number is >= int.MinValue and <= int.MaxValue
                && uid.Number == (int)uid.Number
                && songs.TryGetValue((int)uid.Number, out var song)
                && available((int)side.Number, song.Id) ? song : null;
        }

        manager["IsSongEnableSongSelectPlayer"] = fn("IsSongEnableSongSelectPlayer", c =>
            c.Return(availableSong(c) is not null));
        // This gates the script's switch to Ura. The script tracks which panel it is showing.
        manager["GetUserOpenUraFlag"] = fn("GetUserOpenUraFlag", c =>
            c.Return(availableSong(c)?.Stars.ElementAtOrDefault((int)TaikoCourse.Ura) > 0));
    }

    internal static void BindRecords(LuaTable manager, Func<int, int, int, (long Score, int Crown)?> best,
        Func<int, int, int, IReadOnlyList<int>?>? sectionCrowns = null)
    {
        // Folder panels prepare a chart just before reading it. Keep only the next matching read per player
        // so later visits can see scores refreshed in the background.
        var prepared = new Dictionary<int, (int Song, int Course, (long Score, int Crown)? Best)>();
        static (int Side, int Song, int Course) key(LuaCall c) =>
            ((int)c.OptNumber(0, 0), (int)c.OptNumber(1, -1), (int)c.OptNumber(2, 0));

        (long Score, int Crown)? read(int side, int song, int course) =>
            side is 0 or 1 && song >= 0 && course is >= 0 and <= 4 ? best(side, song, course) : null;

        manager["SetPlayerHiScoreFromBestScore"] = fn("SetPlayerHiScoreFromBestScore", c =>
        {
            var (side, song, course) = key(c);
            if (side is 0 or 1)
                prepared[side] = (song, course, read(side, song, course));
        });
        static LuaTable highScore((long Score, int Crown)? record) =>
            table(("userdata_status", record.HasValue ? 1 : 0), ("score", record?.Score ?? 0));

        var recordInfo = fn("GetEnsoRecordInfo", c =>
        {
            var (side, song, course) = key(c);
            var record = prepared.Remove(side, out var next) && next.Song == song && next.Course == course
                ? next.Best : read(side, song, course);
            if (traceCalls) Console.WriteLine($"[lua-call] record {side} {song} {course} -> {record}");
            c.Return(table(("crown", record?.Crown ?? 0), ("scoreRank", ScoreRank(record?.Score ?? 0)),
                ("isPlay", record.HasValue),
                ("crown_section", list([.. (sectionCrowns?.Invoke(side, song, course) ?? []).Select(static crown => (LuaValue)crown)])),
                ("hiScore", highScore(record))));
        });
        manager["GetEnsoRecordInfo"] = recordInfo;
        manager["GetEnsoRecordInfoOriginal"] = recordInfo;
        manager["GetMusicRecordInfo"] = fn("GetMusicRecordInfo", c =>
        {
            var (side, song, _) = key(c);
            var crowns = new LuaTable();
            var ranks = new LuaTable();
            (long Score, int Crown)? highest = null;
            for (var course = 0; course < 5; course++)
            {
                var record = read(side, song, course);
                crowns[course + 1] = record?.Crown ?? 0;
                ranks[course + 1] = ScoreRank(record?.Score ?? 0);
                if (record is { } current && (highest is null || current.Score > highest.Value.Score))
                    highest = current;
            }
            c.Return(table(("crown", crowns), ("scoreRank", ranks), ("hiScore", highScore(highest))));
        });
    }

    /// <summary>
    /// An account's player is a card player: the scripts show its crowns for disp_crown_level's course (the game's
    /// profile setting; here the course the player last played).
    /// </summary>
    private void seatAccount(int side)
    {
        if (_players?.HasAccount(side) != true)
            return;
        var p = _entryPlayers[side];
        p["user_type"] = 2; // UserType.kCard
        var data = p["user_data"].Table!;
        data["title"] = _players.Title(side) ?? "";
        data["title_base_id"] = _players.TitlePlate(side);
        var records = data["totalRecordInfo"].Table!;
        var course = Math.Clamp(_players.CrownCourse(side), 0, 3); // EnsoLevelType kEasy..kMania
        records["disp_crown_flag"] = true;
        records["disp_crown_level"] = course;
        data["disp_info"].Table!["disp_bestscore_level"] = course; // AI battle's section crowns are that course's
        // Totals by CrownType and ScoreRank (+1: Lua lists), for that course.
        var crowns = new int[4];
        var ranks = new int[8];
        foreach (var (score, crown) in _players.Bests(side, course))
        {
            crowns[Math.Clamp(crown, 0, 3)]++;
            ranks[ScoreRank(score)]++;
        }
        records["crown_num"] = list([.. crowns.Select(static n => (LuaValue)n)]);
        records["scorerank_num"] = list([.. ranks.Select(static n => (LuaValue)n)]);
    }

    private static LuaTable makePlayData()
    {
        var tokenData = new LuaTable { MissingIndex = (_, _) => table(("id", 0), ("point", 0)) };
        LuaTable dispInfo() => table(("is_disp_dani", false), ("is_disp_bestscore", false), ("is_aitutorial_play", true), ("is_oni_open", true));
        return table(
            ("user_type", 0),
            ("is_use_credit", false),
            ("user_data", table(
                ("title", ""), ("title_base_id", 0), ("tournament_entry_no", ""),
                ("disp_info", dispInfo()),
                ("daniRecordInfo", table(("now_dani", 0), ("normal_rank", new LuaTable { MissingIndex = static (_, _) => 0 }))),
                ("tokenData", tokenData),
                ("challengeCompe", table(
                    ("challenge", new LuaTable()), ("challenge_size", 0),
                    ("user_compe", new LuaTable()), ("user_compe_size", 0),
                    ("bng_compe", new LuaTable()), ("bng_compe_size", 0))),
                ("totalRecordInfo", table(("disp_crown_flag", false))))),
            ("disp_info", dispInfo()),
            ("qr_data", table(("qrDataList_size", 0), ("qrDataList", new LuaTable()))));
    }

    private void installSongSelectData(LuaTable g)
    {
        g["is_joinPlayer"] = list(true, BothEntered);
        g["globalSeasonId"] = 4;
        g["DefaultTokenSeason"] = enumeration("kSpring", "kSummer", "kAutumn", "kWinter");
        g["globalIsTournamentMode"] = false;
        g["playSongCount"] = _players?.Stage ?? 1;
        // ponytail: dani, shop, custom (by QR code) and the arcade server's own folders stay out: nothing fills them here.
        _event = _aiBattle ? null : _players?.Event; // normal play only, as Green's
        _folders = _event is null ? SongFolders(_catalog) : EventFirst(SongFolders(_catalog), _event, _catalog.Songs);
        var folders = _folders.Where(folder => folder.Id switch
        {
            "sort_select" => true,
            "favorite" => _players?.Favourites.Count > 0,
            "recent" => _players?.RecentSongs.Count > 0,
            _ => folder.Songs.Any(_songsByUniqueId.ContainsKey),
        }).ToList();
        var genres = folders.ConvertAll(static folder => folder.Id);
        g["tbl_genreName"] = list([.. genres.Select(static n => (LuaValue)n)]);
        foreach (var name in new[] { "tbl_is_lock_", "tbl_is_urafumen_lock_", "tbl_closeDispType", "daniMusicList", "needTokenList" })
            g[name] = new LuaTable();
        g["is_favoriteFolder"] = genres.Contains("favorite");
        g["is_recentFolder"] = genres.Contains("recent");
        foreach (var name in new[] { "is_customFolder", "is_customExFolder", "is_daniFolder",
                     "is_shopFolder", "is_EnableChangeSortSelect", "select_sort_data_1P_use", "select_sort_data_2P_use" })
            g[name] = false;
        g["is_already_play_tutorial_"] = true;
        if (_aiBattle)
        {
            var (wins, toNext) = _players?.AiBattleWins ?? (0, 1);
            _entryPlayers[0]["user_data"].Table!["aiBattleRecordInfo"] = table(("current_win_num", wins), ("v11_ai_rank", 0), ("v11_win_num", 0));
            g["nextRewardNeedTotalWins"] = toNext;
            g["aiCondition"] = 3; // AICondition.kNormal, as Green's always is
        }
        foreach (var side in new[] { "1P", "2P" })
        {
            g[$"select_sort_data_{side}_star"] = 1;
            g[$"select_sort_data_{side}_level"] = 1;
            g[$"select_sort_data_{side}_priority"] = 1;
            // The sort folder's crowns per CrownType (+1) and its song count, for the player board.
            g[$"select_sort_data_{side}_crown_num"] = list(0, 0, 0, 0);
            g[$"select_sort_data_{side}_crown_max"] = 0;
        }
        foreach (var name in new[] { "saveCurrentLevel", "saveCurrentPriority", "saveCurrentStar", "saveLastSelectPlayer" })
            g[name] = 1;
        foreach (var name in new[] { "open_select_sort_window_player", "backPanelNum", "randomPanelNum", "reselectSortPanelNum" })
            g[name] = 0;

        var order = new LuaTable();
        g["GenreFolderInfo"] = table(("create", fn("create", c =>
        {
            var key = c[0].IsNil ? "pops" : c[0].ToString();
            var index = genres.IndexOf(key);
            c.Return(table(
                ("unique_id", index < 0 ? 1 : folders[index].UniqueId), ("id", key), ("order", index < 0 ? 1 : index + 1),
                ("vo_toneId", index < 0 ? "senkyoku_loop" : folders[index].Voice),
                ("isServerReleasedFlag", true)));
        })));

        foreach (var song in _catalog.Songs)
            order[order.Length + 1] = song.UniqueId;
        g["tbl_songUniqueId"] = order;
        g["selectedSongNum"] = order.Length;
        g["MusicInfo"] = table(("create", fn("create", c =>
        {
            var uid = (int)c.OptNumber(0, 1);
            var song = _songsByUniqueId.GetValueOrDefault(uid)
                ?? new NijiiroSongEntry(uid, $"song_{uid}", 0, [1, 2, 3, 4, 0], new bool[5], false, $"song_{uid}");
            c.Return(table(
                ("unique_id", song.UniqueId), ("id", song.Id), ("is_papamama", song.IsPapaMama), ("genre", song.GenreNo),
                ("song_key", $"song_{song.Id}"), ("song_sub_key", $"song_sub_{song.Id}"), ("detail_song_key", $"song_detail_{song.Id}"),
                ("song_bankname", song.SongBankName),
                ("GetStar", fn("GetStar", s => s.Return(song.Stars.ElementAtOrDefault((int)s.OptNumber(1, 0))))),
                ("IsBranch", fn("IsBranch", s => s.Return(song.Branches.ElementAtOrDefault((int)s.OptNumber(1, 0)))))));
        })));
        g["MusicAISectionData"] = table(("create", fn("create", c =>
        {
            var song = _songsByUniqueId.GetValueOrDefault((int)c.OptNumber(0, 0));
            c.Return(table(("sectionNum", list([.. (song?.AiSections ?? [5, 5, 5, 5, 5]).Select(static count => (LuaValue)count)]))));
        })));
        g["MusicAttribute"] = table(("create", fn("create", c =>
            c.Return(table(("is_newsong", _catalog.NewSongs.Contains((int)c.OptNumber(0, 0))))))));
        g["QRCodeInfo"] = table(("create", fn("create", c => c.Return(table(("titleUID", -1), ("titleDesignID", 0))))));
    }

    internal static void InstallResultGlobals(LuaTable g, INijiiroPlayerData? players, NijiiroEnsoResult r)
    {
        var second = r.Second;
        LuaTable pair(Func<NijiiroEnsoResult, int> read) => list(read(r), second is null ? 0 : read(second));
        g["g_entryType"] = second is null ? 0 : 2;
        g["g_isFadefinish"] = false;
        foreach (var name in new[] { "g_isGameOver", "g_isTournamentMode", "g_isQRCodeImageValid" })
            g[name] = false;
        g["g_isLastSong"] = r.LastSong;
        g["g_songTitle"] = $"song_{r.SongId}";
        g["g_difficulty"] = list(r.CourseIndex, second?.CourseIndex ?? r.CourseIndex);
        g["g_totalScore"] = pair(play => play.Score);
        g["g_goodNum"] = pair(play => play.Great);
        g["g_okNum"] = pair(play => play.Good);
        g["g_badNum"] = pair(play => play.Miss);
        g["g_maxcomboNum"] = pair(play => play.MaxCombo);
        g["g_dramrollNum"] = pair(play => play.RollHits);
        g["g_tamashiiGage"] = pair(play => play.GaugeSegments);
        g["g_crown"] = pair(crown);
        g["g_scoreRank"] = pair(play => ScoreRank(play.RankedScore));
        g["g_resultType"] = pair(play => play.Cleared ? (play.Miss == 0 ? 2 : 1) : 0);
        g["g_isCardUser"] = list(players?.HasAccount(0) == true, second is not null && players?.HasAccount(1) == true);
        g["g_resultDispOffDonKatsu"] = list(false, false);
        g["g_resultCharaStringId"] = list("", "");
        g["g_resultStandCharaFlaFile"] = list("", "");
        g["g_eventTokenId"] = 0;
        g["g_isValidEvent"] = list(false, false);
        g["g_isFinishAllEffect"] = false;
        g["g_isFinishGameOver"] = false;
        g["g_isDefaultTokenComplete"] = list(false, false);
        g["g_isEventTokenComplete"] = list(false, false);
        foreach (var name in new[] { "g_noticeRewardNum", "g_currentNormalToken", "g_addNormalToken", "g_currentEventToken", "g_addEventToken" })
            g[name] = list(0, 0);
        foreach (var side in new[] { "1p", "2p" })
            foreach (var name in new[] { "g_rewardTokenNeedPoint", "g_rewardType", "g_rewardUniqueId", "g_rewardValue", "g_rewardNameKey",
                         "g_rewardMessage", "g_rewardNoticeType", "g_rewardNoticeNameKey", "g_rewardNoticeTokenNeedPoint" })
                g[name + side] = new LuaTable();
        long best(int side, NijiiroEnsoResult play) => play.PreviousBest ?? players?.Best(side, play.SongId, play.CourseIndex)?.Score ?? 0;
        g["g_hiscore"] = list(best(0, r), second is null ? 0 : best(1, second));
        var options = players?.Options(0) ?? default;
        var other = second is null ? default : players?.Options(1) ?? default;
        g["g_optionSpeed"] = list(options.Speed, other.Speed);
        g["g_optionDron"] = list(options.Doron ? 1 : 0, other.Doron ? 1 : 0);
        g["g_optionReverse"] = list(options.Reverse ? 1 : 0, other.Reverse ? 1 : 0);
        g["g_optionRandomlv"] = list(options.Random, other.Random);
        g["g_optionNoteDrawAdjust"] = list(options.NoteDrawAdjust, other.NoteDrawAdjust);
        foreach (var name in new[] { "g_getRewardNum", "g_resultMessageRate", "g_resultPuchiCharaID" })
            g[name] = list(0, 0);
        foreach (var name in new[] { "g_rewardTokenId1p", "g_rewardTokenId2p", "g_qrcodeWindowGuideTextList", "g_qrcodeWindowTitleTextList",
                     "g_qrcodeWindowTitleTextSubList" })
            g[name] = new LuaTable();
    }

    /// <summary>AI battle's results (the last play) and the credit's summary (every play).</summary>
    internal static void InstallAiResultGlobals(LuaTable g, INijiiroPlayerData? players, IReadOnlyList<NijiiroEnsoResult> plays)
    {
        var r = plays[^1];
        var ai = r.Ai!;
        g["g_joinSide_"] = 1; // one player, always in the scripts' first slot
        g["g_entryType_"] = 0;
        g["g_isLastSong_"] = r.LastSong;
        g["g_currentSongCount_"] = g["g_maxSongCount_"] = plays.Count;
        g["g_isCardUser_"] = ai.Wins.HasValue;
        g["g_winCount_"] = ai.Wins ?? 0;
        g["g_nextReward_"] = ai.NextRewardWins;
        g["g_winCountDisplay_"] = !ai.Wins.HasValue ? 0 : ai.NextRewardWins == 0 ? 1 : 2;
        g["g_songTitle_"] = $"song_{r.SongId}";
        g["g_result_"] = ai.Won ? 1 : 2;
        g["g_ensoResult_"] = !r.Cleared ? 0 : r.Miss != 0 ? 1 : r.Good != 0 ? 2 : 3;
        g["g_difficulty_"] = r.CourseIndex;
        g["g_crown_"] = crown(r);
        g["g_scoreRank_"] = ScoreRank(r.RankedScore);
        g["g_tamashiiGage_"] = r.GaugeSegments;
        g["g_scoreNum_"] = r.Score;
        g["g_goodNum_"] = r.Great;
        g["g_okNum_"] = r.Good;
        g["g_badNum_"] = r.Miss;
        g["g_maxcomboNum_"] = r.MaxCombo;
        g["g_dramrollNum_"] = r.RollHits;
        g["g_bestScore_"] = r.PreviousBest ?? 0;
        var options = players?.Options(0) ?? default;
        g["g_optionSpeed_"] = options.Speed;
        g["g_optionDron_"] = options.Doron;
        g["g_optionReverse_"] = options.Reverse;
        g["g_optionRandomlv_"] = options.Random;
        g["g_optionNoteDrawAdjust_"] = options.NoteDrawAdjust;
        g["g_sectionMax_"] = ai.Sections.Count;
        g["g_sectionResult_"] = each(ai.Sections, static section => section.Won ? 1 : 2);
        g["g_sectionCrown_"] = each(ai.Sections, static section => section.Crown);
        g["g_sectionScore_"] = each(ai.Scores, static score => score);
        g["g_sectionGoodNum_"] = each(ai.Sections, static section => section.Player.Great);
        g["g_sectionOkNum_"] = each(ai.Sections, static section => section.Player.Good);
        g["g_sectionBadNum_"] = each(ai.Sections, static section => section.Player.Miss);
        g["g_sectionDramrollNum_"] = each(ai.Sections, static section => section.Player.Rolls);
        var best = bests(ai);
        g["g_sectionTotalBestScore_"] = each(best, static section => section.Score); // 0: no difference shown
        g["g_sectionBestGoodNum_"] = each(best, static section => section.Counts.Great);
        g["g_sectionBestOkNum_"] = each(best, static section => section.Counts.Good);
        g["g_sectionBestBadNum_"] = each(best, static section => section.Counts.Miss);
        g["g_sectionBestDramrollNum_"] = each(best, static section => section.Counts.Rolls);
        // The rewards got now, each shown and offered to wear; then the next one. A value is what the script hands back:
        // a title's plate, a costume part's id (the game's is its file's number; ours are ids everywhere).
        g["g_aiGetRewardNum"] = ai.Rewards.Count;
        g["g_aiRewardType"] = each(ai.Rewards, static reward => reward.Type);
        g["g_aiRewardUniqueId"] = each(ai.Rewards, static reward => reward.UniqueId);
        g["g_aiRewardMessage"] = each(ai.Rewards, static _ => "result_reward_get");
        g["g_aiRewardValue"] = each(ai.Rewards, static reward => reward.Type == 0 ? reward.Plate : reward.UniqueId);
        g["g_aiRewardNameKey"] = each(ai.Rewards, static reward => reward.NameKey);
        g["g_aiRewardTokenId"] = each(ai.Rewards, static _ => -1); // no event's
        g["g_aiRewardTokenNeedPoint"] = each(ai.Rewards, static reward => reward.Wins);
        g["g_aiWinCountComplete"] = ai.NextRewardWins == 0;
        g["g_aiNoticeRewardNum"] = ai.NextRewardWins == 0 ? 0 : 1;
        g["g_aiRewardNoticeTokenNeedPoint"] = list(ai.NextRewardWins);
        g["g_aiRewardNoticeType"] = list(ai.NextReward?.Type ?? 0);
        g["g_aiRewardNoticeUniqueId"] = list(ai.NextReward?.UniqueId ?? 0);
        g["g_aiRewardNoticeNameKey"] = list(ai.NextReward?.NameKey ?? "");

        // One play's in the results, every play's in the summary.
        g["g_isAllOnpuEnd_"] = g["g_isAllOnpuEnd_"].Table is null ? ai.PlayedToEnd : each(plays, static play => play.Ai!.PlayedToEnd);
        g["g_totalSectionNum_"] = each(plays, static play => play.Ai!.Sections.Count);
        g["g_totalSongName_"] = each(plays, static play => $"song_{play.SongId}");
        g["g_totalDifficulty_"] = each(plays, static play => play.CourseIndex);
        g["g_totalScoreNum_"] = each(plays, static play => play.Score);
        g["g_totalCrown_"] = each(plays, static play => crown(play));
        g["g_totalscoreRank_"] = each(plays, static play => ScoreRank(play.RankedScore));
        g["g_totalBestScoreNum_"] = each(plays, static play => play.PreviousBest ?? 0);
        g["g_totalBestCrown_"] = each(plays, static _ => 0);
        g["g_totalBestScoreRank_"] = each(plays, static play => ScoreRank(play.PreviousBest ?? 0));
        g["g_totalSectionCrown_"] = each(plays, static play => each(play.Ai!.Sections, static section => section.Crown));
        g["g_totalSectionTotalScore_"] = each(plays, static play => each(play.Ai!.Scores, static score => score));
        g["g_totalBestSectionCrown_"] = each(plays, static play => each(bests(play.Ai!), static section => section.Crown));
        g["g_totalBestSectionTotalScore_"] = each(plays, static play => each(bests(play.Ai!), static section => section.Score));

        static LuaTable each<T>(IEnumerable<T> values, Func<T, LuaValue> read) => list([.. values.Select(read)]);
        static IReadOnlyList<Waddamburo.Game.Gameplay.AiSectionBest> bests(NijiiroAiResult ai) =>
            ai.Best is { } kept && kept.Count == ai.Sections.Count ? kept : new Waddamburo.Game.Gameplay.AiSectionBest[ai.Sections.Count];
    }

    private static int crown(NijiiroEnsoResult play) => !play.Cleared ? 0 : play.Miss != 0 ? 1 : play.Good != 0 ? 2 : 3;

    private void storeSettings(int side, LuaTable settings)
    {
        if (_players is null || _entryPlayers[side]["user_type"].Number == 0) return;
        _players.SetOptions(side, ReadOptions(settings, _players.Options(side)));
    }

    internal static NijiiroOptions ReadOptions(LuaTable settings, NijiiroOptions previous)
    {
        int read(string field, int fallback) => settings[field] is { IsNumber: true } value ? (int)value.Number : fallback;
        return new(read("speed", previous.Speed), read("dron", previous.Doron ? 1 : 0) != 0,
            read("reverse", previous.Reverse ? 1 : 0) != 0, read("randomlv", previous.Random),
            read("neiro", previous.Tone), read("noteDrawAdjust", previous.NoteDrawAdjust),
            read("ensoSkip", previous.EnsoSkip), read("voiceSkip", previous.VoiceSkip));
    }

    internal static bool IsJoin(LuaValue nextMode) => nextMode is { IsNumber: true, Number: 2 }; // SceneType.kEntry

    private void luaFinish(int scene)
    {
        if (PendingTransition is not null) return; // AI battle's Song Select asks every tick
        Console.WriteLine($"[LuaHost] Common.LuaFinish(SceneType={scene})");
        if (scene == 0 && Id is NijiiroScreenId.DaniSelect or NijiiroScreenId.SongSelect
            && _lua.Globals["user_setting_Original_data_"].Table is { } settings)
            for (var side = 0; side < 2; side++)
                if (_entryPlayers[side]["user_type"].Number != 0
                    && (_aiBattle && side == 0 ? settings : settings[side + 1].Table) is { } set)
                    storeSettings(side, set);
        if (Id == NijiiroScreenId.DaniSelect && scene == 0)
        {
            PendingTransition = NijiiroScreenId.Enso;
            return;
        }
        // The other drum joined on the first song: back through the entry, which charges it.
        if (Id == NijiiroScreenId.SongSelect && IsJoin(_lua.Globals["nextMode"]))
        {
            PendingTransition = NijiiroScreenId.Entry;
            return;
        }
        if (Id == NijiiroScreenId.SongSelect && scene == 0 && _lua.Globals["songIdstr"].String is { Length: > 0 } songId)
        {
            var course = Math.Clamp((int)(_lua.Globals["selectedCourse1P"].IsNumber ? _lua.Globals["selectedCourse1P"].Number : 0), 0, 4);
            SelectedSong = new NijiiroSongSelection(songId, course, BothEntered
                ? Math.Clamp((int)_lua.Globals["selectedCourse2P"].Number, 0, 4) : null);
            PendingTransition = NijiiroScreenId.Enso;
            Console.WriteLine($"[LuaHost] Song confirmed: '{songId}' course={course}");
            return;
        }
        AiBattlePicked = Id == NijiiroScreenId.Entry && scene == 5;
        PendingTransition = Id == NijiiroScreenId.Result ? NijiiroScreenId.SongSelect : scene switch
        {
            0 => Id,
            1 => NijiiroScreenId.Title,
            2 => NijiiroScreenId.Entry,
            4 when Id == NijiiroScreenId.Entry && !BothEntered && _players?.DanAvailable == true => NijiiroScreenId.DaniSelect,
            _ => NijiiroScreenId.SongSelect,
        };
    }

    // ---- MovieClip handles -----------------------------------------------------------------------

    /// <summary>A clip handle: (movie index, clip path inside that movie). Unknown keys are child clips.</summary>
    private LuaTable movieClip(int movie, string path)
    {
        var mc = table(("_mid", movie), ("_path", path));
        mc.MissingIndex = (self, key) =>
        {
            var name = key.ToString();
            if (name == "current_frame") return currentFrame(self);
            var method = _movieClipMethods[key];
            return method.IsNil ? childClip(self, name) : method;
        };
        // A method we lack resolves as a child clip; calling it lands here.
        mc.CallHook = c => logMissing($"MovieClip method '{c[0].Table?["_path"]}'");
        return mc;
    }

    private void installMovieClip()
    {
        var m = _movieClipMethods;
        m["GetChildMc"] = fn("GetChildMc", c => c.Return(childClip(c.Table(0), c[1].IsNil ? "" : c.String(1))));
        m["GotoAndPlay"] = fn("GotoAndPlay", c => gotoFrame(c, play: true));
        m["GotoAndStop"] = fn("GotoAndStop", c => gotoFrame(c, play: false));
        m["Play"] = fn("Play", c => playClip(c.Table(0), true));
        m["Stop"] = fn("Stop", c => playClip(c.Table(0), false));
        m["IsPlay"] = fn("IsPlay", c =>
        {
            var (player, path) = clip(c.Table(0));
            c.Return(player?.InstanceFrame(path)?.Playing ?? false);
        });
        m["SetVisible"] = fn("SetVisible", c =>
        {
            var (player, path) = clip(c.Table(0));
            if (player is null) return;
            if (path.Length == 0) player.Hidden = !c[1].IsTruthy;
            else player.SetInstanceHidden(path, !c[1].IsTruthy);
        });
        m["SetText"] = fn("SetText", c => setText(c, wordlist: true));
        m["SetTextString"] = fn("SetTextString", c => setText(c, wordlist: false));
        m["IsInCurrentLabelMc"] = fn("IsInCurrentLabelMc", c =>
        {
            var (player, path) = clip(c.Table(0));
            path = joinPath(path, c.String(1));
            c.Return(player?.InstanceFrame(path) is { } state
                && player.TryGetLabelFrame(path, c.String(2), out var frame) && state.Frame == frame);
        });
        m["GetCurrentFrame"] = fn("GetCurrentFrame", c => c.Return(currentFrame(c.Table(0))));
        m["GetTotalFrames"] = fn("GetTotalFrames", c =>
        {
            var (player, path) = clip(c.Table(0));
            c.Return(player?.InstanceFrameCount(path) ?? 0);
        });
        m["GetVisible"] = fn("GetVisible", c =>
        {
            var (player, path) = clip(c.Table(0));
            c.Return(player?.IsInstanceVisible(path) == true);
        });
        m["LoadMovie"] = fn("LoadMovie", c =>
        {
            var self = c.Table(0);
            loadMovieAt((int)self["_mid"].Number, joinPath(self["_path"].ToString(), c[2].IsNil ? "" : c.String(2)), c.String(1));
        });
        foreach (var name in new[] { "SetColorTransform", "SetTextBorderColor", "SetTextColor", "SetTextSize", "SetAlpha", "SetColor", "SetScale", "SetPos" })
            m[name] = fn(name, setAppearance);
    }

    // Optional child and field names precede the numeric arguments, as in SetText.
    private void setAppearance(LuaCall c)
    {
        var self = c.Table(0);
        var path = self["_path"].ToString();
        var i = 1;
        for (; c[i].String is { } child; i++)
            path = joinPath(path, child);
        var (movie, target) = resolveMounted((int)self["_mid"].Number, path);
        var player = _movies[movie];
        if (!c[i].IsNumber || !double.IsFinite(c[i].Number)) return;
        var value = (float)c[i].Number;
        var rgb = (uint)(int)value & 0xffffff;
        switch (c.FunctionName)
        {
            case "SetTextBorderColor": player.SetInstanceTextStyle(target, border: rgb); break;
            case "SetTextColor": player.SetInstanceTextStyle(target, fill: rgb); break;
            case "SetTextSize": player.SetInstanceTextStyle(target, size: value); break;
            case "SetAlpha": player.TrySetInstanceAlpha(target, Math.Clamp(value, 0, 1)); break;
            case "SetPos" when c[i + 1].IsNumber:
                player.SetInstanceTransform(target, value, (float)c[i + 1].Number, scale: false);
                break;
            case "SetScale":
                player.SetInstanceTransform(target, value, (float)c.OptNumber(i + 1, value), scale: true);
                break;
            case "SetColor":
                player.SetInstanceColour(target, new((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1));
                break;
            case "SetColorTransform" when c.Count == i + 8:
                player.SetInstanceColour(target, channels(c, i, 256), channels(c, i + 4, 255));
                break;
        }

        static LumenRenderColor channels(LuaCall call, int start, float divisor) =>
            new((float)call.Number(start) / divisor, (float)call.Number(start + 1) / divisor,
                (float)call.Number(start + 2) / divisor, (float)call.Number(start + 3) / divisor);
    }

    private (LumenPlayer? Player, string Path) clip(LuaTable mc)
    {
        var movie = (int)mc["_mid"].Number;
        return ((uint)movie < (uint)_movies.Count ? _movies[movie] : null, mc["_path"].ToString());
    }

    private LuaValue childClip(LuaTable self, string name)
    {
        var (movie, path) = resolveMounted((int)self["_mid"].Number, joinPath(self["_path"].ToString(), name));
        return movieClip(movie, path);
    }

    private LuaValue currentFrame(LuaTable mc)
    {
        var (player, path) = clip(mc);
        return (player?.InstanceFrame(path)?.Frame ?? 0) + 1;
    }

    /// <summary>
    /// A child a script names is found at any depth: the note position's box takes its text, number and arrows by names two
    /// clips down. <paramref name="direct"/> when it is there, or nothing below has the name.
    /// </summary>
    internal static string Named(LumenPlayer player, string path, string child, string direct)
    {
        if (child.Length == 0 || child.Contains('/') || player.InstanceFrame(direct) is not null)
            return direct;
        var below = player.FindBelow(path, child);
        if (traceCalls) Console.WriteLine($"[lua-named] {player.Name} {direct} -> {below ?? "(missing)"}");
        return below ?? direct;
    }

    /// <summary>mc:GotoAndPlay(frame) or mc:GotoAndPlay("child", frame); frames are 1-based, labels strings.</summary>
    private void gotoFrame(LuaCall c, bool play)
    {
        var self = c.Table(0);
        var (player, path) = clip(self);
        var target = c[1];
        if (!c[2].IsNil)
        {
            int movie;
            (movie, path) = resolveMounted((int)self["_mid"].Number, joinPath(path, c[1].ToString()));
            player = _movies[movie];
            path = Named(player, self["_path"].ToString(), c[1].ToString(), path);
            target = c[2];
        }
        if (player is null) return;
        // The script plays the flip's sound next (its flip back to oni has the same one, and stays plain).
        if (_players?.GlitchUra == true && target.String == "change_ura" && player.TryGotoLabel(path, "change_ura_ymkk", play))
        {
            _glitchSound = true;
            return;
        }
        if (target.IsNumber) player.TryGotoFrame(path, Math.Max(0, (int)target.Number - 1), play);
        else if (target.String is { Length: > 0 } label && !(play && AlreadyOpen(player, path, label)))
            player.TryGotoLabel(path, label, play);
    }

    // Opening a folder plays "on", then requests "select_on" when the preview starts.
    // The latter starts closed and leads back into "on". Scrolling still opens a closed board.
    internal static bool AlreadyOpen(LumenPlayer player, string path, string label) =>
        label == "select_on" && player.Name == "common_song_select_main_song_board" && path == "main/board"
        && player.InstanceFrame(path) is { } state
        && player.TryGetLabelFrame(path, "on", out var open) && state.Frame >= open
        && player.TryGetLabelFrame(path, "select_off", out var closing) && state.Frame < closing;

    private void playClip(LuaTable mc, bool play)
    {
        var (player, path) = clip(mc);
        if (player is null) return;
        if (path.Length == 0)
        {
            if (play) player.Play();
            else player.Stop();
        }
        else if (player.InstanceFrame(path) is { } state)
            player.TryGotoFrame(path, state.Frame, play);
    }

    private NijiiroEvent? _event;
    private IReadOnlyList<NijiiroFolder> _folders = [];

    // The event's folder comes first: the event's own themed folder where the game has one, else おすすめ楽曲特集, whose
    // songs only the arcade's server knew. It holds the event's songs alone (the ones that earn tickets).
    public static IReadOnlyList<NijiiroFolder> EventFirst(IReadOnlyList<NijiiroFolder> folders, NijiiroEvent running,
        IReadOnlyList<NijiiroSongEntry> catalog)
    {
        var id = EventFolder(running);
        int[] songs = [.. PersonalFolder(catalog, running.Songs).Select(static song => song.UniqueId)];
        return songs.Length == 0 || folders.FirstOrDefault(folder => folder.Id == id) is not { } own ? folders
            : [own with { Songs = songs, Swapped = [] }, .. folders.Where(folder => folder.Id != id)];
    }

    public static string EventFolder(NijiiroEvent running) => running.Key switch { "touhou" => "event1", "imas" => "event2", _ => "event3" };

    // The installation's folders, or the genres and the sort without its folder table.
    public static IReadOnlyList<NijiiroFolder> SongFolders(NijiiroCatalogData catalog)
    {
        if (catalog.Folders.Count > 0)
            return catalog.Folders;
        string[] voices = ["focus_pops_loop", "focus_anime_loop", "focus_kids_loop", "focus_vocaloid_loop",
            "focus_gamemusic_loop", "focus_namcooriginal_loop", "focus_variety_loop", "focus_classic_loop"];
        return [.. Genres.Select((id, genre) => new NijiiroFolder(id, 100 + genre, voices[genre],
                [.. catalog.Songs.Where(song => song.GenreNo == genre).Select(static song => song.UniqueId)], [])),
            new("sort_select", 1006, "focus_muzukashisa_loop", [], []),
            new("favorite", 1000, "senkyoku_loop", [], []), new("recent", 1001, "senkyoku_loop", [], [])];
    }

    internal static IEnumerable<NijiiroSongEntry> PersonalFolder(IReadOnlyList<NijiiroSongEntry> catalog, IReadOnlyList<string> ids)
    {
        var byId = new Dictionary<string, NijiiroSongEntry>();
        foreach (var song in catalog) byId.TryAdd(song.Id, song);
        return ids.Distinct().Where(byId.ContainsKey).Select(id => byId[id]);
    }

    // Priorities 2..4 put charts still missing the requested crown first, retaining catalog order within each group.
    internal static IEnumerable<NijiiroSongEntry> Prioritize(IEnumerable<NijiiroSongEntry> songs, int priority,
        Func<NijiiroSongEntry, int> crown) => priority is >= 2 and <= 4
        ? songs.OrderBy(song => crown(song) >= priority - 1) : songs;

    private void fillFolder(string genreId)
    {
        var g = _lua.Globals;
        var folder = _folders.FirstOrDefault(folder => folder.Id == genreId && folder.Songs.Count > 0);
        // The sort folders: the songs whose course (select_sort_data_1P_level, 1 easy .. 5 ura) has the stars chosen
        // (_star, 1..10); 0 or 99 = not chosen (every song).
        static int chosen(LuaValue value) => value.IsNumber && value.Number is >= 1 and < 99 ? (int)value.Number : 0;
        bool sorted(NijiiroSongEntry song, string side) => chosen(g[$"select_sort_data_{side}_level"]) is var level
            && chosen(g[$"select_sort_data_{side}_star"]) is var star
            && (level == 0 || star == 0 || (level <= song.Stars.Length && song.Stars[level - 1] == star));
        var sortCourse = Math.Max(chosen(g["select_sort_data_1P_level"]), 1) - 1;
        var entries = genreId switch
        {
            "favorite" => PersonalFolder(_catalog.Songs, _players?.Favourites ?? []),
            "recent" => PersonalFolder(_catalog.Songs, _players?.RecentSongs ?? []),
            _ when folder is not null => folder.Songs.Where(_songsByUniqueId.ContainsKey).Select(id => _songsByUniqueId[id]),
            _ => Prioritize(_catalog.Songs.Where(song => sorted(song, "1P")), chosen(g["select_sort_data_1P_priority"]),
                song => _players?.Best(0, song.Id, sortCourse)?.Crown ?? 0),
        };
        var songs = new LuaTable();
        var swapped = new LuaTable();
        foreach (var song in entries)
        {
            songs[songs.Length + 1] = song.UniqueId;
            swapped[songs.Length] = folder?.Swapped.Contains(song.UniqueId) == true ? 1 : 0;
        }
        g["tbl_closeDispType"] = swapped;
        g["tbl_songUniqueId"] = songs;
        g["selectedSongNum"] = songs.Length;
        if (folder is not null || genreId is "favorite" or "recent" || _players is null)
            return;
        // The player boards' counts for the sort: each side's crowns (by CrownType, +1) over its sort's songs.
        for (var side = 0; side < 2; side++)
        {
            var name = side == 0 ? "1P" : "2P";
            var course = Math.Max(chosen(g[$"select_sort_data_{name}_level"]), 1) - 1;
            var crowns = new int[4];
            var count = 0;
            foreach (var song in _catalog.Songs)
            {
                if (!sorted(song, name) || course >= song.Stars.Length || song.Stars[course] == 0)
                    continue;
                count++;
                if (_players.Best(side, song.Id, course) is { } best)
                    crowns[Math.Clamp(best.Crown, 0, 3)]++;
            }
            g[$"select_sort_data_{name}_crown_num"] = list([.. crowns.Select(static n => (LuaValue)n)]);
            g[$"select_sort_data_{name}_crown_max"] = count;
        }
    }

    /// <summary>
    /// The keys the game fills itself: name plates (user_name/user_title_p1/p2), the song counter
    /// (attract_numberofstage/song, from their "_pre" words) and the credit counters (credit_rest_1p/2p).
    /// </summary>
    private string? playerText(string key) => key switch
    {
        "attract_numberofstage" => word("attract_numberofstage_pre", _players?.Stages ?? 1),
        "attract_numberofsong" => word("attract_numberofsong_pre", _players?.Stage ?? 1),
        // The results bar starts immediately after the soul icon, leaving no target column.
        "clear_theme_soul_gauge" when _danResult is not null =>
            $"{_catalog.Wordlist.GetValueOrDefault(key, "Soul Gauge")} {DanTarget(_danResult.Course, "requirement_soul_gauge", _catalog.Wordlist)}".TrimEnd(),
        "requirement_soul_gauge" when _danResult is not null => "",
        _ when _danResult is not null && key.StartsWith("requirement_", StringComparison.Ordinal) => DanTarget(_danResult.Course, key, _catalog.Wordlist),
        _ when _event is not null && key == $"folder_{EventFolder(_event)}" => _event.Name,
        _ when _event is not null && key == $"folder_intro_{EventFolder(_event)}" => _event.Intro,
        "credit_rest_1p" => creditText(1),
        "credit_rest_2p" => creditText(2),
        "user_name_p1" => _players?.Name(0) ?? "",
        "user_name_p2" => _players?.Name(1) ?? "",
        "user_name_entry" => _players?.Card?.Card?.DisplayName ?? "",
        "user_title_entry" => _players?.Card?.Card?.Title ?? "",
        "user_name_ai" or "ai_result_rival_name" => _catalog.Wordlist.GetValueOrDefault("ai_result_rival_name_default", ""),
        "user_title_ai" => "",
        "user_title_p1" => _entryPlayers[0]["user_data"].Table!["title"].String ?? "",
        "user_title_p2" => _entryPlayers[1]["user_data"].Table!["title"].String ?? "",
        _ => null,
    };

    private string word(string key, int value) =>
        _catalog.Wordlist.GetValueOrDefault(key, "%s").Replace("%s", value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Trim();

    private readonly Dictionary<(LumenPlayer Player, string Path), int> _creditRows = [];
    private int? _shownBalance;

    private string creditText(int players) => CreditPrompt(_catalog.Wordlist, _players?.Coins, players,
        _entryPlayers.Count(p => p["is_use_credit"].IsTruthy));

    internal static string CreditPrompt(IReadOnlyDictionary<string, string> words, CoinBank? coins, int players, int joined)
    {
        if (coins is null)
            return words.GetValueOrDefault("credit_freeplay", "");
        var cost = players == 1 ? coins.Settings.CreditsOnePlayer : coins.Settings.CreditsTwoPlayers;
        var paid = joined switch { 0 => 0, 1 => coins.Settings.CreditsOnePlayer, _ => coins.Settings.CreditsTwoPlayers };
        var missing = cost - paid - coins.Credits;
        return missing <= 0 ? words.GetValueOrDefault("credit_start", "")
            : words.GetValueOrDefault("credit_rest", "%s").Replace("%s",
                missing.ToString(System.Globalization.CultureInfo.InvariantCulture)).Trim();
    }

    internal static string? CreditFillPath(string field)
    {
        const string outlined = "/text_message_instance_2/text_credit";
        return field.EndsWith(outlined, StringComparison.Ordinal)
            ? field[..^outlined.Length] + "/text_message_instance/text_credit" : null;
    }

    private void setText(LuaCall c, bool wordlist)
    {
        var (player, path) = clip(c.Table(0));
        if (player is null) return;
        var arg1 = c[1].IsNil ? "" : c[1].ToString();
        var arg2 = c[2].IsNil ? null : c[2].ToString();
        var arg3 = c[3].IsNil ? null : c[3].ToString();
        var text = arg3 ?? arg2 ?? arg1;
        var row = wordlist ? text switch { "credit_rest_1p" => 1, "credit_rest_2p" => 2, _ => 0 } : 0;
        if (wordlist && text.Length > 0)
        {
            if (playerText(text) is { } own) text = own;
            else if (_catalog.Wordlist.TryGetValue(text, out var localized)) text = localized;
            else if (_danResult is not null && text.StartsWith("song_", StringComparison.Ordinal)
                && _danResult.Course.Songs.Find(song => song.SongKey == text[5..]) is { } track)
                text = track.Title ?? track.SongKey;
            else
            {
                // A key the wordlist lacks shows nothing (mode select's mode_select_small_enso, songs' empty subtitles).
                if (traceCalls) Console.WriteLine($"[lua-text] no word '{text}'");
                text = "";
            }
        }
        var target = arg2 is not null ? Named(player, path, arg1, joinPath(path, arg1)) : path;
        if (arg3 is not null && arg2 is not null && write(joinPath(target, arg2)))
            return;
        if (target.Length > 0)
            write(target);

        bool write(string field)
        {
            if (!player.SetInstanceText(field, text)) return false;
            if (row != 0)
            {
                _creditRows[(player, field)] = row;
                // Entry animates the fill and outline separately. Both need the same glyph positions.
                if (Id == NijiiroScreenId.Entry && CreditFillPath(field) is { } plain)
                    player.MatchTextFill(plain, field);
            }
            else _creditRows.Remove((player, field));
            return true;
        }
    }

    /// <summary>Follows a clip path into the movies mounted along it.</summary>
    private (int Movie, string Path) resolveMounted(int movie, string path)
    {
        while (path.Length > 0)
        {
            if (_mounted.TryGetValue((movie, path), out var exact)) return (exact, "");
            var advanced = false;
            for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
            {
                if (_mounted.TryGetValue((movie, path[..slash]), out var inner))
                {
                    (movie, path, advanced) = (inner, path[(slash + 1)..], true);
                    break;
                }
            }
            if (!advanced) return (movie, path);
        }
        return (movie, "");
    }

    private void loadMovieAt(int baseMovie, string fullPath, string moviePath)
    {
        if (fullPath.Length == 0) return;
        var slash = fullPath.LastIndexOf('/');
        var (movie, path) = slash < 0 ? (baseMovie, fullPath) : resolveMounted(baseMovie, fullPath[..slash]);
        if (slash >= 0) path = joinPath(path, fullPath[(slash + 1)..]);

        // A slot can belong to a movie mounted below this one (course select's instance_guide is on its board).
        var (owner, slot) = (OwnerOf(movie, id => _movies[id].InstanceFrame(path) is not null, _mounted) ?? movie, path);
        if (_danResult is not null && path == "nameplate_instance_1") slot = "main_mc/plate_1p_instance";
        var child = _builder.MountChild(_movies[owner], slot, stripLumenPrefix(moviePath), out var canonical);
        if (child is null)
        {
            Console.WriteLine($"[LuaHost] LoadMovie miss: '{moviePath}' -> '{path}' (movie #{movie})");
            return;
        }
        // Frame 0 now, so nested LoadMovie calls find the child's own clips.
        child.Advance(LumenInputSnapshot.Empty);
        var id = _movies.Count;
        _movies.Add(child);
        BindDon(child);
        if (Id == NijiiroScreenId.SongSelect && Path.GetFileNameWithoutExtension(stripLumenPrefix(moviePath)) == "common_song_select_main_diff_board")
        {
            // The flip between Oni and Ura creates fresh title clips on the board timeline.
            if (_catalog.Wordlist.TryGetValue("course_mania", out var oni))
                child.SetClipLabel("text_course_title_oni", "text_course_title", oni);
            if (_catalog.Wordlist.TryGetValue("course_ura", out var ura))
                child.SetClipLabel("text_course_title_ura", "text_course_title", ura);
        }
        _mounted[(movie, path)] = id;
        // The movie can be addressed by any suffix of its canonical path too.
        for (var suffix = canonical; suffix.Length > 0; suffix = suffix.IndexOf('/') is var i and >= 0 ? suffix[(i + 1)..] : "")
            _mounted[(owner, suffix)] = id;
    }

    /// <summary>The movie that has a clip at this path: this one, or the first one mounted below it.</summary>
    internal static int? OwnerOf(int movie, Func<int, bool> hasClip, IReadOnlyDictionary<(int Movie, string Path), int> mounted)
    {
        if (hasClip(movie)) return movie;
        // Ids only grow downwards: a movie is numbered after the one it is mounted on.
        foreach (var below in mounted.Where(m => m.Key.Movie == movie && m.Value > movie).Select(static m => m.Value).Distinct().Order())
            if (OwnerOf(below, hasClip, mounted) is { } owner) return owner;
        return null;
    }

    // ---- helpers ---------------------------------------------------------------------------------

    // Diagnostic: WADDAMBURO_LUA_TRACE=1 prints every host call the scripts make.
    private static readonly bool traceCalls = Environment.GetEnvironmentVariable("WADDAMBURO_LUA_TRACE") == "1";

    private static LuaHostFunction fn(string name, LuaHostCallback callback) => new(name, !traceCalls ? callback : c =>
    {
        var line = $"[lua-call] {name}";
        foreach (var arg in c.Args)
            line += arg.Table is not { } t ? $" {arg}" : t["_mid"].IsNil ? " {}" : $" #{t["_mid"]}:{t["_path"]}";
        Console.WriteLine(line);
        callback(c);
    });

    private static LuaHostFunction constant(LuaValue value) => new("constant", c => c.Return(value));

    private static LuaTable table(params (string Key, LuaValue Value)[] fields)
    {
        var t = new LuaTable();
        foreach (var (key, value) in fields) t[key] = value;
        return t;
    }

    private static LuaTable list(params LuaValue[] values)
    {
        var t = new LuaTable();
        for (var i = 0; i < values.Length; i++) t[i + 1] = values[i];
        return t;
    }

    /// <summary>ScoreRank's value for a score (kIkiWhite from 500 000, up a rank each 100 000 to kKiwami at 1 000 000).</summary>
    /// <summary>A score's rank: 0 none, 1 to 7.</summary>
    public static int ScoreRank(long score) => score switch
    {
        >= 1_000_000 => 7, >= 950_000 => 6, >= 900_000 => 5, >= 800_000 => 4,
        >= 700_000 => 3, >= 600_000 => 2, >= 500_000 => 1, _ => 0,
    };

    private static LuaTable enumeration(params string[] names)
    {
        var t = new LuaTable();
        for (var i = 0; i < names.Length; i++) t[names[i]] = i;
        return t;
    }

    /// <summary>A host table whose unknown functions log once and return <paramref name="fallback"/>.</summary>
    private LuaTable stub(string owner, LuaValue fallback, params (string Key, LuaValue Value)[] fields)
    {
        var t = table(fields);
        t.MissingIndex = (_, key) => fn($"{owner}.{key}", c =>
        {
            logMissing($"{owner}.{key}");
            if (!fallback.IsNil) c.Return(fallback);
        });
        return t;
    }

    public static void BindDon(LumenPlayer movie)
    {
        if (Don is not { } don) return;
        // Each don1p / don2p clip's quad is a whole 16:9 frame of the Don render (1920x1080 in entry, 960x540 in
        // song select, scaled by the movie): the fill takes the quad itself.
        movie.SetTintedNativeFill("don1p", don.Surface(0));
        movie.SetTintedNativeFill("don2p", don.Surface(1));
    }

    private static int? donPlayer(LuaCall c) => Don is not null && (int)c.OptNumber(0, -1) is var player and >= 0 and <= 1 ? player : null;

    public static Waddamburo.Game.Scores.DonLook? Preset(Waddamburo.Game.Scores.DonLook? look, int preset)
    {
        if (preset < 1 || look?.Presets?.ElementAtOrDefault(preset - 1) is not [var whole, var head, var body, var puchi, .. var make])
            return look;
        return look with { Costume = [whole, head, body, make is [var worn, ..] ? worn : look.Costume.ElementAtOrDefault(3), puchi] };
    }

    // Don.kType_*: Don-chan (0) and Katsu-chan (1) by colour. ponytail: AI-don (2) and the others keep their colours.
    private void donKind(LuaCall c)
    {
        if (donPlayer(c) is not { } player || c[1].IsNil) return;
        var kind = (int)c[1].Number;
        if (kind is 0 or 1)
            Don!.Kind(player, kind);
        else if (kind == 2) // kType_AI: AI-Don's whole costume
            Don!.Appearance?.Invoke(player, AiDonLook);
    }

    private static readonly string[] s_costumeParts = ["kigurumi", "head", "body", "face", "puchi"];

    // A costume table (GetUserClothes') as a look's: [kigurumi, head, body, face, puchi].
    private static int[] costumeParts(LuaTable costume) =>
        [.. s_costumeParts.Select(part => costume[part] is { IsNumber: true } id ? (int)id.Number : 0)];

    /// <summary>Don-chan without a costume.</summary>
    public static Waddamburo.Game.Scores.DonLook DefaultLook { get; } = new([0, 0, 0, 0, 0], "#F94C2C", "#6CC3C6", "#F8F0DC");

    /// <summary>AI-Don (costume_kigurumi_149).</summary>
    public static Waddamburo.Game.Scores.DonLook AiDonLook { get; } = new([149, 0, 0, 0, 0], "#F94C2C", "#6CC3C6", "#F8F0DC");

    private void donLoop(LuaCall c)
    {
        if (donPlayer(c) is { } player && !c[1].IsNil)
            _donMotions[player].SetLoop(donMotion(c[1].ToString()));
    }

    private void donOneShot(LuaCall c)
    {
        if (donPlayer(c) is { } player && !c[1].IsNil)
            _donMotions[player].SetOneShot(donMotion(c[1].ToString()), hold: c[2].Type == LuaType.Boolean && c[2].IsTruthy);
    }

    private void logMissing(string what)
    {
        if (_loggedMissing.Add(what)) Console.WriteLine($"[LuaHost] not implemented: {what}");
    }

    private static string stripLumenPrefix(string path)
    {
        var normalized = path.Replace('\\', '/').TrimStart('/');
        return normalized.StartsWith("lumen/", StringComparison.OrdinalIgnoreCase) ? normalized["lumen/".Length..] : normalized;
    }

    private static string joinPath(string parent, string child) =>
        parent.Length == 0 ? child : child.Length == 0 ? parent : $"{parent}/{child}";
}
