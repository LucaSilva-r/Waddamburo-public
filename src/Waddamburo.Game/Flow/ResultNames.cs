using Waddamburo.Catalog;
using Waddamburo.Game.Dan;
using Waddamburo.Game.Gameplay;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Flow;

/// <summary>
/// The provider's result names (WdNames scope result, dan) for a results movie of ours, whichever frontend shows it:
/// each play under its drum's number, a course's totals, requirements and songs.
/// </summary>
public static class ResultNames
{
    private static LumenHostValue n(double value) => LumenHostValue.FromNumber(value);

    /// <summary>
    /// A song's results: each play (one, or both drums') under its drum, with the bests before it, its place on the
    /// chart's ranking, the options it was played with and the player's name board.
    /// </summary>
    public static void Publish(LumenPlayer movie, IReadOnlyList<TaikoPlayResult> plays, CreditState credit, TaikoCreditNext next)
    {
        ArgumentNullException.ThrowIfNull(movie);
        ArgumentNullException.ThrowIfNull(plays);
        ArgumentNullException.ThrowIfNull(credit);
        if (!movie.UsesProvider)
            return;
        movie.Publish("result.mode", LumenHostValue.FromString(credit.AiBattle ? "ai" : credit.Waiwai ? "waiwai" : "normal"));
        movie.Publish("result.next", LumenHostValue.FromString(next switch
        {
            TaikoCreditNext.Revival => "revival",
            TaikoCreditNext.End => "end",
            _ => "song",
        }));
        movie.Publish("song.stage", n(credit.SongInfo.Stage));
        for (var index = 0; index < plays.Count; index++)
        {
            var play = plays[index];
            var drum = (plays.Count == 2 ? index : credit.PlayerSide) + 1;
            void tell(string name, LumenHostValue value) => movie.Publish(name, value, drum);
            tell("result.course", LumenHostValue.FromString(play.Course.ToString().ToLowerInvariant()));
            tell("result.score", n(play.Score));
            tell("result.best", credit.Best(index) is { } best ? n(best) : LumenHostValue.Undefined);
            tell("result.good", n(play.Great));
            tell("result.ok", n(play.Good));
            tell("result.bad", n(play.Miss));
            tell("result.maxCombo", n(play.MaxCombo));
            tell("result.rolls", n(play.Rolls + play.BalloonHits));
            tell("result.gauge", n((double)play.GaugeSegments / TaikoSoulGauge.Segments));
            tell("result.gaugeClearLine", n((double)TaikoSoulGauge.ClearFor(play.Course) / TaikoSoulGauge.Max));
            tell("result.cleared", LumenHostValue.FromBoolean(play.Cleared));
            tell("result.fullCombo", LumenHostValue.FromBoolean(play.FullCombo));
            var options = play.Options;
            tell("player.speed", n(options.ScrollSpeed));
            tell("player.doron", LumenHostValue.FromBoolean(options.Doron));
            tell("player.abekobe", LumenHostValue.FromBoolean(options.Abekobe));
            tell("player.random", n((int)options.Random));
            tell("player.shinuchi", LumenHostValue.FromBoolean(options.Shinuchi));
            publishBoard(movie, drum);
            var ranking = credit.Placement(index);
            tell("result.rankIn", ranking is null ? LumenHostValue.Undefined : n(ranking.RankIn));
            for (var rank = 0; rank < ranking?.Top.Count; rank++)
            {
                movie.PublishItem("result.rankName", rank, LumenHostValue.FromString(ranking.Top[rank].Name), drum);
                movie.PublishItem("result.rankScore", rank, n(ranking.Top[rank].Score), drum);
            }
        }
    }

    /// <summary>
    /// An AI battle's results: who won each section with the player's counts there (and those of their best play before,
    /// <paramref name="best"/>), then what it brought.
    /// </summary>
    public static void PublishAi(LumenPlayer movie, AiBattleOutcome outcome, AiResultNumbers numbers, IReadOnlyList<AiSectionCounts>? best)
    {
        ArgumentNullException.ThrowIfNull(movie);
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(numbers);
        if (!movie.UsesProvider)
            return;
        movie.Publish("result.aiWon", LumenHostValue.FromBoolean(outcome.Won));
        for (var section = 0; section < outcome.Sections.Count; section++)
        {
            movie.PublishItem("result.aiSectionWon", section, LumenHostValue.FromBoolean(outcome.Sections[section].Won));
            counts("", outcome.Sections[section].Player);
            if (section < best?.Count)
                counts("Best", best[section]);
            void counts(string play, AiSectionCounts of)
            {
                movie.PublishItem("result.aiGood" + play, section, n(of.Great));
                movie.PublishItem("result.aiOk" + play, section, n(of.Good));
                movie.PublishItem("result.aiBad" + play, section, n(of.Miss));
                movie.PublishItem("result.aiRolls" + play, section, n(of.Rolls));
            }
        }
        movie.Publish("result.aiRank", n(numbers.RankBefore));
        movie.Publish("result.aiRankAfter", n(numbers.RankAfter));
        movie.Publish("result.aiRankStep", n(numbers.RankStep));
        movie.Publish("result.aiPoints", n(numbers.PointsIntoRank));
        movie.Publish("result.aiPointsGained", n(numbers.Gained));
        movie.Publish("result.aiFirstWinBonus", LumenHostValue.FromBoolean(numbers.FirstWinBonus));
        movie.Publish("result.aiHighLevelBonus", LumenHostValue.FromBoolean(numbers.HighLevelBonus));
        movie.Publish("result.aiWins", n(numbers.WinsBefore));
        movie.Publish("result.aiRewardAt", n(numbers.NextRewardWins));
    }

