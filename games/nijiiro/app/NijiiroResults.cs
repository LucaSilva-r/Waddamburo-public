using Waddamburo.Game.Gameplay;
using Waddamburo.Catalog;
using Waddamburo.Game.Scores;
using Waddamburo.Providers.Stock;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Frontends;

/// <summary>What the results screens (the game's Lua) are told: the plays, their earlier bests, the credit's AI battles, the rewards.</summary>
internal sealed class NijiiroResults(GameShell shell, NijiiroPlayers players, NijiiroRewards rewards)
{
    private string? _lastSong, _lastTitle; // the title: another library's song's
    private readonly long[] _previousBest = new long[2];

    /// <summary>The song picked last ends the credit.</summary>
    public bool LastStage { get; set; }

    /// <summary>The credit's AI battles, for its summary.</summary>
    public List<NijiiroEnsoResult> AiPlays { get; } = [];

    /// <summary>What the results need of a pick, before it is played (score saving runs before they do).</summary>
    public void Prepare(PlayRequest request)
    {
        _lastSong = request.Song.StableId;
        _lastTitle = request.Song.Source != SongSourceKind.Nijiiro && shell.FindSong(request.Song) is { } song
            ? shell.TitleOf(song.Descriptor.Title) : null;
        for (var lane = 0; lane < request.Players.Length; lane++)
        {
            var side = (int)request.Players[lane].Player;
            // Score saving runs before Results. Keep each lane's previous score for its own chart.
            _previousBest[lane] = shell.Arcade.ArcadeScore ? 0 : shell.Best(side, request.Players[lane].Chart.ToString())?.Score ?? 0;
            TaikoGuest.LastCourse[side] = Math.Min((int)request.Players[lane].Course, (int)TaikoCourse.Oni);
        }
        LastStage = !shell.Arcade.Home && players.Stage >= players.Stages;
    }

    /// <summary>The play just finished; null: none.</summary>
    public NijiiroEnsoResult? Of(NijiiroInstallation? installation)
    {
        players.ForgetSections();
        var plays = shell.PlayResults();
        NijiiroEnsoResult lane(int index)
        {
            var play = plays[index];
            return new NijiiroEnsoResult(_lastSong ?? "", (int)play.Course, (int)play.Score, play.Great, play.Good, play.Miss,
                play.MaxCombo, play.Rolls + play.BalloonHits, play.GaugeSegments,
                play.Cleared && !shell.GameplayFlow.Skipped, _previousBest.ElementAtOrDefault(index), LastStage)
                { RankedScore = (int)(shell.Gameplay.Results.ElementAtOrDefault(index)?.Score ?? play.Score), Title = _lastTitle };
        }
        if (plays.Count == 0) return null;
        // The other lane of a battle is AI-Don's.
        if (shell.Credit.AiBattle && shell.AiBattle.Outcome is { } battle)
        {
            var ai = NijiiroAiResult.Of(battle, (int)plays[0].Score, shell.GameplayFlow.Skipped, shell.AiBattle.SectionBest,
                shell.AiBattle.Numbers is { } numbers ? numbers.WinsBefore + (battle.Won ? 1 : 0) : null);
            if (TaikoGuest.Profiles[shell.Credit.PlayerSide] is not { } player)
                ai = ai with { NextRewardWins = 0 }; // a guest's wins are counted, but rewards are an account's
            else if (installation is { } installed)
            {
                ai = ai.WithRewards(installed.Catalog.AiRewards, rewards.Seen(player));
                if (ai.Rewards is [.., var last])
                    rewards.SetSeen(player.Baid, last.Wins);
            }
            return lane(0) with { Ai = ai };
        }
        // The song was just saved: what it gives is asked for while the scores count up.
        // ponytail: not after an AI battle (its win rewards have their own lists): those show with the next song's.
        for (var index = 0; index < plays.Count && shell.Dan.Result is null; index++)
        {
            var side = plays.Count > 1 ? index : shell.Credit.PlayerSide;
            if (side != shell.Credit.PartnerSide && TaikoGuest.Profiles[side] is { } profile && shell.Sync.ServerFor(profile) is not null)
                _songRewards.Add(new(index, profile, shell.Sync.SongRewards(profile, creditEnd: LastStage)));
        }
        NijiiroEnsoResult asked(int index) => lane(index) with { RewardsExpected = _songRewards.Any(asked => asked.Lane == index) };
        return asked(0) with { Second = plays.Count > 1 ? asked(1) : null };
    }

    // The rewards of the song whose results show, by lane; Handed: those on their way to the screen.
    private sealed record SongRewards(int Lane, ScoreProfile Profile, Task<List<PendingReward>> Answer)
    {
        public List<(PendingReward Reward, string NameKey)>? Handed { get; set; }
    }

    private readonly List<SongRewards> _songRewards = [];

    // TaikOnline's item types to the scripts': titles, whole costumes, bodies, heads, faces, puchi chara.
    private static int rewardType(int type) => type switch { 0 => 0, 3 => 5, 4 => 2, 5 => 1, 6 => 3, 7 => 4, _ => -1 };

    /// <summary>The answers that came go to the results; a few rewards a song, as the rest wait for the next.</summary>
    public void HandRewards(NijiiroLuaScreen screen, NijiiroInstallation installed)
    {
        foreach (var asked in _songRewards.Where(static asked => asked.Handed is null && asked.Answer.IsCompletedSuccessfully))
        {
            var rewards = asked.Answer.Result.Select(reward => (Reward: reward, Type: rewardType(reward.Type)))
                .Select(static entry => (entry.Reward, entry.Type, NameKey: NijiiroCatalogProvider.RewardNameKey(entry.Type, entry.Reward.Id)))
                .Where(entry => installed.Catalog.Wordlist.ContainsKey(entry.NameKey)) // a part this release does not have
                .Take(NijiiroAiResult.MostRewards).ToArray();
            asked.Handed = [.. rewards.Select(static entry => (entry.Reward, entry.NameKey))];
            screen.SetRewards(asked.Lane, [.. rewards.Select(entry => new NijiiroReward(0, entry.Type, entry.Reward.Id, entry.NameKey,
                entry.Type == 0 ? installed.Catalog.TitlePlates.GetValueOrDefault(entry.Reward.Id) : 0))]);
        }
    }

    /// <summary>The results are over: what they showed is told to the server; the rest comes again.</summary>
    public void RewardsShown(NijiiroLuaScreen? screen)
    {
        foreach (var asked in _songRewards)
            if (asked.Handed?.Where(entry => screen?.HasWritten(entry.NameKey) == true).Select(static entry => entry.Reward).ToList() is { Count: > 0 } shown)
                shell.Rewards.Seen(asked.Profile, shown);
        _songRewards.Clear();
    }
}
