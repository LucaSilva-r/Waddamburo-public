// The settings in the TaikOnline screen's look, from the shared parts: the page the engine has up (scope menu), drawn.
// Sidebar layout: the sections (group.*) as bars on the yellow board at the left, the cursor's section's rows at the
// right under its name; pages layout: the page's rows alone. The rows scroll to keep the cursor in view; only the rows
// on screen are made. A centred page (the pause menu, a question) is the shop's question box over the darkened game,
// its choices as bars. Each new page.revision is drawn, then answered with page.drawn.

var self = this;
var board = self.board;
var ROW = 66, ROWH = 58, HEAD = 40, TOP = 172, BOTTOM = 638;
var drawn = -1, drawnScale = 1;
var made = 0;

Wd.tint(self.veil, 0x000000);
self.veil._alpha = 55;
// The round button at the top right (the engine draws it): back a page, or out of the menu at its first.
board.back.onRelease = function() { Wd.request("app.back"); };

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

// The pointer: a click or tap presses a row, on an option's ‹ or › steps its value; a section goes to its first row.
function pressable(clip, i, stepper) {
    clip.onRelease = function() {
        if (dragged) return; // the end of a drag, not a tap
        if (stepper) Wd.request("item.press", i, this.stepAt(this._xmouse));
        else Wd.request("item.press", i);
    };
}

function row(x, y, width, i, selected, editing) {
    var kind = Wd.get("item.kind", i);
    var k = scale();
    if (kind == "header") {
        attach(board.page, "head", x, y + 22 * k).label.text = Wd.get("item.label", i);
        return;
    }
    var clip = attach(board.page, "parts:valueRow", x, y);
    var on = i == selected;
    clip.setSize(width, ROWH * k, k);
    clip.setRow(kind, Wd.get("item.label", i), Wd.get("item.value", i));
    clip.setState(on, on && editing, Wd.get("item.changed", i) == true, Wd.get("item.alert", i) == true);
    if (kind != "info") pressable(clip, i, kind == "option");
}

// A centred page: the question box with its title, the message, then the choices (side by side when two) and the
// cursor's hint.
function drawAsk(rows, selected) {
    var message = Wd.get("page.message");
    // Rows that only say something join the message; the others are the choices.
    var choices = [];
    for (var j = 0; j < rows; j++) {
        if (Wd.get("item.kind", j) != "info") {
            choices.push(j);
            continue;
        }
        var value = Wd.get("item.value", j);
        var line = Wd.get("item.label", j) + (value == undefined ? "" : "  " + value);
        message = message == undefined ? line : message + "\n" + line;
    }
    var count = choices.length;
    var side = count == 2;
    var box = attach(self.ask, "askBox", 0, 0);
    box.title.text = Wd.get("page.title");
    var text, body = 0;
    if (message != undefined) {
        text = attach(self.ask, "askText", 0, 0);
        text.label.text = message;
        body = text.label.textHeight + 24;
    }
    var hint = selected >= 0 ? Wd.get("item.hint", selected) : undefined;
    var noted = hint != undefined && hint != "";
    // Many choices (a song's pause menu) sit closer together so the box stays on the stage.
    var step = side ? 74 : Math.min(66, (520 - body) / Math.max(1, count));
    var bar = side ? 64 : step - 8;
    var h = 84 + body + (side ? step : count * step) + (noted ? 48 : 22);
    var top = -h / 2;
    box.box._y = top;
    box.box._yscale = h / 240 * 100;
    box.title._y = top + 48;
    var y = top + 84 + body;
    // The message in the middle between the title and the first bar.
    if (text != undefined) text._y = (top + 72 + y) / 2;
    for (var i = 0; i < count; i++) {
        var width = side ? 230 : 400;
        var choice = attach(self.ask, "parts:bevel", side ? (i == 0 ? -240 : 10) : -width / 2, side ? y : y + i * step);
        choice.setSize(width, bar);
        choice.setLabel(Wd.get("item.label", choices[i]));
        choice.setPicked(choices[i] == selected);
        pressable(choice, choices[i], false);
    }
    if (noted) attach(self.ask, "askNote", 0, top + h - 34).label.text = hint;
}

// A section: the cursor goes to its first row the cursor can take (past headers and text-only rows).
function sectionTap(at) {
    return function() {
        var count = Wd.get("item.count");
        while (at < count - 1 && (Wd.get("item.kind", at) == "header" || Wd.get("item.kind", at) == "info")) at++;
        Wd.request("item.point", at);
    };
}

