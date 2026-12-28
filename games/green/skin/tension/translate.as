// AI battle's song select: AI-don's mood, 0 to 4 here.
Wd.on("screen.ready", function() { Wd.call("AITensionInitialize", Wd.get("ai.mood") - 1); });
