using Waddamburo.Features.Dan;
using Waddamburo.Features.AiBattle;
using Waddamburo.Features.Rewards;
using Waddamburo.Features.Shop;
using Waddamburo.Skins.Green.Art;
using Waddamburo.Catalog;
using Waddamburo.Game.Dan;
using Waddamburo.Game.Don;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Skins.Green.Gameplay;
using Waddamburo.Skins.Green.Sound;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Scores;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

/// <summary>
/// Creates each scene layer's host by its host id: the game's bindings, which also serve our movies on the provider.
/// The flow sets the credit's state before a scene loads and asks the loaded screens through <see cref="IScreenHosts"/>.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001:Types that own disposable fields should be disposable",
    Justification = "The rewritten song select is its layer's host: the layer disposes it.")]
public sealed class GreenScreenHosts(
    CreditState credit,
    ShopModule shop,
    RewardsModule medals,
    AiBattleModule ai,
    DanModule dan,
    Func<bool, SongSelectSession> createSelectSession,
    GameFlowSession flow,
    SongCatalogSnapshot catalog,
    ISongBoardTextureService textures,
    GreenScreenSounds? sounds,
    IDonPresentationController? don,
    ISongPreviewController previews,
    bool countdown,
    Func<IReadOnlyList<TaikoPlayResult>> playResults,
    Func<ArcadeSettings> arcadeSettings,
    CoinBank? coins) : IScreenHosts
{
    /// <summary>The credit's state the flow sets before a screen loads.</summary>
    public CreditState Credit { get; } = credit;

    // The game's movies end a screen with _global.isAllEnd (LumenPlayerCalls.IsEnd) or a call their host keeps.
    public bool Ended(SceneId screen, IReadOnlyList<LumenPlayer> movies)
    {
        if (screen == FlowScenes.Result)
            // AI battle's end with its section results, not with the normal ones before them.
            return ai.Outcome is not null
                ? _aiSections is { } sections && LumenPlayerCalls.IsEnd(sections)
                : LumenPlayerCalls.IsEnd(movies[0]);
        if (screen == FlowScenes.AiRemind || screen == FlowScenes.AiRankUp || screen == FlowScenes.AiReward)
            return LumenPlayerCalls.IsEnd(movies[1]); // remind, rankup or reward, over their backdrop
        // A stand-in for a boot movie that exists nowhere has nothing to show: over at once.
        if (screen == FlowScenes.Boot && movies.Single().StandIn)
            return true;
        // The title waits for the end of its jingle (traced).
        if (screen == FlowScenes.Title && sounds?.MusicPlaying == true)
            return false;
        // The revival and the credit's last screens. Where the game's movie calls its host instead, its translator sets the flag.
        // (The medal screen's end only lets the game over under it go on.)
        return movies.Any(movie => movie.Translated && LumenPlayerCalls.IsEnd(movie) && (movie != _shopMovie || screen != FlowScenes.GameOver));
    }

    public void Poll(SceneId screen)
    {
        // Most movies have their callbacks once their first frame ran; some later.
        for (var index = _unready.Count - 1; index >= 0; index--)
            if (_unready[index] is { HasCallbacks: true } ready)
            {
                _unready.RemoveAt(index);
                ready.Emit("screen.ready");
            }
        if (screen == FlowScenes.Entry)
            _entry?.Advance();
        else if (screen == FlowScenes.GameOver)
        {
            pollShop(); // the medal screen over it
            tellGameOverWaits();
        }
        else if (screen == FlowScenes.RewardShop)
        {
            pollShop();
            // Home's reward animation: its medal music fades out with the picture (the fade takes half a second).
            if (shopOver && medals.Showing is not null && !_medalMusicFading)
            {
                _medalMusicFading = true;
                sounds?.StopMusic(TimeSpan.FromSeconds(0.5));
            }
        }
        else
        {
            // Song Select's flow: its tutorials and the course list too.
            // The provider movie has no native init callback. Wait for the companion movies here.
            if (screen == FlowScenes.SongSelect && _pendingSelectParts is { } parts && parts.PollReady())
            {
                _pendingSelectParts = null;
                int[] sides = Credit.TwoPlayers ? [0, 1] : [Credit.PlayerSide];
                if (Credit.PartnerSide is { } partner && !sides.Contains(partner))
                    sides = [.. sides, partner];
                parts.ShowGuestNames(sides);
                for (var side = 0; side < 2; side++)
                    parts.SetIndicator(side, sides.Contains(side) ? 2 : 0);
            }
            if (screen == FlowScenes.SongSelect)
            {
                _selectPanels?.Poll();
                if (_rewritten?.Session.TimeLeft is { } seconds && seconds != _lastSelectSecond)
                {
                    _lastSelectSecond = seconds;
                    foreach (var (bank, cue) in _selectCues.Advance(seconds))
                        sounds?.Frontend.PlayCue(bank, cue);
                }
                // By reference: a pick taken back and made again (online) jumps again.
                if (_rewritten?.Session.Selection is { } pick && !ReferenceEquals(pick, _selectDeparted) && don is not null)
                {
                    _selectDeparted = pick;
                    if (pick.PlayerOneChart is not null) don.SetMotion(new(0, "don_select1P_out", null));
                    if (pick.PlayerTwoChart is not null) don.SetMotion(new(1, "don_select2P_out", null));
                }
            }
            if (screen == FlowScenes.DaniSelect)
                _danCourses?.Invoke();
        }
    }

    // The attract stream (the title's) and game over's music, which the game's movies start.
    public void Left(SceneId screen)
    {
        _unready.Clear();
        if (screen == FlowScenes.Title)
            sounds?.StopMusic();
        else if (screen == FlowScenes.GameOver)
        {
            sounds?.StopMusic();
            _shopMovie = null;
        }
        else if (screen == FlowScenes.RewardShop)
        {
            sounds?.StopMusic();
            _shopMovie = null;
            _medalMusicFading = false;
        }
    }

    private bool _medalMusicFading;

    private Gameplay.GreenGameplayScreen? _gameplay;

    public IGameplayScreen Gameplay(LumenGameSceneInstance scene) =>
        _gameplay is { } shown && shown.Scene == scene ? shown
            : _gameplay = new(scene, sounds is null ? null : sounds.Frontend.PlayCue);

    public void MuteAttract(bool muted)
    {
        if (muted && !_attractMuted)
            sounds?.Green.StopBank("SE_ATTRACT"); // short one-shots: stopping them is as good as muting
        _attractMuted = muted;
    }

    public void TimeOut(SceneId screen)
    {
        if (screen == FlowScenes.AiRemind)
            _aiStanding?.Emit("screen.timeUp");
    }

    public DanSelectChoice? DanSelectChoice => _danPick;

    public bool RevivalSucceeded => _revivalWon;

    /// <summary>The lobby's scenery from the installed entry.</summary>
    public LobbyArtwork? LobbyArt { get; init; }

    public void ShowNameBoard(LumenPlayer board, int side, ScoreProfile? profile, string? name = null)
    {
        if (profile is null)
            GuestNameBoard.Tell(board, "hide");
        else
            GuestNameBoard.Show(board, side, name, profile: profile);
    }

    public void LobbyShown(LumenPlayer movie) => LobbyArt?.InstallMotion(movie);

    public bool PreviewTone(int tone, int? side)
    {
        sounds?.Frontend.PreviewTone(tone, side);
        return sounds is not null;
    }

    private readonly CountdownCues _resumeCues = new();

    public void ResumeCountdown(int? seconds)
    {
        if (seconds is not { } left)
        {
            _resumeCues.Reset();
            return;
        }
        foreach (var (bank, cue) in _resumeCues.Advance(left))
            sounds?.Green.Play(bank, cue, trace: false);
    }

    public Dictionary<int, string>? LibraryArt(LumenPlayer movie, SongSelectSession session) =>
        GreenLibraryArt.Bind(movie, session, Credit.AiBattle);

    public LumenNativeSurfaceKey? DanPlate(string series, int challenge, string kind) =>
        Art.DanChallengeArt.Key(series, challenge, kind);

    // Without audio: the game's sound requests are traced.
    private readonly ISongSelectSoundController songSelectSounds = sounds is null ? TraceSoundController.Instance : sounds.Frontend;
    private readonly ILumenFrontendServices frontend = new ViewerFrontendServices(sounds?.Frontend, arcadeSettings().FreePlay);

    // Live: the service menu changes settings (e.g. songs per session) while the game runs.
    private ArcadeSettings arcade => arcadeSettings();

    private EntrySceneHost? _entry;

    /// <summary>The cabinet's coins (null on free play); replaced when the service menu changes the coin settings.</summary>
    public CoinBank? Coins { get; set; } = coins;

    /// <summary>A drum's player's crowns by chart key, read as Song Select loads (null: a guest).</summary>
    public Func<int, IReadOnlyDictionary<string, TaikoCrown>?>? Crowns { get; init; }

    /// <summary>AI battle's song select panels: the player's rank, points to the next, wins, wins to the next reward.</summary>
    private AiBattlePanels aiPanels() => ai.Standing() is var (points, wins, _)
        ? new(ai.Ranks.RankOf(points), ai.Ranks.PointsToNextRank(points), wins, AiBattleRanks.WinsToNextReward(wins), AiBattlePanels.NewPlayer.Tension)
        : AiBattlePanels.NewPlayer;

    /// <summary>Song select's score windows from the server (null offline): fetch a song's, and those fetched.</summary>
    public Action<SongSelectSong>? RankingWanted { get; init; }

    public Func<SongSelectSong, IReadOnlyList<RankingEntry>?[]?>? Rankings { get; init; }

    /// <summary>Song Select's favourite songs.</summary>
    public SongFavourites? Favourites { get; init; }



    /// <summary>The loaded entry's host (null outside the entry).</summary>
    public EntrySceneHost? Entry => _entry;

    IEntryScreen? IScreenHosts.Entry => _entry;

    public bool InsertEntryCard(ScoreProfile card) => _entry?.InsertCard(card) == true;

    /// <summary>The entry gives up (see EntrySceneHost.ReturnToAttract).</summary>
    public Action? ReturnToAttract { get; init; }

    public void RejectEntryCard() => _entry?.RejectCard();

    public bool EntryCardPending => _entry?.CardBusy == true;

    public bool RefuseEntryCard() => _entry?.RefuseCardInUse() == true;

    /// <summary>The name of an account chosen for a drum before the entry (its board shows it at the join).</summary>
    public Func<int, string?>? PlayerName { get; init; }

    /// <summary>
    /// The costumes a profile player may pick: (side, set 0 kigurumi / 1 head / 2 body) → ids, or null for a guest (the
    /// traced guest lists).
    /// </summary>
    public Func<int, int, IReadOnlyList<int>?>? OwnedCostumes { get; init; }

    /// <summary>The look of the player about to join a drum (see EntrySceneHost.PlayerLook).</summary>
    public Func<int, DonLook?>? PlayerLook { get; init; }

    /// <summary>The entry gave the card to a drum (EntryData).</summary>
    public Action<int, ScoreProfile>? CardClaimed { get; init; }
    private IndicatorParts? _parts;

    // --- The credit's state, set by the flow ---

    /// <summary>The live show_oni setting (the Settings menu changes it while the game runs).</summary>
    public Func<bool>? ShowOni { get; init; }

    /// <summary>Home without the arcade HUD: the timer and song number are hidden.</summary>
    public Func<bool>? HideArcadeHud { get; init; }

    /// <summary>The live timer freeze setting: timers show but never run out.</summary>
    public Func<bool>? TimerFreeze { get; init; }

    private bool counting => countdown && TimerFreeze?.Invoke() != true;

    /// <summary>The boot's music credit pages there are (the copyright NUT's).</summary>
    public int CopyrightPages { get; init; }

    /// <summary>Whether TaikOnline answers (checked from boot on): the entry's mode select then offers the reward shop.</summary>
    public Func<bool>? ServerOnline { get; init; }

    /// <summary>Whether online play can start (the entry's Online board).</summary>
    public Func<bool>? OnlineAvailable { get; init; }

    /// <summary>Starts online play; true when it starts.</summary>
    public Func<bool>? StartOnline { get; init; }

    /// <summary>Whether Green's AI battle movies are installed (the entry's mode select offers it only then).</summary>


    /// <summary>Called when a player joins at entry (coin mode updates the indicator panel).</summary>
    public Action<int>? EntryJoined { get; init; }

    /// <summary>Drums already paid for on this credit, including on return from Online.</summary>
    public IReadOnlySet<int>? PaidDrums { get; init; }

    /// <summary>Called with each layer's host id as a scene loads (the flow scopes per-scene state).</summary>
    public Action<string>? LayerLoading { get; init; }

    // --- The loaded hosts the flow polls ---

    ISongSelectScreen? IScreenHosts.SongSelect => _rewritten;

    // Green's song select (GreenSongSelectRewrite: our script on its timelines), on the provider's session.
    private ProviderSongSelect? _rewritten;
    private IndicatorParts? _pendingSelectParts;
    private GreenSelectPanels? _selectPanels;
    private object? _selectDeparted;
    private readonly CountdownCues _selectCues = new();
    private int? _lastSelectSecond;

    /// <summary>What follows the results (see <see cref="TaikoCredit"/>).</summary>
    // Home: an endless credit, song after song, no revival and no end message.
    public TaikoCreditNext CreditNext => arcade.Home ? TaikoCreditNext.NextSong : TaikoCredit.Next(Credit.SongInfo.Stage,
        [.. playResults().Select(play => play.Cleared)], arcade.SongsPerSession);

    // --- Host construction ---

    public LumenLayerHost Create(SceneLayerDefinition layer)
    {
        LayerLoading?.Invoke(layer.HostId);
        // A front-end scene movie starts the indicator parts its following layers attach to.
        if (layer.HostId == "reward-shop-visit")
            _parts = new IndicatorParts(IndicatorPartsScene.RewardShop, counting) { ShowCounter = HideArcadeHud?.Invoke() != true };
        // The medal screen: its name boards only.
        if (layer.HostId == "reward-shop")
            _parts = new IndicatorParts(IndicatorPartsScene.RewardShop, counting) { ShowCounter = false };
        if (layer.HostId == "player-entry")
        {
            _parts = new IndicatorParts(IndicatorPartsScene.Entry, counting) { ShowCounter = HideArcadeHud?.Invoke() != true };
            var session = new EntrySession { Coins = Coins, Card = Credit.EntryCard, SetupMode = Credit.EntrySetup };
            if (Credit.EntryRejoined is { } rejoined)
                session.PreJoin(rejoined);
            session.Entered += player => EntryJoined?.Invoke(player);
            session.CardClaimed += (side, card) => CardClaimed?.Invoke(side, card);
            _entry = new EntrySceneHost(_parts, session)
            {
                PlayVoice = sounds is null ? null : sounds.Frontend.PlayEntryVoice,
                PlayCue = sounds is null ? null : sounds.Frontend.PlayCue,
                CostumeIcon = static (type, id, name) => type is < 0 or > 2 ? null
                    : name ? CostumeIconTextures.NameKey(type, id) : CostumeIconTextures.Key(type, id),
                Don = don,
                ReturnToAttract = () => ReturnToAttract?.Invoke(),
                PlayerLook = side => PlayerLook?.Invoke(side),
                OwnedCostumes = (side, set) => OwnedCostumes?.Invoke(side, set),
                PlayerName = side => PlayerName?.Invoke(side),
                Arcade = !arcade.Home,
                PreJoined = Credit.EntryRejoined,
                Starter = Credit.EntryTrigger,
                // Green always offers the shop (traced IsAvailableShop 1) and greys it itself for a drum without card
                // data. Fixed for the scene: an answer that changes rebuilds the boards (the shop popped in late).
                ShopAvailable = ServerOnline?.Invoke() == true ? static () => true : static () => false,
                AiBattleAvailable = ai.Installed,
                OnlineAvailable = OnlineAvailable,
                StartOnline = StartOnline,
            };
            Credit.EntryRejoined = null;
            Credit.EntryCard = null;
            if (Credit.EntryCardRejected)
                _entry.RejectCard();
            Credit.EntryCardRejected = false;
        }
        else if (layer.HostId == "song-select")
        {
            // time_counter has art for songs 1-4 (red when final); home's endless credit stays on 1.
            var next = arcade.Home ? 1 : Credit.SongsPlayed + 1;
            _parts = new IndicatorParts(IndicatorPartsScene.SongSelect, counting)
            {
                MusicNumber = Math.Min(next, 4),
                AiPanels = Credit.AiBattle ? aiPanels() : AiBattlePanels.NewPlayer,
                FinalStage = !arcade.Home && next >= arcade.SongsPerSession,
                ShowCounter = HideArcadeHud?.Invoke() != true,
            };
        }
        return layer.HostId switch
        {
            "player-entry" => entryHost(_entry!),
            LayerRoles.IndicatorPart => partHost(_parts
                ?? throw new InvalidOperationException("Indicator part loaded without its scene movie."),
                Path.GetFileNameWithoutExtension(layer.MovieId)),
            "song-select" => songSelectHost(),
            GameplaySceneComposition.StaticHostId or GameplaySceneComposition.PlayerTwoHostId =>
                new LumenLayerHost(new TaikoGameplayHostBinding(() => Credit.SongInfo, sounds is null ? null : sounds.Frontend.PlayCue)),
            RainbowTransitionComposition.StaticHostId => new LumenLayerHost(null),
            LayerRoles.SystemIndicators => new LumenLayerHost(null),
            "result" => resultHost(aiBattle: false),
            "ai-result" => resultHost(aiBattle: true),
            "ai-result-section" => aiSectionResultHost(backdrop: false),
            "ai-remind" => aiRemindHost(),
            "ai-rankup" => aiProgressHost(reward: false),
            "ai-reward" => aiProgressHost(reward: true),
            "ai-remind-bg" => new LumenLayerHost(null),
            "ai-result-bg" => aiSectionResultHost(backdrop: true),
            "waiwai-result" => waiwaiResultHost(),
            "dani-result" => daniResultHost(),
            "waiwai-result-board-0" => new LumenLayerHost(null, static board => GuestNameBoard.Show(board, 0)),
            "waiwai-result-board-1" => new LumenLayerHost(null, static board => GuestNameBoard.Show(board, 1)),
            "dani-board-0" => new LumenLayerHost(null, static board => GuestNameBoard.Show(board, 0)),
            "dani-board-1" => new LumenLayerHost(null, static board => GuestNameBoard.Show(board, 1)),
            "waitinput" => new LumenLayerHost(null), // the game never calls its Start (traced)
            "retry" => retryHost(),
            "tutorial" => tutorialHost(),
            "waiwai-tutorial" => modeTutorialHost(),
            "ai-tutorial" => modeTutorialHost(),
            "ai-story" => modeTutorialHost(),
            "ai-tutorial-timer" => new LumenLayerHost(null, setUpTutorialCounter),
            "dani-select" => daniSelectHost(),
            "gameover" => gameOverHost(),
            "reward-shop" => rewardShopHost(),
            "reward-shop-visit" => rewardShopVisitHost(),
            "attract" => attractHost(),
            "boot" => translated("boot", null, bootCredits),
            "online-guide" or "online-board-0" or "online-board-1" => new LumenLayerHost(null),
            "online-lobby" => new LumenLayerHost(null), // provider-driven (OnlineFlow publishes online.*)
            "don-room-effect" => new LumenLayerHost(null, static movie => movie.ClearStage()),
            "don-room" => new LumenLayerHost(null), // provider-driven (DonRoomFlow publishes don.*)
            "don-room-board" => new LumenLayerHost(null, board => GuestNameBoard.Show(board, Credit.PlayerSide)),
            _ => throw new KeyNotFoundException($"No Lumen host is configured for '{layer.HostId}'."),
        };
    }

    private void bootCredits(LumenPlayer player)
    {
        for (var page = 1; page <= CopyrightPages; page++)
            player.SetNativeFill($"copyright{page}", CopyrightArt.Key(page));
        player.Publish("boot.credits", LumenHostValue.FromNumber(CopyrightPages));
    }

    private LumenLayerHost entryHost(EntrySceneHost entry) => new(
        new LumenFrontendHostBinding(frontend, flow, don, entry),
        player =>
        {
            initializeEntry(player);
            entry.AttachEntry(player);
            if (player.UsesProvider && entry.Arcade && entry.PreJoined is null && PaidDrums is { Count: > 0 })
            {
                foreach (var side in PaidDrums)
                    entry.Session.PreJoin(side);
                Credit.EntryTrigger = 3; // no new drum on the way back from Online
            }
        });

    private void initializeEntry(LumenPlayer player) => EntrySceneHost.Prepare(player, don);

    private static LumenLayerHost partHost(IndicatorParts parts, string movie) =>
        new(null, player => parts.Attach(movie, player));

    private LumenLayerHost songSelectHost()
    {
        _rewritten = null;
        _selectPanels = null;
        _selectDeparted = null;
        _pendingSelectParts = null;
        if (GreenSongSelectRewrite.Script is null)
            throw new InvalidOperationException("Green's song select script (skins/green/song_select/main.as) is missing.");
        var own = _rewritten = new ProviderSongSelect(createSelectSession(_parts?.Countdown ?? true))
        {
            WaitForTitle = true,
            SupportCounts = Credit.AiBattle ? SupportCounts : null,
            PartnerChanged = () => _pendingSelectParts = _parts, // Poll shows the name boards with them
        };
        own.Session.CountdownStarted += _ =>
        {
            _selectCues.Reset();
            _lastSelectSecond = null;
        };
        own.Session.FolderCursorMoved += index =>
        {
            var folders = own.Session.Catalog.Categories;
            if ((uint)index < (uint)folders.Length)
            {
                if (folders[index].Key == SongSelectCatalogView.AiChallengeKey)
                    sounds?.Frontend.PlayCue("VO_AIBTL_SEL", 1);
                else
                    songSelectSounds.SelectCategoryVoice(folders[index].Name, folders[index].FeatureArt);
            }
        };
        if (_parts is { } parts)
        {
            _pendingSelectParts = parts;
            own.Session.CountdownStarted += parts.StartCountdown;
            own.Session.CountdownStopped += parts.StopCountdown;
        }
        return new LumenLayerHost(own, movie =>
        {
            own.Attach(movie);
            if (don is not null) DonLumenBinding.Attach(movie, don);
            _selectPanels = new GreenSelectPanels(movie, own.Session, _parts, don, Credit.TwoPlayers, Credit.PlayerSide, () => Credit.PartnerSide);
        });
    }

    /// <summary>AI battle's intermediate levels per song (below かんたん, ふつう, むずかしい, おに).</summary>
    public Func<SongDescriptor, int[]>? SupportCounts { get; init; }

    // The game's results movies, told by our translator (skins/green/result/translate.as). AI battle's show the player's play
    // only (AI-don's lane is not shown); closing them starts the sections'.
    private LumenLayerHost resultHost(bool aiBattle)
    {
        var plays = playResults();
        if (plays.Count == 0)
            throw new InvalidOperationException("Results loaded without a finished play.");
        if (aiBattle)
            plays = [plays[0]];
        // Both players stand left of their panel, facing it: the second's Don-chan takes the unmirrored camera too.
        return translated("result", DonPresentationLayout.OpposedPlayers, player => ResultNames.Publish(player, plays, Credit, CreditNext),
            (requests, _) => requests.Handle("result.continue", _ =>
            {
                if (!aiBattle)
                    return "the results end by themselves";
                _aiSections?.Emit("result.closed");
                return null;
            }));
    }

    /// <summary>
    /// A movie of the game's with a translator of ours in front of its code (skins/green/&lt;screen&gt;/translate.as): Don-chan
    /// on its stage, the requests every translator may make and the screen's own, what the screen knows, and the word to
    /// start. It is over when _global.isAllEnd is set.
    /// </summary>
    private LumenLayerHost translated(string scope, DonPresentationLayout? stage, Action<LumenPlayer>? tell = null,
        Action<WdRequests, LumenPlayer>? more = null) => new(null, player =>
    {
        var requests = new WdRequests(scope);
        if (stage is { } layout)
        {
            if (don is not null)
                DonLumenBinding.Attach(player, don, layout);
            requests.Handle("don.motion", arguments =>
            {
                if (arguments is not [var once, var loop, { Kind: LumenHostValueKind.Number } drum] || drum.AsNumber() is not (1 or 2))
                    return "don.motion takes a motion, the loop after it (either may be undefined) and a drum (1 or 2)";
                don?.SetMotion(new DonMotionRequest((int)drum.AsNumber() - 1, text(once), text(loop)));
                return null;
                static string? text(LumenHostValue value) => value.Kind == LumenHostValueKind.Text ? value.AsString() : null;
            });
        }
        if (scope == "result")
            requests.Handle("name.show", arguments =>
            {
                if (arguments is not [{ Kind: LumenHostValueKind.Text } clip, { Kind: LumenHostValueKind.Number } drum] || drum.AsNumber() is not (1 or 2))
                    return "name.show takes a name board's clip and a drum (1 or 2)";
                var side = (int)drum.AsNumber() - 1;
                NameText.ShowBoard(player, clip.AsString(), TaikoGuest.Name(side), ranked: TaikoGuest.DanRank(side) > 0);
                return null;
            });
        more?.Invoke(requests, player);
        player.RequestHandler = requests.Take;
        tell?.Invoke(player);
        if (player.HasCallbacks)
            player.Emit("screen.ready");
        else
            _unready.Add(player);
    });

    // Those without callbacks yet: told as they get them (Poll).
    private readonly List<LumenPlayer> _unready = [];

    private Action<string, int>? playCue => sounds is null ? null : sounds.Frontend.PlayCue;

    // AI battle's standing screens, each one movie over ghost/common_bg. Farewell: a credit's end; rank-up and reward:
    // after the results of a battle that brought them.
    private LumenPlayer? _aiStanding;

    private LumenLayerHost standingHost(AiBattlePanels standing, AiResultNumbers? numbers, params (string Slot, LumenNativeSurfaceKey Art)[] fills) =>
        translated("result", null, player =>
        {
            _aiStanding = player;
            foreach (var (slot, art) in fills)
                player.SetNativeFill(slot, art);
            static LumenHostValue number(int value) => LumenHostValue.FromNumber(value);
            player.Publish("ai.rank", number(standing.Rank));
            player.Publish("ai.toRank", number(standing.PointsToNextRank));
            player.Publish("ai.wins", number(standing.Wins));
            player.Publish("ai.toReward", number(standing.WinsToNextReward));
            player.Publish("result.aiRank", number(numbers?.RankBefore ?? standing.Rank));
            player.Publish("result.aiRankAfter", number(standing.Rank));
        });

    private LumenLayerHost aiRemindHost()
    {
        var standing = aiPanels();
        return standingHost(standing, null, ("dummy_reward_name", AiRewardTextures.Next(AiStanding.RewardNumber(AiBattleRanks.NextRewardWins(standing.Wins)))));
    }

    // The battle's own numbers: the account's standing may not have them yet.
    private LumenLayerHost aiProgressHost(bool reward)
    {
        var numbers = ai.Numbers ?? AiResultNumbers.NewPlayer;
        var wins = numbers.WinsBefore + 1;
        var standing = new AiBattlePanels(numbers.RankAfter, numbers.PointsToNextRankAfter, wins, AiBattleRanks.WinsToNextReward(wins), AiBattlePanels.NewPlayer.Tension);
        return reward
            ? standingHost(standing, numbers, ("dummy_get_reward_name", AiRewardTextures.Got(AiStanding.RewardNumber(wins))),
                ("dummy_next_reward_name", AiRewardTextures.Next(AiStanding.RewardNumber(AiBattleRanks.NextRewardWins(wins)))))
            : standingHost(standing, numbers);
    }

    // The sections' results, and the backdrop behind them. They start once the normal results close (resultHost).
    private LumenPlayer? _aiSections;

    private LumenLayerHost aiSectionResultHost(bool backdrop)
    {
        var outcome = ai.Outcome ?? throw new InvalidOperationException("AI battle results without a battle.");
        return translated("result", null, player =>
        {
            if (!backdrop)
                _aiSections = player;
            ResultNames.PublishAi(player, outcome, ai.Numbers ?? AiResultNumbers.NewPlayer, ai.SectionBest?.Select(static best => best.Counts).ToArray());
        });
    }

    // The songs' titles are filled in as the screen is entered (CreditEndFlow).
    private LumenLayerHost daniResultHost()
    {
        var result = dan.Result ?? throw new InvalidOperationException("Dan results loaded without a course play.");
        return translated("result", DonPresentationLayout.Standard, player => ResultNames.PublishDan(player, result, Credit.PlayerSide + 1, []));
    }

    private LumenLayerHost waiwaiResultHost()
    {
        var outcome = Credit.WaiwaiOutcome?.Invoke() ?? throw new InvalidOperationException("Waiwai results without a Waiwai song.");
        return translated("result", DonPresentationLayout.Standard, player =>
        {
            player.SetNativeFill("dummy_bg", WaiwaiResultTextures.Background);
            // ponytail: 00_taiko has one rare note kind; every slot shows it.
            for (var slot = 1; slot <= 5; slot++)
                player.SetNativeFill($"dummy_rare_onp_0{slot}", WaiwaiResultTextures.RareNote);
            player.Publish("result.waiwaiGauge", LumenHostValue.FromNumber(outcome.GaugeSegments));
            player.Publish("result.duet", LumenHostValue.FromNumber(outcome.DuetPercent));
            for (var note = 0; note < outcome.RareNotesHit.Count; note++)
                player.PublishItem("result.rareHit", note, LumenHostValue.FromBoolean(outcome.RareNotesHit[note]));
        }, static (requests, player) => requests.Handle("result.comment", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } sentence] || sentence.AsNumber() is not (>= 0 and < 70))
                return "result.comment takes a sentence, 0 to 69";
            player.SetNativeFill("dummy_sentence", WaiwaiResultTextures.Sentence((int)sentence.AsNumber()));
            return null;
        }));
    }

    private bool _revivalWon;

    private LumenLayerHost retryHost()
    {
        _revivalWon = false;
        return translated("retry", DonPresentationLayout.Retry, more: (requests, _) => requests.Handle("revival.won", _ =>
        {
            _revivalWon = true;
            don?.SetCameraLayout(DonPresentationLayout.RetrySuccess);
            return null;
        }));
    }

    // AI battle's how-to-play has a counter beside it, which stands until the tutorial asks (timer.resume).
    private LumenPlayer? _tutorialCounter;

    private LumenLayerHost modeTutorialHost() => translated("tutorial", null, more: (requests, _) => requests.Handle("timer.resume", _ =>
    {
        _tutorialCounter?.Emit("timer.pause", LumenHostValue.FromBoolean(false));
        return null;
    }));

    private void setUpTutorialCounter(LumenPlayer counter)
    {
        _tutorialCounter = counter;
        counter.Emit("screen.ready");
        counter.Emit("timer.start", LumenHostValue.FromNumber(120));
        counter.Emit("timer.pause", LumenHostValue.FromBoolean(true));
    }

    private LumenLayerHost tutorialHost() => translated("tutorial", DonPresentationLayout.Gameplay, more: (requests, player) =>
    {
        // Two markers: the lane's (top left, 448x256) and the balloons' square one. Only the one he stands in shows him.
        string? stood = null;
        player.RemoveNativeFill("don1pM");
        player.RemoveNativeFill("don2pM");
        requests.Handle("don.stand", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } clip, { Kind: LumenHostValueKind.Text } view]
                || view.AsString() switch
                {
                    "gameplay" => DonPresentationLayout.Gameplay,
                    "balloon" => DonPresentationLayout.Balloon,
                    "kusudama" => DonPresentationLayout.Kusudama,
                    _ => (DonPresentationLayout?)null,
                } is not { } layout)
                return "don.stand takes a clip and a view (gameplay, balloon or kusudama)";
            if (don is null)
                return null;
            don.SetCameraLayout(0, layout);
            if (stood is not null && stood != clip.AsString())
                player.RemoveNativeFill(stood);
            stood = clip.AsString();
            player.SetNativeFill(stood, don.GetSurface(0),
                layout == DonPresentationLayout.Gameplay ? LumenNativeSurfacePlacement.Centered(448, 256) : DonLumenBinding.Placement);
            return null;
        });
    });

    private LumenLayerHost daniSelectHost()
    {
        _danPick = null;
        var songs = new List<SongDescriptor?>();
        IReadOnlyList<DanCourseStatus> courses = [];
        return translated("dojo", DonPresentationLayout.Standard, movie =>
        {
            for (var side = 0; side < 2; side++)
                movie.Publish("player.joined", LumenHostValue.FromBoolean(Credit.PlayerSide == side), side + 1);
            _danCourses = () =>
            {
                if (!dan.Ready)
                    return;
                _danCourses = null;
                courses = dan.Courses(dan.Series);
                DaniSelectBoards.Tell(movie, dan.Series, courses, dan.Bests(), dan.SongOf, dan.Genre, songs);
            };
            _danCourses();
        }, (requests, movie) => requests.Handle("dojo.title", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } clip, { Kind: LumenHostValueKind.Number } song])
                return "dojo.title takes a clip and a song";
            if (DaniSelectBoards.Title(songs, (int)song.AsNumber(), textures) is { } title)
                movie.SetNativeFill(clip.AsString(), title);
            return null;
        }).Handle("dojo.pick", arguments =>
        {
            _danPick = new(arguments is [{ Kind: LumenHostValueKind.Number } course] ? courses.ElementAtOrDefault((int)course.AsNumber()) : null);
            return null;
        }));
    }

    // The course list's: its courses still to tell (they load in the background), and what it ended with.
    private Action? _danCourses;
    private DanSelectChoice? _danPick;

    private LumenPlayer? _gameOver;

    private LumenLayerHost gameOverHost() => translated("gameover", null, player =>
    {
        _gameOver = player;
        tellGameOverWaits();
        for (var side = 0; side < 2; side++)
            player.Publish("player.joined", LumenHostValue.FromBoolean(Credit.TwoPlayers || Credit.PlayerSide == side), side + 1);
    });

    // The medal screen, when there is one, goes first.
    private void tellGameOverWaits() =>
        _gameOver?.Publish("gameover.waiting", LumenHostValue.FromBoolean(medals.Showing is not null && !shopOver));

    // --- The reward shop: a credit's medals and rewards (over the game over, or home's "New rewards"), or a visit to buy ---

    private LumenPlayer? _shopMovie;
    private IReadOnlyList<int> _shopPlayers = [];
    private bool _shopNamed, _shopTimed, _shopTimerRuns;
    private int _shopBuyer;
    private Task<ShopPurchase?>? _purchase;

    private bool shopOver => _shopMovie is { } movie && LumenPlayerCalls.IsEnd(movie);

    private void pollShop()
    {
        // The parts are set up as their movies are; the names come first (traced).
        if (_shopMovie is { } movie && _parts is { } parts && parts.PollReady())
        {
            if (!_shopNamed)
                parts.ShowShopNames(_shopPlayers);
            _shopNamed = true;
            if (_shopTimed && !_shopTimerRuns)
            {
                _shopTimerRuns = true;
                parts.StartCountdown(100);
            }
        }
        if (_purchase is not { IsCompleted: true } purchase)
            return;
        _purchase = null;
        var answer = purchase.IsCompletedSuccessfully && purchase.Result is { Result: "ok" } bought ? bought : null;
        if (answer is not null && !arcade.Home)
            _parts?.ShowPurchase("bought");
        _shopMovie?.Emit("shop.answer", answer is null ? LumenHostValue.Undefined : LumenHostValue.FromNumber(answer.Medals));
    }

    // What both screens show: the season's art and the players' Don-chan in their costumes (don1pM / don2pM), as at the entry.
    private LumenLayerHost shopScreen(int season, string telop, IReadOnlyList<int> players, bool open, Action<LumenPlayer> tell,
        Action<WdRequests, LumenPlayer>? more = null) => translated("shop", DonPresentationLayout.Standard, movie =>
    {
        _shopMovie = movie;
        _shopPlayers = players;
        _shopNamed = _shopTimed = _shopTimerRuns = false;
        // ponytail: slot names guessed from the movie's strings; checked on screen.
        movie.SetNativeFill("season_BG", SeasonArt.Key("BG", season));
        movie.SetNativeFill("season_thema", SeasonArt.Key("thema", season));
        for (var side = 0; side < 2; side++)
        {
            movie.SetNativeFill($"season_fan_{side + 1}p", SeasonArt.Key("daishi_1p2p", season, side));
            movie.SetNativeFill($"medalbase{side + 1}p", SeasonArt.Key("medal_1p2p", season, side));
            movie.Publish("player.joined", LumenHostValue.FromBoolean(players.Contains(side)), side + 1);
        }
        movie.Publish("shop.open", LumenHostValue.FromBoolean(open));
        movie.Publish("shop.season", LumenHostValue.FromNumber(season));
        movie.Publish("shop.telop", LumenHostValue.FromString(telop));
        movie.Publish("shop.medalCap", LumenHostValue.FromNumber(DonMedals.Cap));
        movie.Publish("timer.frozen", LumenHostValue.FromBoolean(!countdown));
        tell(movie);
    }, more);

    private Dictionary<string, (SongSelectSong Song, SongSelectCategory Category)> stockSongs() =>
        new SongSelectCatalogView(catalog).Categories.SelectMany(category => category.Songs.Select(song => (Song: song, Category: category)))
            .Where(static entry => entry.Song.Descriptor.Key.Source == SongSourceKind.Stock)
            .GroupBy(static entry => entry.Song.Descriptor.Key.StableId).ToDictionary(static group => group.Key, static group => group.First());

    // A costume's icon set, by the shop's kinds: a whole one (3), a body (4), a head (5).
    private static int iconSet(int type) => type switch { 3 => 0, 5 => 1, _ => 2 };

    private LumenLayerHost rewardShopHost()
    {
        var player = medals.Showing ?? throw new InvalidOperationException("reward_shop without a carded player.");
        var (season, telop) = DonMedals.Season(DateOnly.FromDateTime(DateTime.Now));
        var songs = player.Rewards is { Count: > 0 } ? stockSongs() : [];
        var rewards = (player.Rewards ?? []).Where(reward => installed(reward.Type, reward.Id, reward.MusicId, songs.ContainsKey)).ToList();
        return shopScreen(season, telop, [player.Side], open: false, movie =>
        {
            // Waddamburo's wallet is already earned minus spent.
            movie.Publish("shop.medals", LumenHostValue.FromNumber(player.MedalsBefore + player.Credit.Medals), player.Side + 1);
            movie.Publish("shop.medalsPaid", LumenHostValue.FromNumber(player.Credit.Medals));
            movie.Publish("shop.bonusDay", LumenHostValue.FromBoolean(player.Credit.Daily));
            movie.Publish("shop.bonusWeek", LumenHostValue.FromBoolean(player.Credit.Weekly));
            movie.Publish("shop.bonusMonth", LumenHostValue.FromBoolean(player.Credit.Monthly));
            // The reward sliders' fills (rewardicon_/rewardname_<n>p_<index>): a costume's icon and name plate, a song's title.
            for (var index = 0; index < rewards.Count; index++)
            {
                var reward = rewards[index];
                movie.PublishItem("shop.rewardType", index, LumenHostValue.FromNumber(reward.Type));
                movie.PublishItem("shop.rewardId", index, LumenHostValue.FromNumber(reward.Id));
                var slot = $"{player.Side + 1}p_{index}";
                if (reward.Type is 3 or 4 or 5)
                {
                    movie.SetNativeFill($"rewardicon_{slot}", CostumeIconTextures.Key(iconSet(reward.Type), reward.Id));
                    movie.SetNativeFill($"rewardname_{slot}", CostumeIconTextures.NameKey(iconSet(reward.Type), reward.Id));
                }
                else if (reward.MusicId is { } musicId && songs.TryGetValue(musicId, out var entry))
                    movie.SetNativeFill($"rewardname_{slot}", textures.GetTransitionTitle(entry.Song));
            }
        });
    }

    // Whether this install can show a good TaikOnline serves (the latest Green revision's): a stock song in the library, a
    // costume or puchi with its model. Tones always pass.
    private bool installed(int type, int id, string? musicId, Func<string, bool> hasSong) => type switch
    {
        1 => musicId is { } music && hasSong(music),
        3 or 4 or 5 or 7 => don?.HasCostume(type, id) ?? true,
        _ => true,
    };

    // The movie's GENRELABEL order (1-8).
    private static readonly string[] ShopGenres = ["J-POP", "アニメ", "ボーカロイド", "童謡", "バラエティ", "クラシック", "ゲームミュージック", "ナムコオリジナル"];

    /// <summary>
    /// The reward shop after a card entry: the season's goods TaikOnline serves, songs found in the stock library by musicid
    /// (their genre, stars, title and preview), costumes previewed on the player's Don.
    /// </summary>
    private LumenLayerHost rewardShopVisitHost()
    {
        var state = shop.WaitForGoods();
        // Each joined drum: a card whose shop came in buys with its medals; anyone else (a guest, a card the server missed)
        // only looks.
        int[] joined = Credit.TwoPlayers ? [0, 1] : [Credit.PlayerSide];
        var songs = stockSongs();
        (SongSelectSong Song, SongSelectCategory Category)? song(int id) =>
            state.Goods.FirstOrDefault(goods => goods.Type == 1 && goods.Id == id)?.MusicId is { } musicId
            && songs.TryGetValue(musicId, out var entry) ? entry : null;
        var goods = state.Goods.Where(item => installed(item.Type, item.Id, item.MusicId, songs.ContainsKey)).ToList();
        return shopScreen(state.SeasonId, state.Telop, joined, open: true, movie =>
        {
            foreach (var side in joined)
                if (shop.Medals(side) is { } wallet)
                    movie.Publish("shop.medals", LumenHostValue.FromNumber(wallet), side + 1);
            // The goods boxes' icons (CostumeIconFillrect clips attached as goods_icon_<box>): box 0 is the exit, costumes from
            // box 1, songs and tones from box 12 (the movie's UpdateLineup). The game draws them without being asked.
            var (costumeBox, songBox) = (1, 12);
            for (var index = 0; index < goods.Count; index++)
            {
                var good = goods[index];
                foreach (var (name, value) in new[] { ("shop.goodNo", good.No), ("shop.goodType", good.Type), ("shop.goodId", good.Id), ("shop.goodPrice", good.Price) })
                    movie.PublishItem(name, index, LumenHostValue.FromNumber(value));
                for (var side = 0; side < 2; side++)
                    movie.PublishItem("shop.goodOwned", index * 2 + side, LumenHostValue.FromBoolean(shop.Owns(side, good.No)));
                if (good.Type == 1 && song(good.Id) is var (entry, category))
                {
                    movie.PublishItem("shop.goodGenre", index, LumenHostValue.FromNumber(Array.IndexOf(ShopGenres, category.AuthoredLabel) + 1));
                    for (var course = 0; course < 4; course++)
                        movie.PublishItem("shop.goodStars", index * 4 + course, LumenHostValue.FromNumber(entry.Level(TaikoCourse.Easy + course) ?? 0));
                }
                var box = good.Type is 1 or 2 ? songBox++ : costumeBox++;
                if (good.Type is 3 or 4 or 5)
                    movie.SetNativeFill($"goods_icon_{box}", CostumeIconTextures.Key(iconSet(good.Type), good.Id));
            }
        }, (requests, movie) =>
        {
            static int? whole(LumenHostValue value) => value.Kind == LumenHostValueKind.Number ? (int)value.AsNumber() : null;
            requests.Handle("shop.picture", arguments =>
            {
                if (arguments is not [{ Kind: LumenHostValueKind.Text } clip, { Kind: LumenHostValueKind.Text } picture, var kind, var number]
                    || whole(kind) is not { } type || whole(number) is not { } id)
                    return "shop.picture takes a clip, a picture (name, icon or title), a kind and a number";
                LumenNativeSurfaceKey? surface = (picture.AsString(), type) switch
                {
                    // The detail's song name is vertical, like Song Select's boards.
                    ("title", 1) when song(id) is var (entry, category) => textures.GetSongTitle(entry, category.BoardStyle, SongBoardTextureKind.Expanded),
                    ("name", 3 or 4 or 5) => CostumeIconTextures.NameKey(iconSet(type), id),
                    ("icon", 3 or 4 or 5) => CostumeIconTextures.Key(iconSet(type), id),
                    _ => null,
                };
                if (surface is { } drawn)
                    movie.SetNativeFill(clip.AsString(), drawn);
                return null;
            }).Handle("shop.preview", arguments =>
            {
                if (arguments is not [var drum, var kind, var number] || whole(drum) is not (1 or 2) || whole(kind) is not { } type || whole(number) is not { } id)
                    return "shop.preview takes a drum (1 or 2), a kind and a number";
                // ponytail: one preview player; the last cursor to move picks the song.
                if (type == 1 && song(id) is { Song.Descriptor: { AudioAsset: { } audio } descriptor })
                    previews.SetPreview(new SongPreviewRequest(descriptor.Key, audio, descriptor.PreviewStart ?? TimeSpan.Zero));
                else
                    previews.Silence();
                var side = whole(drum)!.Value - 1;
                if (type is 3 or 4 or 5)
                    don?.SetCostume(side, new DonCostume(type == 3 ? id : null, type == 5 ? id : 0, type == 4 ? id : 0, 0));
                else
                    don?.SetLook(side, TaikoGuest.Profiles[side]?.Look);
                return null;
            }).Handle("shop.buy", arguments =>
            {
                if (arguments is not [var drum, var number] || whole(drum) is not (1 or 2) || whole(number) is not { } no)
                    return "shop.buy takes a drum (1 or 2) and a good's number";
                if (_purchase is not null)
                    return "a purchase is under way";
                _shopBuyer = whole(drum)!.Value - 1;
                _purchase = shop.Purchase(_shopBuyer, no);
                // "Connecting", for authenticity; home skips the wait it suggests.
                if (!arcade.Home)
                    _parts?.ShowPurchase("connecting");
                return null;
            }).Handle("shop.answered", _ =>
            {
                _parts?.ShowPurchase(null);
                return null;
            }).Handle("timer.run", arguments =>
            {
                if (arguments is not [{ Kind: LumenHostValueKind.Boolean } on])
                    return "timer.run takes true or false";
                if (!_shopTimerRuns)
                    _shopTimed |= on.AsBoolean(); // its counter may come after it
                else if (on.AsBoolean())
                    _parts?.ResumeCountdown();
                else
                    _parts?.PauseCountdown();
                return null;
            });
        });
    }

    private bool _attractMuted;

    // The attract's screens; under a menu their cues (which share the menu sounds' bus) play nothing.
    private LumenLayerHost attractHost() => translated("attract", null, tell: player =>
    {
        var take = player.RequestHandler;
        player.RequestHandler = (name, arguments) => _attractMuted && name == "sound.play" ? null : take?.Invoke(name, arguments);
    });
}
