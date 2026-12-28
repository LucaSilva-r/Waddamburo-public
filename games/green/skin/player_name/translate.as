// A player's name board (indicator/player_name): name.board says when it changes, from the player.* it was told. The name
// itself is host text over the board, whose own letters are kana only.
Wd.on("name.board", function(how) {
    if (how == "set" || how == "show" || how == "wait") {
        var plate = Wd.get("player.titlePlate");
        Wd.call("SetPlayer", Wd.get("player.side")); // 2: a card no drum has taken yet
        Wd.call("SetKinotake", -1);
        Wd.call("SetTitleName", Wd.has("player.title") ? Wd.get("player.title") : "");
        Wd.call("SetTitlePanelID", plate >= 0 && plate <= 3 ? plate : 0); // Green has four plates
        Wd.call("SetDani", Wd.has("player.dan") ? Wd.get("player.dan") : 0, Wd.get("player.danGold") == true);
        Wd.call("SetCover", how == "wait"); // greyed: a card given to a drum that has not joined yet
        Wd.call("SetNameSize", 0);
        Wd.call("Apply");
    }
    if (how == "show" || how == "hide") Wd.call("SetVisible", how == "show");
    else if (how == "fadeIn") Wd.call("Fadein");
    else if (how == "fadeOut") Wd.call("Fadeout");
});
