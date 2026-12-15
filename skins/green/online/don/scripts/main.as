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
for (var t = 0; t < 6; t++) {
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
    card.onRelease = function() {
        if (!dragged) Wd.request("don.press", "item", firstRow * COLUMNS + this.slot);
    };
    cardClips.push(card);
}

// The colours tab: a row of slots (face, body, limbs: a swatch in each button), the palette under it.
var PALETTE_COLUMNS = 13, SWATCH = 50, PALETTE_MAX = 65;
var slotClips = [];
for (var s = 0; s < 3; s++) {
    var slotBtn = self.slots.attachMovie("parts:button", "s" + s, s * 2);
    slotBtn.slot = s;
    slotBtn.onRelease = function() { Wd.request("don.press", "slot", this.slot); };
    slotBtn.swatch = self.slots.attachMovie("swatch", "w" + s, s * 2 + 1);
    slotBtn.swatch.focus._visible = slotBtn.swatch.worn._visible = slotBtn.swatch.gap._visible = false;
    slotBtn.swatch._xscale = slotBtn.swatch._yscale = 60;
    slotClips.push(slotBtn);
}
var swatchClips = [];
for (var w = 0; w < PALETTE_MAX; w++) {
    var sw = self.palette.attachMovie("swatch", "p" + w, w);
    sw._x = (w % PALETTE_COLUMNS) * SWATCH;
    sw._y = Math.floor(w / PALETTE_COLUMNS) * SWATCH;
    sw.slot = w;
    sw.onRelease = function() { Wd.request("don.press", "item", this.slot); };
    swatchClips.push(sw);
}

// The sets: numbered pills over Don-chan, the worn one red.
var presetClips = [];
for (var q = 0; q < 9; q++) {
    var pre = self.presets.attachMovie("parts:button", "q" + q, q);
    pre._x = q * 52;
    pre.setLabel("" + (q + 1));
    pre.setSize(44, 40);
    pre.slot = q;
    pre.onRelease = function() { Wd.request("don.press", "preset", this.slot); };
    presetClips.push(pre);
}

function hex(text) { return text == undefined ? WHITE : parseInt(text.substr(1), 16); }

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

    var preset = Wd.get("don.preset");
    for (var q = 0; q < presetClips.length; q++) {
        var pre = presetClips[q];
        pre._visible = q < Wd.get("don.presetCount") && note == undefined;
        pre.setColour(q == preset ? RED : CREAM, q == preset ? WHITE : INK);
        pre.setFocus(false);
    }

    var colours = Wd.get("don.colours") == true && note == undefined;
    self.slots._visible = self.palette._visible = colours;
    self.grid._visible = !colours;
    if (colours) {
        showColours(count, cursor, onTabs);
        self.barTrack._visible = self.barThumb._visible = false;
        return;
    }
    if (cursor < firstRow * COLUMNS) scrollTo(Math.floor(cursor / COLUMNS), count);
    if (cursor >= (firstRow + ROWS) * COLUMNS) scrollTo(Math.floor(cursor / COLUMNS) - ROWS + 1, count);
    showCards(count, cursor, onTabs, note);
}

function showColours(count, cursor, onTabs) {
    var onSlots = Wd.get("don.onSlots") == true;
    var slot = Wd.get("don.slot");
    var x = 0;
    for (var s = 0; s < slotClips.length; s++) {
        var b = slotClips[s];
        var width = b.setLabel(Wd.get("don.slotName", s)) + 96;
        b.setSize(width, 52);
        b._x = x;
        b.swatch._x = x + 14;
        b.swatch._y = 13;
        Wd.tint(b.swatch.fill, hex(Wd.get("don.slotColour", s)));
        b.setColour(s == slot ? INK : CREAM, s == slot ? WHITE : INK);
        b.setFocus(onSlots && s == slot);
        x += width + 10;
    }
    for (var w = 0; w < swatchClips.length; w++) {
        var sw = swatchClips[w];
        sw._visible = w < count;
        if (!sw._visible) continue;
        Wd.tint(sw.fill, hex(Wd.get("don.itemColour", w)));
        // An ink outline on each; the slot's colour now: ringed again, with a white gap.
        sw.worn._visible = sw.gap._visible = Wd.get("don.itemState", w) == "worn";
        sw.focus._visible = !onTabs && !onSlots && w == cursor;
    }
}

// The scrollbar at the grid's right: shown when the part has more rows than show.
function showBar(count) {
    var rows = Math.ceil(count / COLUMNS);
    var shown = rows > ROWS;
    self.barTrack._visible = self.barThumb._visible = shown;
    if (!shown) return;
    var height = ROWS * (CARD_H + GAP) - GAP;
    var thumb = barThumbHeight = Math.max(40, height * ROWS / rows);
    self.barThumb._yscale = thumb / 40 * 100;
    self.barThumb._y = self.barTrack._y + (height - thumb) * firstRow / (rows - ROWS);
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
    showBar(note == undefined ? count : 0);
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

function redrawCards() {
    showCards(Wd.get("don.itemCount"), Wd.get("don.cursor"), Wd.get("don.onTabs"), Wd.get("don.message"));
}

// The grid takes a drag anywhere on it (between the cards too), the scrollbar a drag of its own, the wheel a row a notch.
var barDrag = false, barThumbHeight = 40;
var gridPointer = {};
gridPointer.onMouseDown = function() {
    if (Wd.get("don.colours") == true || !self.grid._visible) return;
    var x = self._xmouse, y = self._ymouse, height = ROWS * (CARD_H + GAP) - GAP;
    if (y < self.grid._y || y > self.grid._y + height || x < self.grid._x || x > self.barTrack._x + 16) return;
    dragged = false;
    if (x >= self.barTrack._x - 10 && self.barTrack._visible) barDrag = true;
    else dragY = _root._ymouse;
};
gridPointer.onMouseUp = function() { dragY = undefined; barDrag = false; };
gridPointer.onMouseWheel = function(delta) {
    if (Wd.get("don.colours") == true || delta == 0) return;
    scrollTo(firstRow + (delta > 0 ? -1 : 1), Wd.get("don.itemCount"));
    redrawCards();
};
Mouse.addListener(gridPointer);

this.onEnterFrame = function() {
    if (barDrag) {
        // The thumb follows the pointer: its middle under it.
        var rows = Math.ceil(Wd.get("don.itemCount") / COLUMNS);
        var height = ROWS * (CARD_H + GAP) - GAP;
        var thumb = barThumbHeight;
        var share = (self._ymouse - self.barTrack._y - thumb / 2) / (height - thumb);
        var row = Math.round(Math.max(0, Math.min(1, share)) * (rows - ROWS));
        if (!isNaN(row) && row != firstRow) {
            scrollTo(row, Wd.get("don.itemCount"));
            redrawCards();
        }
    } else if (dragY != undefined && Math.abs(_root._ymouse - dragY) > (CARD_H + GAP) / 2) {
        var step = _root._ymouse < dragY ? 1 : -1;
        dragY = _root._ymouse;
        dragged = true;
        scrollTo(firstRow + step, Wd.get("don.itemCount"));
        redrawCards();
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
