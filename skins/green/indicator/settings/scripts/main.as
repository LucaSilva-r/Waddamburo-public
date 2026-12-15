// The settings in Green's look: the page the engine has up (scope menu), drawn. Sidebar layout: the sections (group.*)
// as a rail at the left, the cursor's section's rows at the right under its title; pages layout: the page's rows
// alone. The rows scroll to keep the cursor in view; only the rows on screen are made. A centred page (the pause menu,
// a question) is a card in the middle: its title on a tab, its message, its choices as buttons. Each new page.revision
// is drawn, then answered with page.drawn.

var self = this;
var board = self.board;
var ROW = 52, ROWH = 46, HEAD = 44, RW = 804, BOTTOM = 612;
var INK = 0x1a1a1a, WHITE = 0xffffff, BROWN = 0x6b5a3a, RED = 0xef3d2b, BLUE = 0x4cb6c6, ORANGE = 0xe2600b;
var drawn = -1, drawnScale = 1;
var made = 0;

Wd.tint(self.veil, 0x000000);
self.veil._alpha = 55;

function attach(holder, id, x, y) {
    var clip = holder.attachMovie(id, "c" + made, made);
    made++;
    clip._x = x;
    clip._y = y;
    return clip;
}

function clearAll() {
    var holders = [board.page, board.groups, self.ask];
    for (var i = 0; i < made; i++)
        for (var h = 0; h < holders.length; h++)
            if (holders[h]["c" + i] != undefined) holders[h]["c" + i].removeMovieClip();
    made = 0;
}

// The interface size (ui.scale, 1 when the engine has none).
function scale() {
    var s = Wd.get("ui.scale");
    return s > 1 ? s : 1;
}

// The pointer: a click or tap presses a row, a section goes to its first row. An option's ‹ › discs, shown under the
// pointer and while it is being changed, step its value down or up.
var hovered = undefined; // the row under the pointer: a redraw makes its clip again, still hovered
function pressable(clip, i, stepper) {
    clip.onRelease = function() {
        if (dragged) return; // the end of a drag, not a tap
        if (!stepper) {
            Wd.request("item.press", i);
            return;
        }
        var x = this._xmouse;
        var k = scale();
        var shown = this.less._visible;
        Wd.request("item.press", i, !shown ? 0 : x > RW - 44 * k ? 1 : Math.abs(x - this.less._x) < 24 * k ? -1 : 0);
    };
    if (!stepper) return;
    clip.onRollOver = function() {
        hovered = i;
        steppers(clip, true);
    };
    clip.onRollOut = function() {
        if (hovered == i) hovered = undefined;
        steppers(clip, clip.editing);
    };
}

function steppers(clip, on) {
    clip.less._visible = clip.lessDot._visible = clip.more._visible = clip.moreDot._visible = on;
    // The value moves in for the › disc while they show.
    var k = scale();
    clip.value._x = on ? RW - 46 * k : RW - 18;
    clip.less._x = clip.lessDot._x = clip.value._x - (clip.value.textWidth + 22) * k;
}

function row(x, y, i, selected, editing, n) {
    var kind = Wd.get("item.kind", i);
    var k = scale();
    if (kind == "header") {
        var header = attach(board.page, "head", x, y);
        header.label.text = Wd.get("item.label", i);
        header.label._y = 30 * k;
        return;
    }
    var clip = attach(board.page, "row", x, y);
    var on = i == selected;
    clip.line._yscale = clip.tick._yscale = ROWH * k / 52 * 100;
    clip.hit._yscale = ROWH * k / 4 * 100;
    clip.label._y = clip.value._y = clip.less._y = clip.more._y = clip.lessDot._y = clip.moreDot._y = ROWH * k / 2;
    clip.tick._visible = on;
    clip.line._visible = !on;
    Wd.tint(clip.line, n % 2 == 0 ? 0xfffaf0 : 0xfdeccb);
    // The whole row takes the pointer, not only its words.
    clip.hit._visible = false;
    clip.hitArea = clip.hit;
    clip.label.text = Wd.get("item.label", i);
    Wd.tint(clip.label, Wd.get("item.alert", i) == true ? RED : kind == "info" ? BROWN : INK);
    if (kind != "info") pressable(clip, i, kind == "option");
    var value = Wd.get("item.value", i);
    if (value == undefined) value = kind == "command" ? "›" : "";
    clip.value.text = value;
    Wd.tint(clip.value, editing && on || Wd.get("item.changed", i) == true ? ORANGE : kind == "command" ? BROWN : INK);
    clip.less.text = "‹";
    clip.more.text = "›";
    clip.editing = kind == "option" && on && editing;
    steppers(clip, clip.editing || kind == "option" && hovered == i);
}

