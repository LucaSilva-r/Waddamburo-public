// The reward a won AI battle brought (ghost/reward). It ends with _global.isAllEnd. From traces of the game.
_global.LumenMethod = _global.Lumen = { PlaySound: Green.aiSound };

Wd.on("screen.ready", function() {
    var next = Wd.get("ai.toReward");
    Wd.call("SetPlayerJoin", true, false);
    Wd.call("SetWinNumber", Wd.get("ai.wins"), next == 0); // the second: every reward is had
    Wd.call("SetNextRewardNumber", next);
});
