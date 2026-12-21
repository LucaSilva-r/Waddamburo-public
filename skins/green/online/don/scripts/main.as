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

self.hints.setSize(1280, 56);


// The shared buttons still supply the hit areas. Picture and Katsu Shop share the reward tags.
var sectionBars = [], categoryLabels = [];
var figures = [], lastBalance = undefined;
function showBalance() {
    var amount = Wd.get("don.medalCount");
    self.market.balance.text = Wd.get("don.currency");
    if (amount == lastBalance) return;
    lastBalance = amount;
    for (var old = 0; old < figures.length; old++) figures[old].removeMovieClip();
    figures = [];
    var step = Math.min(34, 138 / amount.length);
    for (var i = 0; i < amount.length; i++) {
        var digit = self.market.digits.attachMovie("medal" + amount.substr(i, 1), "d" + i, i);
        digit._xscale = digit._yscale = step * 2.4;
        digit._x = 171 + (i - amount.length / 2) * step - step * 0.1;
        digit._y = 29 - step * 0.72;
        figures.push(digit);
    }
}
var sectionClips = [];
for (var n = 0; n < 5; n++) {
    var sec = self.sections.attachMovie("parts:button", "n" + n, n);
    sec.slot = n;
    sec.onRelease = function() { Wd.request("don.press", "section", this.slot); };
    sectionBars.push(self.market.attachMovie("parts:pageBar", "sectionBar" + n, 30 + n));
    sectionClips.push(sec);
}
var saveBtn = self.actions.attachMovie("parts:button", "save", 0);
saveBtn.onRelease = function() { Wd.request("don.press", "save"); };

// One pointer owner for the whole modal. The shared dialog's button boxes are hidden here,
// so route by the painted rectangles even when the labels have no drawable quads.
var purchaseDialog = self.ask.attachMovie("parts:dialog", "question", 0);
purchaseDialog._visible = false;
var answerDown = -1;
function answerAtPointer() {
    var x = self._xmouse, y = self._ymouse;
    if (y < 390 || y >= 460) return -1;
    if (x >= 405 && x < 635) return 0;
    if (x >= 645 && x < 875) return 1;
    return -1;
}
self.promptArt.onPress = function() { answerDown = answerAtPointer(); };
self.promptArt.onRelease = function() {
    if (answerDown >= 0 && answerDown == answerAtPointer())
        Wd.request("don.press", "answer", answerDown);
    answerDown = -1;
};
self.promptArt.onReleaseOutside = function() { answerDown = -1; };

// The pose tab's rows: a label, then the value between a step down and up.
var rowClips = [];
for (var r = 0; r < SETTINGS; r++) {
    var row = self.rows.createEmptyMovieClip("r" + r, r);
    row.frame = row.attachMovie("poseRow", "frame", 0);
    row.label = row.attachMovie("parts:button", "label", 1);
    row.label.setSize(300, 46);
    row.label.slot = r;
    row.label.onRelease = function() { if (!dragged) Wd.request("don.press", "item", this.slot); };
    row.less = row.attachMovie("parts:button", "less", 2);
    row.less._x = 312;
    row.less.setSize(52, 46);
    row.less.setLabel("<");
    row.less.slot = r;
    row.less.onRelease = function() { if (!dragged) Wd.request("don.press", "less", this.slot); };
    row.value = row.attachMovie("parts:button", "value", 3);
    row.value._x = 372;
    row.value.setSize(300, 46);
    row.value.slot = r;
    row.value.onRelease = function() { if (!dragged) Wd.request("don.press", "item", this.slot); };
    row.more = row.attachMovie("parts:button", "more", 4);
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
    categoryLabels.push(self.market.attachMovie("parts:categoryTab", "categoryText" + t, 40 + t));
    tabClips.push(tab);
}

