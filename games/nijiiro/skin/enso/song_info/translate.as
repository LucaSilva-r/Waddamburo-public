// The song's title and its pill (song_info.nulm), which takes turns: the genre, "Song 1 / 3 Songs" (a credit's or a dan's).
(function() {
    var GENRES = { jpop: "pops", anime: "anime", vocaloid: "vocalo", doyo: "kids", variety: "variety", classic: "classic", game: "game", namco: "namco" };
    _root.text_song_title_center_mc._visible = false; // the short titles' centred place; the other holds any

    function count() {
        var dan = Wd.has("dan.song"), song = Wd.get(dan ? "dan.song" : "song.stage"), songs = Wd.get("song.stages");
        if (dan) for (songs = 0; Wd.has("dan.songTitle", songs); songs++);
        if (song == undefined || !(songs > 0)) return;
        _root.song_number.text_song_count.text = Nijiiro.word("attract_numberofsong_pre", song);
        _root.song_number.text_song_max.text = Nijiiro.word("attract_numberofstage_pre", songs);
        _root.gotoAndPlay("loop");
    }
    Wd.on("song.title", function(title) { if (title != undefined) _root.text_song_title_mc.song_name.text = title; });
    Wd.on("song.genre", function(genre) {
        if (GENRES[genre] == undefined) return;
        _root.genre.gotoAndStop(GENRES[genre]);
        _root.genre_name_mc.genre_name.text = Nijiiro.word("genre_" + GENRES[genre]);
    });
    Wd.on("song.stage", count);
    Wd.on("dan.song", count);
})();
