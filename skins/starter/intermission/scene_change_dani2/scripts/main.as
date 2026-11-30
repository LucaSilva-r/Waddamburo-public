// The timeline supplies the motion. The engine tells the movie when to cover and reveal.
if (this.listening == undefined) {
    this.listening = true;
    var transition = this;
    Wd.on("transition.phase", function(phase) {
        if (phase == "cover") transition.gotoAndPlay("in");
        if (phase == "reveal") transition.gotoAndPlay("out");
    });
}
stop();