    // What a name board shows beside the name.
    private static void publishBoard(LumenPlayer movie, int drum)
    {
        var title = TaikoGuest.Title(drum - 1);
        movie.Publish("player.title", title.Length > 0 ? LumenHostValue.FromString(title) : LumenHostValue.Undefined, drum);
        movie.Publish("player.titlePlate", n(TaikoGuest.TitlePlate(drum - 1)), drum);
        var dan = TaikoGuest.DanRank(drum - 1);
        movie.Publish("player.dan", dan > 0 ? n(dan) : LumenHostValue.Undefined, drum);
        movie.Publish("player.danGold", LumenHostValue.FromBoolean(TaikoGuest.DanGold(drum - 1)), drum);
    }

    /// <summary>A course's <see cref="DanCourseResult.LevelOf"/> as movies read it (dan.passed).</summary>
    public static string DanPassed(int level) => level switch { 2 => "gold", 1 => "red", _ => "failed" };

    /// <summary>
    /// A course's results: its totals under the player's <paramref name="drum"/>, its outcome, the requirements where the
    /// course ended, and each song's row (<paramref name="titles"/>: the course's song titles, in order).
    /// </summary>
    public static void PublishDan(LumenPlayer movie, DanCourseResult dan, int drum, IReadOnlyList<string?> titles)
    {
        ArgumentNullException.ThrowIfNull(movie);
        ArgumentNullException.ThrowIfNull(dan);
        ArgumentNullException.ThrowIfNull(titles);
        if (!movie.UsesProvider)
            return;
        var total = dan.Total;
        publishBoard(movie, drum);
        movie.Publish("dan.level", n(dan.Course.Level));
        movie.Publish("dan.name", LumenHostValue.FromString(dan.Course.Name));
        movie.Publish("dan.passed", LumenHostValue.FromString(DanPassed(dan.Level)));
        movie.Publish("dan.songsPlayed", n(dan.SongsPlayed));
        movie.Publish("result.score", n(total.Score), drum);
        movie.Publish("result.good", n(total.Goods), drum);
        movie.Publish("result.ok", n(total.Oks), drum);
        movie.Publish("result.bad", n(total.Bads), drum);
        movie.Publish("result.maxCombo", n(total.MaxCombo), drum);
        movie.Publish("result.rolls", n(total.Rolls), drum);
        movie.Publish("result.gauge", n(total.GaugePercent / 100.0), drum);
        movie.Publish("result.cleared", LumenHostValue.FromBoolean(dan.Level > 0), drum);
        var requirements = dan.Course.Requirements;
        // The gauge's line on a course: its soul gauge exam's red target, else none.
        var soul = requirements.FirstOrDefault(static requirement => requirement.Type == "soul_gauge");
        movie.Publish("result.gaugeClearLine", soul is { Red: [var line, ..] } ? n(line / 100.0) : LumenHostValue.Undefined, drum);
        movie.Publish("dan.rank", n(dan.Course.Rank));
        movie.Publish("dan.exam.count", n(requirements.Count));
        for (var index = 0; index < requirements.Count; index++)
        {
            var requirement = requirements[index];
            movie.PublishItem("dan.exam.type", index, LumenHostValue.FromString(requirement.Type));
            movie.PublishItem("dan.exam.target", index, requirement.Red is [var red, ..] ? n(red) : LumenHostValue.Undefined);
            movie.PublishItem("dan.exam.gold", index, n(requirement.Gold is [var gold, ..] ? gold : 0));
            movie.PublishItem("dan.exam.value", index, n(DanExams.ValueOf(requirement.Type, total)));
            movie.PublishItem("dan.exam.sum", index, n(requirement.Red.Sum()));
        }
        var shown = new DanExams(dan.Course).OnResults(total, dan.SongEnds);
        for (var place = 0; place < shown.Count; place++)
            movie.PublishItem("dan.exam.order", place, n(requirements.IndexOf(shown[place])));
        for (var index = 0; index < dan.Songs.Count; index++)
        {
            var song = dan.Songs[index];
            var counts = song.Counts;
            movie.PublishItem("dan.songGenre", index, n(song.Genre));
            movie.PublishItem("dan.songCourse", index, LumenHostValue.FromString(((TaikoCourse)song.Course).ToString().ToLowerInvariant()));
            movie.PublishItem("dan.songStars", index, n(song.Level));
            var title = index < titles.Count ? titles[index] : null;
            movie.PublishItem("dan.songTitle", index, title is null ? LumenHostValue.Undefined : LumenHostValue.FromString(title));
            movie.PublishItem("dan.songGood", index, index < dan.SongsPlayed ? n(counts.Goods) : LumenHostValue.Undefined);
            movie.PublishItem("dan.songOk", index, index < dan.SongsPlayed ? n(counts.Oks) : LumenHostValue.Undefined);
            movie.PublishItem("dan.songBad", index, index < dan.SongsPlayed ? n(counts.Bads) : LumenHostValue.Undefined);
            movie.PublishItem("dan.songRolls", index, index < dan.SongsPlayed ? n(counts.Rolls) : LumenHostValue.Undefined);
        }
    }
}
