// The score is bound in movie.json. The combo and progress show two ways a script can animate a clip.
var board = this;
Wd.on("play.combo", function(combo) {
    board.combo.text = combo > 0 && combo != undefined ? combo + " combo" : "";
});
Wd.on("play.progress", function(progress) {
    board.bar._xscale = progress == undefined ? 0 : 100 * progress;
});
board.bar._xscale = 0;
stop();