var picture = false, marketPage = false, tileClips = [], pulse = 0, edge = undefined;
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
    var tile = self.tiles.attachMovie("tile", "tile" + c, c);
    tile._x = card._x;
    tile._y = card._y;
    tileClips.push(tile);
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

// Presets use the row occupied by Save in Picture.
var presetClips = [];
for (var q = 0; q < 9; q++) {
    var pre = self.presets.attachMovie("parts:button", "q" + q, q);
    pre.frame = self.market.attachMovie("parts:bevel", "presetFrame" + q, 60 + q);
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
function viewRows() { return settingsShown() ? SETTING_VIEW : shifted() && marketPage ? 2 : ROWS; }
// Under the picture's save bar (the event's dates) the cards are shorter, three rows still fitting.
function shifted() { return Wd.get("don.message") == undefined && (Wd.get("don.section") <= 1 || Wd.get("don.shop") == true && Wd.get("don.event") != ""); }
// Keep the full icon box and add room around it. Priced tiles reserve their own footer.
function cardHeight() {
    if (Wd.get("don.section") == 4) return CARD_H;
    if (shifted()) return marketPage ? 174 : 126;
    return 144;
}
function cardGap() { return shifted() && !marketPage ? 8 : GAP; }
function rowStep() { return settingsShown() ? ROW_H : cardHeight() + cardGap(); }
function listHeight() { return viewRows() * rowStep() - (settingsShown() ? ROW_H - 46 : cardGap()); }
var laidHeight = CARD_H, laidWidth = CARD_W;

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
    var section = Wd.get("don.section");
    marketPage = section >= 2 && note == undefined;
    picture = section == 1 && note == undefined;
    COLUMNS = section == 4 ? 3 : 5;
    CARD_W = section == 4 ? 242 : 140;
    self.market._visible = true;
    self.market.balance._visible = self.market.digits._visible = marketPage;
    self.medal._visible = marketPage && section != 3;
    self.market.title.text = Wd.get("don.title");
    var focus = Wd.get("don.pageFocus");
    self.market.tone._visible = marketPage && Wd.get("don.goodKind") == "drum";
    self.market.record._visible = marketPage && Wd.get("don.goodKind") == "song";
    self.market.musicPanel._visible = self.market.record._visible || self.market.tone._visible;
    var subtitle = Wd.get("don.songInfo", 1) != "";
    self.market.info0._y = subtitle ? 383 : 363;
    self.market.info1._y = 343;
    for (var info = 0; info < 4; info++) {
        var line = self.market["info" + info];
        line._visible = self.market.record._visible;
        if (line._visible) line.text = Wd.get("don.songInfo", info);
    }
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
        sec.box._visible = false;
        var bar = sectionBars[n];
        bar._visible = true;
        bar._x = self.sections._x + sec._x;
        sec._y = n == focus ? -6 : 0;
        bar._y = self.sections._y + sec._y;
        bar.tag._xscale = sw / 72 * 100;
        bar._alpha = n == section || n == focus ? 100 : 90;
        Wd.tint(sec.label, n == section ? 0xffd535 : n == focus ? WHITE : 0xcac6bb);
    }
    saveBtn._visible = self.circle._visible = picture; // the circle TaikOnline shows the picture in
    var top = shifted() ? SAVE_ROOM : 0;
    showShop(Wd.get("don.shop") == true && note == undefined);
    self.grid._y = self.rows._y = self.slots._y = self.barTrack._y = 192 + top;
    if (!marketPage) self.grid._y = 244;
    self.palette._y = 266 + top;
    var presetFocus = Wd.get("don.presetFocus");
    var saveFocus = picture && Wd.get("don.saveFocus") == true;
    self.market.saveOn._visible = saveFocus;
    self.market.saveOff._visible = picture && !saveFocus;
    if (picture) {
        saveBtn.box._visible = false;
        saveBtn.setLabel(Wd.get("don.saveLabel"));
        saveBtn.setSize(756, 52);
        saveBtn._x = 472;
        saveBtn._y = 183;
        saveBtn.setColour(CREAM, saveFocus ? INK : WHITE);
        saveBtn.setFocus(false);
    }
    self.message.text = note == undefined ? "" : note;

    var part = Wd.get("don.part");
    // Reserve the padding and gaps first, then fit all seven labels at one scale.
    var tabCount = Wd.get("don.partCount");
    var tabScale = 1;
    if (tabCount > 0) {
        var labels = 0;
        for (var j = 0; j < tabCount; j++)
            labels += tabClips[j].setLabel(Wd.get("don.partName", j));
        tabScale = Math.min(1, (766 - tabCount * 32 + 6) / Math.max(1, labels));
    }
    var x = 0;
    for (var t = 0; t < tabClips.length; t++) {
        var tab = tabClips[t];
        var shown = t < Wd.get("don.partCount") && note == undefined;
        var category = categoryLabels[t];
        category._visible = shown;
        tab._visible = shown;
        if (!shown) continue;
        // Seven tabs (the picture's pose too) fit with less room round the words.
        var many = Wd.get("don.partCount") > 6;
        var width = tab.setLabel(Wd.get("don.partName", t)) * tabScale + 26;
        tab.label._xscale = tab.label._yscale = tabScale * 100;
        tab.setSize(width, 52);
        tab._x = x;
        x += width + (many ? 6 : 8);
        tab.setColour(t == part ? RED : CREAM, t == part ? WHITE : INK);
        tab.setFocus(false);
        tab.box._visible = tab.label._visible = false;
        category._x = self.tabs._x + tab._x + width / 2;
        category._y = self.tabs._y + (focus < 0 && presetFocus < 0 && !saveFocus && onTabs && t == part ? -6 : 0);
        category.caption.text = Wd.get("don.partName", t);
        category.caption._xscale = category.caption._yscale = tabScale * 100;
        category.marker._visible = t == part;
        category.marker._x = -(width - 10) / 2;
        category.marker._xscale = (width - 10) / 42 * 100;
    }

    var preset = presetFocus >= 0 ? presetFocus : Wd.get("don.preset");
    for (var q = 0; q < presetClips.length; q++) {
        var pre = presetClips[q];
        pre._visible = q < Wd.get("don.presetCount") && note == undefined;
        pre.frame._visible = pre._visible;
        if (!pre._visible) continue;
        var step = 756 / Wd.get("don.presetCount");
        pre._x = q * step;
        pre.setSize(step - 5, 52);
        pre.box._visible = false;
        pre.frame._x = self.presets._x + pre._x;
        pre._y = q == presetFocus ? -5 : 0;
        pre.frame._y = self.presets._y + pre._y;
        pre.frame.picked._xscale = pre.frame.idle._xscale = step - 5;
        pre.frame.picked._visible = q == preset;
        pre.frame.idle._visible = q != preset;
        pre.setColour(CREAM, q == preset ? INK : WHITE);
        pre.setFocus(false);
    }

    var colours = Wd.get("don.colours") == true && note == undefined;
    var settings = Wd.get("don.settings") == true && note == undefined;
    self.slots._visible = self.palette._visible = colours;
    for (var v = 0; v < slotClips.length; v++)
        if (slotClips[v].frame != undefined) slotClips[v].frame._visible = colours;
    self.rows._visible = settings;
    self.market.options._visible = colours;
    self.tiles._visible = !settings && !colours;
    self.tiles._y = self.grid._y;
    if (focus >= 0 || presetFocus >= 0 || saveFocus) onTabs = true;
    self.grid._visible = !colours && !settings;
    if (settings) {
        if (cursor < firstRow) scrollTo(cursor, count);
        if (cursor >= firstRow + SETTING_VIEW) scrollTo(cursor - SETTING_VIEW + 1, count);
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
            var labelWidth = row.label.setLabel(Wd.get("don.itemName", r));
            var valueWidth = row.value.setLabel(Wd.get("don.itemValue", r));
            row.label.label._xscale = row.label.label._yscale = Math.min(100, 28000 / Math.max(1, labelWidth));
            row.value.label._xscale = row.value.label._yscale = Math.min(100, 29000 / Math.max(1, valueWidth));
            var taken = on && locked;
            Wd.tint(row.frame.strip, on ? RED : 0xffefb7);
            Wd.tint(row.frame.setting, taken ? 0x572713 : on ? 0xffdf36 : WHITE);
            row.label.box._visible = row.less.box._visible = row.value.box._visible = row.more.box._visible = false;
            row.label.setColour(CREAM, on ? WHITE : INK);
            row.value.setColour(CREAM, taken ? 0xffdf36 : INK);
            row.less.setColour(CREAM, taken ? 0xffdf36 : RED);
            row.more.setColour(CREAM, taken ? 0xffdf36 : RED);
            row.label.setFocus(false);
            row.value.setFocus(false);
            row.less.setFocus(false);
            row.more.setFocus(false);
        }
        showBar(count);
}

