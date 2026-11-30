// The engine handles drum input during seat setup. The movie draws each drum's choices.
var dan = false, account = -1;
var pulse = 0;
function shown(value) { return value == undefined ? "" : value; }
function beginMode() { Wd.request("session.start", dan ? "dan" : "normal"); }
function hit(d, side, part) {
    pulse = 18;
    if (Wd.get("seat.open")) return;
    if (Wd.get("account.picking")) {
        var count = Wd.get("account.count")+1;
        if (part == "don") {
            if (Wd.request("account.pick", account)) Wd.request("player.join", d);
        } else account = (account+1+(side == "left" ? -1 : 1)+count)%count-1;
    } else if (part == "don") {
        if (Wd.get("player.joined", d)) beginMode();
        else Wd.request("player.join", d);
    } else if (Wd.get("player.joined", d)) dan = !dan;
}
Wd.on("drum.hit", function(side, part) { hit(1,side,part); }, 1);
Wd.on("drum.hit", function(side, part) { hit(2,side,part); }, 2);
Wd.on("entry.setup", function(open) { if (!open && Wd.get("seat.next") == "songs") beginMode(); });
Wd.on("entry.timeLeft", function(left) { if (left == 0 && (Wd.get("player.joined",1) || Wd.get("player.joined",2))) beginMode(); });
function seat(d) {
    if (!Wd.get("seat.open")) return "";
    return "P"+d+"    "+shown(Wd.get("seat.label",d))+"    "+shown(Wd.get("seat.code",d))+"    "+shown(Wd.get("seat.message",d));
}
this.onEnterFrame = function() {
    // A hit swells the badge briefly. The panel also follows the selected mode.
    pulse *= 0.84;
    this.badge._xscale = this.badge._yscale = 100 + pulse;
    var target = dan ? 115 : 87;
    this.modeCard._x += (target - this.modeCard._x) * 0.2;
    this.logo.text = "Waddamburo";
    var joined = Wd.get("player.joined",1) || Wd.get("player.joined",2);
    this.mode.text = Wd.get("account.picking") ? (account < 0 ? "Guest" : shown(Wd.get("account.name",account))) :
        Wd.get("seat.open") ? "Who is playing?" : joined ? (dan ? "Play     [Dan]" : "[Play]     Dan") : "Hit DON to join";
    this.seatOne.text = seat(1);
    this.seatTwo.text = seat(2);
    this.music.text = (Wd.get("music.paused") ? "Paused    " : "")+shown(Wd.get("music.title"))+"    "+shown(Wd.get("music.artist"))+"    "+shown(Wd.get("music.category"));
};
stop();
