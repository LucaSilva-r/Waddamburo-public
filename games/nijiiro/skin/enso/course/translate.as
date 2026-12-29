// The course's plate (course.nulm): its picture and its name.
(function() {
    var LABELS = { easy: "easy", normal: "normal", hard: "hard", oni: "mania", ura: "ura" };
    Wd.on("screen.ready", function() {
        var course = Wd.has("dan.rank") ? "dani" : LABELS[Wd.get("play.course")];
        _root.course.gotoAndStop(course);
        _root.course.text_mc.course_text.text = Nijiiro.word("course_" + course);
    });
})();