// A centred page: a card with the title on a tab, the message, then the choices (side by side when two) and the
// cursor's hint.
function drawAsk(count, selected) {
    var message = Wd.get("page.message");
    var side = count == 2;
    var card = attach(self.ask, "askCard", 0, 0);
    var text;
    var body = 0;
    if (message != undefined) {
        text = attach(self.ask, "askText", 0, 0);
        text.label.text = message;
        body = text.label.textHeight + 20;
    }
    var hint = selected >= 0 ? Wd.get("item.hint", selected) : undefined;
    var h = 56 + body + (side ? 64 : count * 64) + (hint == undefined || hint == "" ? 16 : 44);
    var top = -h / 2;
    card._y = top;
    card.box._yscale = (h + 4) / 52 * 100;
    card.label.text = Wd.get("page.title");
    var w = card.label.textWidth + 80;
    card.tab._xscale = card.tabRim._xscale = w / 48 * 100;
    card.tab._x = card.tabRim._x = -w / 2;
    card.tab._y = card.tabRim._y = -30;
    card.label._x = -card.label.textWidth / 2;
    var y = top + 56 + body + 32;
    // Centre the message between the bottom of the title tab and the first button's outer ring.
    if (text != undefined) text._y = (top + 28 + y - 30) / 2;
    for (var i = 0; i < count; i++) {
        var choice = attach(self.ask, "choice", side ? (i == 0 ? -128 : 128) : 0, side ? y : y + i * 64);
        var on = i == selected;
        choice.label.text = Wd.get("item.label", i);
        if (side) {
            // Narrow the button including its hit area. Keep the letters proportional within the padded width.
            choice._xscale = 70;
            var size = choice.label.textWidth > 210 ? 210 / choice.label.textWidth : 1;
            choice.label._xscale = size * 100 / 0.7;
            choice.label._yscale = size * 100;
        }
        choice.label._y = 2;
        choice.on._visible = choice.rim._visible = choice.tick._visible = on;
        choice.off._visible = !on;
        Wd.tint(choice.on, RED);
        Wd.tint(choice.label, on ? WHITE : INK);
        choice.hit._visible = false;
        choice.hitArea = choice.hit;
        pressable(choice, i, false);
    }
    y += (side ? 1 : count) * 64 - 18;
    attach(self.ask, "askNote", 0, y).label.text = hint == undefined ? "" : hint;
}

// A section: the cursor goes to its first row the cursor can take (past headers and text-only rows).
function sectionTap(at) {
    return function() {
        var count = Wd.get("item.count");
        while (at < count - 1 && (Wd.get("item.kind", at) == "header" || Wd.get("item.kind", at) == "info")) at++;
        Wd.request("item.point", at);
    };
}

function showLegend(text) {
    self.legend.text = text;
    var w = self.legend.textWidth + 40;
    self.legendBox._x = 640 - w / 2;
    self.legendBox._xscale = w / 40 * 100;
    self.legend._x = self.legendBox._x + 20;
}

function draw() {
    clearAll();
    var depth = Wd.get("page.depth");
    var shown = depth > 0;
    self._visible = shown;
    if (!shown) return;
    var count = Wd.get("item.count");
    var selected = Wd.get("item.selected");
    var editing = Wd.get("item.editing") == true;
    var groups = Wd.get("group.count");
    var sidebar = groups > 0;
    var centred = Wd.get("page.centred") == true;
    board._visible = !centred;
    showLegend(centred ? "Rims: move  ·  Centre: pick  ·  Esc: back"
        : editing ? "Rims: change  ·  Centre: set  ·  Esc: back"
        : "Rims: move  ·  Centre: change  ·  Esc: back" + (sidebar ? "  ·  Left / Right: sections" : ""));
    if (centred) {
        drawAsk(count, selected);
        return;
    }
    var k = scale();
    // Close (a touch screen has no Escape): back a page, or out of the menu at its first.
    board.close.label.text = depth > 1 ? "Back" : "Close";
    board.closeTick._visible = false;
    board.heading.text = Wd.get("page.title");
    board.tabBox._xscale = board.tabBoxRim._xscale = (board.heading.textWidth + 68) / 48 * 100;
    // The sections: the cursor's in blue; its rows are the ones from its first to the next section's.
    var current = -1;
    for (var g = 0; g < groups; g++)
        if (Wd.get("group.item", g) <= selected) current = g;
    for (var r = 0; r < groups; r++) {
        // Further apart as the interface grows, as far as every section stays on the board.
        var item = attach(board.groups, "section", 0, r * Math.min(56 * k, 500 / groups));
        var on = r == current;
        item.fill._yscale = item.rim._yscale = Math.min(48 * k, 500 / groups - 6) / 52 * 100;
        item.label._y = Math.min(24 * k, (500 / groups - 6) / 2);
        item.fill._visible = item.rim._visible = on;
        Wd.tint(item.fill, BLUE);
        item.label.text = Wd.get("group.label", r);
        Wd.tint(item.label, on ? WHITE : INK);
        item.hit._visible = false;
        item.hitArea = item.hit;
        item.onRelease = sectionTap(Wd.get("group.item", r));
    }
    var first = 0, last = count;
    var title = Wd.get("page.title");
    if (current >= 0) {
        first = Wd.get("group.item", current);
        if (current + 1 < groups) last = Wd.get("group.item", current + 1);
        title = Wd.get("group.label", current);
        if (Wd.get("item.kind", first) == "header") first++;
    }
    var x = sidebar ? 400 : 238;
    board.title._x = x;
    board.title.text = sidebar ? title : "";
    board.pos.text = current >= 0 ? (current + 1) + " / " + groups : "";
    var top = sidebar ? 136 + 30 * k : 120;
    // The rows: each one's place, then the window around the cursor.
    var at = [];
    var y = 0, cursorAt = 0;
    for (var i = first; i < last; i++) {
        at.push(y);
        if (i == selected) cursorAt = y;
        y += (Wd.get("item.kind", i) == "header" ? HEAD : ROW) * k;
    }
    var window = BOTTOM - top;
    var scroll = Math.max(0, Math.min(cursorAt + ROW * k / 2 - window / 2, y - window));
    for (var j = 0; j < at.length; j++)
        if (at[j] >= scroll - 4) {
            scroll = Math.min(at[j], cursorAt);
            break;
        }
    rowsFirst = first;
    rowsLast = last;
    rowsLeft = x - 20;
    rowStep = ROW * k;
    var bottom = top;
    var shownRows = 0;
    for (var n = first; n < last; n++) {
        var rowAt = top + at[n - first] - scroll;
        if (rowAt < top - 4 || rowAt + ROWH * k > BOTTOM + 4) continue;
        row(x, rowAt, n, selected, editing, shownRows++);
        bottom = rowAt + ROW * k;
    }
    // The cursor's hint under the rows.
    var hint = selected >= 0 ? Wd.get("item.hint", selected) : undefined;
    attach(board.page, "hintLine", x + 6, bottom + 2).label.text = hint == undefined ? "" : hint;
}

