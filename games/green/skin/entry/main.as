// Home and cabinet entry. At home, the stands preview seats; only confirmation joins the players.
class EntryPart extends MovieClip {
    // Startup and the digit pulse have no follow-up action in provider mode.
    function Startup(label) {}
    function Notify_FinishedTween(label) {}
    function Command(label) { _root.panelReached(this, label); }
    function UpdateCenterArrow() {
        this.arrow_center_left._visible = true;
        this.arrow_center_right._visible = true;
        this.arrow_center_left.play();
        this.arrow_center_right.play();
    }
    function FinishTween(label) {
        if (label == "fadeout") _root.depart();
        if (label == "effect_end") {
            this.gotoAndStop("init");
            if (this == _root.roomSmoke) return;
            for (var d = 1; d <= 2; d++) if (this == _root.stands[d].body.effect) _root.smoke[d] = false;
        }
        if (label == "entry" && this == _root.taiko_1p && !_root.arcade) _root.standIn = true;
        if (label == "gamestart" && _root.fadeOut > 0) {
            _root.fadeOut = 0;
            Wd.request("session.start", _root.modes[_root.selected].id);
        }
    }
}

class EntryModes extends MovieClip {
    function FinishDecide() { _root.fadeOut = 1; }
}

Object.registerClass("ModeSelect", EntryModes);
Object.registerClass("CostumeDialog [1p]", EntryPart);
Object.registerClass("CostumeDialog [2p]", EntryPart);
Object.registerClass("Taiko [1p]", EntryPart);
Object.registerClass("Taiko [2p]", EntryPart);
Object.registerClass("CostumeChangeEffect", EntryPart);
Object.registerClass("ModeTitle [player entry]", EntryPart);
Object.registerClass("Main", EntryPart);
Object.registerClass("Timer", EntryPart);
Object.registerClass("CardDialog_Select", EntryPart);
stop();
_global.entryScreen = this;
var stands = [];
var modes = [];
var selected = 0;
var age = 0;
var slide = 0;
var leaving = false;
var fadeOut = 0;
var reveal = 0;
var started = false;
var choosing = false;

var arcade = false;
var reading = false;
var dialogAge = 0;
var cardSide = 0;
var confirming = false;
var useCard = true;
var claimed = [];
var seated = [];
var revealAt = 0;
// Home voices, spaced as the game's (traced: cue 2 at the entry, 47 1.51 s later, 55 1.66 s after 47): the host says
// cue 2 as the entry opens; 47 waits for it and for the stand's entry animation, 55 for 47.
var openedAt = 0;
var standIn = false;
var joinVoiceAt = 0;

function say(cue) {
    Wd.request("sound.play", "VO_ENTRY#" + cue);
}

// Only the face joins: a stray rim never spends a credit.
function joinDrum(d, part) {
    if (part != "don") return;
    if (arcade && Wd.get("credits.toJoin") > 0) return;
    if (Wd.request("player.join", d)) Wd.request("sound.play", "entry.don", d);
}

function finishCard(d) {
    if (d == 0) Wd.request("card.take", 0);
    else {
        Wd.request("card.take", d);
        claimed[d] = true;
        change(d);
        if (!joined(d)) joinDrum(d, "don");
        if (choosing && !dressing) {
            selected = 0;
            showModes();
        }
    }
    entryScreen.cardDialog._visible = false;
    reading = false;
    if (choosing) Wd.request("timer.run", true);
}

function cardHit(side, part, d) {
    if (Wd.get("card.dialog") <= 0) return;
    Wd.request("sound.play", part == "don" ? "entry.don" : "entry.ka", d);
    if (part != "don") {
        if (confirming) useCard = side == "left";
        else cardSide = Math.max(-1, Math.min(1, cardSide + (side == "left" ? -1 : 1)));
    } else if (confirming) {
        dialogAge = 0;
        if (useCard) confirming = false;
        else finishCard(0);
    } else if (cardSide == 0) {
        dialogAge = 0;
        confirming = true;
        useCard = true;
    } else finishCard(cardSide < 0 ? 1 : 2);
}

