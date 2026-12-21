// The notices in the TaikOnline screen's look: what the engine says shows (scope notices), drawn. Toasts and tasks stack
// down from under the round buttons; the panel lists every task, then every notice, newest first, scrolled to keep the
// cursor in view (the wheel scrolls too). Tiles grow with their text (textHeight). Each new inbox.revision is drawn, then
// answered with inbox.drawn (the engine's sign that this movie works).

var self = this;
var WIDTH = 388, TASK = 76, CLEAR = 48, GAP = 10, TOP = 100, BOTTOM = 648;
var YELLOW = 0xffd21a, RED = 0xef3d2b;
var SEVERITY = {info: 0x3099dc, warning: 0xff8a00, critical: RED};
var drawn = -1;
Wd.tint(self.dim, 0x000000);
self.dim._alpha = 60;
var cards = 0;         // clips attached to the holders
var busy = [];         // fills of the tasks that can't say how far they are (a block sweeps), and their widths
var toastClips = [];   // toast i's clip, faded each frame
var first = 0, last = 0; // the panel's first notice in view, and the furthest it can scroll to
var pointed = undefined; // the cursor's notice last drawn: only its moves scroll to it

function clearAll() {
    for (var i = 0; i < cards; i++) {
        if (self.toasts["c" + i] != undefined) self.toasts["c" + i].removeMovieClip();
        if (self.list["c" + i] != undefined) self.list["c" + i].removeMovieClip();
    }
    cards = 0;
    busy = [];
    toastClips = [];
}

function attach(holder, id, y) {
    var clip = holder.attachMovie(id, "c" + cards, cards);
    cards++;
    clip._y = y;
    return clip;
}

function pressable(clip, what) {
    clip.hitArea = clip.hit;
    clip.onRelease = function() { Wd.request("inbox.press", what); };
}

// A task: its title over a gauge, red when it failed. Among the toasts a press opens the panel.
function task(holder, open, i, y) {
    var clip = attach(holder, "task", y);
    if (!open) pressable(clip, "open");
    clip.title.text = Wd.get("task.title", i);
    var width = 348;
    var state = Wd.get("task.state", i);
    var progress = Wd.get("task.progress", i);
    Wd.tint(clip.fill, state == "failed" ? RED : YELLOW);
    if (progress == undefined && state == "running") busy.push({fill: clip.fill, width: width, x: clip.fill._x});
    else clip.fill._xscale = (progress == undefined ? 1 : progress) * width / 40 * 100;
    return y + TASK + GAP;
}

// A notice or a toast (list: inbox or toast): the severity disc ("i" for news, "!" for a warning or worse), who and when,
// the message. The tile's height is left in clip.height.
function notice(holder, list, i, y) {
    var clip = attach(holder, "notice", y);
    clip.from.text = Wd.get(list + ".from", i);
    clip.message.text = Wd.get(list + ".text", i);
    var kind = Wd.get(list + ".severity", i);
    var colour = SEVERITY[kind];
    Wd.tint(clip.dot, colour == undefined ? SEVERITY.info : colour);
    clip.glyph.text = kind == "info" || kind == undefined ? "i" : "!";
    var h = Math.max(78, 36 + clip.message.textHeight + 16);
    clip.box._yscale = h;
    clip.edge._yscale = h + 8;
    clip.edge._visible = false;
    clip.hit._yscale = h / 4 * 100;
    clip.ring._y = clip.dot._y = clip.glyph._y = h / 2;
    clip.height = h;
    return clip;
}

