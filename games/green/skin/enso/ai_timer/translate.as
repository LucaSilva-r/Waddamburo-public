// AI battle's section timer (time.lm): how far into the section, in percent.
(function() {
    _global.Lumen = Green.battleSounds;
    Wd.on("ai.started", function() { Wd.call("SetSectionType", Wd.get("ai.sections") == 5 ? 1 : 0); });
    Wd.on("ai.progress", function(percent) { if (percent != undefined) Wd.call("SetProgress", percent); });
    Wd.on("ai.sectionEnded", function(won, last) { if (!last) Wd.call("ChangeNextSection"); });
})();