function paintCard(dialog, left) {
    // The card container has one frame. It fades under the band and closes on the hit.
    dialog._visible = true;
    var page = confirming ? dialog.confirm : dialog.select;
    page._alpha = Math.min(100, ++dialogAge * 100 / 16);
    dialog.NewCardMsg._visible = false;
    dialog.select._visible = !confirming;
    dialog.confirm._visible = confirming;
    if (confirming) dialog.confirm.gotoAndStop(useCard ? "use" : "not_use");
    else {
        if (dialog.lastSide != cardSide) {
            dialog.select.gotoAndStop(cardSide == 0 ? "not_use" : (cardSide < 0 ? "player_left" : "player_right"));
            dialog.lastSide = cardSide;
        }
        dialog.select.bncoin_bar._visible = false;
        dialog.select.panel.gotoAndStop("small");
        dialog.select.shadow_left._visible = false;
        dialog.select.shadow_right._visible = false;
    }
    var counter = dialog.localtimer.counter;
    counter.gotoAndStop(left < 10 ? "num1" : "num2");
    if (left >= 10) counter.digit1.gotoAndStop("_" + Math.floor(left / 10));
    counter.digit0.gotoAndStop("_" + left % 10);
}

function cabinet() {
    var left = Wd.get("card.dialog");
    var dialog = entryScreen.cardDialog;
    if (left != undefined) {
        if (!reading) {
            reading = true;
            dialogAge = 1;
            dialog.lastSide = 2;
            cardSide = 0;
            confirming = false;
            Wd.request("timer.run", false);
        }
        if (left == 0) finishCard(0);
        else if (left > 0) paintCard(dialog, left);
        return;
    }
    dialog._visible = false;
    if (reading && choosing) Wd.request("timer.run", true);
    reading = false;
    if (!choosing || leaving || Wd.get("entry.timeLeft") != 0) return;
    selected = 0;
    if (dressing) {
        leaveDress();
    } else {
        decide(joined(1) ? 1 : 2);
    }
}

function joined(d) {
    return Wd.get("player.joined", d) == true;
}

var smoke = [];

function change(d) {
    smoke[d] = true;
    stands[d].body.effect.gotoAndPlay("effect_start");
}

function openEntry() {
    openedAt = age;
    this.gotoAndStop("entry");
    stands = [null, this.taiko_1p, this.taiko_2p];
    this.modeSelect._visible = false;
    this.name_bg.gotoAndStop(arcade ? 1 : "1p_2p_on");
    this.titlePlayer.gotoAndPlay("fadein");
    this.cardDialog._visible = false;
    this.mobileDialog._visible = false;
    for (var d = 1; d <= 2; d++) {
        this["dondialog_" + d + "p"]._visible = false;
        this["costume_" + d + "p"]._visible = false;
        if (!arcade) stands[d].gotoAndPlay("entry");
    }
    started = true;
}

var dressing = false;
var panels = [];

function outfit(d, slot, field) {
    return Wd.get("costume.outfit", slot * 5 + field, d);
}

function dressDon(d, whole, head, body, paint, puchi) {
    Wd.request("costume.wear", d, whole, head, body, paint, puchi);
}

function dressSet(d, slot) {
    dressDon(d, outfit(d, slot, 0), outfit(d, slot, 1), outfit(d, slot, 2), outfit(d, slot, 3), outfit(d, slot, 4));
}

// A set (1 to 4) puts on everything; separate parts and whole costumes go on a bare Don.
function preview(d) {
    var p = panels[d];
    var id = p.part == "" ? 0 : Wd.get("costume." + p.part, p.cursor, d);
    if (p.part == "" && p.cursor >= 1 && p.cursor <= 4) dressSet(d, p.cursor);
    else if (p.part == "head") dressDon(d, 0, id, Wd.get("costume.body", p.body, d), 0, 0);
    else if (p.part == "body") dressDon(d, 0, 0, id, 0, 0);
    else dressDon(d, id, 0, 0, 0, 0);
}

function paintIcons(d) {
    var p = panels[d];
    if (p.part == "") {
        p.box.root_icons.gotoAndStop("cos_" + p.cursor);
        return;
    }
    var suffix = d == 1 ? "L" : "R";
    for (var j = 0; j < 5; j++) {
        var index = (p.cursor + j - 2 + p.count * 2) % p.count;
        var id = Wd.get("costume." + p.part, index, d);
        Wd.request("costume.icon", "icon_" + j + suffix, p.part, id);
        if (j == 2) Wd.request("costume.icon", "name_" + suffix, p.part, id, true);
    }
}

