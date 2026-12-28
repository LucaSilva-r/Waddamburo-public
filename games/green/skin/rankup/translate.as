// The rank a won AI battle took the player to (ghost/rankup). It ends with _global.isAllEnd. From traces of the game.
_global.LumenMethod = _global.Lumen = { PlaySound: Green.aiSound };

Wd.on("screen.ready", function() {
    var after = Wd.get("result.aiRankAfter");
    Wd.call("SetPlayerJoin", true, false);
    Wd.call("SetRankNumber", Wd.get("result.aiRank"), after, after >= 10); // 10: the top
    Wd.call("SetNextRankNumber", Wd.get("ai.toRank"));
});
