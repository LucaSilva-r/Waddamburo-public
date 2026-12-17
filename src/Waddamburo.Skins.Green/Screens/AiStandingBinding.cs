using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Green.Art;

namespace Waddamburo.Skins.Green;

/// <summary>
/// AI battle's standing screens, each one movie over ghost/common_bg that takes its numbers once, plays its own sounds
/// (result_section's banks) and ends with _global.isAllEnd:
/// <list type="bullet">
/// <item>remind (ghost/remind, a credit's end, traced session-ai-battle-3): rank, points to the next rank, wins to the
/// next reward; it waits for a don.</item>
/// <item>rankup (ghost/rankup, after the results of a battle that took the rank up, traced session-ai-battle-10).</item>
/// <item>reward (ghost/reward, after the results of the win a reward comes at, traced session-ai-battle-4 and -9).</item>
/// </list>
/// </summary>
public sealed class AiStandingBinding(IReadOnlyList<(string Name, LumenHostValue[] Arguments)> setup, Action<string, int>? playCue,
    IReadOnlyList<(string Slot, LumenNativeSurfaceKey Art)>? fills = null) : ILumenHostBinding
{
    // ponytail: rank 10 is the top reachable (10+ only through the 課題曲 folder, not kept).
    private const int TopRank = 10;

    private static LumenHostValue n(int value) => LumenHostValue.FromNumber(value);
    private static LumenHostValue b(bool value) => LumenHostValue.FromBoolean(value);
    private static readonly (string, LumenHostValue[]) join = ("SetPlayerJoin", [b(true), b(false)]);

    /// <summary>The credit's farewell: SetRankNumber(rank, at the top), SetNextWinPointNumber, SetNextRewardNumber(wins to go, every reward had).</summary>
    public static AiStandingBinding Remind(AiBattlePanels standing, Action<string, int>? playCue) => new([join,
        ("SetRankNumber", [n(standing.Rank), b(standing.Rank >= TopRank)]),
        ("SetNextWinPointNumber", [n(standing.PointsToNextRank)]),
        ("SetNextRewardNumber", [n(standing.WinsToNextReward), b(standing.WinsToNextReward == 0)])], playCue,
        [("dummy_reward_name", AiRewardTextures.Next(subid(AiBattleRanks.NextRewardWins(standing.Wins))))]);

    /// <summary>Traced SetRankNumber(1, 2, false), SetNextRankNumber(15): ranks before and after (after at the top), points to the next.</summary>
    public static AiStandingBinding RankUp(AiResultNumbers numbers, Action<string, int>? playCue) => new([join,
        ("SetRankNumber", [n(numbers.RankBefore), n(numbers.RankAfter), b(numbers.RankAfter >= TopRank)]),
        ("SetNextRankNumber", [n(numbers.PointsToNextRankAfter)])], playCue);

    /// <summary>Traced SetWinNumber(1, false), SetNextRewardNumber(2): wins after the battle (every reward had), wins to the next.</summary>
    public static AiStandingBinding Reward(int wins, Action<string, int>? playCue) => new([join,
        ("SetWinNumber", [n(wins), b(AiBattleRanks.NextRewardWins(wins) == 0)]),
        ("SetNextRewardNumber", [n(AiBattleRanks.WinsToNextReward(wins))])], playCue,
        [("dummy_get_reward_name", AiRewardTextures.Got(subid(wins))), ("dummy_next_reward_name", AiRewardTextures.Next(subid(AiBattleRanks.NextRewardWins(wins))))]);

    // ghostinfo.xml's winningparam subid for a reward's win count (0: none; subid 0 is the 0-win placeholder).
    private static int subid(int wins) => AiBattleRanks.RewardWins.ToList().IndexOf(wins) + 1;

    /// <summary>The screens a battle's results lead to, in the game's order (rankup, then reward; both untraced together).</summary>
    public static bool RanksUp(AiResultNumbers numbers) => numbers.ShowProgress && numbers.RankAfter > numbers.RankBefore;

    /// <summary>The win that reaches one of the reward counts.</summary>
    public static bool Rewards(AiResultNumbers numbers, bool won) => won && AiBattleRanks.RewardWins.Contains(numbers.WinsBefore + 1);

    /// <summary>The reward names the movie shows, per placeholder clip.</summary>
    public IReadOnlyList<(string Slot, LumenNativeSurfaceKey Art)> Fills => fills ?? [];

    /// <summary>The callbacks the movie is sent once it has registered them, in order.</summary>
    public IReadOnlyList<(string Name, LumenHostValue[] Arguments)> Setup => setup;

    private LumenPlayer? _movie;
    private bool _sent;

    public void Install(LumenHostContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var name in new[] { "LumenMethod", "Lumen" })
            context.RegisterObject(name, method =>
            {
                // Their SoundConstants are result_section's (SE/VO_AIBTL_RSLT, SE_COM).
                method.RegisterMethod("PlaySound", call =>
                {
                    AiSectionResultBinding.PlaySound(call, playCue);
                    return LumenHostValue.Undefined;
                });
                method.RegisterMethod("SetPlayerBasicData", static _ => LumenHostValue.Undefined);
            });
    }

    public void Attach(LumenPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        _movie = player;
        foreach (var (slot, art) in Fills)
            player.SetNativeFill(slot, art);
        Poll();
    }

    /// <summary>Each tick: the numbers go out once the movie has registered its callbacks (after its first frame).</summary>
    public void Poll()
    {
        if (_sent || _movie is not { CallbackNames.Length: > 0 } movie)
            return;
        _sent = true;
        foreach (var (name, arguments) in Setup)
            movie.TryInvokeCallback(name, arguments);
    }

    /// <summary>The cabinet's own end (a timeout): remind closes as if the player had hit the drum.</summary>
    public void Exit() => _movie?.TryInvokeCallback("SetExitSignal", []);
}