function panelTitle(p) {
    return p.part == "" ? "category" : (p.part == "whole" ? "kigurumi" : p.part);
}

// The box slides in with its title, grows, then the choices fade in over it.
function slideIn(p) {
    p.wait = -1; // Locked until the panel reports fadein_end.
    p.box._visible = true;
    p.box.effect_.title_.gotoAndStop(panelTitle(p));
    p.box.gotoAndPlay("start");
}

// The labels the panel's timeline reports.
function panelReached(box, label) {
    var d = box == entryScreen.costume_1p ? 1 : 2;
    var p = panels[d];
    if (!dressing || p.done) return;
    if (label == "slidein_end") {
        if (p.part != "") say((p.part == "whole" ? 24 : (p.part == "body" ? 26 : 28)) + d - 1);
        else if (d == 1 || !joined(1)) say(53);
    } else if (label == "expand_effect") {
        box.effect_.gotoAndPlay("start");
    } else if (label == "fadein") {
        var rootPage = p.part == "";
        var suffix = d == 1 ? "L" : "R";
        box.title_.gotoAndStop(panelTitle(p));
        box.root_icons._visible = rootPage;
        box["name_" + suffix]._visible = !rootPage;
        for (var i = 0; i < 5; i++) box["icon_" + i + suffix]._visible = !rootPage;
        paintIcons(d);
    } else if (label == "fadein_end") {
        box.effect_.gotoAndStop("init");
        p.wait = 0;
        if (!arcade || p.part != "" || (d == 2 && joined(1))) return;
        if (Wd.get("entry.timeLeft") < 15) Wd.request("timer.set", 15);
        Wd.request("timer.run", true);
    }
}

function openPanels() {
    if (arcade) Wd.request("timer.run", false);
    dressing = true;
    leaving = false;
    fadeOut = 0;
    for (var d = 1; d <= 2; d++) {
        var box = entryScreen["costume_" + d + "p"];
        var initial = claimed[d] || Wd.get("player.guest", d) == false ? 1 : 0;
        panels[d] = {box:box, cursor:initial, part:"", count:7, done:!joined(d), wait:74};
        if (joined(d)) Wd.request("don.motion", "don_entry" + d + "P_cosch_in", "don_entry_loop", d);
    }
}

function category(d, part) {
    var p = panels[d];
    p.part = part;
    p.count = Wd.get("costume." + part + ".count", d);
    p.cursor = 0;
    slideIn(p);
}

function pick(d, delta) {
    var p = panels[d];
    if (p.done || p.wait != 0 || (delta == 0 && smoke[d])) return;
    Wd.request("sound.play", delta == 0 ? "entry.don" : "entry.ka", d);
    if (delta != 0) {
        p.cursor = (p.cursor + delta + p.count) % p.count;
        p.wait = 5;
        paintIcons(d);
        preview(d);
    } else if (p.part == "" && p.cursor >= 5) {
        category(d, p.cursor == 5 ? "body" : "whole");
    } else if (p.part == "body") {
        p.body = p.cursor;
        category(d, "head");
    } else {
        p.done = true;
        p.box._visible = false;
        Wd.request("legend.set", d, 0); // No more hints for a drum that is done.
        if (panels[1].done && panels[2].done) leaveDress();
    }
}

// The last choice leaves at once for ordinary play.
function leaveDress() {
    for (var d = 1; d <= 2; d++) panels[d].box._visible = false;
    dressing = false;
    leaving = true;
    selected = 0;
    fadeOut = 11; // The board row is already gone.
    this.titlePlayer.gotoAndPlay("fadeout");
}

Wd.on("entry.back", function() {
    if (arcade || !dressing) return;
    Wd.request("entry.consumeBack");
    for (var d = 1; d <= 2; d++) {
        panels[d].box._visible = false;
        if (joined(d)) {
            dressSet(d, 0);
            Wd.request("legend.set", d, 2);
        }
    }
    dressing = false;
    showModes();
});

