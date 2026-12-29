// The end banner (action_result.nulm): its versions are all on stage; the song's shows, its words in the player's language.
(function() {
    var VERSIONS = ["failMc", "successMc", "fullcomboMc", "dondafullMc", "fail_dani_mc", "success_dani_mc", "fullcombo_dani_mc", "dondafull_dani_mc"];
    var WORDS = ["moji_donderful_under_lang", "moji_donderful_001_lang", "moji_donderful_002_lang", "moji_donderful_003_lang",
        "moji_full_001_lang", "moji_full_002_lang", "moji_full_003_lang"];
    function rest() {
        for (var i = 0; i < VERSIONS.length; i++) {
            _root[VERSIONS[i]]._visible = false;
            _root[VERSIONS[i]].gotoAndStop(1);
        }
    }
    rest();
    Wd.on("screen.ready", rest);
    Wd.on("song.ended", function(cleared, fullCombo) {
        var great = Wd.get("play.ok") == 0 && Wd.get("play.bad") == 0, language = Nijiiro.language();
        var banner = _root[!cleared ? "failMc" : !fullCombo ? "successMc" : great ? "dondafullMc" : "fullcomboMc"];
        var text = !cleared ? "fail" : fullCombo ? "full" : "clear";
        banner._visible = true;
        banner.gotoAndPlay("start");
        for (var i = 0; i < WORDS.length; i++) banner[WORDS[i]].gotoAndStop(language);
        banner.moji_donderful_blink.moji_donderful_003_lang.gotoAndStop(language);
        banner.moji_full_blink.moji_full_003_lang.gotoAndStop(language);
        var words = banner["enso_" + text + "_lang"];
        words.gotoAndStop(language);
        words[text + "_lang_" + language].gotoAndPlay("start");
    });
})();
