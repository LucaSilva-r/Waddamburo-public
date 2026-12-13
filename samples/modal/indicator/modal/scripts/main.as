// The engine owns selection. A release asks it to activate the displayed index.
var self = this;
var drawn = -1;
function bind(button, index) {
    button.onRelease = function() { Wd.request("modal.press", index); };
}
for (var i = 0; i < 3; i++) bind(self.card["choice" + i], i);

this.onEnterFrame = function() {
    var revision = Wd.get("modal.revision");
    if (revision == drawn) return;
    self.card.heading.text = Wd.get("modal.title");
    self.card.message.text = Wd.get("modal.message");
    var count = Wd.get("modal.count");
    for (var i = 0; i < 3; i++) {
        var button = self.card["choice" + i];
        button._visible = i < count;
        if (i < count) {
            button._y = 48 + (i - (count - 1) / 2) * 70;
            button.focus._visible = Wd.get("modal.selected") == i;
            button.label.text = Wd.get("modal.label", i);
        }
    }
    drawn = revision;
    Wd.request("modal.drawn", revision);
};
stop();