function availableModes() {
    var list = [{id:"normal", art:"演奏ゲーム", voice:49}];
    if (Wd.get("entry.battle")) {
        var pair = joined(1) && joined(2);
        list.push({id:"ai", art:pair ? "演奏バトルグレー" : "演奏バトル", voice:60, locked:pair});
    }
    list.push({id:"dress", art:"着せ替え", voice:48});
    var shop = Wd.get("entry.shop");
    if (shop == "open" || shop == "locked")
        list.push({id:"shop", art:"ごほうびショップ", voice:54, locked:shop == "locked"});
    if (Wd.get("lobby.available")) list.push({id:"online", art:ONLINE_ART});
    return list;
}

// The Online board is the training board, which the game has art for and never lists, with our lettering over its own.
var ONLINE_ART = "特訓";
function letter(clip, online, fill, english, japanese, style, width) {
    for (var d = 0; d < 5; d++) {
        var part = clip.getInstanceAtDepth(d - 16384); // timeline depths count from there (Flash)
        if (part == undefined || online == (part.covered == true)) continue;
        part.covered = online;
        part._visible = !online;
    }
    var mine = clip[fill];
    if (mine != undefined) mine._visible = online;
    if (!online || mine != undefined) return;
    clip.createEmptyMovieClip(fill, clip.getNextHighestDepth());
    Wd.request("text.draw", fill, Wd.get("app.language") == "ja" ? japanese : english, style, width, 420);
}

function focus() {
    for (var i = 0; i < modes.length; i++) {
        var b = this.modeSelect["board" + i];
        var page = modes[i].locked ? "グレーアウト" : "通常";
        if (i == selected) page = (modes[i].locked ? "グレーアウト_" : "") + "オンカーソルin" + (modes.length <= 3 ? "_wide" : "");
        if (i == selected) b.gotoAndPlay(page);
        else b.gotoAndStop(page);
        var art = modes[i].art;
        b.name.gotoAndStop(art);
        b.nameon.gotoAndStop(art);
        var online = modes[i].id == "online";
        letter(b.name, online, "online_name", "ONLINE", "オンライン", "mode-name", 70);
        letter(b.nameon, online, "online_nameon", "ONLINE", "オンライン", "mode-name-on", 70);
        if (b.namegray != undefined) {
            b.namegray._visible = i != selected && !online; // An open board has its own title.
            b.namegray.gotoAndStop(art);
            b.namegray.balloon.gotoAndStop("banapass");
        }
        b.explain.gotoAndStop(modes[i].id == "ai" ? "演奏バトル" : art);
        letter(b.explain, online, "online_explain", "Play together\nwith others\nonline!",
            "ほかのプレイヤーと\nオンラインで\nいっしょにあそぼう!", "mode-explain", 120);
        if (art == "演奏ゲーム") b.explain.msg2player._visible = true;
    }
}

function paintFloor() {
    this.name_bg.gotoAndStop(joined(1) && joined(2) ? "1p_2p_on" : (joined(1) ? "1p_on" : "2p_on"));
}

function showModes() {
    paintFloor();
    if (arcade && !choosing) say(47);
    choosing = true;
    modes = availableModes();
    var row = this.modeSelect;
    row.gotoAndStop("演奏ゲーム");
    row._visible = true;
    if (row.board4 == undefined) row.board3.duplicateMovieClip("board4", 4);
    reveal = 15;
    row.msgpanel._visible = false;
    for (var i = 0; i < 5; i++) row["board" + i]._visible = i < modes.length;
    focus();
}

function move(i, d) {
    if (slide > 0 || leaving || i < 0 || i >= modes.length || i == selected) return;
    Wd.request("sound.play", "entry.ka", d);
    selected = i;
    slide = 8;
    focus();
}

function decide(d) {
    var mode = modes[selected];
    if (slide > 0 || leaving || mode.locked) return;
    if (mode.id == "online") {
        if (Wd.request("session.start", "online")) Wd.request("sound.play", "entry.don", d);
        return;
    }
    Wd.request("sound.play", "entry.don", d);
    if (mode.voice != undefined) say(mode.voice);
    this.modeSelect["board" + selected].gotoAndPlay(modes.length <= 3 ? "決定_wide" : "決定");
    leaving = true;
}

