// The leaderboard in the TaikOnline screen's look: what the engine says shows (scope board), drawn. The cursor (board.selected) is -3
// on close, -2 on the list switch, -1 on the difficulties, else on a play; the plays scroll to keep it in view. Each
// new board.revision is drawn, then answered with board.drawn.

var self = this;
var ROW = 60, WIDTH = 1180, TOP = 144, BOTTOM = 648;
var CLOSE = -3, KIND = -2, TABS = -1;
var INK = 0x1a1a1a, WHITE = 0xffffff;
var CROWN = {allGreat: 0xff5fb0, fullCombo: 0xffd21a, clear: WHITE};
var MEDAL = [0xffd21a, 0xd7dde3, 0xe69a5a];
// board.list's names for the lists, in board.kindName's order.
var LISTS = ["leaderboard", "shinuchi", "mine"];
var drawn = -1;
var made = 0;

self.heading.text = "Rankings";

function attach(holder, id, x, y) {
    var clip = holder.attachMovie(id, "c" + made, made);
    made++;
    clip._x = x;
    clip._y = y;
    return clip;
}

function clearAll() {
    for (var i = 0; i < made; i++) {
        if (self.tabs["c" + i] != undefined) self.tabs["c" + i].removeMovieClip();
        if (self.list["c" + i] != undefined) self.list["c" + i].removeMovieClip();
        if (self.kinds["c" + i] != undefined) self.kinds["c" + i].removeMovieClip();
    }
    made = 0;
}

function thousands(n) {
    var s = "" + Math.floor(n);
    var out = "";
    while (s.length > 3) {
        out = "," + s.substr(s.length - 3) + out;
        s = s.substr(0, s.length - 3);
    }
    return s + out;
}

// The pointer: an unseen box over a whole row or tab takes it (hitArea), not only the words.
function pressable(clip, part, index) {
    clip.hitArea = clip.hit;
    clip.onRelease = function() { Wd.request("board.press", part, index); };
}

// The lists, after the title as the TaikOnline screen's pages. None without an account: the own plays alone.
function lists(selected) {
    self.kinds._x = self.heading._x + self.heading.textWidth + 40;
    var x = 0;
    for (var k = 0; k < Wd.get("board.kindCount"); k++) {
        var tab = attach(self.kinds, "parts:pageBar", x, 0);
        x += tab.setPage(Wd.get("board.kindName", k), LISTS[k] == Wd.get("board.list")) + 8;
        tab.setFocus(selected == KIND && k == Wd.get("board.focus"));
        pressable(tab, "kind", k + 1);
    }
}

function course(t, tabs, tab, focus, k) {
    var width = Math.min(236, (WIDTH / k + 8) / tabs) - 8;
    var x = t * (width + 8);
    var clip = attach(self.tabs, "parts:bevel", x, 0);
    var level = Wd.get("board.tabLevel", t);
    clip.setSize(width, 56);
    clip.setLabel(Wd.get("board.tabName", t) + (level == undefined ? "" : " ★" + level));
    clip.setPicked(t == tab);
    pressable(clip, "tab", t);
    clip.setFocus(t == focus);
}

// A play on its gold tile, width wide: the rank and the name from the left, the rest from the right; the web link after it.
function play(i, y, selected, width) {
    var clip = attach(self.list, "play", 0, y);
    pressable(clip, "play", i);
    var focused = i == selected && Wd.get("board.linkSelected") == true;
    var replayId = Wd.get("board.replayId", i);
    if (replayId != undefined) {
        var link = attach(self.list, "replayLink", width + 10, y);
        link.hitArea = link.hit;
        link.edge._visible = focused;
        Wd.tint(link.disc, 0x3099dc);
        link.onRelease = function() { Wd.request("board.openReplay", replayId); };
    }
    clip.tile._xscale = width;
    clip.edge._xscale = width + 8;
    // A play without a link takes the link's place too.
    clip.hit._xscale = (width + (replayId == undefined ? 56 : 0)) / 4 * 100;
    clip.edge._visible = i == selected && !focused;
    clip.badLabel._x = width - 108;
    clip.bad._x = width - 68;
    clip.okLabel._x = width - 188;
    clip.ok._x = width - 166;
    clip.goodLabel._x = width - 300;
    clip.good._x = width - 248;
    clip.crown._x = width - 334;
    clip.score._x = width - 362;
    clip.mods._x = width - 516;
    var rank = Wd.get("board.rank", i);
    clip.rank.text = rank == undefined ? "" : "" + rank;
    clip.medal._visible = rank != undefined;
    Wd.tint(clip.medal, rank != undefined && rank <= 3 ? MEDAL[rank - 1] : WHITE);
    clip.who.text = Wd.get("board.name", i);
    var crown = Wd.get("board.crown", i);
    clip.crown._visible = CROWN[crown] != undefined;
    if (clip.crown._visible) Wd.tint(clip.crown, CROWN[crown]);
    clip.score.text = thousands(Wd.get("board.score", i));
    clip.score._alpha = crown == "local" ? 60 : 100;
    counts(clip, ("" + Wd.get("board.judges", i)).split(" / "));
    // The name shrinks before the options would cover it.
    var room = clip.mods._x - mods(clip.mods, i) - 8 - clip.who._x;
    clip.who._xscale = clip.who._yscale = Math.min(100, room / Math.max(1, clip.who.textWidth) * 100);
}

