// The Don-chan room in Green's look: what the engine says shows (scope don), drawn with the skin's widgets
// (parts:button, parts:itemCard, parts:hints). The engine keeps the cursor and takes the keys and the pad; the pointer
// presses here come back as don.press. The grid shows three rows of five and follows the cursor (a drag scrolls it);
// don.window tells the engine which items the cards show, so it draws their pictures into the cards' art slots.

var self = this;
var INK = 0x1a1a1a, WHITE = 0xffffff, CREAM = 0xfff6e0, RED = 0xef3d2b, KA = 0x4cb6c6;
var COLUMNS = 5, ROWS = 3, CARD_W = 140, CARD_H = 132, GAP = 14;
var drawn = -1;
var firstRow = 0;
var dragY = undefined, dragged = false;

self.close.label.text = "Back";
self.close.onRelease = function() { Wd.request("don.press", "close"); };
self.hints.setSize(1280, 56);

var tabClips = [];
for (var t = 0; t < 5; t++) {
    var tab = self.tabs.attachMovie("parts:button", "t" + t, t);
    tab.slot = t;
    tab.onRelease = function() { Wd.request("don.press", "tab", this.slot); };
    tabClips.push(tab);
}

var cardClips = [];
for (var c = 0; c < COLUMNS * ROWS; c++) {
    var card = self.grid.attachMovie("parts:itemCard", "c" + c, c);
    card._x = (c % COLUMNS) * (CARD_W + GAP);
    card._y = Math.floor(c / COLUMNS) * (CARD_H + GAP);
    card.setSize(CARD_W, CARD_H);
    card.slot = c;
    card.onPress = function() { dragY = _root._ymouse; dragged = false; };
    card.onRelease = function() {
        dragY = undefined;
        if (!dragged) Wd.request("don.press", "item", firstRow * COLUMNS + this.slot);
    };
    card.onReleaseOutside = function() { dragY = undefined; };
    cardClips.push(card);
}

// The grid's top row: the cursor's row stays in view; a drag moves it a row at a time.
function scrollTo(row, count) {
    var last = Math.max(0, Math.ceil(count / COLUMNS) - ROWS);
    firstRow = Math.max(0, Math.min(last, row));
}

function draw() {
    var count = Wd.get("don.itemCount");
    var cursor = Wd.get("don.cursor");
    var onTabs = Wd.get("don.onTabs");
    var note = Wd.get("don.message");
    self.heading.text = Wd.get("don.title");
    self.name.text = Wd.get("don.playerName");
    var titleText = Wd.get("don.playerTitle");
    self.title.text = titleText;
    self.titleBack._visible = self.title._visible = titleText != "" && titleText != undefined;
    self.message.text = note == undefined ? "" : note;

    var part = Wd.get("don.part");
    var x = 0;
    for (var t = 0; t < tabClips.length; t++) {
        var tab = tabClips[t];
        var shown = t < Wd.get("don.partCount") && note == undefined;
        tab._visible = shown;
        if (!shown) continue;
        var width = tab.setLabel(Wd.get("don.partName", t)) + 40;
        tab.setSize(width, 52);
        tab._x = x;
        x += width + 8;
        tab.setColour(t == part ? RED : CREAM, t == part ? WHITE : INK);
        tab.setFocus(onTabs && t == part);
    }

    if (cursor < firstRow * COLUMNS) scrollTo(Math.floor(cursor / COLUMNS), count);
    if (cursor >= (firstRow + ROWS) * COLUMNS) scrollTo(Math.floor(cursor / COLUMNS) - ROWS + 1, count);
    showCards(count, cursor, onTabs, note);
}

function showCards(count, cursor, onTabs, note) {
    var first = firstRow * COLUMNS;
    for (var c = 0; c < cardClips.length; c++) {
        var card = cardClips[c];
        var index = first + c;
        card._visible = note == undefined && index < count;
        if (!card._visible) continue;
        var state = Wd.get("don.itemState", index);
        card.setItem(Wd.get("don.itemName", index));
        card.setTag("", CREAM);
        card.setLocked(state == "locked");
        var on = !onTabs && index == cursor;
        card.setFocus(on);
        card.setSelected(on);
        // The set worn now: a blue card (the cursor's yellow wins).
        if (!on && state == "worn") Wd.tint(card.back, 0xbfe7ec);
    }
    // Each time: a request made before the engine listens is lost (the engine fills only when the window changed).
    Wd.request("don.window", first, cardClips.length);
}

// A drag over Don-chan turns him (half a degree a pixel); he keeps the turn.
var turn = 0, turnX = undefined;
var turner = {};
turner.onMouseDown = function() {
    // The preview's square (its layer in movie.json: at 46, 130, 364 across).
    if (self._xmouse >= 46 && self._xmouse <= 410 && self._ymouse >= 130 && self._ymouse <= 494)
        turnX = self._xmouse;
};
turner.onMouseMove = function() {
    if (turnX == undefined) return;
    turn = (turn + (self._xmouse - turnX) / 2) % 360;
    turnX = self._xmouse;
    Wd.request("don.turn", turn);
};
turner.onMouseUp = function() { turnX = undefined; };
Mouse.addListener(turner);

this.onEnterFrame = function() {
    if (dragY != undefined && Math.abs(_root._ymouse - dragY) > (CARD_H + GAP) / 2) {
        var step = _root._ymouse < dragY ? 1 : -1;
        dragY = _root._ymouse;
        dragged = true;
        scrollTo(firstRow + step, Wd.get("don.itemCount"));
        showCards(Wd.get("don.itemCount"), Wd.get("don.cursor"), Wd.get("don.onTabs"), Wd.get("don.message"));
    }
    var revision = Wd.get("don.revision");
    if (revision != drawn) {
        draw();
        var hintList = [];
        for (var h = 0; h < Wd.get("don.hintCount"); h++)
            hintList.push([Wd.get("don.hintKey", h), Wd.get("don.hintText", h)]);
        self.hints.setHints(hintList);
        drawn = revision;
        Wd.request("don.drawn", revision);
    }
};
stop();