// All shops act on the tile itself.
function showShop(shop) {
    var banner = shop && Wd.get("don.goodKind") == "banner";
    self.bannerName._visible = banner;
    if (banner) self.bannerName.text = Wd.get("don.detailName");
    self.preview._x = banner ? 92 : shop ? 51 : 46;
    self.preview._y = shop ? 155 : 130;
    self.preview._xscale = self.preview._yscale = banner ? 272 : shop ? 354 : 364;
    var titles = Wd.get("don.section") == 4;
    self.detailNote._visible = shop && (titles || Wd.get("don.section") == 3);
    self.detailNote._y = self.market.record._visible ? 489 : 505;
    self.market.info2._y = titles || Wd.get("don.section") == 3 ? 411 : 424;
    self.market.info3._y = titles || Wd.get("don.section") == 3 ? 450 : 467;
    self.market.banner._visible = shop && Wd.get("don.event") != "";
    self.detailName._visible = shop && !banner;
    var line = shop ? Wd.get("don.event") : "";
    self.eventLine._visible = line != "";
    self.eventLine.text = line;
    var asking = Wd.get("don.asking") == true;
    purchaseDialog._visible = asking;
    self.promptArt._visible = asking;
    if (asking) {
        purchaseDialog.setText(Wd.get("don.askTitle"), Wd.get("don.askBody"));
        purchaseDialog.setChoices(Wd.get("don.askYes"), Wd.get("don.askNo"));
        var yes = Wd.get("don.askAnswer") == 0;
        dragY = turnX = undefined;
        barDrag = false;
        self.promptArt.answerMark._visible = Wd.get("don.answerFocus");
        self.promptArt.answerMark._x = yes ? 436 : 676;
        purchaseDialog.veil._visible = purchaseDialog.back._visible = false;
        purchaseDialog.tab._visible = purchaseDialog.tabRim._visible = false;
        purchaseDialog.yes.box._visible = purchaseDialog.no.box._visible = false;
        purchaseDialog.body._visible = false;
        self.promptArt.questionBody.text = Wd.get("don.askBody");
        purchaseDialog.title._y = 265;
        purchaseDialog.yes.setSize(230, 70);
        purchaseDialog.no.setSize(230, 70);
        purchaseDialog.yes._x = 405;
        purchaseDialog.no._x = 645;
        purchaseDialog.yes._y = purchaseDialog.no._y = 390;
        var choiceScale = Math.min(100, 19800 / Math.max(1, Math.max(purchaseDialog.yes.label.textWidth, purchaseDialog.no.label.textWidth)));
        purchaseDialog.yes.label._xscale = purchaseDialog.yes.label._yscale = choiceScale;
        purchaseDialog.no.label._xscale = purchaseDialog.no.label._yscale = choiceScale;
        Wd.tint(purchaseDialog.yes.label, yes ? INK : WHITE);
        Wd.tint(purchaseDialog.no.label, yes ? WHITE : INK);
        self.promptArt.yespicked._visible = self.promptArt.noidle._visible = yes;
        self.promptArt.nopicked._visible = self.promptArt.yesidle._visible = !yes;
    }
    if (!shop) {
        self.detailName._visible = Wd.get("don.message") == undefined && !Wd.get("don.colours") && !Wd.get("don.settings") && Wd.get("don.itemCount") > 0;
        self.detailName._y = 509;
        self.detailName.text = Wd.get("don.itemName", Wd.get("don.cursor"));
        return;
    }
    self.detailName._y = self.market.record._visible ? 310 : self.market.tone._visible ? 395 : self.detailNote._visible ? 472 : 505;
    self.detailName.text = Wd.get("don.detailName");
    self.detailNote.text = Wd.get("don.detailNote");
    showBalance();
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
        b.box._visible = false;
        if (b.frame == undefined) b.frame = self.market.attachMovie("parts:bevel", "slotFrame" + s, 50 + s);
        b.frame._visible = true;
        b.frame._x = self.slots._x + x;
        b.frame._y = self.slots._y;
        b.frame._alpha = onSlots && s != slot ? 75 : 100;
        b.frame.picked._xscale = b.frame.idle._xscale = width;
        b.frame.picked._visible = s == slot;
        b.frame.idle._visible = s != slot;
        Wd.tint(b.label, s == slot ? INK : WHITE);
        b.setFocus(false);
        x += width + 10;
    }
    for (var w = 0; w < swatchClips.length; w++) {
        var sw = swatchClips[w];
        sw._visible = w < count;
        if (!sw._visible) continue;
        Wd.tint(sw.fill, hex(Wd.get("don.itemColour", w)));
        // An ink outline on each; the slot's colour now: ringed again, with a white gap.
        var here = !onTabs && !onSlots && w == cursor;
        sw.focus._visible = here;
        sw.worn._visible = sw.gap._visible = here || Wd.get("don.itemState", w) == "worn";
        Wd.tint(sw.worn, here ? RED : INK);
        Wd.tint(sw.gap, WHITE);
    }
}

