// AI battle's song select: the player's rank, the way to the next one, wins and the way to the next reward.
Wd.on("screen.ready", function() {
    Wd.call("AIRankPanelInitialize", Wd.get("ai.rank"), Wd.get("ai.toRank"), Wd.get("ai.wins"), Wd.get("ai.toReward"));
});
