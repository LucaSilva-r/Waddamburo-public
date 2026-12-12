// The card prompt (card.*): the pairing code, a player linking a card, a card just linked. Each card.revision is
// drawn, then answered with card.drawn (unanswered, the engine draws its built-in pill).

var self = this;
var drawn = -1;

Wd.tint(self.link.veil, 0x000000);
self.link.veil._alpha = 45;
Wd.tint(self.done.veil, 0x000000);
self.done.veil._alpha = 45;
Wd.tint(self.plate.dash, 0x1a1a1a);

self.link.tabLabel.text = "カードを登録";
self.link.account.text = "TaikOnlineのアカウント";
self.link.body1.text = "カードをリーダーに";
self.link.body2.text = "タッチしてね!";
self.link.note1.text = "バナパスポート・交通系ICカード";
self.link.note2.text = "スマホやウォッチもOK";
self.link.foot.text = "いまのカードと入れ替わります · 太鼓をたたくとキャンセル";

self.done.tabLabel.text = "登録完了!";
self.done.account.text = "TaikOnlineのアカウント";
self.done.body1.text = "カードを登録したよ!";
self.done.note1.text = "次からこのカードをタッチすると";
self.done.note2.text = "ログインできます";

var fullFill = self.link.fill._xscale;

function draw() {
    var code = Wd.get("card.code");
    var linking = Wd.get("card.linking");
    var linked = Wd.get("card.linked");
    self.done._visible = linked != undefined;
    self.link._visible = linked == undefined && linking != undefined;
    self.plate._visible = linked == undefined && linking == undefined && code != undefined;
    if (linked != undefined)
        self.done.name.text = linked;
    if (linking != undefined) {
        var left = Wd.get("card.linkSeconds");
        self.link.name.text = linking;
        self.link.count.text = "" + left;
        self.link.fill._xscale = Math.max(0.05, Math.min(1, left / 60)) * fullFill;
    }
    if (code != undefined) {
        code = "" + code; // "482-715"
        for (var i = 0; i < 6; i++)
            self.plate["t" + i].label.text = code.charAt(i < 3 ? i : i + 1);
        self.plate.secs.text = "" + Wd.get("card.codeSeconds");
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
