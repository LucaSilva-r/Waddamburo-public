using Waddamburo.Game.Gameplay;
using Waddamburo.Catalog;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.Scores;
using Waddamburo.Game.SongSelect;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Flow;

// Songs by key and the ways between screens other parts ask for: back to the attract or the entry, dan, online, the
// player setup, the cards taken.
internal sealed partial class GameShell
{
    /// <summary>Songs another player sent this session, in memory only.</summary>
    public ReceivedSongs ReceivedSongs { get; } = new();

    /// <summary>A song by its key: one of the libraries', else one received this session; null when neither has it.</summary>
    public SongSelectSong? FindSong(SongKey song)
    {
        // The menus ask for the playing song every frame: a walk of the whole library each time (~1 ms on the Switch).
        // The last answer holds while the catalog's categories are the same array (they are replaced when they change).
        var categories = SongCatalog.Categories;
        if (_foundSong is { } last && last.Key == song && last.Categories.Equals(categories))
            return last.Song;
        var found = categories.SelectMany(static category => category.Songs).FirstOrDefault(entry => entry.Descriptor.Key == song);
        // Embedded dojo charts have no standalone song-select category.
        if (found is null && _libraries.Snapshot.Songs.TryGetValue(song, out var embedded) && embedded.Dan is not null)
            found = SongSelectCatalogView.CreateSong(embedded);
        if (found is not null)
            _foundSong = (song, categories, found);
        return found ?? (ReceivedSongs.Find(song) is { } received ? SongSelectCatalogView.CreateSong(received) : null);
    }

    private (SongKey Key, System.Collections.Immutable.ImmutableArray<SongSelectCategory> Categories, SongSelectSong Song)? _foundSong;


    /// <summary>The system indicators (panels, coins, network), once loaded.</summary>
    public ISystemIndicators? Indicators => _indicators;

    /// <summary>The indicators restart with the next scene (it reloads under the same id).</summary>
    public void ResetIndicatorScene() => _indicatorScene = null;

    /// <summary>The active scene's uploaded textures, by the scene's texture index.</summary>
    public RenderTextureId[] SceneTextureIds => _presenter.Textures;

    /// <summary>Back to the attract loop on the next tick (outside the callbacks asking for it).</summary>
    public void ReturnToAttract() => _returnToAttract = true;

    /// <summary>Fades picture and sound out, runs <paramref name="action"/> under the black, fades the new scene in.</summary>
    public void FadeThen(Action action) => _home.FadeThen(action);

    /// <summary>The attract (or its demo play) is leaving for the entry: its movies and music start nothing more to hear.</summary>
    public void MuteAttract(bool muted) => _home.MuteAttract(muted);

    /// <summary>Back to the attract loop now (false when a song or boot is on: nothing happens).</summary>
    public bool GoToAttract() => backToAttract(true);

