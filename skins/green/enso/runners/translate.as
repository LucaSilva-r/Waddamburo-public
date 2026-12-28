// The strip of runners (chibi_*.lm): every hit sends one across, every miss a soul. A skin may lack either.
(function() {
    Wd.on("note.judged", function(result) {
        var name = result == "bad" ? "CreateTamashii" : "Create";
        if (Wd.callable(name)) Wd.call(name);
    });
})();
