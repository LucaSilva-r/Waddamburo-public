using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

public enum IndicatorPartsScene
{
    Entry,
    SongSelect,
    /// <summary>The reward shop: only the counter, hidden until the shop starts it (traced session-rewards-1 scene 21).</summary>
    RewardShop,
}

/// <summary>
/// The indicator movies a front-end scene loads beside its own (header, name boards, countdown,
/// messages), set up as the game does (traced, research/traces). Parts register their callbacks on
/// their first frame, so setup waits for <see cref="PollReady"/>, driven by the scene's init poll.
/// </summary>
public sealed class IndicatorParts(IndicatorPartsScene scene, bool countdown)
{
    /// <summary>Host id of indicator part layers.</summary>
    public const string HostId = Waddamburo.Game.Scenes.LayerRoles.IndicatorPart;

    private readonly List<(LumenPlayer Player, Action Setup)> _pending = [];
    private LumenPlayer? _counter;
    private LumenPlayer? _indicator;
    private LumenPlayer? _message;
    private readonly List<LumenPlayer> _nameBoards = [];

    /// <summary>The cabinet's countdown option: when off, timers show but never run out.</summary>
    public bool Countdown { get; } = countdown;

    /// <summary>Song select's song number (N曲目) and whether it is the credit's last song.</summary>
    public int MusicNumber { get; init; } = 1;
    public bool FinalStage { get; init; }

    /// <summary>
    /// AI battle's song select panels (traced AIRankPanelInitialize(2, 9, 8, 2) beside rank 2, 9 points to the next rank,
    /// 8 wins, 2 wins to the next reward; AIRankupTodoInitialize(rank); AITensionInitialize(2), 調子 フツー).
    /// </summary>
    public AiBattlePanels AiPanels { get; init; } = AiBattlePanels.NewPlayer;

    /// <summary>The timer (and song select's song number) shows; false hides it (home without the arcade HUD).</summary>
    public bool ShowCounter { get; init; } = true;

    public void Attach(string movie, LumenPlayer player) => _pending.Add((player, () => setup(movie, player)));

    /// <summary>Runs pending setups whose callbacks exist; true once all parts are set up.</summary>
    public bool PollReady()
    {
        _pending.RemoveAll(part =>
        {
            // A stand-in (no such movie) never registers any. One of ours reads the provider: nothing to wait for.
            if (!part.Player.HasCallbacks && !part.Player.StandIn && !(part.Player.UsesProvider && !part.Player.Translated)) return false;
            part.Setup();
            return true;
        });
        return _pending.Count == 0;
    }

    private void setup(string movie, LumenPlayer player)
    {
        switch (movie)
        {
            case "indicator":
                _indicator = player;
                break;
            case "player_name":
                _nameBoards.Add(player);
                GuestNameBoard.Tell(player, "hide"); // until its player is known
                break;
            case "time_counter":
                _counter = player;
                player.Publish("timer.shown", LumenHostValue.FromBoolean(ShowCounter));
                player.Publish("timer.frozen", LumenHostValue.FromBoolean(!Countdown));
                if (scene == IndicatorPartsScene.SongSelect)
                {
                    player.Publish("song.stage", LumenHostValue.FromNumber(MusicNumber));
                    player.Publish("song.finalStage", LumenHostValue.FromBoolean(FinalStage));
                }
                break;
            case "over_msg":
                _message = player;
                break;
            case "ai_rank_panel" or "ai_rankup_todo" or "tension":
                foreach (var (name, value) in new[] { ("ai.rank", AiPanels.Rank), ("ai.toRank", AiPanels.PointsToNextRank), ("ai.wins", AiPanels.Wins),
                    ("ai.toReward", AiPanels.WinsToNextReward), ("ai.mood", AiPanels.Tension + 1) })
                    player.Publish(name, LumenHostValue.FromNumber(value));
                break;
        }
        player.Emit("screen.ready");
    }

    // --- The countdown ---

    public void StartCountdown(double seconds) => _counter?.Emit("timer.start", LumenHostValue.FromNumber(seconds));

    public void StopCountdown() => _counter?.Emit("timer.stop");

    public void PauseCountdown() => _counter?.Emit("timer.pause", LumenHostValue.FromBoolean(true));

    public void ResumeCountdown() => _counter?.Emit("timer.pause", LumenHostValue.FromBoolean(false));

    // --- The legend and the message band ---

    /// <summary>The header's per-player legend (0 = not joined).</summary>
    public void SetIndicator(int player, int bits) => _indicator?.Publish("player.legend", LumenHostValue.FromNumber(bits), player + 1);

    /// <summary>The card band (card.step): reading, read, failed, playing (its player is in already) or none.</summary>
    public void ShowCard(string? step) => message("card.step", step);

