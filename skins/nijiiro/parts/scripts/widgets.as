// Nijiiro widgets: part sprites a movie attaches (attachMovie("parts:button", name, depth); list the part in the
// movie's "uses") or places, then sizes and fills through these methods. Methods only, no constructors: a class's
// methods work as soon as the clip is attached, its constructor runs later. Sizes are in stage pixels; every widget's
// top left is its (0, 0). Colours are 0xRRGGBB.

// A pill button: setSize, setLabel (returns the text's width), setColour(fill, text), setFocus (the yellow glow).
// Its "hit" box takes the pointer: give the clip onRelease.
class GreenButton extends MovieClip {
    function setSize(width, height) {
        this.box._xscale = width / 48 * 100;
        this.box._yscale = height / 52 * 100;
        this.glow._xscale = (width + 14) / 62 * 100;
        this.glow._yscale = (height + 10) / 62 * 100;
        this.label._x = width / 2;
        this.label._y = height / 2;
        this.hit._xscale = width / 4 * 100;
        this.hit._yscale = height / 4 * 100;
        this.hitArea = this.hit;
    }
    function setLabel(text) {
        this.label.text = text;
        var scale = Wd.get("app.language") == "ja" ? 0.8 : 1;
        this.label._xscale = this.label._yscale = scale * 100;
        return this.label.textWidth * scale;
    }
    function setColour(fill, text) { Wd.tint(this.box, fill); Wd.tint(this.label, text == undefined ? 0x1a1a1a : text); }
    function setFocus(on) { this.glow._alpha = on ? 100 : 0; }
}
Object.registerClass("parts:button", GreenButton);

// A shop or wardrobe item: a card with a picture well ("art", a fill slot the engine draws a picture into, square in
// the well's middle), a name and a tag pill.
// setItem(name), setTag(text, fill, textColour), setLocked (padlock over the well), setSelected (yellow card),
// setFocus. The well's box: artWidth by artHeight at (10, 10).
class GreenItemCard extends MovieClip {
    var artWidth = 0;
    var artHeight = 0;
    var cardWidth = 0;
    var cardHeight = 0;
    function setSize(width, height) {
        this.cardWidth = width;
        this.cardHeight = height;
        this.back._xscale = width / 48 * 100;
        this.back._yscale = height / 52 * 100;
        this.glow._xscale = (width + 14) / 48 * 100;
        this.glow._yscale = (height + 10) / 48 * 100;
        this.hit._xscale = width / 4 * 100;
        this.hit._yscale = height / 4 * 100;
        this.hitArea = this.hit;
        this.layout();
    }
    // The well takes what the name (and the tag, when there is one) leave; the name's box is the card's width.
    function layout() {
        var width = this.cardWidth, height = this.cardHeight;
        var tagged = this.tag.text != "";
        this.artWidth = width - 20;
        this.artHeight = height - (tagged ? 76 : 44);
        this.well._xscale = this.artWidth / 48 * 100;
        this.well._yscale = this.artHeight / 52 * 100;
        var side = Math.min(this.artWidth, this.artHeight) - 4;
        this.art._x = 10 + (this.artWidth - side) / 2;
        this.art._y = 10 + (this.artHeight - side) / 2;
        this.art._xscale = this.art._yscale = side;
        this.lock._x = width / 2;
        this.lock._y = 10 + this.artHeight / 2;
        this.name._x = width / 2;
        this.name._width = width - 16;
        this.name._y = tagged ? height - 50 : height - 22;
        this.tag._x = width / 2;
        this.tag._y = height - 22;
        this.tagBack._y = height - 35;
        this.setTagBox();
    }
    function setTagBox() {
        var w = Math.min(this.cardWidth - 10, this.tag.textWidth + 22);
        this.tagBack._visible = this.tag.text != "";
        this.tagBack._x = (this.cardWidth - w) / 2;
        this.tagBack._xscale = w / 40 * 100;
        this.tagBack._yscale = 26 / 40 * 100;
    }
    function setItem(name) { this.name.text = name; }
    function setTag(text, fill, textColour) {
        this.tag.text = text;
        if (fill == 0x4cb6c6) fill = 0x075976;
        Wd.tint(this.tagBack, fill == undefined ? 0xfff6e0 : fill);
        Wd.tint(this.tag, textColour == undefined ? 0x1a1a1a : textColour);
        this.layout();
    }
    function setLocked(on) { this.lock._alpha = on ? 100 : 0; Wd.tint(this.well, on ? 0xe6d9bd : 0xfdeccb); }
    function setSelected(on) { Wd.tint(this.back, on ? 0xffe680 : 0xffffff); }
    function setFocus(on) { this.glow._alpha = on ? 100 : 0; }
}
Object.registerClass("parts:itemCard", GreenItemCard);

// A wallet: an ink pill with a coin and an amount. setValue(text, coinColour) sizes the pill to the text and returns
// its width (40 tall).
class GreenCurrency extends MovieClip {
    function setValue(text, coin) {
        this.value.text = text;
        if (coin != undefined) Wd.tint(this.coin, coin);
        var w = this.value.textWidth + 54;
        this.back._xscale = w / 40 * 100;
        return w;
    }
}
Object.registerClass("parts:currency", GreenCurrency);