// The notices from the first in view down to the bottom, and the scrollbar when they don't all fit.
function listNotices(count, selected, y) {
    var grown = Wd.get("ui.scale");
    // The panel grows with the interface size from the top, the hint from the bottom: less room between them.
    var scale = grown > 1 ? grown : 1;
    var room = (720 - (720 - BOTTOM) * scale) / scale - TOP;
    var clips = [];
    for (var n = 0; n < count; n++) clips.push(notice(self.list, "inbox", n, 0));
    // The furthest scroll: the last notices that fit together.
    var filled = 0;
    last = count;
    while (last > 0 && filled + clips[last - 1].height <= room - y) filled += clips[--last].height + GAP;
    last = Math.min(last, count - 1);
    if (selected != pointed) {
        if (selected < first) first = Math.max(0, selected);
        var reach = 0;
        for (var s = selected; s >= first; s--) {
            reach += clips[s].height + (s == selected ? 0 : GAP);
            if (reach > room - y) { first = Math.min(s + 1, selected); break; }
        }
    }
    pointed = selected;
    first = Math.max(0, Math.min(first, last));
    var top = y;
    for (var i = 0; i < count; i++) {
        var clip = clips[i];
        clip._visible = i >= first && (i == first || y + clip.height <= room);
        if (i >= first && !clip._visible) room = -1; // the rest wait below
        if (!clip._visible) continue;
        clip._y = y;
        clip.edge._visible = i == selected;
        pressable(clip, i);
        y += clip.height + GAP;
    }
    self.barTrack._visible = self.barThumb._visible = last > 0;
    if (last > 0) {
        var height = (720 - (720 - BOTTOM) * scale) / scale - TOP - top;
        var thumb = height * (count - last) / count;
        self.barTrack._y = TOP + top;
        self.barTrack._yscale = height / 40 * 100;
        self.barThumb._y = TOP + top + (height - thumb) * first / last;
        self.barThumb._yscale = thumb / 40 * 100;
    }
}

function draw() {
    clearAll();
    var open = Wd.get("inbox.open") == true;
    self.dim._visible = self.panel._visible = self.edge._visible = self.back._visible = self.hintBox._visible = open;
    self.barTrack._visible = self.barThumb._visible = false;
    var count = Wd.get("inbox.count");
    self.heading.text = open ? Wd.get("inbox.title") : "";
    self.hint.text = open ? Wd.get("inbox.hint") : "";
    self.empty.text = open && !(count > 0) ? Wd.get("inbox.empty") : "";
    // Under the round buttons, or the engine's touch buttons when they show along the top (a phone).
    var taken = Wd.get("ui.top");
    self.toasts._y = Math.max(84, 16 + (taken == undefined ? 0 : taken));
    var holder = open ? self.list : self.toasts;
    var y = 0;
    var tasks = Wd.get("task.count");
    for (var t = 0; t < tasks; t++) y = task(holder, open, t, y);
    if (!open) {
        first = 0;
        pointed = undefined;
        var toasts = Wd.get("toast.count");
        for (var i = 0; i < toasts; i++) {
            var made = notice(holder, "toast", i, y);
            pressable(made, "open");
            toastClips.push(made);
            y += made.height + GAP;
        }
        return;
    }
    self.empty._y = TOP + y + 40;
    if (!(count > 0)) return;
    var selected = Wd.get("inbox.selected");
    var clear = attach(holder, "parts:bevel", y);
    clear.setSize(WIDTH, CLEAR);
    clear.setLabel(Wd.get("inbox.clearAll"));
    clear.setPicked(false);
    clear.setFocus(selected == -1);
    pressable(clear, "clear");
    listNotices(count, selected, y + CLEAR + GAP);
}

// Open, the inbox closes on its Back (the engine draws the button) or a press beside it (the dim takes the whole stage).
self.away._visible = false;
self.dim.hitArea = self.away;
self.dim.onRelease = self.back.onRelease = function() { Wd.request("inbox.press", "close"); };
self.panel.onRelease = function() {};

var wheel = new Object();
wheel.onMouseWheel = function(delta) {
    if (Wd.get("inbox.open") != true || delta == 0) return;
    var to = Math.max(0, Math.min(last, first + (delta > 0 ? -1 : 1)));
    if (to == first) return;
    first = to;
    draw();
};
Mouse.addListener(wheel);

var sweep = 0;
this.onEnterFrame = function() {
    var revision = Wd.get("inbox.revision");
    if (revision != drawn) {
        draw();
        drawn = revision;
        Wd.request("inbox.drawn", revision);
    }
    // Toasts slide in from the right as they fade in, and fade out before they go.
    for (var i = 0; i < toastClips.length; i++) {
        var clip = toastClips[i];
        var shown = Wd.get("toast.shown", i);
        if (shown == undefined) shown = 1;
        clip._alpha = shown * 100;
        clip._x = (1 - shown) * 40;
    }
    sweep = (sweep + 1) % 90;
    for (var b = 0; b < busy.length; b++) {
        var bar = busy[b];
        bar.fill._xscale = bar.width * 0.3 / 40 * 100;
        bar.fill._x = bar.x + sweep / 90 * bar.width * 0.7;
    }
};

stop();