function hit(side, part, d) {
    if (arcade && !leaving) {
        if (reading) {
            cardHit(side, part, d);
            return;
        }
        if (!joined(d)) {
            if (!dressing) joinDrum(d, part);
            return;
        }
    }
    if (!choosing || leaving) return;
    if (dressing) {
        pick(d, part == "don" ? 0 : (side == "left" ? -1 : 1));
        return;
    }
    if (!joined(d)) {
        joinDrum(d, part);
        return;
    }
    if (part == "don") decide(d);
    else move(selected + (side == "left" ? -1 : 1), d);
}

function depart() {
    for (var d = 1; d <= 2; d++) {
        if (!joined(d)) continue;
        Wd.request("don.motion", "don_entry" + d + "P_out", undefined, d);
        stands[d].body.gotoAndPlay("gamestart");
    }
}

// Board centres relative to the row. The focused board expands into the gaps on both sides.
function boardX(i, cursor, count) {
    var spacing = 276 - 20 * count;
    var x = (i - (count - 1) / 2) * spacing;
    var extra = count <= 3 ? 106 : (count == 4 ? 54 : 35);
    if (i == cursor) return x;
    return x + (i < cursor ? -extra : extra);
}

function drawModes() {
    var row = this.modeSelect;
    if (reveal > 0) {
        reveal--;
        row._alpha = 100 - reveal * 100 / 15;
    }
    if (slide > 0) slide--;
    for (var i = 0; i < modes.length; i++) {
        var b = row["board" + i];
        // Cursor and decision frames replace the arrows.
        b.arrowL._visible = selected > 0;
        b.arrowR._visible = selected + 1 < modes.length;
        var x = boardX(i, selected, modes.length);
        b._x = slide > 0 ? b._x + (x - b._x) / (slide + 1) : x;
    }
    // The variable board row has no fade timeline. The title takes over at the end.
    if (fadeOut > 0 && fadeOut <= 10) {
        row._alpha = 100 - fadeOut * 10;
        if (fadeOut++ < 10) return;
        row._visible = false;
        if (modes[selected].id == "dress") openPanels();
        else this.titlePlayer.gotoAndPlay("fadeout");
    }
}

// In the Don room only the installed smoke timeline is needed.
var puffId = 0;
var cloud = undefined;
this.onEnterFrame = function() {
    var nextPuff = Wd.get("don.puff");
    if (nextPuff != undefined) {
        if (cloud == undefined) cloud = this.attachMovie("CostumeChangeEffect", "roomSmoke", 900);
        if (nextPuff != puffId) {
            puffId = nextPuff;
            // The cloud's centre sits about 105 pixels from the symbol origin.
            var shopPreview = Wd.get("don.section") == 2;
            cloud._xscale = cloud._yscale = shopPreview ? 105 : 115;
            cloud._x = shopPreview ? 118 : 107;
            cloud._y = shopPreview ? 220 : 191;
            if (puffId == 0) cloud.gotoAndStop("init");
            else cloud.gotoAndPlay("effect_start");
        }
        return;
    }
    updateToolbar();
    if (!started) {
        if (Wd.get("entry.setup") == undefined) return;
        Wd.request("drum.sounds", false);
        arcade = Wd.get("app.arcade") == true;
        openEntry();
    }
    age++;
    if (arcade) cabinet();
    // Voice delays and board reveal are independent of the stand animation.
    if (arcade && revealAt > 0 && age == revealAt + 98 && !leaving && !dressing && !reading) say(55);
    if (!arcade && standIn && joinVoiceAt == 0 && age >= openedAt + 91) {
        say(47);
        joinVoiceAt = age;
    }
    if (!arcade && joinVoiceAt > 0 && age == joinVoiceAt + 99 && !choosing) say(55);
    // Back from Online the players are already in: new boards run their own first frame before they can be played.
    if (age > 2 && !choosing && !Wd.get("entry.setup") && (joined(1) || joined(2))) {
        if (arcade && revealAt == 0) revealAt = age + 84;
        if (!arcade || age >= revealAt) showModes();
    }
    for (var d = 1; d <= 2; d++) {
        var stand = stands[d];
        stand._visible = (!arcade && !choosing) || joined(d);
        if (arcade && joined(d) && !seated[d]) {
            seated[d] = true;
            stand.gotoAndPlay("entry");
            paintFloor();
            if (choosing) {
                selected = 0;
                showModes();
            }
        }
        this.name_bg["touch_msg_" + d + "p"]._visible = arcade && !claimed[d] && !dressing && (!leaving || this.modeSelect._visible);
        stand.body["don" + d + "pM"]._visible = arcade || choosing || Wd.get("seat.model", d) == true;
    }
    if (dressing) {
        for (var side = 1; side <= 2; side++) {
            var p = panels[side];
            if (p.done) continue;
            // The first wait: the Don changes pose before the panel slides onto the stand.
            if (p.wait > 0 && --p.wait == 0 && !p.started) {
                p.started = true;
                slideIn(p);
            }
        }
    } else if (choosing) drawModes();
};