// A bar: setSize(width, height), setValue(0..1), setColour(bar).
class GreenProgress extends MovieClip {
    var barWidth = 0;
    var barHeight = 0;
    var shown = 0;
    function setSize(width, height) {
        this.barWidth = width;
        this.barHeight = height;
        this.track._xscale = width / 40 * 100;
        this.track._yscale = height / 40 * 100;
        this.bar._yscale = (height - 8) / 40 * 100;
        this.setValue(this.shown);
    }
    function setValue(part) {
        this.shown = Math.max(0, Math.min(1, part));
        var inner = this.barHeight - 8;
        this.bar._visible = this.shown > 0;
        this.bar._xscale = Math.max(inner, this.shown * (this.barWidth - 8)) / 40 * 100;
    }
    function setColour(colour) { Wd.tint(this.bar, colour); }
}
Object.registerClass("parts:progress", GreenProgress);

// The controls strip at the bottom of a screen: setSize(width, height), setHints([[key, what], ...]) (up to six).
class GreenHints extends MovieClip {
    var stripHeight = 56;
    function setSize(width, height) {
        this.stripHeight = height;
        this.back._xscale = width / 4 * 100;
        this.back._yscale = height / 4 * 100;
    }
    function setHints(list) {
        var x = 28;
        for (var i = 0; i < 6; i++) {
            var hint = this["h" + i];
            if (i >= list.length) { hint._alpha = 0; continue; }
            hint._alpha = 100;
            hint.key.text = list[i][0];
            hint.label.text = list[i][1];
            var keyWidth = Math.max(34, hint.key.textWidth + 26);
            hint.keyBack._xscale = keyWidth / 40 * 100;
            hint.keyBack._yscale = 30 / 40 * 100;
            hint.key._x = keyWidth / 2;
            hint.label._x = keyWidth + 8;
            hint._x = x;
            hint._y = this.stripHeight / 2;
            x += keyWidth + 8 + hint.label.textWidth + 26;
        }
    }
}
Object.registerClass("parts:hints", GreenHints);

// A question over a dimmed stage: a cream card with a green title tab, a line or two, two buttons ("yes" picks,
// "no" goes back). setText(title, body), setChoices(yes, no), setFocus(0 yes, 1 no). The stage is 1280 by 720.
class GreenDialog extends MovieClip {
    function setText(title, body) {
        var cardWidth = 520, cardHeight = 250;
        var left = (1280 - cardWidth) / 2, top = (720 - cardHeight) / 2;
        this.back._x = left;
        this.back._y = top;
        this.back._xscale = cardWidth / 48 * 100;
        this.back._yscale = cardHeight / 52 * 100;
        this.title.text = title;
        var tabWidth = this.title.textWidth + 56;
        this.tab._x = this.tabRim._x = 640 - tabWidth / 2;
        this.tab._y = this.tabRim._y = top - 28;
        this.tab._xscale = this.tabRim._xscale = tabWidth / 48 * 100;
        this.tab._yscale = this.tabRim._yscale = 54 / 52 * 100;
        this.title._x = 640;
        this.title._y = top - 1;
        this.body.text = body;
        this.body._x = 640;
        this.body._y = top + 92;
        var buttons = [this.yes, this.no];
        for (var i = 0; i < 2; i++) {
            buttons[i].setSize(220, 60);
            buttons[i]._x = left + 30 + i * 240;
            buttons[i]._y = top + cardHeight - 90;
        }
        this.no.setColour(0xfff6e0);
        this.yes.setColour(0xef3d2b, 0xffffff);
    }
    function setChoices(yes, no) { this.yes.setLabel(yes); this.no.setLabel(no); }
    function setFocus(index) { this.yes.setFocus(index == 0); this.no.setFocus(index == 1); }
}
Object.registerClass("parts:dialog", GreenDialog);

// The TaikOnline screen's look, made from the shop's art: a bevelled bar (yellow picked, brown idle).
// setSize(width, height), setLabel(text) (shrunk to the bar), setPicked(on), setFocus(on): the cursor's yellow ring, as every
// part here has in its own shape. Its "hit" box takes the pointer.
class GreenBevel extends MovieClip {
    var barWidth = 100;
    // How far apart bars filling a board stand.
    function gap() { return 10; }
    function setSize(width, height) {
        this.barWidth = width;
        this.picked._xscale = this.idle._xscale = width;
        this.picked._yscale = this.idle._yscale = height / 70 * 100;
        this.edge._xscale = (width + 8) / 186 * 100;
        this.edge._yscale = (height + 8) / 64 * 100;
        this.label._x = width / 2;
        this.label._y = height / 2;
        this.hit._xscale = width / 4 * 100;
        this.hit._yscale = height / 4 * 100;
        this.hitArea = this.hit;
    }
    function setFocus(on) { this.edge._alpha = on ? 100 : 0; }
    function setLabel(text) {
        this.label.text = text;
        this.label._xscale = this.label._yscale = Math.min(100, (this.barWidth - 28) / Math.max(1, this.label.textWidth) * 100);
    }
    function setPicked(on) {
        this.picked._visible = on;
        this.idle._visible = !on;
        Wd.tint(this.label, on ? 0x1a1a1a : 0xffffff);
    }
}
Object.registerClass("parts:bevel", GreenBevel);