// Dragging the rows (a touch screen has no wheel): the cursor moves a row per row height, the rows with it; let go
// moving, it runs on and slows (a fling). Headers and text-only rows are skipped, as the rims skip them.
var rowsFirst = 0, rowsLast = 0, rowsLeft = 0, rowStep = ROW;
var drag = undefined, dragged = false, fling = 0, flingAt = 0;

function stepCursor(n) {
    var at = Wd.get("item.selected");
    for (; n != 0; n += n > 0 ? -1 : 1) {
        var next = at;
        do next += n > 0 ? 1 : -1;
        while (next >= rowsFirst && next < rowsLast && (Wd.get("item.kind", next) == "header" || Wd.get("item.kind", next) == "info"));
        if (next < rowsFirst || next >= rowsLast) break;
        at = next;
    }
    if (at != Wd.get("item.selected")) Wd.request("item.point", at);
}

var dragger = new Object();
dragger.onMouseDown = function() {
    fling = 0;
    dragged = false;
    var page = board.page;
    drag = self._visible && Wd.get("page.centred") != true && page._xmouse > rowsLeft && !(Wd.get("item.editing") == true)
        ? {at: page._ymouse, last: page._ymouse, v: 0} : undefined;
};
dragger.onMouseMove = function() {
    if (drag == undefined) return;
    var y = board.page._ymouse;
    drag.v = drag.v * 0.5 + (y - drag.last) * 0.5;
    drag.last = y;
    if (!dragged && Math.abs(y - drag.at) < 12) return;
    dragged = true;
    var n = (drag.at - y) / rowStep; // the finger up: the rows up, the cursor down
    n = n > 0 ? Math.floor(n) : Math.ceil(n);
    drag.at -= n * rowStep;
    stepCursor(n);
};
dragger.onMouseUp = function() {
    if (drag != undefined && dragged && Math.abs(drag.v) > 4) {
        fling = -drag.v;
        flingAt = 0;
    }
    drag = undefined;
};
Mouse.addListener(dragger);

function flingTick() {
    if (fling == 0) return;
    flingAt += fling;
    var n = flingAt / rowStep;
    n = n > 0 ? Math.floor(n) : Math.ceil(n);
    flingAt -= n * rowStep;
    stepCursor(n);
    fling *= 0.9;
    if (Math.abs(fling) < 1.5 || !self._visible) fling = 0;
}

board.close.onRelease = function() { Wd.request("app.back"); };
board.box.onRelease = function() {};

var asked;
this.onEnterFrame = function() {
    flingTick();
    var wanted = Wd.setting("settingsLayout") == "pages" ? "pages" : "sidebar";
    if (wanted != asked) {
        asked = wanted;
        Wd.request("page.useLayout", wanted);
    }
    var revision = Wd.get("page.revision");
    if (revision != drawn || scale() != drawnScale) {
        drawnScale = scale();
        draw();
        drawn = revision;
        Wd.request("page.drawn", revision);
    }
};

stop();