    /// <summary>Song Select's way back (the top of its list, its pause menu): the player entry, the players still in.</summary>
    public string? BackToEntry()
    {
        if (Reload.Busy || Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        SongSelectFlow.AbandonCover();
        // Everyone still in stands on their drum there: one who joined after the credit started was left out, but played on.
        if (Players.JoinedSides.Count > 0)
            Credit.EntryTrigger = Players.JoinedSides.Count == 2 ? 2 : Players.JoinedSides.Min;
        Reload.Start(static () => { }, FlowScenes.Entry, Screens.Fade);
        return null;
    }

    /// <summary>
    /// Where a session starts and ends: Green's attract loop, or on Waddamburo's frontend (no attract) the entry with
    /// nobody joined yet.
    /// </summary>
    public SceneId Home(int side = 0)
    {
        if (Frontend.Attract)
            return FlowScenes.Logo;
        Credit.EntryTrigger = 3; // nobody joined: the entry waits for the picker's player
        _avatars?.Preload();
        Setup?.Open(side);
        _accountPicker?.Open(profile => seat(profile, side), side);
        return FlowScenes.Entry;
    }

    // The picker's player takes the drum that opened it.
    private void seat(Waddamburo.Game.Scores.ScoreProfile? profile, int side)
    {
        Players.Reset();
        Credit.SongsPlayed = 0;
        TaikoGuest.Profiles[side] = profile;
        if (profile is not null)
        {
            Sync.RefreshBests(profile);
            RefreshPlayer(side);
        }
        Console.WriteLine($"Account picker: {(profile is null ? "guest" : $"{profile.Name} (baid {profile.Baid})")}.");
        Players.Join(side);
        Credit.EntryTrigger = side;
        Scenes.Show(FlowScenes.Entry);
    }

    /// <summary>
    /// The dan dojo straight from the entry (its session.start "dan"): the course select opens under the dan cover, as
    /// from song select's dojo. Null when it starts, else why not.
    /// </summary>
    public string? StartDanDojo()
    {
        if (Reload.Busy || Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        // Single player only (Song Select drops its Dan folder for two the same way).
        if (Hosts.Entry?.Session.JoinedCount > 1 || Credit.TwoPlayers)
            return "the dan dojo is one player only";
        Players.ChooseMode(aiBattle: false);
        Dan.Series = Frontend.ScriptedScreens ? Dan.NijiiroSeries() : Arcade.DanSeries;
        Catalog.Replace(Screens.DaniSelect(Credit.PlayerSide));
        Reload.Start(static () => { }, FlowScenes.DaniSelect, Screens.DanCover);
        return null;
    }

    /// <summary>
    /// Online play from the entry (its session.start "online"): the lobby screen opens under the fade. Null when it starts,
    /// else why not.
    /// </summary>
    public string? StartOnline()
    {
        if (Reload.Busy || Coordinator.Flow.State != GameFlowState.Active)
            return "the screen is already changing";
        if (!Lobby.Available)
            return "online needs one player with a TaikOnline account and a server";
        Players.ChooseMode(aiBattle: false);
        Reload.Start(static () => { }, FlowScenes.Online, Screens.Fade);
        return null;
    }

    private static bool refusedOnline(string why)
    {
        Console.WriteLine($"Online: {why}.");
        return false;
    }

    /// <summary>Back to the title from the menu: an open player setup closes.</summary>
    public void ClosePlayerSetup() => _playerSetup?.Close();

    /// <summary>Home: the entry about to show opens on the player setup, the other drum joining (false: no setup here).</summary>
    public bool RejoinPlayerSetup(int joining)
    {
        _playerSetup?.Rejoin(joining);
        return _playerSetup is not null;
    }

    public void ReportDiagnostics()
    {
        foreach (var layer in Active.Layers.Select((loaded, index) => (loaded, index)))
            foreach (var diagnostic in Active.Player.Layers[layer.index].Player.Diagnostics)
                Console.WriteLine(
                    $"{layer.loaded.Definition.MovieId}: {diagnostic.Severity} {diagnostic.Code} "
                    + $"at character {diagnostic.CharacterId} frame {diagnostic.Frame}: {diagnostic.Message}");
    }

    /// <summary>Home: a drum hit in the attract loop opens the player setup (that drum starts on the default account).</summary>
    public bool OpenPlayerSetup(int side)
    {
        _playerSetup?.Open(side);
        return _playerSetup is not null;
    }

    /// <summary>A drum takes a card: its player's scores and shop are fetched.</summary>
    public void CardClaimed(int side, ScoreProfile card)
    {
        TaikoGuest.Profiles[side] = card;
        Sync.RefreshBests(card);
        FetchShop(side, card);
    }

    /// <summary>A paired card was rejected by the server (shown once).</summary>
    public bool TakeCardFailure()
    {
        var failed = _cardReplay is not null ? replayCard(failure: true) is not null : Sync.Pairing?.TakeCardFailure() == true;
        if (failed && _traceInput)
            Console.WriteLine($"[card] {Tick} reject");
        return failed;
    }

    /// <summary>A card was paired during the attract loop: it starts the credit (SCENE_TRIGGER_CARD).</summary>
    public ScoreProfile? TakeCard()
    {
        var card = _cardReplay is not null ? replayCard(failure: false) : Sync.Pairing?.TakeCard();
        if (card is not null && _traceInput)
            Console.WriteLine($"[card] {Tick} {System.Text.Json.JsonSerializer.Serialize(card, CardReplayJson.Default.ScoreProfile)}");
        return card;
    }

    // Recorded pairings stand in for the server (a replay of a session recorded with WADDAMBURO_INPUT_TRACE=1):
    // WADDAMBURO_CARD_REPLAY=<file> holds its "[card] <tick> <profile json | reject>" lines. Each is taken at the
    // first ask on or after its tick.
    // ponytail: test tool; a failure is returned as a placeholder profile, null means none due.
    private readonly Queue<(long Tick, ScoreProfile? Card)>? _cardReplay =
        Environment.GetEnvironmentVariable("WADDAMBURO_CARD_REPLAY") is { Length: > 0 } path
            ? new(File.ReadLines(path).Where(static line => line.StartsWith("[card] ", StringComparison.Ordinal))
                .Select(static line => line[7..].Split(' ', 2))
                .Select(static parts => (long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
                    parts[1] == "reject" ? null : System.Text.Json.JsonSerializer.Deserialize(parts[1], CardReplayJson.Default.ScoreProfile))))
            : null;

    private ScoreProfile? replayCard(bool failure)
    {
        if (_cardReplay is not { Count: > 0 } replay || replay.Peek().Tick > Tick || (replay.Peek().Card is null) != failure)
            return null;
        return replay.Dequeue().Card ?? ScoreProfile.LocalGuest;
    }
}
