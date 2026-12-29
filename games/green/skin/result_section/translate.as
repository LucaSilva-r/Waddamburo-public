// AI battle's results by section (ghost/result's result_section.lm), after the normal results: told everything as it loads,
// started once those close. From traces of the game.
(function() {
    var TOP_RANK = 10;
    var TIME = 13 * 60; // from their start to the game moving on
    var told = false;
    var closed = false;

    // The movie asks through all three.
    _global.LumenMethod = _global.Lumen = _global.LumenAI = {
        PlaySound: Green.aiSound,
        Start: function() { _global.isAllEnd = true; }
    };

    function start() {
        if (!told || !closed) return;
        closed = false;
        Wd.call("Start");
        var left = TIME;
        _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() {
            if (--left > 0) return;
            _global.isAllEnd = true;
            this.onEnterFrame = undefined;
        };
    }

    // A count of each section: the player's best there before this play, then this play's.
    function tellCounts(callback, name) {
        for (var i = 0; Wd.has("result.aiSectionWon", i); i++)
            Wd.call(callback, i + 1, Wd.has(name + "Best", i) ? Wd.get(name + "Best", i) : 0, Wd.get(name, i));
    }

    Wd.on("screen.ready", function() {
        var gained = Wd.get("result.aiPointsGained");
        var after = Wd.get("result.aiRankAfter");
        var reward = Wd.get("result.aiRewardAt");
        Wd.call("SetPlayerJoin", true, false);
        for (var i = 0; Wd.has("result.aiSectionWon", i); i++) Wd.call("SetWinOrLoseSection", i + 1, Wd.get("result.aiSectionWon", i));
        Wd.call("SetWinTokenNumber", Wd.get("result.aiPoints"), gained, gained > 0);
        Wd.call("SetBonusNumberFlag", Wd.get("result.aiFirstWinBonus"), Wd.get("result.aiHighLevelBonus"));
        Wd.call("SetRankNumber", Wd.get("result.aiRank"), after, after >= TOP_RANK);
        Wd.call("SetNextRankNumber", Wd.get("result.aiRankStep"));
        Wd.call("SetNextRewardNumber", reward, reward == 0);
        tellCounts("SetRyoNoteNumber", "result.aiGood");
        tellCounts("SetKaNoteNumber", "result.aiOk");
        tellCounts("SetFukaNoteNumber", "result.aiBad");
        tellCounts("SetRendaNoteNumber", "result.aiRolls");
        // (wins before, wins gained): any gained means the battle was won, so an unranked win still says 1.
        Wd.call("SetWinNumber", Wd.get("result.aiWins"), Wd.get("result.aiWon") ? 1 : 0);
        told = true;
        start();
    });

    // The normal results can close before this movie is ready.
    Wd.on("result.closed", function() { closed = true; start(); });
})();
