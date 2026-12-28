// The message band (indicator/over_msg): a card being read, a purchase being made. The numbers are the movie's own table.
(function() {
    var CARD = {reading: 0, read: 2, failed: 7, playing: 11}, SHOP = {connecting: 0, bought: 27};

    var shown = false;

    function show(type, fade) {
        if (type == undefined) {
            if (shown) Wd.call("TweenVisible", false, 15, 0);
            shown = false;
            return;
        }
        shown = true;
        Wd.call("SetType", type);
        if (fade) Wd.call("TweenVisible", true, 15, 0);
    }

    Wd.on("screen.ready", function() {
        Wd.call("TweenVisible", false, 0, 0);
        // The green "read" replaces the reading band in place; the others appear.
        Wd.on("card.step", function(step) { show(CARD[step], step != "read"); });
        Wd.on("shop.server", function(step) { show(SHOP[step], true); });
    });
})();
