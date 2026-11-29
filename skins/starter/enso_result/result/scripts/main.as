// One column, one value per player who played this song.
var fields = [this.stat0,this.stat1,this.stat2,this.stat3,this.stat4,this.stat5,this.stat6,this.stat7];
var keys = ["result.score","result.good","result.ok","result.bad","result.maxCombo","result.rolls","result.gauge","result.cleared"];
var names = ["Score","Good","OK","Bad","Max combo","Rolls","Gauge","Cleared"];
this.onEnterFrame = function() {
    this.heading.text = Wd.get("song.title");
    for (var i = 0; i < fields.length; i++) {
        var line = names[i];
        for (var d = 1; d <= 2; d++) {
            var value = Wd.get(keys[i], d);
            if (value != undefined) line += "     "+(i == 6 ? Math.round(value*100)+"%" : value);
        }
        fields[i].text = line;
    }
    this.help.text = "Don · continue";
};
function hit(side, part) { if (part == "don") Wd.request("result.continue"); }
Wd.on("drum.hit", hit, 1);
Wd.on("drum.hit", hit, 2);
stop();