// A page of a screen, beside its title: a black tag, 52 high. setPage(text, current) sizes it to its name (yellow when
// it is the page shown) and returns the width; setWidth(width) for a screen that writes the name itself; setFocus(on).
class GreenPageBar extends MovieClip {
    function setWidth(width) {
        this.tag._xscale = width / 72 * 100;
        this.edge._xscale = (width + 12) / 186 * 100;
        this.hit._xscale = width / 4 * 100;
        this.hitArea = this.hit;
    }
    function setPage(text, current) {
        this.label.text = text;
        var width = this.label.textWidth + 40;
        this.label._x = width / 2;
        Wd.tint(this.label, current ? 0xffd535 : 0xcac6bb);
        this.setWidth(width);
        return width;
    }
    function setFocus(on) { this.edge._alpha = on ? 100 : 0; }
}
Object.registerClass("parts:pageBar", GreenPageBar);

// The round Back at the top right (the engine draws the button on it: GameShell.addBack). setFocus(on).
class GreenBackButton extends MovieClip {
    function setFocus(on) { this.edge._alpha = on ? 100 : 0; }
}
Object.registerClass("parts:backButton", GreenBackButton);

// A category's name, a yellow line under it when it is the one shown: setCategory(text, on) returns the text's width.
// Its middle is its x.
class GreenCategoryTab extends MovieClip {
    function setCategory(text, on) {
        this.caption.text = text;
        var width = this.caption.textWidth + 12;
        this.marker._visible = on;
        this.marker._x = -width / 2;
        this.marker._xscale = width / 42 * 100;
        return width;
    }
}
Object.registerClass("parts:categoryTab", GreenCategoryTab);

// A setting on the shop's gold item tile: its name, and its value between the game's blue arrows (an option) or before
// one (a command). The yellow ring marks the cursor's; a brown bar comes under the value while it is changed.
// setSize(width, height, scale) (scale: the interface size, for the words), setRow(kind, name, value) with kind option,
// command or info (words alone, outlined to read on the background), setState(on, editing, changed, alert). stepAt(x): the step a press there makes (-1, 1,
// else 0).
class GreenValueRow extends MovieClip {
    var rowWidth = 0;
    var kind = "option";
    var field = 0;
    function setSize(width, height, scale) {
        this.rowWidth = width;
        this.field = Math.min(310 * scale, width / 2);
        this.tile._xscale = width;
        // A little lower than its place: air between the rows.
        this.tile._y = 2;
        this.tile._yscale = height - 4;
        this.edge._xscale = width + 8;
        this.edge._y = -2;
        this.edge._yscale = height + 4;
        this.setting._x = width - this.field;
        this.setting._xscale = this.field;
        this.setting._yscale = height / 70 * 100;
        this.label._y = this.value._y = this.less._y = this.more._y = height / 2;
        this.label._xscale = this.label._yscale = this.value._xscale = this.value._yscale = scale * 100;
        this.less._yscale = this.more._yscale = this.less._xscale = scale * 50;
        this.more._xscale = -scale * 50;
        this.value._x = width - this.field / 2;
        this.less._x = width - this.field + 34 * scale;
        this.more._x = width - 34 * scale;
        this.label._x = this.info._x = 28;
        this.infoRight._x = width - 28;
        this.info._y = this.infoRight._y = height / 2;
        this.info._xscale = this.info._yscale = this.infoRight._xscale = this.infoRight._yscale = scale * 100;
        this.hit._xscale = width / 4 * 100;
        this.hit._yscale = height / 4 * 100;
        this.hitArea = this.hit;
    }
    function setRow(kind, name, value) {
        this.kind = kind;
        var words = kind == "info";
        if (value == undefined) value = "";
        this.label.text = words ? "" : name;
        this.value.text = words ? "" : value;
        this.info.text = words ? name : "";
        this.infoRight.text = words ? value : "";
        this.less._visible = kind == "option";
        this.more._visible = this.tile._visible = kind != "info";
    }
    function setState(on, editing, changed, alert) {
        this.edge._visible = on;
        this.setting._visible = editing;
        Wd.tint(this.label, alert ? 0xc01810 : 0x1a1a1a);
        Wd.tint(this.info, alert ? 0xffb0a0 : 0xffffff);
        Wd.tint(this.value, editing ? 0xffdf36 : changed ? 0xc01810 : 0x1a1a1a);
        this.less._alpha = this.more._alpha = on ? 100 : 55;
    }
    function stepAt(x) {
        if (this.kind != "option") return 0;
        var reach = this.field / 4, left = this.rowWidth - this.field;
        return x > this.rowWidth - reach ? 1 : x >= left && x < left + reach ? -1 : 0;
    }
}
Object.registerClass("parts:valueRow", GreenValueRow);