    /// <summary>A purchase's band (shop.server): connecting, bought or none.</summary>
    public void ShowPurchase(string? step) => message("shop.server", step);

    private void message(string name, string? step) =>
        _message?.Publish(name, step is null ? LumenHostValue.Undefined : LumenHostValue.FromString(step));

    // --- The name boards. The entry's (FlowScenes): 0 the card's centre board, 1 the left drum's, 2 the right drum's. ---

    // A board a card was given to stays when the game hides the others (traced session13-card).
    private readonly HashSet<int> _claimedBoards = [];

    /// <summary>Hides a drum's entry name board (the home setup's "not playing" side).</summary>
    public void HideEntryBoard(int side)
    {
        if (_nameBoards.Count >= 3)
            GuestNameBoard.Tell(_nameBoards[1 + side], "hide");
    }

    /// <summary>The game re-hides the name boards whenever the entry reports its data select state.</summary>
    public void HideNameBoards()
    {
        for (var index = 0; index < _nameBoards.Count; index++)
            if (!_claimedBoards.Contains(index))
                GuestNameBoard.Tell(_nameBoards[index], "hide");
    }

    /// <summary>The drum holding a card joined: its board comes out of grey (traced, no fade).</summary>
    public void UncoverEntryName(int side, string name)
    {
        if (_nameBoards.Count >= 3)
            GuestNameBoard.Show(_nameBoards[1 + side], side, name, visible: false);
    }

    /// <summary>A card was read: its name goes on the centre board, shown by <see cref="FadeInCardName"/>.</summary>
    public void ShowCardName(string name, ScoreProfile? card = null)
    {
        if (_nameBoards.Count > 0)
            GuestNameBoard.Show(_nameBoards[0], 2, name, visible: false, profile: card);
    }

    /// <summary>Home setup: the choice on a drum's stand changed; its board shows that profile's title (no fade).</summary>
    public void RetitleEntryName(int side, ScoreProfile profile)
    {
        if (_nameBoards.Count >= 3)
            GuestNameBoard.Show(_nameBoards[1 + side], side, "", profile: profile);
    }

    /// <summary>The card waits for a drum; its board fades in.</summary>
    public void FadeInCardName()
    {
        if (_nameBoards.Count > 0)
            GuestNameBoard.Tell(_nameBoards[0], "fadeIn");
    }

    /// <summary>
    /// The card's name moves to that drum's board, greyed until that player joins (<see cref="UncoverEntryName"/>).
    /// </summary>
    public void ShowEntryName(int side, string name, bool joined, ScoreProfile? profile = null)
    {
        if (_nameBoards.Count < 3)
            return;
        var board = _nameBoards[1 + side];
        GuestNameBoard.Show(board, side, name, visible: false, cover: !joined, profile: profile);
        GuestNameBoard.Tell(board, "fadeIn");
        _claimedBoards.Add(1 + side);
        GuestNameBoard.Tell(_nameBoards[0], "hide");
    }

    /// <summary>
    /// Populate and show the guest name boards when Song Select starts: board n shows the player on
    /// sides[n]; boards beyond the players stay hidden (traced two boards for two players).
    /// </summary>
    public void ShowGuestNames(IReadOnlyList<int> sides)
    {
        if (scene != IndicatorPartsScene.SongSelect)
            return;
        for (var index = 0; index < _nameBoards.Count; index++)
            if (index < sides.Count)
                GuestNameBoard.Show(_nameBoards[index], sides[index]);
            else
                GuestNameBoard.Tell(_nameBoards[index], "hide");
    }

    /// <summary>The reward shop: board n is drum n's (left, right); a joined player's fades in (traced), the others stay hidden.</summary>
    public void ShowShopNames(IReadOnlyList<int> sides)
    {
        for (var side = 0; side < Math.Min(2, _nameBoards.Count); side++)
            if (sides.Contains(side))
            {
                GuestNameBoard.Show(_nameBoards[side], side, visible: false);
                GuestNameBoard.Tell(_nameBoards[side], "fadeIn");
            }
    }

    /// <summary>Song Select: a name board fades out under its player's option board, and back (traced).</summary>
    public void FadeSongSelectName(int board, bool visible)
    {
        if (scene == IndicatorPartsScene.SongSelect && board < _nameBoards.Count)
            GuestNameBoard.Tell(_nameBoards[board], visible ? "fadeIn" : "fadeOut");
    }
}

/// <summary>What AI battle's song select panels show: rank and its progress, wins, the AI's mood (2 = フツー).</summary>
public sealed record AiBattlePanels(int Rank, int PointsToNextRank, int Wins, int WinsToNextReward, int Tension)
{
    /// <summary>A player who never battled: rank 0, one point to rank 1, the first reward at the first win.</summary>
    public static AiBattlePanels NewPlayer { get; } = new(0, 1, 0, 1, 2);
}
