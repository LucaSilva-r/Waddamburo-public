// The doors before each of a dan course's songs, with its title (dani_enso_between.nulm).
Wd.on("dan.songStart", function() {
    _root.main.gotoAndPlay("start");
    var title = _root.main.next_song_name;
    title.text_kanban_title_song.text = Wd.get("song.title");
    title.text_song_title_sub.text = Wd.has("song.subtitle") ? Wd.get("song.subtitle") : "";
});