Wd.on("seat.change", function() { change(1); }, 1);
Wd.on("seat.change", function() { change(2); }, 2);
Wd.on("drum.hit", hit, 1);
Wd.on("drum.hit", hit, 2);

// The top-right buttons (notices, back), drawn by the engine into these clips: part of the screen, as in Song Select.
var toolbar;
function updateToolbar() {
    var right = Wd.get("entry.toolbar");
    if (!right) {
        if (toolbar != undefined) toolbar._visible = false;
        return;
    }
    if (toolbar == undefined) {
        toolbar = entryScreen.createEmptyMovieClip("entryTools", 12000);
        toolbar.actions = ["notices.open", "app.back"]; // from the right
        for (var i = 0; i < toolbar.actions.length; i++) {
            var button = toolbar.createEmptyMovieClip("songTool_" + toolbar.actions[i], i + 1);
            button._x = -40 - 80 * i;
        }
        toolbar._y = 40;
    }
    toolbar._x = right;
    toolbar._visible = true;
}
function toolAt() {
    if (toolbar == undefined || !toolbar._visible || Math.abs(toolbar._ymouse) > 39) return undefined;
    var i = Math.floor(-toolbar._xmouse / 80);
    return i >= 0 && i < toolbar.actions.length ? toolbar.actions[i] : undefined;
}

var pointer = new Object();
pointer.onMouseDown = function() {
    this.tool = toolAt();
    if (this.tool != undefined) {
        toolbar["songTool_" + this.tool]._y = 3;
        return;
    }
    if (arcade) return;
    var x = entryScreen._xmouse;
    var y = entryScreen._ymouse;
    if (dressing) {
        var side = x < 640 ? 1 : 2;
        var dx = x - (side == 1 ? 330 : 950);
        if (y >= 105 && y <= 330 && Math.abs(dx) < 210)
            pick(side, Math.max(-2, Math.min(2, Math.round(dx / 76))));
        return;
    }
    if (!started || y < 150 || y > 710) return;
    if (!choosing) {
        var d = x < 640 ? 1 : 2;
        var offset = x - (d == 1 ? 150 : 1130);
        if (Math.abs(offset) > 225) return;
        var arrow = Math.abs(y - 430) < 80 && Math.abs(offset) > 100 && !Wd.get("seat.ready", d) && !Wd.get("seat.code", d);
        Wd.request("seat.press", d, arrow ? (offset < 0 ? "left" : "right") : "don");
        return;
    }
    var drum = joined(1) ? 1 : 2;
    if (y > 540) return;
    for (var i = 0; i < modes.length; i++) {
        var b = entryScreen.modeSelect["board" + i];
        if (Math.abs(x - 640 - b._x) < (i == selected ? 156 : 64)) {
            if (i == selected) decide(drum);
            else move(i, drum);
            return;
        }
    }
};
pointer.onMouseUp = function() {
    var tool = this.tool;
    this.tool = undefined;
    if (tool == undefined) return;
    toolbar["songTool_" + tool]._y = 0;
    if (tool == toolAt() && Wd.request(tool) && tool != "app.back") Wd.request("sound.play", "ui.don");
};
pointer.onMouseLeave = function() {
    if (this.tool != undefined) toolbar["songTool_" + this.tool]._y = 0;
    this.tool = undefined;
};
Mouse.addListener(pointer);
