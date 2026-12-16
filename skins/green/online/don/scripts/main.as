// TaikOnline's screen in Green's look, in sections (the Don-chan room's costumes, the profile picture): what the engine says shows (scope don), drawn with the skin's widgets
// (parts:button, parts:itemCard, parts:hints). The engine keeps the cursor and takes the keys and the pad; the pointer
// presses here come back as don.press. The grid shows three rows of five and follows the cursor (a drag scrolls it);
// don.window tells the engine which items the cards show, so it draws their pictures into the cards' art slots.

var self = this;
var INK = 0x1a1a1a, WHITE = 0xffffff, CREAM = 0xfff6e0, RED = 0xef3d2b, KA = 0x4cb6c6, PURPLE = 0x7a3fd0;
var COLUMNS = 5, ROWS = 3, CARD_W = 140, CARD_H = 132, GAP = 14;
// The pose tab's rows: ten, seven in view; the picture's list sits under its save bar.
var SETTINGS = 10, SETTING_VIEW = 7, ROW_H = 54, SAVE_ROOM = 64;
var drawn = -1;
var firstRow = 0;
var dragY = undefined, dragged = false;

self.close.label.text = "Back";
self.close.onRelease = function() { Wd.request("don.press", "close"); };
self.hints.setSize(1280, 56);

var HEAD_WIDTH = 260; // the heading's bar (its layer's scale in movie.json)

// The sections, pills beside the heading; the picture's save bar over its lists.
var sectionClips = [];
for (var n = 0; n < 4; n++) {
    var sec = self.sections.attachMovie("parts:button", "n" + n, n);
    sec.slot = n;
    sec.onRelease = function() { Wd.request("don.press", "section", this.slot); };
    sectionClips.push(sec);
}
var saveBtn = self.actions.attachMovie("parts:button", "save", 0);
saveBtn.onRelease = function() { Wd.request("don.press", "save"); };

// The shops: the wallet beside Back, the good's buy button under its picture, the purchase question over everything.
var walletPill = self.wallet.attachMovie("parts:button", "pill", 0);
var buyBtn = self.detail.attachMovie("parts:button", "buy", 0);
buyBtn.setSize(340, 40);
buyBtn.onRelease = function() { Wd.request("don.press", "buy"); };
var ask = self.ask.attachMovie("parts:dialog", "question", 0);
ask._visible = false;
ask.yes.onRelease = function() { Wd.request("don.press", "answer", 0); };
ask.no.onRelease = function() { Wd.request("don.press", "answer", 1); };

// The pose tab's rows: a label, then the value between a step down and up.
var rowClips = [];
for (var r = 0; r < SETTINGS; r++) {
    var row = self.rows.createEmptyMovieClip("r" + r, r);
    row.label = row.attachMovie("parts:button", "label", 0);
    row.label.setSize(300, 46);
    row.label.slot = r;
    row.label.onRelease = function() { if (!dragged) Wd.request("don.press", "item", this.slot); };
    row.less = row.attachMovie("parts:button", "less", 1);
    row.less._x = 312;
    row.less.setSize(52, 46);
    row.less.setLabel("<");
    row.less.slot = r;
    row.less.onRelease = function() { if (!dragged) Wd.request("don.press", "less", this.slot); };
    row.value = row.attachMovie("parts:button", "value", 2);
    row.value._x = 372;
    row.value.setSize(300, 46);
    row.value.slot = r;
    row.value.onRelease = function() { if (!dragged) Wd.request("don.press", "more", this.slot); };
    row.more = row.attachMovie("parts:button", "more", 3);
    row.more._x = 680;
    row.more.setSize(52, 46);
    row.more.setLabel(">");
    row.more.slot = r;
    row.more.onRelease = function() { if (!dragged) Wd.request("don.press", "more", this.slot); };
    rowClips.push(row);
}

