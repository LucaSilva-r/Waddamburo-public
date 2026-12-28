// The song's info (song_info.lm, ai_song_info.lm): it asks for the genre and the song's number once, as it starts; a dan
// course's next songs set its clips the same way.
(function() {
    var GENRES = ["jpop", "anime", "vocaloid", "doyo", "variety", "classic", "game", "namco"]; // its genreArray

    // 1 to 4 white, 5 to 8 the same numbers red (the final song).
    function stage() {
        var song = Wd.has("song.stage") ? Wd.get("song.stage") : 1;
        return Math.min(Math.max(song, 1), 4) + (Wd.get("song.finalStage") == true ? 4 : 0);
    }
    _global.LumenSongInfo = {
        GetGenrNumber: function() {
            for (var i = GENRES.length - 1; i > 0; i--) if (GENRES[i] == Wd.get("song.genre")) return i;
            return 0;
        },
        GetPlayCount: stage
    };
    Wd.on("song.genre", function(genre) { if (genre != undefined) _root.main.genre.gotoAndStop(genre); });
    function number() { _root.main.stage.gotoAndStop(stage()); }
    Wd.on("song.stage", number);
    Wd.on("song.finalStage", number);
})();
