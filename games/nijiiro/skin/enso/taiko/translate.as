// The drum (taiko.nulm): a hit lights its quarter.
(function() {
    Wd.on("drum.hit", function(side, part) { _root[side + (part == "don" ? "_don" : "_katsu")].gotoAndPlay("on"); });
})();
