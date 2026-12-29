// The boot screens (kidou: the notice, the credits, the logos): told how many credit pages there are (their pictures are its
// copyright<n> fills), over once it sets _global.is_end.
Wd.on("boot.credits", function(pages) { if (pages > 0) _global.copyright_num = pages; });
_root.createEmptyMovieClip("translatorEnd", 99999).onEnterFrame = function() {
    if (_global.is_end) _global.isAllEnd = true;
};