function draw() {
    clearAll();
    self._visible = Wd.get("page.depth") > 0;
    if (!self._visible) return;
    var count = Wd.get("item.count");
    var selected = Wd.get("item.selected");
    var editing = Wd.get("item.editing") == true;
    var groups = Wd.get("group.count");
    var sidebar = groups > 0;
    var centred = Wd.get("page.centred") == true;
    board._visible = !centred;
    if (centred) {
        drawAsk(count, selected);
        return;
    }
    var k = scale();
    board.heading.text = Wd.get("page.title");
    board.rail._visible = sidebar;
    // The sections: the cursor's in yellow; its rows are the ones from its first to the next section's.
    var current = -1;
    for (var g = 0; g < groups; g++)
        if (Wd.get("group.item", g) <= selected) current = g;
    for (var r = 0; r < groups; r++) {
        // They fill the board, down to a height that still looks like a bar. A kit with a broad-edged board and no clear
        // pixels round its bars asks for room between them (bevel.gap).
        var item = attach(board.groups, "parts:bevel", 0, 0);
        var gap = item.gap == undefined ? -2 : item.gap(); // Green's art has 3 clear pixels all round
        if (r == 0 && gap > 0) {
            board.rail._y = 80;
            board.rail._yscale = 640 / 140 * 100;
            board.groups._y = 118;
        }
        var step = Math.min(76 * k, (gap > 0 ? 574 : 582) / groups);
        item._y = r * step;
        item.setSize(348, step - gap);
        item.setLabel(Wd.get("group.label", r));
        item.setPicked(r == current);
        item.onRelease = sectionTap(Wd.get("group.item", r));
    }
    var first = 0, last = count;
    var x = sidebar ? 472 : 190, width = sidebar ? 756 : 900;
    var top = TOP;
    if (current >= 0) {
        first = Wd.get("group.item", current);
        if (current + 1 < groups) last = Wd.get("group.item", current + 1);
        if (Wd.get("item.kind", first) == "header") first++;
        var name = attach(board.page, "parts:categoryTab", 0, 104);
        name._x = x + name.setCategory(Wd.get("group.label", current), true) / 2;
    } else top = 120;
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
    for (var n = first; n < last; n++) {
        var rowAt = top + at[n - first] - scroll;
        if (rowAt < top - 4 || rowAt + ROWH * k > BOTTOM + 4) continue;
        row(x, rowAt, width, n, selected, editing);
    }
    // The scrollbar, when the rows don't all fit.
    board.barTrack._visible = board.barThumb._visible = y - (ROW - ROWH) * k > window + 4;
    if (board.barTrack._visible) {
        board.barTrack._x = board.barThumb._x = x + width + 10;
        board.barTrack._y = top;
        board.barTrack._yscale = window / 40 * 100;
        var thumb = Math.max(40, window * window / y);
        board.barThumb._yscale = thumb / 40 * 100;
        board.barThumb._y = top + (window - thumb) * Math.min(1, scroll / (y - window));
        barTop = top;
        barHeight = window;
    }
    // The cursor's hint in its own field under the rows.
    var hint = selected >= 0 ? Wd.get("item.hint", selected) : undefined;
    board.hintBox._visible = board.hint._visible = hint != undefined && hint != "";
    board.hint.text = hint == undefined ? "" : hint;
    board.hintBox._x = x + width / 2 - 382;
    board.hint._x = x + width / 2;
}

// Dragging the rows (a touch screen has no wheel): the cursor moves a row per row height, the rows with it; let go
// moving, it runs on and slows (a fling). Headers and text-only rows are skipped, as the rims skip them.
var rowsFirst = 0, rowsLast = 0, rowsLeft = 0, rowStep = ROW;
var barTop = 0, barHeight = 1, barDrag = false;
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

// The scrollbar: the cursor goes to the row as far down the section as the pointer is down the bar.
function barTo() {
    var share = Math.max(0, Math.min(1, (board._ymouse - barTop) / barHeight));
    var at = Wd.get("item.selected");
    stepCursor(rowsFirst + Math.round(share * (rowsLast - 1 - rowsFirst)) - at);
}

var dragger = new Object();
dragger.onMouseDown = function() {
    fling = 0;
    dragged = false;
    var page = board.page;
    barDrag = self._visible && board._visible && board.barTrack._visible && !(Wd.get("item.editing") == true)
        && Math.abs(board._xmouse - board.barTrack._x - 6) < 16 && board._ymouse >= barTop && board._ymouse <= barTop + barHeight;
    if (barDrag) {
        drag = undefined;
        barTo();
        return;
    }
    drag = self._visible && Wd.get("page.centred") != true && page._xmouse > rowsLeft && !(Wd.get("item.editing") == true)
        ? {at: page._ymouse, last: page._ymouse, v: 0} : undefined;
};
dragger.onMouseMove = function() {
    if (barDrag) {
        barTo();
        return;
    }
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
    barDrag = false;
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

var asked = false;
this.onEnterFrame = function() {
    flingTick();
    if (!asked) {
        asked = true;
        Wd.request("page.useLayout", "sidebar");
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
