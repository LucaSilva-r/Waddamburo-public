// The play options' icons under the drum (option.nulm), five places filled from the first.
(function() {
    Wd.on("screen.ready", function() {
        var icons = [], speed = Math.round(Wd.get("player.speed") * 10) / 10, random = Wd.get("player.random");
        if (speed > 1) icons.push("speedx" + speed);
        if (Wd.get("player.doron") == true) icons.push("doron");
        if (Wd.get("player.abekobe") == true) icons.push("abekobe");
        if (random == 1) icons.push("kimagure");
        if (random == 2) icons.push("detarame");
        if (Wd.has("player.notePosition") && Wd.get("player.notePosition") != 0) icons.push("note_pos");
        _root.gotoAndStop("enso_game");
        for (var i = 0; i < 5; i++) _root.option["option" + i].gotoAndStop(i < icons.length ? icons[i] : "none");
    });
})();
