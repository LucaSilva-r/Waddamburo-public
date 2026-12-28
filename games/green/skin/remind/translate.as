// AI battle's farewell at a credit's end (ghost/remind): the player's rank, the points to the next one and the wins to the
// next reward. It waits for a don, and ends with _global.isAllEnd. From traces of the game.
_global.LumenMethod = _global.Lumen = { PlaySound: Green.aiSound };

Wd.on("screen.ready", function() {
    var rank = Wd.get("ai.rank");
    var wins = Wd.get("ai.toReward");
    Wd.call("SetPlayerJoin", true, false);
    Wd.call("SetRankNumber", rank, rank >= 10); // 10: the top
    Wd.call("SetNextWinPointNumber", Wd.get("ai.toRank"));
    Wd.call("SetNextRewardNumber", wins, wins == 0);
});

// The cabinet doesn't wait forever: as if the player had hit the drum.
Wd.on("screen.timeUp", function() { Wd.call("SetExitSignal"); });
