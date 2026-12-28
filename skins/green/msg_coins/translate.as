// The credit line and each drum's join message over every screen (indicator/msg_coins). From traces of the game.
(function() {
    var MESSAGE_DELAY = 51; // ticks from a join to the other drum's message, after Don-chan's entry motion
    var screen, joined = 0, busy = false, joinable = true, credits = "";
    var seats = false; // both drums are choosing who plays
    var delay = -1;

    function isIn(drum) { return Wd.get("player.joined", drum) == true; }
    function count() { return (isIn(1) ? 1 : 0) + (isIn(2) ? 1 : 0); }
    function onRight() { return isIn(2) && !isIn(1); }
    function creditState() {
        return Wd.get("credits.freePlay") ? "" : Wd.get("credits.count") + "," + Wd.get("credits.service") + "," + Wd.get("credits.toJoin");
    }
    function message(shown) { Wd.call("SetVisibieMsg", shown); } // sic

    // The credits each drum still needs, -1 for none to ask. By drum, but on the entry's split panel the joined player's
    // come first whichever drum they are on.
    function missing(own, other) {
        var swapped = onRight() && screen != "entry";
        Wd.call("SetMsgNum", 0, swapped ? other : own);
        Wd.call("SetMsgNum", 1, swapped ? own : other);
    }

    function tellCredits() {
        Wd.call("SetCoinType", Wd.get("credits.service") ? 1 : 0);
        Wd.call("SetCoinNum", Wd.get("credits.count"));
        if (busy) return;
        if (joined > 0 && screen != "attract" && screen != "title" && screen != "demo") missing(-1, Wd.get("credits.toJoin"));
        else missing(Wd.get("credits.toJoin"), Wd.get("credits.toPair")); // the second: what two players take together
    }

    // Free play's type seeks the message's first frame: only when it changes, or its fade never gets on.
    function tellFreePlay() {
        Wd.call("SetCoinType", 2);
        missing(-1, 0);
    }

    // The entry's panel for the drum nobody took. This scene hides the messages.
    function split(left, right) {
        Wd.call("SetScene", 4);
        Wd.call("SetVisibleSplitPanel", left, right);
    }
    function close() {
        delay = -1;
        split(false, false);
        message(false);
    }

    function show() {
        var attract = screen == "attract" || screen == "title" || screen == "demo";
        var entry = screen == "entry", select = screen == "select";
        var ended = screen == "result" || screen == "retry" || screen == "gameover" || screen == "tutorial";
        var prompt = screen == "title" || screen == "demo" || entry || select && joinable;
        delay = -1;
        _root._visible = screen != "play" && screen != "boot" && screen != "danSelect";
        Wd.call("SetScene", entry ? 1 : select || screen == "play" ? 2 : ended ? 3 : 0);
        message(prompt && !busy);
        Wd.call("SetVisibleCoinType", (!attract || prompt) && Wd.get("credits.shown"));
        if (!Wd.get("credits.freePlay")) tellCredits();
        else {
            missing(entry || select ? -1 : 0, select && !joinable ? -1 : 0);
            if (entry && joined == 1) { // a drum started it: the panel is open from the start
                split(onRight(), !onRight());
                if (!busy) message(true);
                missing(-1, 0);
            }
            Wd.call("SetCoinType", 2);
        }
        if (entry && (joined == 2 || seats)) close();
    }

    function join() {
        if (joined == 2) {
            close();
            return;
        }
        split(onRight(), !onRight());
        Wd.get("credits.freePlay") ? tellFreePlay() : tellCredits();
        delay = MESSAGE_DELAY;
    }

    // The entry reads a card: no message until a drum took it.
    function cardChanged() {
        delay = -1;
        message(!busy);
        if (!busy && !Wd.get("credits.freePlay")) tellCredits();
    }

    Wd.on("screen.told", function() {
        var was = { screen: screen, joined: joined, busy: busy, joinable: joinable, credits: credits, seats: seats };
        screen = Wd.get("screen.name");
        joined = count();
        busy = Wd.get("card.busy") == true;
        joinable = Wd.get("credits.joinable") == true;
        credits = creditState();
        seats = Wd.get("seat.open") == true;
        if (screen != was.screen) {
            show();
            return;
        }
        if (screen == "entry") {
            if (seats) { // nobody to ask
                if (!was.seats) close();
            }
            // Home's free play has no panel: a second player joins from the songs.
            else if (joined > was.joined && (Wd.get("app.arcade") || !Wd.get("credits.freePlay"))) {
                join();
                if (joined == 1) was.credits = credits; // told with the panel
            }
        }
        if (busy != was.busy) cardChanged();
        else if (credits != was.credits && credits != "") tellCredits();
        // An online partner came to the other drum, or left it: the screen stays.
        if (screen == "select" && joinable != was.joinable && Wd.get("credits.freePlay")) {
            message(joinable && !busy);
            missing(-1, joinable ? 0 : -1);
        }
        if (delay >= 0 && delay-- == 0 && !busy) {
            message(true);
            Wd.get("credits.freePlay") ? tellFreePlay() : tellCredits();
        }
    });
})();