var tabClips = [];
for (var t = 0; t < 7; t++) {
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

// The list in view: the pose tab's rows (one a row) or the cards (five a row; a row fewer under the picture's save bar).
function settingsShown() { return Wd.get("don.settings") == true && Wd.get("don.message") == undefined; }
function perRow() { return settingsShown() ? 1 : COLUMNS; }
function viewRows() { return settingsShown() ? SETTING_VIEW : ROWS; }
// Under the picture's save bar (the event's dates) the cards are shorter, three rows still fitting.
function shifted() { return Wd.get("don.message") == undefined && (Wd.get("don.picture") == true || Wd.get("don.shop") == true && Wd.get("don.event") != ""); }
function cardHeight() { return shifted() ? 116 : CARD_H; }
function cardGap() { return shifted() ? 10 : GAP; }
function rowStep() { return settingsShown() ? ROW_H : cardHeight() + cardGap(); }
function listHeight() { return viewRows() * rowStep() - (settingsShown() ? ROW_H - 46 : cardGap()); }
var laidHeight = CARD_H;

// The list's top row: the cursor's row stays in view; a drag moves it a row at a time.
function scrollTo(row, count) {
    var last = Math.max(0, Math.ceil(count / perRow()) - viewRows());
    firstRow = Math.max(0, Math.min(last, row));
}

function draw() {
    var count = Wd.get("don.itemCount");
    var cursor = Wd.get("don.cursor");
    var onTabs = Wd.get("don.onTabs");
    var note = Wd.get("don.message");
    self.heading.text = Wd.get("don.title");
    // Centred in its bar (the text is left-aligned).
    self.heading._x = self.headTab._x + (HEAD_WIDTH - self.heading.textWidth) / 2;

    var section = Wd.get("don.section");
    var sx = 0;
    for (var n = 0; n < sectionClips.length; n++) {
        var sec = sectionClips[n];
        sec._visible = n < Wd.get("don.sectionCount");
        if (!sec._visible) continue;
        var sw = sec.setLabel(Wd.get("don.sectionName", n)) + 40;
        sec.setSize(sw, 52);
        sec._x = sx;
        sx += sw + 8;
        sec.setColour(n == section ? RED : CREAM, n == section ? WHITE : INK);
        sec.setFocus(false);
    }
    var picture = Wd.get("don.picture") == true && note == undefined;
    saveBtn._visible = self.circle._visible = picture; // the circle TaikOnline shows the picture in
    var top = shifted() ? SAVE_ROOM : 0;
    showShop(Wd.get("don.shop") == true && note == undefined);
    self.grid._y = self.rows._y = self.slots._y = self.barTrack._y = 192 + top;
    self.palette._y = 266 + top;
    if (picture) {
        var saving = Wd.get("don.saving") == true;
        saveBtn.setLabel(saving ? "Saving..." : "Save picture");
        saveBtn.setSize(778, 52);
        saveBtn._x = 472;
        saveBtn._y = 192;
        saveBtn.setColour(saving ? CREAM : RED, saving ? INK : WHITE);
        saveBtn.setFocus(false);
    }
    self.message.text = note == undefined ? "" : note;

    var part = Wd.get("don.part");
    var x = 0;
    for (var t = 0; t < tabClips.length; t++) {
        var tab = tabClips[t];
        var shown = t < Wd.get("don.partCount") && note == undefined;
        tab._visible = shown;
        if (!shown) continue;
        // Seven tabs (the picture's pose too) fit with less room round the words.
        var many = Wd.get("don.partCount") > 6;
        var width = tab.setLabel(Wd.get("don.partName", t)) + (many ? 24 : 40);
        tab.setSize(width, 52);
        tab._x = x;
        x += width + (many ? 6 : 8);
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
    var settings = Wd.get("don.settings") == true && note == undefined;
    self.slots._visible = self.palette._visible = colours;
    self.rows._visible = settings;
    self.grid._visible = !colours && !settings;
    if (settings) {
        if (!onTabs && cursor < firstRow) scrollTo(cursor, count);
        if (!onTabs && cursor >= firstRow + SETTING_VIEW) scrollTo(cursor - SETTING_VIEW + 1, count);
        showRows(count, cursor, onTabs);
        return;
    }
    if (colours) {
        showColours(count, cursor, onTabs);
        self.barTrack._visible = self.barThumb._visible = false;
        return;
    }
    scrollTo(firstRow, count);
    if (cursor < firstRow * COLUMNS) scrollTo(Math.floor(cursor / COLUMNS), count);
    if (cursor >= (firstRow + viewRows()) * COLUMNS) scrollTo(Math.floor(cursor / COLUMNS) - viewRows() + 1, count);
    showCards(count, cursor, onTabs, note);
}

function showRows(count, cursor, onTabs) {
        var locked = Wd.get("don.locked") == true;
        scrollTo(firstRow, count);
        for (var r = 0; r < rowClips.length; r++) {
            var row = rowClips[r];
            row._visible = r < count && r >= firstRow && r < firstRow + SETTING_VIEW;
            if (!row._visible) continue;
            row._y = (r - firstRow) * ROW_H;
            var on = !onTabs && r == cursor;
            row.label.setLabel(Wd.get("don.itemName", r));
            row.value.setLabel(Wd.get("don.itemValue", r));
            var taken = on && locked;
            row.label.setColour(on ? 0xffe680 : CREAM, INK);
            row.value.setColour(taken ? 0xffe680 : WHITE, INK);
            row.less.setColour(taken ? RED : CREAM, taken ? WHITE : INK);
            row.more.setColour(taken ? RED : CREAM, taken ? WHITE : INK);
            row.label.setFocus(false);
            row.value.setFocus(on);
            row.less.setFocus(false);
            row.more.setFocus(false);
        }
        showBar(count);
}

// A shop: the good's picture smaller, its name, a line about it and the buy button under it; the wallet; the question.
function showShop(shop) {
    // The wallet on top, the good (or Don-chan wearing it) under it, then its name, a line and the buy button.
    self.preview._x = shop ? 121 : 46;
    self.preview._y = shop ? 180 : 130;
    self.preview._xscale = self.preview._yscale = shop ? 214 : 364;
    self.detailName._visible = self.detailNote._visible = self.detail._visible = self.wallet._visible = shop;
    var line = shop ? Wd.get("don.event") : "";
    self.eventLine._visible = line != "";
    self.eventLine.text = line;
    var asking = Wd.get("don.asking") == true;
    ask._visible = asking;
    if (asking) {
        ask.setText(Wd.get("don.askTitle"), Wd.get("don.askBody"));
        ask.setChoices(Wd.get("don.askYes"), Wd.get("don.askNo"));
        ask.setFocus(Wd.get("don.askAnswer"));
    }
    if (!shop) return;
    self.detailName.text = Wd.get("don.detailName");
    self.detailNote.text = Wd.get("don.detailNote");
    var action = Wd.get("don.detailAction");
    buyBtn._visible = action != "";
    buyBtn.setLabel(action);
    var can = Wd.get("don.detailCanBuy") == true;
    buyBtn.setColour(can ? RED : CREAM, can ? WHITE : INK);
    buyBtn.setFocus(false);
    var width = walletPill.setLabel(Wd.get("don.wallet")) + 40;
    walletPill.setSize(width, 40);
    walletPill._x = 228 - width / 2;
    walletPill._y = 134 - self.wallet._y;
    walletPill.setColour(0xffe680, INK);
    walletPill.setFocus(false);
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
    var rows = Math.ceil(count / perRow()), view = viewRows();
    var shown = rows > view;
    self.barTrack._visible = self.barThumb._visible = shown;
    if (!shown) return;
    var height = listHeight();
    self.barTrack._yscale = height / 40 * 100;
    var thumb = barThumbHeight = Math.max(40, height * view / rows);
    self.barThumb._yscale = thumb / 40 * 100;
    self.barThumb._y = self.barTrack._y + (height - thumb) * firstRow / (rows - view);
}

function showCards(count, cursor, onTabs, note) {
    var first = firstRow * COLUMNS;
    if (cardHeight() != laidHeight) {
        laidHeight = cardHeight();
        for (var k = 0; k < cardClips.length; k++) {
            cardClips[k]._y = Math.floor(k / COLUMNS) * (laidHeight + cardGap());
            cardClips[k].setSize(CARD_W, laidHeight);
        }
    }
    for (var c = 0; c < cardClips.length; c++) {
        var card = cardClips[c];
        var index = first + c;
        card._visible = note == undefined && index < count && c < viewRows() * COLUMNS;
        if (!card._visible) continue;
        var state = Wd.get("don.itemState", index);
        card.setItem(Wd.get("don.itemName", index));
        // A shop's price or Owned: yellow to buy, grey too dear, blue owned.
        var tag = Wd.get("don.shop") == true ? Wd.get("don.itemTag", index) : "";
        if (tag == undefined) tag = "";
        card.setTag(tag, state == "owned" ? KA : state == "dear" ? 0xdddddd : 0xffe680, state == "owned" ? WHITE : INK);
        card.setLocked(state == "locked");
        var on = !onTabs && index == cursor;
        card.setFocus(on);
        card.setSelected(on);
        // The set worn now: a blue card (the cursor's yellow wins).
        if (!on && state == "worn") Wd.tint(card.back, 0xbfe7ec);
    }
    showBar(note == undefined ? count : 0);
    // Each time: a request made before the engine listens is lost (the engine fills only when the window changed).
    Wd.request("don.window", first, viewRows() * COLUMNS);
}

// A drag over Don-chan turns him (half a degree a pixel; up and down tilt the picture's); he keeps the turn.
// On the picture, a drag that starts on the puchi moves it instead.
var turnX = undefined, turnY = undefined, movingPuchi = false;
var PREVIEW_X = 46, PREVIEW_Y = 130, PREVIEW_SIZE = 364; // the preview's square (its layer in movie.json)
var turner = {};
turner.onMouseDown = function() {
    if (Wd.get("don.shop") == true) return;
    var x = (self._xmouse - PREVIEW_X) / PREVIEW_SIZE, y = (self._ymouse - PREVIEW_Y) / PREVIEW_SIZE;
    if (x < 0 || x > 1 || y < 0 || y > 1) return;
    turnX = self._xmouse;
    turnY = self._ymouse;
    var left = Wd.get("don.puchiArea", 0), top = Wd.get("don.puchiArea", 1);
    movingPuchi = Wd.get("don.picture") == true && Wd.get("don.puchiArea", 2) > 0
        && x >= left && x <= left + Wd.get("don.puchiArea", 2) && y >= top && y <= top + Wd.get("don.puchiArea", 3);
};
turner.onMouseMove = function() {
    if (turnX == undefined) return;
    var across = self._xmouse - turnX, down = self._ymouse - turnY;
    turnX = self._xmouse;
    turnY = self._ymouse;
    if (across == 0 && down == 0) return;
    if (movingPuchi) Wd.request("don.puchi", across / PREVIEW_SIZE, down / PREVIEW_SIZE);
    else Wd.request("don.turn", across / 2, down / 2);
};
turner.onMouseUp = function() { turnX = undefined; };
Mouse.addListener(turner);

function redrawCards() {
    if (settingsShown()) showRows(Wd.get("don.itemCount"), Wd.get("don.cursor"), Wd.get("don.onTabs"));
    else showCards(Wd.get("don.itemCount"), Wd.get("don.cursor"), Wd.get("don.onTabs"), Wd.get("don.message"));
}

// The grid takes a drag anywhere on it (between the cards too), the scrollbar a drag of its own, the wheel a row a notch.
var barDrag = false, barThumbHeight = 40;
var gridPointer = {};
gridPointer.onMouseDown = function() {
    if (Wd.get("don.colours") == true || !self.grid._visible && !self.rows._visible) return;
    var x = self._xmouse, y = self._ymouse, height = listHeight();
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
        var rows = Math.ceil(Wd.get("don.itemCount") / perRow());
        var height = listHeight();
        var thumb = barThumbHeight;
        var share = (self._ymouse - self.barTrack._y - thumb / 2) / (height - thumb);
        var row = Math.round(Math.max(0, Math.min(1, share)) * (rows - viewRows()));
        if (!isNaN(row) && row != firstRow) {
            scrollTo(row, Wd.get("don.itemCount"));
            redrawCards();
        }
    } else if (dragY != undefined && Math.abs(_root._ymouse - dragY) > rowStep() / 2) {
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
