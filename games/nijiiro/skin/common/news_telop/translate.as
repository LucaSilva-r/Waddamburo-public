// The message bar over the credits, on the attract's title and caution alone (news_telop.nulm), as the game runs it: a pixel a
// tick from the right edge; its second copy follows once the first is at the left edge, or, for a message longer than the
// screen, once its end is at the middle. A cabinet without its server says so.
(function() {
    var WIDTH = 1920, copies = [{}, {}], message = "", wide = false;

    // Its clips are placed anew at a label.
    function field(copy) { return _root.news_instance.news_text_move_mc_instance["news_text_mc_instance_" + copy]; }
    // ponytail: the length from the font's usual letter widths, not its glyphs.
    function lengthOf(text) {
        var length = 0;
        for (var i = 0; i < text.length; i++) length += text.charCodeAt(i) < 0x2e80 ? 15 : 28;
        return length;
    }
    _root._visible = false;
    _root._solidShapes = true; // the bar itself is one
    Wd.on("screen.told", function() {
        var i, text = "";
        if (Wd.get("screen.name") == "title")
            text = Wd.has("card.ready") && Nijiiro.offline() ? Nijiiro.word("telop_not_available") : Wd.has("app.message") ? Wd.get("app.message") : "";
        if (text != message) {
            message = text;
            wide = lengthOf(text) > WIDTH;
            copies[0].at = text.length > 0 ? WIDTH : undefined;
            copies[1].at = undefined;
            _root.news_instance.gotoAndPlay(text.length > 0 ? "main" : "out");
        }
        _root._visible = text.length > 0;
        if (text.length == 0) return;
        for (i = 0; i < 2; i++) {
            if (copies[i].at == undefined) continue;
            copies[i].at--;
            if (copies[i].at < (wide ? -WIDTH / 2 : 0) && copies[1 - i].at == undefined) copies[1 - i].at = WIDTH;
            if (copies[i].at < -WIDTH) copies[i].at = undefined;
        }
        for (i = 0; i < 2; i++) {
            var clip = field(i);
            if (clip == undefined) continue;
            Nijiiro.write(clip.text_news, text);
            if (copies[i].home == undefined) copies[i].home = clip._x; // where the movie has it: at the right edge
            clip._x = copies[i].home + (copies[i].at == undefined ? 0 : copies[i].at - WIDTH);
        }
    });
})();
