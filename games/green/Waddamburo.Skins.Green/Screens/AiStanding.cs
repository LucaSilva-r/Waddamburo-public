using Waddamburo.Game.Gameplay;

namespace Waddamburo.Skins.Green;

/// <summary>What an AI battle's results lead to: the rank-up, then the reward (both together are untraced).</summary>
public static class AiStanding
{
    public static bool RanksUp(AiResultNumbers numbers) => numbers.ShowProgress && numbers.RankAfter > numbers.RankBefore;

    /// <summary>The win that reaches one of the reward counts.</summary>
    public static bool Rewards(AiResultNumbers numbers, bool won) => won && AiBattleRanks.RewardWins.Contains(numbers.WinsBefore + 1);

    /// <summary>ghostinfo.xml's winningparam subid for a reward's win count (0: none; subid 0 is the 0-win placeholder).</summary>
    public static int RewardNumber(int wins) => AiBattleRanks.RewardWins.ToList().IndexOf(wins) + 1;
}
