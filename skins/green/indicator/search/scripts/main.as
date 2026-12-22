// The song search: what the engine says shows (scope search), drawn as the settings' questions are. The cursor
// (search.selected) is 0 on the field, 1 on on the last searches, then Clear history. Each new search.revision is
// drawn, then answered with search.drawn. The pointer: the field opens the results, a choice is pressed
// (search.press), the round Back or a press beside the box closes.

var self = this;
var PITCH = 58;
var drawn = -1;
var made = 0;

Wd.tint(self.veil, 0x000000);
self.veil._alpha = 55;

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

function pressable(clip, row) {
    clip.onRelease = function() { Wd.request("search.press", row); };
}

// A last search or clear history: a bar, yellow on the cursor.
function choice(y, text, row, selected) {
    var clip = attach("parts:bevel", y - 27);
    clip._x = -250;
    clip.setSize(500, 54);
    clip.setLabel(text);
    clip.setPicked(row == selected);
    pressable(clip, row);
}

function draw() {
    clearAll();
    var selected = Wd.get("search.selected");
    var history = Wd.get("search.historyCount");
    var clear = Wd.get("search.clearLabel");
    var lines = Wd.get("search.legendCount");
    // The box's height, centred in the stage's height left by the interface size (the page grows from the top):
    // title, field, count, the last searches, clear; the keys under it. Too tall, the keys go first, then the oldest
    // searches (a phone's keyboard covers the lower half anyway).
    var grown = Wd.get("ui.scale");
    var room = 720 / (grown > 1 ? grown : 1) - 40;
    var fixed = 236 + (clear != undefined ? PITCH + 10 : 0) + 10;
    if (fixed + history * PITCH + 20 + lines * 22 > room) lines = 0;
    while (history > 1 && fixed + history * PITCH > room) history--;
    if (history == 0) fixed -= 40;
    var height = fixed + history * PITCH + (lines > 0 ? 20 + lines * 22 : 0);
    var top = Math.max(40, (room + 40) / 2 - height / 2);
    // A phone's keyboard up (it covers all but the top third): the box holds the field and the count alone, at the
    // top (centred above the keyboard when the phone says where it starts, in stage units over ui.scale).
    var keyboard = Wd.get("search.keyboard") == "up";
    if (keyboard) {
        var keyboardTop = Wd.get("search.keyboardTop");
        top = keyboardTop == undefined ? 36 : Math.max(34, (keyboardTop / (grown > 1 ? grown : 1) - 130) / 2 + 30);
    }
    var card = attach("box", top);
    card.onRelease = function() {}; // a press on the box is not beside it
    card.title.text = Wd.get("search.title");
    var y = top + 106;
    var field = attach("fieldLine", y);
    field.label.text = Wd.get("search.field");
    field.ring._visible = selected == 0;
    field.hitArea = field.hit;
    pressable(field, 0);
    // A phone: the screen keyboard's key at the field's right end (hides it, or brings it back).
    var screenKeyboard = Wd.get("search.keyboard");
    if (screenKeyboard != undefined) {
        var kb = attach("keyboardButton", y);
        kb._x = 304;
        field._x = -36;
        kb.hitArea = kb.hit;
        kb.icon._alpha = screenKeyboard == "up" ? 100 : 60;
        kb.onRelease = function() { Wd.request("search.keyboardToggle"); };
    }
    y += 56;
    attach("textLine", y).label.text = Wd.get("search.count");
    y += 26;
    if (!keyboard && history > 0) {
        y += 14;
        attach("textLine", y).label.text = Wd.get("search.recentLabel");
        y += 40;
        for (var i = 0; i < history; i++) {
            choice(y, "" + Wd.get("search.history", i), i + 1, selected);
            y += PITCH;
        }
        y -= 18;
    }
    if (!keyboard && clear != undefined) {
        y += 46;
        choice(y, "" + clear, Wd.get("search.historyCount") + 1, selected); // after every search, shown or not
        y += 30;
    }
    y += 10;
    card.box._yscale = (y - top + 14) / 240 * 100;
    if (keyboard) return;
    y += 38;
    for (var l = 0; l < lines; l++)
        attach("legendLine", y + l * 22).label.text = Wd.get("search.legend", l);
}

// Back (the engine draws the button), and a press beside the box (the veil takes the whole stage).
self.back.onRelease = function() { Wd.request("search.close"); };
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
