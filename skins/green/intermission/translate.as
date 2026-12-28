// The movies over the screen between two others: the rainbow, the fade and the dan covers have their labels (in_extra and
// out_extra with the song's title, which the engine draws into scene_change_song_name); the shutters take Close(side), and
// the next screen opens on the same closed art (traced), so nothing opens them.
(function() {
    Wd.on("transition.phase", function(phase) {
        if (phase == undefined) return;
        if (Wd.callable("Close")) {
            if (phase == "cover") Wd.call("Close", Wd.get("transition.side"));
            return;
        }
        _root.gotoAndPlay((phase == "cover" ? "in" : "out") + (Wd.get("transition.title") == true ? "_extra" : ""));
    });
})();