// Keep labels and right-aligned values in separate fixed columns.
function counts(clip, judges) {
    clip.goodLabel.text = "Good";
    clip.okLabel.text = "OK";
    clip.badLabel.text = "Bad";
    clip.good.text = judges[0];
    clip.ok.text = judges[1];
    clip.bad.text = judges[2];
    Wd.tint(clip.good, 0xb83200);
    Wd.tint(clip.ok, 0x3a3a3a);
    Wd.tint(clip.bad, 0x1c4f94);
}

// The play's options (and that it is only on this PC) as black pills, right to left ending before the score. Returns
// their width.
function mods(holder, i) {
    var list = [];
    if (Wd.get("board.crown", i) == "local") list.push(Wd.get("board.crownText", i));
    var speed = Wd.get("board.speed", i);
    if (speed != undefined && speed != 1) list.push("×" + speed);
    if (Wd.get("board.doron", i) == true) list.push("Hidden");
    if (Wd.get("board.abekobe", i) == true) list.push("Mirror");
    var random = Wd.get("board.random", i);
    if (random > 0) list.push(random == 2 ? "Chaos" : "Random");
    if (Wd.get("board.shinuchi", i) == true) list.push("Shinuchi");
    var x = 0;
    for (var m = list.length - 1; m >= 0; m--) {
        var pill = holder.attachMovie("opt", "m" + m, m);
        pill.label.text = list[m];
        var w = pill.label.textWidth + 14;
        pill.box._xscale = w / 40 * 100;
        x -= w;
        pill._x = x;
        x -= 4;
    }
    return -x;
}

function draw() {
    clearAll();
    var selected = Wd.get("board.selected");
    var grown = Wd.get("ui.scale");
    // The interface size grows the difficulties and the plays; past this the columns no longer fit.
    var k = Math.max(1, Math.min(1.2, grown > 1 ? grown : 1));
    self.back.setFocus(selected == CLOSE);
    self.title.text = Wd.get("board.title");
    lists(selected);
    self.tabs._xscale = self.tabs._yscale = self.list._xscale = self.list._yscale = k * 100;
    var tabs = Wd.get("board.tabCount");
    for (var t = 0; t < tabs; t++) course(t, tabs, Wd.get("board.tab"), selected == TABS ? Wd.get("board.focus") : -1, k);
    // The plays (or what shows instead), scrolled to keep the cursor in the middle.
    var message = Wd.get("board.message");
    self.message.text = message == undefined ? "" : message;
    var count = message == undefined ? Wd.get("board.count") : 0;
    var top = self.list._y = TOP + 68 * k;
    var visible = Math.floor((BOTTOM - top) / (ROW * k));
    var first = Math.max(0, Math.min(selected - Math.floor(visible / 2), count - visible));
    for (var i = first; i < count && i < first + visible; i++)
        play(i, (i - first) * ROW, selected, WIDTH / k - 62);
    rows = count;
    // The scrollbar, when the plays don't all fit.
    self.barTrack._visible = self.barThumb._visible = count > visible;
    if (count > visible) {
        barTop = self.barTrack._y = top;
        barHeight = visible * ROW * k - 6;
        self.barTrack._yscale = barHeight / 40 * 100;
        var thumb = Math.max(40, barHeight * visible / count);
        self.barThumb._yscale = thumb / 40 * 100;
        self.barThumb._y = top + (barHeight - thumb) * first / (count - visible);
    }
    self.keys.text = Wd.get("board.keys");
}

// The round button at the top right: the engine draws it.
self.back.onRelease = function() { Wd.request("board.press", "close"); };

// The wheel moves a play; the scrollbar goes to the play as far down the list as the pointer is down the bar. A press on
// the cursor's own play would open it: only another one is asked for.
var rows = 0, barTop = 0, barHeight = 1, barAt = undefined;
function barTo() {
    var share = Math.max(0, Math.min(1, (self._ymouse - barTop) / barHeight));
    var at = Math.round(share * (rows - 1));
    if (at == barAt) return;
    barAt = at;
    Wd.request("board.press", "play", at);
}
var pointer = new Object();
pointer.onMouseWheel = function(delta) {
    if (delta != 0) Wd.request("board.press", "move", delta > 0 ? -1 : 1);
};
pointer.onMouseDown = function() {
    if (!self.barTrack._visible || Math.abs(self._xmouse - self.barTrack._x - 6) > 14
        || self._ymouse < barTop || self._ymouse > barTop + barHeight) return;
    barAt = Wd.get("board.selected");
    dragging = true;
    barTo();
};
pointer.onMouseMove = function() { if (dragging) barTo(); };
pointer.onMouseUp = function() { dragging = false; };
var dragging = false;
Mouse.addListener(pointer);

this.onEnterFrame = function() {
    var revision = Wd.get("board.revision");
    if (revision != drawn) {
        draw();
        drawn = revision;
        Wd.request("board.drawn", revision);
    }
};

stop();
