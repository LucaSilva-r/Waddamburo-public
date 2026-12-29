// The backdrop of AI battle's results (ghost/result's result_bg.lm): the winner's, or the loser's.
Wd.on("screen.ready", function() { Wd.call("SetWinTotalFlag", Wd.get("result.aiWon")); });
