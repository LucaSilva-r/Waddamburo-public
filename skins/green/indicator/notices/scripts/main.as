// The notices in Green's look: what the engine says shows (scope notices), drawn. Toasts and task pills stack down
// from the top right; the panel lists every task, then every notice, newest first, as far as the board goes. Cards
// grow with their text (textHeight). Each new inbox.revision is drawn, then answered with inbox.drawn (the engine's
// sign that this movie works).

var self = this;
var PILL = 76, TASK = 46, CLEAR = 44, GAP = 12, TOAST_GAP = 8, BOTTOM = 676;
var INK = 0x1a1a1a, CREAM = 0xfff6e0, YELLOW = 0xffd21a, RED = 0xef3d2b;
var SEVERITY = {info: 0x4cb6c6, warning: 0xffb01a, critical: RED};
var drawn = -1;
Wd.tint(self.dim, 0x000000);
self.dim._alpha = 35;
Wd.tint(self.edge, INK);
Wd.tint(self.panel, CREAM);
self.close.label.text = "Close";
var cards = 0;         // clips attached to the holders
var busy = [];         // fills of the tasks that can't say how far they are (a block sweeps), and their widths
var toastClips = [];   // toast i's clip, faded each frame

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

// A gauge's fill: its share of the track, red when the task failed.
function gauge(clip, i, width) {
    var state = Wd.get("task.state", i);
    var progress = Wd.get("task.progress", i);
    Wd.tint(clip.fill, state == "failed" ? RED : YELLOW);
    if (progress == undefined && state == "running") busy.push({fill: clip.fill, width: width, x: clip.fill._x});
    else clip.fill._xscale = (progress == undefined ? 1 : progress) * width / 40 * 100;
}

// A task: a pill among the toasts, a title over a gauge in the panel.
function task(holder, open, i, y) {
    var clip = attach(holder, open ? "task" : "pill", y);
    if (!open) clip.onRelease = function() { Wd.request("inbox.press", "open"); };
    clip.title.text = Wd.get("task.title", i);
    gauge(clip, i, open ? 380 : 358);
    return y + (open ? TASK + GAP : PILL + TOAST_GAP);
}

// The severity disc: its colour, "i" for news, "!" for a warning or worse.
function severity(clip, list, i) {
    var kind = Wd.get(list + ".severity", i);
    var colour = SEVERITY[kind];
    Wd.tint(clip.dot, colour == undefined ? SEVERITY.info : colour);
    clip.glyph.text = kind == "info" || kind == undefined ? "i" : "!";
}

// A 9-sliced box (48 wide, 52 tall with its drop) stretched over h, and a row's ring and hit box with it.
function size(clip, h, drop) {
    clip.box._yscale = (h + drop) / 52 * 100;
    if (clip.tick != undefined) clip.tick._yscale = (h + 8) / 48 * 100;
    if (clip.hit != undefined) clip.hit._yscale = h / 4 * 100;
}

function toast(i, y) {
    var clip = attach(self.toasts, "toast", y);
    clip.onRelease = function() { Wd.request("inbox.press", "open"); };
    clip.from.text = Wd.get("toast.from", i);
    clip.message.text = Wd.get("toast.text", i);
    severity(clip, "toast", i);
    var h = Math.max(78, 38 + clip.message.textHeight + 17);
    size(clip, h, 4);
    clip.ring._y = clip.dot._y = clip.glyph._y = h / 2;
    clip.height = h;
    return clip;
}

// The pointer: a hidden box over a whole row takes it (hitArea).
function pressable(clip, what) {
    clip.hit._visible = false;
    clip.hitArea = clip.hit;
    clip.onRelease = function() { Wd.request("inbox.press", what); };
}

function entry(i, y, selected) {
    var clip = attach(self.list, "entry", y);
    pressable(clip, i);
    clip.from.text = Wd.get("inbox.from", i);
    clip.message.text = Wd.get("inbox.text", i);
    severity(clip, "inbox", i);
    clip.tick._visible = i == selected;
    clip.box = clip.line;
    var h = Math.max(76, 38 + clip.message.textHeight + 16);
    size(clip, h, 4);
    return h;
}

function draw() {
    clearAll();
    var open = Wd.get("inbox.open") == true;
    self.dim._visible = self.panel._visible = self.edge._visible = self.rim._visible = self.tabBox._visible = self.tabBoxRim._visible = self.close._visible = open;
    var count = Wd.get("inbox.count");
    self.heading.text = open ? Wd.get("inbox.title") : "";
    // The tab hugs its word: 26 of padding and 6 of outline each side.
    self.tabBox._xscale = self.tabBoxRim._xscale = (self.heading.textWidth + 64) / 48 * 100;
    self.hint.text = open ? Wd.get("inbox.hint") : "";
    // Under the engine's touch buttons when they show along the top (a phone).
    var taken = Wd.get("ui.top");
    self.toasts._y = 16 + (taken == undefined ? 0 : taken);
    var holder = open ? self.list : self.toasts;
    var y = 0;
    var tasks = Wd.get("task.count");
    for (var t = 0; t < tasks; t++) y = task(holder, open, t, y);
    if (open) {
        var selected = Wd.get("inbox.selected");
        self.empty.text = count > 0 ? "" : Wd.get("inbox.empty");
        if (count > 0) {
            var clear = attach(holder, "clearRow", y);
            pressable(clear, "clear");
            clear.label.text = Wd.get("inbox.clearAll");
            clear.tick._visible = selected == -1;
            y += CLEAR + GAP;
        }
        self.empty._y = 92 + y + 30;
        // The board grows with the interface size from the top: fewer notices fit above the bottom.
        var grown = Wd.get("ui.scale");
        var room = BOTTOM / (grown > 1 ? grown : 1) - 92;
        for (var n = 0; n < count && y < room; n++) {
            y += entry(n, y, selected) + GAP;
            if (y - GAP > room) self.list["c" + (cards - 1)].removeMovieClip();
        }
    } else {
        self.empty.text = "";
        var toasts = Wd.get("toast.count");
        for (var i = 0; i < toasts; i++) {
            var made = toast(i, y);
            toastClips.push(made);
            y += made.height + TOAST_GAP;
        }
    }
}

// Open, the inbox closes on a press beside the board or on its close button (the dim takes the whole stage).
self.away._visible = false;
self.dim.hitArea = self.away;
self.dim.onRelease = function() { Wd.request("inbox.press", "close"); };
self.close.onRelease = function() { Wd.request("inbox.press", "close"); };
self.panel.onRelease = function() {};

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
