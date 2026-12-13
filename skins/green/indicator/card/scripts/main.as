// The card prompt (card.*): the pairing code, a player linking a card. Each card.revision is
// drawn, then answered with card.drawn (unanswered, the engine draws its built-in pill).

var self = this;
var drawn = -1;

Wd.tint(self.link.veil, 0x000000);
self.link.veil._alpha = 45;

self.link.tabLabel.text = "Link a card";
self.link.account.text = "TaikOnline account";
self.link.body1.text = "Tap your card";
self.link.body2.text = "on the reader!";
self.link.note1.text = "BANAPASSPORT or transit IC card";
self.link.note2.text = "Phones and watches work too";
self.link.foot.text = "Replaces your current card · Hit the drum to cancel";

var fullFill = self.link.fill._xscale;

function draw() {
    var code = Wd.get("card.code");
    var linking = Wd.get("card.linking");
    self.link._visible = linking != undefined;
    self.plate._visible = linking == undefined && code != undefined;
    if (linking != undefined) {
        var left = Wd.get("card.linkSeconds");
        self.link.name.text = linking;
        self.link.count.text = "" + left;
        self.link.fill._xscale = Math.max(0.05, Math.min(1, left / 60)) * fullFill;
    }
    if (code != undefined) {
        self.plate.code.text = "" + code; // "482-715"
        self.plate.secs.text = Wd.get("card.codeSeconds") + "s";
    }
}

this.onEnterFrame = function() {
    var revision = Wd.get("card.revision");
    if (revision != drawn) {
        draw();
        drawn = revision;
        Wd.request("card.drawn", revision);
    }
};

stop();
