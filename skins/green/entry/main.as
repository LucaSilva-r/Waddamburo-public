// Home and cabinet entry. At home, the stands preview seats; only confirmation joins the players.
class EntryPart extends MovieClip {
    function Startup(label) {}
    function Command(label) {}
    function UpdateCenterArrow() {}
    function FinishTween(label) {}
    function Notify_FinishedTween(label) {}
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
var cardSide = 0;
var confirming = false;
var useCard = true;
var claimed = [];
var seated = [];
var revealAt = 0;

function joinDrum(d, part) {
    if (arcade && Wd.get("credits.toJoin") > 0) return;
    if (Wd.request("player.join", d)) Lumen.RequestSystemSE(d - 1, part == "don" ? 0 : 1);
}

function finishCard(d) {
    if (d == 0) Lumen.NotifyDataSelect(0);
    else {
        Lumen.EntryData(d - 1);
        claimed[d] = true;
        if (!joined(d)) joinDrum(d, "don");
        if (choosing && !dressing) {
            selected = 0;
            showModes();
        }
    }
    entryScreen.cardDialog._visible = false;
    reading = false;
    if (choosing) Lumen.ResumeTimer();
}

function cardHit(side, part, d) {
    if (Wd.get("card.dialog") <= 0) return;
    Lumen.RequestSystemSE(d - 1, part == "don" ? 0 : 1);
    if (part != "don") {
        if (confirming) useCard = side == "left";
        else cardSide = Math.max(-1, Math.min(1, cardSide + (side == "left" ? -1 : 1)));
    } else if (confirming) {
        if (useCard) confirming = false;
        else finishCard(0);
    } else if (cardSide == 0) {
        confirming = true;
        useCard = true;
    } else finishCard(cardSide < 0 ? 1 : 2);
}

function paintCard(dialog, left) {
    dialog._visible = true;
    dialog.NewCardMsg._visible = false;
    dialog.select._visible = !confirming;
    dialog.confirm._visible = confirming;
    if (confirming) dialog.confirm.gotoAndStop(useCard ? "use" : "not_use");
    else {
        dialog.select.gotoAndStop(cardSide == 0 ? "not_use" : (cardSide < 0 ? "player_left" : "player_right"));
        dialog.select.bncoin_bar._visible = false;
        dialog.select.panel.gotoAndStop("small");
        dialog.select.shadow_left._visible = false;
        dialog.select.shadow_right._visible = false;
    }
    var counter = dialog.localtimer.counter;
    counter.digit2._visible = false;
    counter.digit0_effect._visible = false;
    counter.digit1._visible = left >= 10;
    counter.digit1.gotoAndStop("_" + Math.floor(left / 10));
    counter.digit0.gotoAndStop("_" + left % 10);
}

function cabinet() {
    var left = Wd.get("card.dialog");
    var dialog = entryScreen.cardDialog;
    if (left != undefined) {
        if (!reading) {
            reading = true;
            cardSide = 0;
            confirming = false;
            Lumen.PauseTimer();
        }
        if (left == 0) finishCard(0);
        else if (left > 0) paintCard(dialog, left);
        return;
    }
    dialog._visible = false;
    if (reading) {
        reading = false;
        if (choosing) Lumen.ResumeTimer();
    }
    if (!choosing || leaving || Wd.get("entry.timeLeft") != 0) return;
    if (dressing) {
        for (var d = 1; d <= 2; d++) panels[d].box._visible = false;
        dressing = false;
        leaving = true;
        selected = 0;
        fadeOut = 1;
    } else {
        selected = 0;
        decide(joined(1) ? 1 : 2);
    }
}

function joined(d) {
    return Wd.get("player.joined", d) == true;
}

function change(d) {
    var smoke = stands[d].body.effect;
    smoke._visible = true;
    smoke.gotoAndPlay("effect_start");
    stands[d].smoke = 68;
}

function openEntry() {
    this.gotoAndStop("entry");
    stands = [null, this.taiko_1p, this.taiko_2p];
    this.modeSelect._visible = false;
    this.name_bg.gotoAndStop(arcade ? 1 : "1p_2p_on");
    this.name_bg.touch_msg_1p._visible = false;
    this.name_bg.touch_msg_2p._visible = false;
    this.titlePlayer.gotoAndPlay("fadein");
    this.cardDialog._visible = false;
    this.mobileDialog._visible = false;
    this.dondialog_1p._visible = false;
    this.dondialog_2p._visible = false;
    this.costume_1p._visible = false;
    this.costume_2p._visible = false;
    for (var d = 1; d <= 2; d++) {
        stands[d].gotoAndPlay("entry");
        stands[d].body.effect._visible = false;
    }
    started = true;
}

var dressing = false;
var panels = [];

function outfit(d, slot, field) {
    return Wd.get("costume.outfit", slot * 5 + field, d);
}

function dressDon(d, whole, head, body, slot) {
    if (whole > 0) Lumen.ChangeCostume(d - 1, whole);
    else Lumen.ChangeDivideCostume(d - 1, head, body, outfit(d, slot, 3));
    Lumen.ChangeAccessory(d - 1, outfit(d, slot, 4), 0);
}

function preview(d) {
    var p = panels[d];
    var slot = p.cursor <= 4 && p.part == "" ? p.cursor : 0;
    var whole = outfit(d, slot, 0);
    var head = outfit(d, slot, 1);
    var body = outfit(d, slot, 2);
    if (p.part != "") {
        var id = Wd.get("costume." + p.part, p.cursor, d);
        whole = p.part == "whole" ? id : 0;
        if (p.part == "body") body = id;
        if (p.part == "head") {
            head = id;
            body = Wd.get("costume.body", p.body, d);
        }
    } else if (p.cursor == 0) {
        Lumen.ChangeDivideCostume(d - 1, 0, 0, 0);
        Lumen.ChangeAccessory(d - 1, 0, 0);
        return;
    } else if (p.cursor > 4) return;
    dressDon(d, whole, head, body, slot);
}

function paintPanel(d) {
    var p = panels[d];
    var box = p.box;
    var rootPage = p.part == "";
    box.title_.gotoAndStop(rootPage ? "category" : (p.part == "whole" ? "kigurumi" : p.part));
    box.root_icons._visible = rootPage;
    if (rootPage) box.root_icons.gotoAndStop("cos_" + p.cursor);
    var suffix = d == 1 ? "L" : "R";
    box["name_" + suffix]._visible = !rootPage;
    for (var i = 0; i < 5; i++) box["icon_" + i + suffix]._visible = !rootPage;
    if (rootPage || !p.dirty) return;
    var kind = p.part == "whole" ? 0 : (p.part == "head" ? 1 : 2);
    for (var j = 0; j < 5; j++) {
        var index = (p.cursor + j - 2 + p.count * 2) % p.count;
        var id = Wd.get("costume." + p.part, index, d);
        Lumen.UpdateFillrect((d - 1) * 5 + j, id, kind);
        if (j == 2) Lumen.UpdateFillrect(9 + d, id, kind);
    }
    p.dirty = false;
}

function resumeDress() {
    if (Wd.get("entry.timeLeft") < 15) Lumen.StartTimer(15);
    Lumen.ResumeTimer();
}

function openPanels() {
    dressing = true;
    leaving = false;
    fadeOut = 0;
    for (var d = 1; d <= 2; d++) {
        var box = entryScreen["costume_" + d + "p"];
        var initial = claimed[d] || Wd.get("player.guest", d) == false ? 1 : 0;
        panels[d] = {box:box, cursor:initial, part:"", count:7, done:!joined(d), wait:92};
        if (joined(d)) Lumen.EntryDress(d - 1);
    }
}

function category(d, part) {
    var p = panels[d];
    p.part = part;
    p.count = Wd.get("costume." + part + ".count", d);
    p.cursor = 0;
    p.dirty = true;
    p.box.gotoAndPlay("fadein");
    p.wait = 12;
    Lumen.RequestSE(4, (part == "whole" ? 24 : (part == "body" ? 26 : 28)) + d - 1);
    preview(d);
}

function pick(d, delta) {
    var p = panels[d];
    if (p.done || p.wait > 0) return;
    Lumen.RequestSystemSE(d - 1, delta == 0 ? 0 : 1);
    if (delta != 0) {
        p.cursor = (p.cursor + delta + p.count) % p.count;
        p.wait = 6;
        p.dirty = true;
        preview(d);
    } else if (p.part == "" && p.cursor >= 5) {
        category(d, p.cursor == 5 ? "body" : "whole");
    } else if (p.part == "body") {
        p.body = p.cursor;
        category(d, "head");
    } else {
        p.done = true;
        p.box._visible = false;
        if (panels[1].done && panels[2].done) {
            dressing = false;
            leaving = true;
            selected = 0;
            fadeOut = 1;
        }
    }
}

Wd.on("entry.back", function() {
    if (arcade || !dressing) return;
    Wd.request("entry.consumeBack");
    for (var d = 1; d <= 2; d++) {
        panels[d].box._visible = false;
        if (joined(d)) dressDon(d, outfit(d, 0, 0), outfit(d, 0, 1), outfit(d, 0, 2), 0);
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
    if (Wd.get("lobby.available")) list.push({id:"online", art:"online"});
    return list;
}

function focus() {
    for (var i = 0; i < modes.length; i++) {
        var b = this.modeSelect["board" + i];
        var page = modes[i].locked ? "グレーアウト" : "通常";
        if (i == selected) page = (modes[i].locked ? "グレーアウト_" : "") + "オンカーソルin" + (modes.length <= 3 ? "_wide" : "");
        if (i == selected) b.gotoAndPlay(page);
        else b.gotoAndStop(page);
    }
}

function showModes() {
    if (arcade && !choosing) Lumen.RequestSE(4, 47);
    choosing = true;
    modes = availableModes();
    var row = this.modeSelect;
    row.gotoAndStop("演奏ゲーム");
    row._visible = true;
    reveal = 15;
    row.msgpanel._visible = false;
    for (var i = 0; i < 5; i++) row["board" + i]._visible = i < modes.length;
    focus();
}

function move(i, d) {
    if (slide > 0 || leaving || i < 0 || i >= modes.length || i == selected) return;
    Lumen.RequestSystemSE(d - 1, 1);
    selected = i;
    slide = 8;
    focus();
}

function decide(d) {
    var mode = modes[selected];
    if (slide > 0 || leaving || mode.locked) return;
    if (mode.id == "online") {
        if (Wd.request("session.start", "online")) Lumen.RequestSystemSE(d - 1, 0);
        return;
    }
    Lumen.RequestSystemSE(d - 1, 0);
    if (arcade && mode.id == "dress") Lumen.PauseTimer();
    if (mode.voice != undefined) Lumen.RequestSE(4, mode.voice);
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
    Lumen.EntryDeparture();
    for (var d = 1; d <= 2; d++) if (joined(d)) stands[d].body.gotoAndPlay("gamestart");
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
        var x = boardX(i, selected, modes.length);
        b._x = slide > 0 ? b._x + (x - b._x) / (slide + 1) : x;
        var art = modes[i].art;
        b.name.gotoAndStop(art);
        b.nameon.gotoAndStop(art);
        if (b.namegray != undefined) {
            b.namegray.gotoAndStop(art);
            b.namegray.balloon.gotoAndStop("banapass");
        }
        b.explain.gotoAndStop(modes[i].id == "ai" ? "演奏バトル" : art);
        if (art == "演奏ゲーム") b.explain.msg2player._visible = true;
        b.arrowL._visible = selected > 0;
        b.arrowR._visible = selected + 1 < modes.length;
    }
    // FinishDecide ends the flash. Fade the row before the players jump off the stands.
    if (fadeOut > 0) {
        if (fadeOut == 10 && modes[selected].id == "dress") {
            row._visible = false;
            openPanels();
            return;
        }
        if (fadeOut == 1 && modes[selected].id != "dress") this.titlePlayer.gotoAndPlay("fadeout");
        if (fadeOut <= 10) row._alpha = 100 - fadeOut * 10;
        if (fadeOut == 10) row._visible = false;
        if (fadeOut == 12) depart();
        if (fadeOut == 39) Wd.request("session.start", modes[selected].id);
        fadeOut++;
    }
}

this.onEnterFrame = function() {
    if (!started) {
        if (Wd.get("entry.setup") == undefined) return;
        Wd.request("drum.sounds", false);
        arcade = Wd.get("app.arcade") == true;
        openEntry();
    }
    age++;
    if (arcade) cabinet();
    if (arcade && revealAt > 0 && age == revealAt + 98 && !leaving && !dressing && !reading) Lumen.RequestSE(4, 55);
    if (!arcade && age == 150 && !choosing) Lumen.RequestSE(4, 55);
    if (!arcade && age == 52) Lumen.RequestSE(4, 47);
    // Back from Online the players are already in: new boards run their own first frame before they can be played.
    if (age > 2 && !choosing && !Wd.get("entry.setup") && (joined(1) || joined(2))) {
        if (arcade && revealAt == 0) revealAt = age + 84;
        if (!arcade || age >= revealAt) showModes();
    }
    for (var d = 1; d <= 2; d++) {
        var stand = stands[d];
        if (arcade) {
            stand._visible = joined(d);
            if (joined(d) && !seated[d]) {
                seated[d] = age;
                stand.gotoAndPlay("entry");
                this.name_bg.gotoAndStop(joined(1) && joined(2) ? "1p_2p_on" : d + "p_on");
                if (choosing) {
                    selected = 0;
                    showModes();
                }
            }
            if (age == seated[d] + 52) stand.gotoAndStop("wait");
            this.name_bg["touch_msg_" + d + "p"]._visible = !claimed[d];
        } else {
            if (age == 52) stand.gotoAndStop("wait");
            stand._visible = !choosing || joined(d);
        }
        stand.body["don" + d + "pM"]._visible = arcade || choosing || Wd.get("seat.model", d) == true;
        if (stand.smoke > 0) stand.smoke--;
        stand.body.effect._visible = stand.smoke > 0;
    }
    if (dressing) {
        for (var side = 1; side <= 2; side++) {
            var p = panels[side];
            if (p.done) continue;
            if (p.wait > 0) p.wait--;
            // The Don changes pose before the panel slides onto the stand.
            if (p.wait == 20) {
                if (arcade && (side == 1 || !joined(1))) resumeDress();
                if (side == 1 || !joined(1)) Lumen.RequestSE(4, 53);
                p.box._visible = true;
                p.box.gotoAndPlay("start");
            }
            if (p.wait < 21) paintPanel(side);
        }
    } else if (choosing) drawModes();
};

Wd.on("seat.change", function() { change(1); }, 1);
Wd.on("seat.change", function() { change(2); }, 2);
Wd.on("drum.hit", hit, 1);
Wd.on("drum.hit", hit, 2);

var pointer = new Object();
pointer.onMouseDown = function() {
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
Mouse.addListener(pointer);
