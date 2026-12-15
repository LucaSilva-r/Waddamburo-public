// The song search in Green's look: what the engine says shows (scope search), drawn as the pause menu is. The cursor
// (search.selected) is 0 on the field, 1 on on the last searches, then Clear history. Each new search.revision is
// drawn, then answered with search.drawn. The pointer: the field opens the results, a choice is pressed
// (search.press), the close button or a press beside the card closes.

var self = this;
var INK = 0x1a1a1a, WHITE = 0xffffff, RED = 0xef3d2b;
var PITCH = 58;
var drawn = -1;
var made = 0;

Wd.tint(self.veil, 0x000000);
self.veil._alpha = 55;
self.close.label.text = "Close";

function attach(id, y) {
    var clip = self.page.attachMovie(id, "c" + made, made);
    made++;
    clip._y = y;
    return clip;
}

function clearAll() {
    for (var i = 0; i < made; i++)
        if (self.page["c" + i] != undefined) self.page["c" + i].removeMovieClip();
    made = 0;
}

// A clip the pointer presses (its whole box: hitArea).
function pressable(clip, row) {
    clip.hit._visible = false;
    clip.hitArea = clip.hit;
    clip.onRelease = function() { Wd.request("search.press", row); };
}

// A button: the cursor's red with a yellow ring, a last search cream, clear history a dark key.
function choice(y, text, row, selected, key) {
    var clip = attach("choice", y);
    var on = row == selected;
    clip.label.text = text;
    clip.tick._visible = on;
    clip.on._visible = clip.rim._visible = on;
    clip.off._visible = !on && !key;
    clip.key._visible = clip.keyRim._visible = !on && key;
    Wd.tint(clip.on, RED);
    Wd.tint(clip.label, on || key ? WHITE : INK);
    pressable(clip, row);
}

function draw() {
    clearAll();
    var selected = Wd.get("search.selected");
    var history = Wd.get("search.historyCount");
    var clear = Wd.get("search.clearLabel");
    var lines = Wd.get("search.legendCount");
    // The card's height, centred in the stage's height left by the interface size (the page grows from the top):
    // tab, field, count, the last searches, clear; the keys under it. Too tall, the keys go first, then the oldest
    // searches (a phone's keyboard covers the lower half anyway).
    var grown = Wd.get("ui.scale");
    var room = 720 / (grown > 1 ? grown : 1) - 40;
    var fixed = 40 + 100 + 40 + 30 + (clear != undefined ? PITCH + 10 : 0) + 10;
    if (fixed + history * PITCH + 20 + lines * 22 > room) lines = 0;
    while (history > 1 && fixed + history * PITCH > room) history--;
    if (history == 0) fixed -= 40;
    var height = fixed + history * PITCH + (lines > 0 ? 20 + lines * 22 : 0);
    var top = Math.max(40, (room + 40) / 2 - height / 2);
    // A phone's keyboard up (it covers all but the top third): the card holds the field and the count alone, at the
    // top (centred above the keyboard when the phone says where it starts, in stage units over ui.scale).
    var keyboard = Wd.get("search.keyboard") == "up";
    if (keyboard) {
        var keyboardTop = Wd.get("search.keyboardTop");
        top = keyboardTop == undefined ? 36 : Math.max(34, (keyboardTop / (grown > 1 ? grown : 1) - 130) / 2 + 30);
    }
    var card = attach("cardClip", top);
    card.label.text = Wd.get("search.title");
    var w = card.label.textWidth + 80;
    card.tab._xscale = card.tabRim._xscale = w / 48 * 100;
    card.tab._x = card.tabRim._x = -w / 2;
    card.label._x = -card.label.textWidth / 2;
    var y = top + 70;
    var field = attach("fieldLine", y);
    field.label.text = Wd.get("search.field");
    field.tick._visible = selected == 0;
    pressable(field, 0);
    // A phone: the screen keyboard's key at the field's right end (hides it, or brings it back).
    var screenKeyboard = Wd.get("search.keyboard");
    if (screenKeyboard != undefined) {
        var kb = attach("keyboardButton", y);
        kb._x = 300;
        field._x = -34;
        kb.hit._visible = false;
        kb.hitArea = kb.hit;
        kb.icon._alpha = screenKeyboard == "up" ? 100 : 60;
        kb.onRelease = function() { Wd.request("search.keyboardToggle"); };
    }
    y += 56;
    attach("countLine", y).label.text = Wd.get("search.count");
    y += 26;
    if (!keyboard && history > 0) {
        y += 14;
        attach("recentLine", y).label.text = Wd.get("search.recentLabel");
        y += 40;
        for (var i = 0; i < history; i++) {
            choice(y, "" + Wd.get("search.history", i), i + 1, selected, false);
            y += PITCH;
        }
        y -= 18;
    }
    if (!keyboard && clear != undefined) {
        y += 46;
        choice(y, "" + clear, Wd.get("search.historyCount") + 1, selected, true); // after every search, shown or not
        y += 30;
    }
    y += 10;
    card.box._yscale = (y - top + 4) / 52 * 100;
    if (keyboard) return;
    y += 26;
    for (var l = 0; l < lines; l++)
        attach("legendLine", y + l * 22).label.text = Wd.get("search.legend", l);
}

// Close, and a press beside everything (the veil takes the whole stage; the card holds its own).
self.close.onRelease = function() { Wd.request("search.close"); };
self.veil.onRelease = function() { Wd.request("search.close"); };

this.onEnterFrame = function() {
    var revision = Wd.get("search.revision");
    if (revision != drawn) {
        draw();
        drawn = revision;
        Wd.request("search.drawn", revision);
    }
};

stop();