// The scrollbar at the grid's right: shown when the part has more rows than show.
function showBar(count) {
    var rows = Math.ceil(count / perRow()), view = viewRows();
    var shown = rows > view;
    if (!settingsShown()) self.barTrack._y = self.grid._y;
    self.barTrack._visible = self.barThumb._visible = shown;
    if (!shown) return;
    var height = listHeight();
    self.barTrack._yscale = height / 40 * 100;
    var thumb = barThumbHeight = Math.max(40, height * view / rows);
    self.barThumb._yscale = thumb / 40 * 100;
    self.barThumb._y = self.barTrack._y + (height - thumb) * firstRow / (rows - view);
}

function showCards(count, cursor, onTabs, note) {
    edge = undefined;
    var first = firstRow * COLUMNS;
    if (cardHeight() != laidHeight || laidWidth != CARD_W) {
        laidWidth = CARD_W;
        laidHeight = cardHeight();
        for (var k = 0; k < cardClips.length; k++) {
            cardClips[k]._x = tileClips[k]._x = (k % COLUMNS) * (CARD_W + GAP);
            tileClips[k].gold._xscale = tileClips[k].mint._xscale = tileClips[k].silver._xscale = CARD_W;
            tileClips[k].edge._xscale = CARD_W + 8;
            cardClips[k]._y = Math.floor(k / COLUMNS) * (laidHeight + cardGap());
            cardClips[k].setSize(CARD_W, laidHeight);
        }
    }
    for (var c = 0; c < cardClips.length; c++) {
        var card = cardClips[c];
        var index = first + c;
        card._visible = note == undefined && index < count && c < viewRows() * COLUMNS;
        var tile = tileClips[c];
        tile._visible = card._visible;
        if (!card._visible) continue;
        var state = Wd.get("don.itemState", index);
        var textItem = Wd.get("don.section") == 4;
        var banner = textItem && Wd.get("don.goodKind") == "banner";
        tile.bannerText._visible = banner;
        if (banner) tile.bannerText.text = Wd.get("don.itemName", index);
        card.setItem(textItem && !banner ? Wd.get("don.itemName", index) : "");
        // A shop's price or Owned: yellow to buy, grey too dear, blue owned.
        var tag = Wd.get("don.shop") == true ? Wd.get("don.itemTag", index) : "";
        if (tag == undefined) tag = "";
        card.setTag(tag, state == "owned" ? KA : state == "dear" ? 0xdddddd : 0xffe680, state == "owned" ? WHITE : INK);
        card.setLocked(state == "locked");
        var on = !onTabs && index == cursor;
        card.back._visible = card.well._visible = false;
        var side = 96;
        card.art._x = (CARD_W - side) / 2;
        card.art._y = (laidHeight - side - (tag == "" ? 0 : 32)) / 2;
        card.art._xscale = card.art._yscale = side;
        if (textItem && !banner) {
            card.name._y = laidHeight / 2 - (tag == "" ? 0 : 12);
            card.name._width = 180;
            card.name._xscale = card.name._yscale = 120;
        }
        tile._y = card._y;
        tile.gold._yscale = tile.mint._yscale = tile.silver._yscale = laidHeight;
        tile.edge._yscale = laidHeight + 8;
        tile.music._y = tile.tone._y = (laidHeight - 94 - (tag == "" ? 0 : 32)) / 2;
        tile.music._visible = marketPage && Wd.get("don.goodKind") == "song";
        tile.tone._visible = marketPage && Wd.get("don.goodKind") == "drum";
        tile.gold._visible = state == "sale" || state == "info" || !marketPage && state == "owned";
        tile.mint._visible = state == "worn" || marketPage && state == "owned";
        tile.silver._visible = state == "locked" || state == "dear";
        tile.edge._visible = on;
        if (on) edge = tile.edge;
        card.setFocus(false);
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
    if (Wd.get("don.asking")) return;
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
    var tabs = Wd.get("don.presetFocus") >= 0 || Wd.get("don.pageFocus") >= 0 || Wd.get("don.onTabs") || picture && Wd.get("don.saveFocus");
    if (settingsShown()) showRows(Wd.get("don.itemCount"), Wd.get("don.cursor"), tabs);
    else showCards(Wd.get("don.itemCount"), Wd.get("don.cursor"), tabs, Wd.get("don.message"));
}

// The grid takes a drag anywhere on it (between the cards too), the scrollbar a drag of its own, the wheel a row a notch.
var barDrag = false, barThumbHeight = 40;
var gridPointer = {};
gridPointer.onMouseDown = function() {
    if (Wd.get("don.asking")) return;
    if (Wd.get("don.colours") == true || !self.grid._visible && !self.rows._visible) return;
    var x = self._xmouse, y = self._ymouse, height = listHeight();
    if (y < self.grid._y || y > self.grid._y + height || x < self.grid._x || x > self.barTrack._x + 16) return;
    dragged = false;
    if (x >= self.barTrack._x - 10 && self.barTrack._visible) barDrag = true;
    else dragY = _root._ymouse;
};
gridPointer.onMouseUp = function() { dragY = undefined; barDrag = false; };
gridPointer.onMouseWheel = function(delta) {
    if (Wd.get("don.asking")) return;
    if (Wd.get("don.colours") == true || delta == 0) return;
    scrollTo(firstRow + (delta > 0 ? -1 : 1), Wd.get("don.itemCount"));
    redrawCards();
};
Mouse.addListener(gridPointer);

this.onEnterFrame = function() {
    if (edge != undefined) {
        pulse = (pulse + 1) % 48;
        edge._alpha = 100 - Math.abs(pulse - 24);
    }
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
