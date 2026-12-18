// Home entry. The stands preview seats; only confirmation joins the players.
class EntryPart extends MovieClip {
    function Startup(label) {}
    function Command(label) {}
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
    this.name_bg.gotoAndStop("1p_2p_on");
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

function availableModes() {
    var list = [{id:"normal", art:"演奏ゲーム", voice:49}];
    if (Wd.get("entry.battle")) {
        var pair = joined(1) && joined(2);
        list.push({id:"ai", art:pair ? "演奏バトルグレー" : "演奏バトル", voice:60, locked:pair});
    }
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
    if (mode.voice != undefined) Lumen.RequestSE(4, mode.voice);
    this.modeSelect["board" + selected].gotoAndPlay(modes.length <= 3 ? "決定_wide" : "決定");
    leaving = true;
}

function hit(side, part, d) {
    if (!choosing || leaving) return;
    if (!joined(d)) {
        if (Wd.request("player.join", d)) Lumen.RequestSystemSE(d - 1, part == "don" ? 0 : 1);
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
        if (fadeOut == 1) this.titlePlayer.gotoAndPlay("fadeout");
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
        openEntry();
    }
    age++;
    if (age == 150 && !choosing) Lumen.RequestSE(4, 55);
    if (age == 52) Lumen.RequestSE(4, 47);
    // Back from Online the players are already in: new boards run their own first frame before they can be played.
    if (age > 2 && !choosing && !Wd.get("entry.setup") && (joined(1) || joined(2))) showModes();
    for (var d = 1; d <= 2; d++) {
        var stand = stands[d];
        if (age == 52) stand.gotoAndStop("wait");
        stand._visible = !choosing || joined(d);
        stand.body["don" + d + "pM"]._visible = choosing || Wd.get("seat.model", d) == true;
        if (stand.smoke > 0) stand.smoke--;
        stand.body.effect._visible = stand.smoke > 0;
    }
    if (choosing) drawModes();
};

Wd.on("seat.change", function() { change(1); }, 1);
Wd.on("seat.change", function() { change(2); }, 2);
Wd.on("drum.hit", hit, 1);
Wd.on("drum.hit", hit, 2);

var pointer = new Object();
pointer.onMouseDown = function() {
    var x = entryScreen._xmouse;
    var y = entryScreen._ymouse;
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
