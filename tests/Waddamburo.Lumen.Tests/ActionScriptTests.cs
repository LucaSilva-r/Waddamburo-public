using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Lumen.Tests;

/// <summary>Scripts are compiled, run by the interpreter, and judged by what they report to the host.</summary>
public sealed class ActionScriptTests
{
    [Fact]
    public void OnlyFunctionBodiesHaveSixteenBitLengths()
    {
        var body = string.Concat(Enumerable.Repeat("x = 1;", 8000));
        Assert.True(ActionScript.Compile(body, "main.as", _ => 0).Length > ushort.MaxValue);
        Assert.Throws<ActionScriptException>(() => ActionScript.Compile("function huge() {" + body + "}", "main.as", _ => 0));
    }

    private const string Movie = """
        {
          "format": 1, "root": "main",
          "classes": [CLASSES],
          "shapes": { "box": { "rect": [0, 0, 10, 10] } },
          "sprites": {
            "clip": { "frames": 3, "export": "Clip", "labels": { "idle": 0, "go": 2 },
                      "layers": [ { "character": "box", "keys": [ { "frame": 0 } ] } ] },
            "main": { "frames": 2, "scripts": { "0": "main.as" },
                      "layers": [ { "character": "clip", "name": "clip", "keys": [ { "frame": 0 } ] } ] }
          }
        }
        """;

    private static (LumenPlayer Player, List<string> Reports) run(string script, string? classes = null, bool clean = true,
        Action<LumenPlayer>? beforeFirstFrame = null, LumenRuntimeLimits? limits = null)
    {
        var reports = new List<string>();
        var files = new Dictionary<string, string> { ["main.as"] = script, ["classes.as"] = classes ?? "" };
        var assembled = MoviePackage.Assemble(Movie.Replace("CLASSES", classes is null ? "" : "\"classes.as\""), file => files[file]);
        var read = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(0));
        Assert.Empty(read.Diagnostics);
        var player = new LumenPlayer(read.Value, 1280, 720, hostBinding: new Host(context => context.RegisterFunction("report", call =>
        {
            reports.Add(string.Join(",", call.Arguments.Select(static value => value.Kind switch
            {
                LumenHostValueKind.Number => value.AsNumber().ToString(System.Globalization.CultureInfo.InvariantCulture),
                LumenHostValueKind.Text => value.AsString(),
                LumenHostValueKind.Boolean => value.AsBoolean() ? "true" : "false",
                var kind => kind.ToString().ToLowerInvariant(),
            })));
            return LumenHostValue.FromNumber(reports.Count);
        })), beforeFirstFrame: beforeFirstFrame, limits: limits);
        Assert.True(!clean || player.Diagnostics.IsEmpty, string.Join(" | ", player.Diagnostics.Select(static each => $"{each.Code}: {each.Message}")));
        return (player, reports);
    }

    [Fact]
    public void PointerEventsReachTheButtonClipUnderIt()
    {
        var (player, reports) = run("""
            clip.onRollOver = function() { report("over", this._xmouse); };
            clip.onRollOut = function() { report("out"); };
            clip.onPress = function() { report("press"); };
            clip.onRelease = function() { report("release"); };
            clip.onReleaseOutside = function() { report("outside"); };
            var wheel = new Object();
            wheel.onMouseWheel = function(delta, target) { report("wheel", delta, target == clip); };
            Mouse.addListener(wheel);
            stop();
            """, beforeFirstFrame: movie => movie.SetNativeFill("clip", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("fill")));
        void send(LumenPointerKind kind, float x, float y, float wheel = 0) => player.SendPointer(new(kind, x, y, wheel));
        send(LumenPointerKind.Move, 50, 50);
        send(LumenPointerKind.Move, 4, 5);
        send(LumenPointerKind.Down, 4, 5);
        send(LumenPointerKind.Move, 50, 50); // dragged off: released outside, then it rolls out
        send(LumenPointerKind.Up, 50, 50);
        send(LumenPointerKind.Down, 5, 5);   // a tap: over, press, release
        send(LumenPointerKind.Up, 5, 5);
        send(LumenPointerKind.Wheel, 5, 5, 1);
        Assert.True(player.PointerOverButton);
        send(LumenPointerKind.Leave, 5, 5);
        Assert.Equal(["over,4", "press", "outside", "out", "over,5", "press", "release", "wheel,1,true", "out"], reports);
        Assert.False(player.PointerOverButton);
    }

    [Fact]
    public void AButtonMovedUnderAStillPointerRollsOverOnlyOnceThePointerMoves()
    {
        var (player, reports) = run("""
            clip.onRollOver = function() { report("over"); };
            clip.onRollOut = function() { report("out"); };
            this.onEnterFrame = function() { clip._x = 40; }; // the keys scrolled a list: the button comes under the pointer
            stop();
            """, beforeFirstFrame: movie => movie.SetNativeFill("clip", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("fill")));
        player.SendPointer(new(LumenPointerKind.Move, 45, 5));
        player.Advance();
        player.SendPointer(new(LumenPointerKind.Move, 45, 5));   // the app's repeat of a still pointer
        Assert.Empty(reports);
        Assert.True(player.PointerOverButton);                     // the hand cursor still shows
        player.SendPointer(new(LumenPointerKind.Move, 46, 5));   // the player points at it
        Assert.Equal(["over"], reports);
    }

    [Fact]
    public void AHitAreaClipTakesTheButtonsPlaceEvenHidden()
    {
        var (player, reports) = run("""
            var area = _root.attachMovie("Clip", "area", 5);
            area._x = 100;
            area._visible = false;
            clip.hitArea = area;
            clip.onRelease = function() { report("release", area._visible); };
            stop();
            """, beforeFirstFrame: movie =>
            {
                movie.SetNativeFill("clip", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("fill"));
                movie.SetNativeFill("area", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("fill"));
            });
        void click(float x, float y)
        {
            player.SendPointer(new(LumenPointerKind.Down, x, y));
            player.SendPointer(new(LumenPointerKind.Up, x, y));
        }
        click(5, 5);   // the button's own shape no longer counts
        click(105, 5); // its hidden hitArea does
        Assert.Equal(["release,false"], reports);
    }

    [Fact]
    public void HitTestChecksPointsAndClips()
    {
        var (_, reports) = run("""
            report(clip.hitTest(5, 5, true), clip.hitTest(50, 5), clip.hitTest(clip));
            stop();
            """, beforeFirstFrame: movie => movie.SetNativeFill("clip", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("fill")));
        Assert.Equal(["true,false,true"], reports);
    }

    [Fact]
    public void ArtPreviewSkipsScriptsButAdvancesTimelines()
    {
        var assembled = MoviePackage.Assemble(Movie.Replace("CLASSES", ""), _ => "this.clip._visible = false; stop();");
        var movie = LmbSemanticReader.Read(LmbFile.Parse(assembled.Lmb), validationContext: new LmbSemanticValidationContext(0)).Value;
        var normal = new LumenPlayer(movie, 1280, 720);
        var art = new LumenPlayer(movie, 1280, 720, scriptsEnabled: false);
        Assert.False(normal.InspectDisplayList().Single(clip => clip.Name == "clip").Visible);
        Assert.True(art.InspectDisplayList().Single(clip => clip.Name == "clip").Visible);
        art.Advance();
        Assert.Equal(1, art.CurrentFrame);
        Assert.True(art.InspectDisplayList().Single(clip => clip.Name == "clip").Visible);
    }

    [Fact]
    public void EnterFrameRunsRepeatedlyEvenWhenTimelineIsStopped()
    {
        var (player, reports) = run("this.onEnterFrame = function() { report('tick'); }; stop();");
        Assert.Empty(reports);
        player.Advance();
        player.Advance();
        player.Advance();
        Assert.Equal(Enumerable.Repeat("tick", 3), reports);
        Assert.Equal(0, player.CurrentFrame);
    }

    [Fact]
    public void AttachingAnUnknownExportIsReported()
    {
        // run fails on any diagnostic, with its code.
        var failure = Assert.ThrowsAny<Exception>(() => run("this.attachMovie('No such clip', 'x', 5); stop();"));
        Assert.Contains("LUM_AVM_ATTACH_EXPORT_NOT_FOUND", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NextFrameAndPrevFrameStepOneFrameAndStopThere()
    {
        var (player, reports) = run("""
            clip.gotoAndStop(1);
            clip.prevFrame();
            report(clip._currentframe);
            clip.nextFrame();
            report(clip._currentframe);
            clip.nextFrame();
            clip.nextFrame();
            report(clip._currentframe);
            clip.prevFrame();
            this.onEnterFrame = function() { report(clip._currentframe); };
            stop();
            """);
        player.Advance();
        player.Advance();
        Assert.Equal(["1", "2", "3", "2", "2"], reports);
    }

    [Fact]
    public void AScriptDrawsTextOnItsClipAndMasksItWithTheOneBelow()
    {
        var (player, _) = run("""
            this.createEmptyMovieClip("window", 100);
            var line = this.createEmptyMovieClip("line", 101);
            report(Wd.request("text.draw", "window", "W", "plain", 20, 10));
            report(Wd.request("text.draw", "line", "Hello", "plain", 40, 30));
            line.setMask(window);
            stop();
            """);
        player.Advance();
        var quads = player.CreateRenderSnapshot().Quads;
        Assert.Equal([LumenRenderMaskOperation.Push, LumenRenderMaskOperation.Draw, LumenRenderMaskOperation.Pop], quads.Select(static quad => quad.MaskOperation));
        // The box is centred on the clip.
        Assert.Equal((-20f, -15f, 20f, 15f), (quads[1].TopLeft.X, quads[1].TopLeft.Y, quads[1].BottomRight.X, quads[1].BottomRight.Y));
        Assert.True(LumenTextSurface.TryParse(quads[1].NativeSurface!.Value, out var text, out _, out _, out _, out _, out _));
        Assert.Equal("Hello", text);
    }

    // The walk collects only clips that may have a handler (children first, the highest depth first): one given its first
    // handler while the walk runs still gets its turn if that is yet to come; a clip made meanwhile waits for the next tick.
    [Fact]
    public void AHandlerGivenDuringTheEnterFrameWalkRunsInItsTurn()
    {
        var (player, reports) = run("""
            var low = this.createEmptyMovieClip("low", 101);
            var inner = low.createEmptyMovieClip("inner", 1);
            var giver = this.createEmptyMovieClip("giver", 102);
            var high = this.createEmptyMovieClip("high", 103);
            giver.onEnterFrame = function() {
                report("giver");
                if (_root.given) return;
                _root.given = true;
                high.onEnterFrame = function() { report("high"); };
                inner.onEnterFrame = function() { report("inner"); };
                low.onEnterFrame = function() { report("low"); };
                _root.onEnterFrame = function() { report("root"); };
                var made = _root.createEmptyMovieClip("made", 100);
                made.onEnterFrame = function() { report("made"); };
            };
            stop();
            """);
        player.Advance();
        Assert.Equal(["giver", "inner", "low", "root"], reports);
        reports.Clear();
        player.Advance();
        Assert.Equal(["high", "giver", "inner", "low", "made", "root"], reports);
    }

    // Only branches that changed are walked for the next motion's start: a clip deep in still ones, moved, comes to rest
    // there, and moves from there again.
    [Fact]
    public void AMovedClipStartsItsNextMotionWhereItCameToRest()
    {
        var (player, _) = run("""
            var tick = 0;
            this.onEnterFrame = function() { tick++; if (tick == 3 || tick == 6) clip._x += 10; };
            stop();
            """, beforeFirstFrame: movie => movie.SetNativeFill("clip", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("fill")));
        var moved = new List<float>();
        for (var tick = 0; tick < 7; tick++)
        {
            player.Advance();
            moved.Add(player.CreateRenderSnapshot(1).Quads[0].TopLeft.X - player.CreateRenderSnapshot(0).Quads[0].TopLeft.X);
        }
        Assert.Equal([0, 0, 10, 0, 0, 10, 0], moved);
    }

    [Theory]
    [InlineData("report(1 + 2 * 3, (1 + 2) * 3, 7 % 4, 10 / 4, -3, 2 - 5);", "7,9,3,2.5,-3,-3")]
    // Flash 8's String methods: negative starts from the end where Flash takes them, a missing length to the end.
    [InlineData("var s = '1002340'; report(s.substr(4), s.substr(-3), s.substr(0, 4), s.substr(2, 99));", "340,340,1002,02340")]
    [InlineData("var s = 'Waddamburo'; report(s.substring(4, 1), s.slice(-4), s.slice(1, -4), s.indexOf('d'), s.lastIndexOf('d'), s.indexOf('z'));", "add,buro,addam,2,3,-1")]
    [InlineData("var j = '966 / 11 / 0'.split(' / '); report(j.length, j[0], j[1], j[2]);", "3,966,11,0")]
    [InlineData("report('a::b:'.split(':').join('|'), 'a:b:c'.split(':', 2).join('|'), 'abc'.split('').length);", "a||b|,a|b,3")]
    [InlineData("report('abc'.split()[0], 'abc'.split('b', 0).length);", "abc,0")]
    [InlineData("report('Don'.toUpperCase(), 'KA'.toLowerCase(), 'abc'.substring(1));", "DON,ka,bc")]
    [InlineData("report('a' + 1 + 2, 1 + 2 + 'a', \"x\\ty\", 0x10, 1e3, .5);", "a12,3a,x\ty,16,1000,0.5")]
    [InlineData("report(1 < 2, 2 <= 2, 3 > 4, 4 >= 5, 1 == '1', 1 === '1', 1 != 2, 1 !== 1);", "true,true,false,false,true,false,true,false")]
    [InlineData("report(6 & 3, 6 | 3, 6 ^ 3, ~5, 1 << 4, -16 >> 2, 16 >>> 2, !0);", "2,7,5,-6,16,-4,4,true")]
    [InlineData("var a = 0; var b = (a && report('no')) || 'right'; report(b, a || 0, 1 && 2, null, undefined);", "right,0,2,null,undefined")]
    [InlineData("var n = 5; n += 2; n *= 3; n -= 1; n /= 4; var a = n++; var b = ++n; var c = n--; var d = --n; report(a, b, c, d, n);", "5,7,7,5,5")]
    // Arguments are evaluated last to first, as Flash's own compiler does.
    [InlineData("var n = 0; report(n++, n++, n++);", "2,1,0")]
    [InlineData("var t = 0; for (var i = 0; i < 10; i++) { if (i == 2) continue; if (i == 5) break; t += i; } report(t, i);", "8,5")]
    [InlineData("var i = 0, t = ''; while (i < 3) { t += i; i++; } do { t += 'x'; } while (false); report(t);", "012x")]
    [InlineData("function f(a, b) { return a * b; } var g = function(x) { return f(x, x) + 1; }; report(f(3, 4), g(3), h());"
        + " function h() { return 'hoisted'; }", "12,10,hoisted")]
    [InlineData("function counter() { var n = 0; return function() { n++; return n; }; } var c = counter(); c(); c(); report(c(), counter()(), [counter()][0]());", "3,1,1")]
    [InlineData("var o = { a: 1, 'b c': [10, 20, 30] }; o.d = o.a + 1; o['b c'][1] += 5; o.a++; report(o.a, o.d, o['b c'][1], o['b c'].length);", "2,2,25,3")]
    [InlineData("var o = { n: 2, twice: function() { return this.n * 2; } }; report(o.twice(), [1, 2, 3].length, new Array(1, 2).length);", "4,3,2")]
    [InlineData("function pick(v) { switch (v) { case 1: return 'one'; case 2: case 3: var r = 'few'; break; default: r = 'many'; } return r; }"
        + " report(pick(1), pick(2), pick(3), pick(9));", "one,few,few,many")]
    [InlineData("var t = ''; for (var i = 0; i < 4; i++) { switch (i) { case 1: continue; case 2: t += 'b'; break; } t += i; } report(t);", "0b23")]
    [InlineData("report(true ? 1 : 2, false ? 1 : 2, 1 ? (0 ? 'a' : 'b') : 'c'); // comment\n/* block\ncomment */", "1,2,b")]
    [InlineData("var x: Number = 3; function typed(a: String, b: flash.geom.Point): Void { report(a, x); } typed('t');", "t,3")]
    [InlineData("var o = { a: 1 }; delete o.a; report(o.a, Math.floor(2.7), Math.abs(-4));", "undefined,2,4")]
    // The conversion functions, as Flash's.
    [InlineData("report(String(3) + 'x', String(1.5), String(true), Number('12') + 1, Number(''), isNaN(Number('a')), Boolean(''), Boolean('a'), Boolean(0));",
        "3x,1.5,true,13,0,true,false,true,false")]
    // Objects compare by reference: the same one is equal, two alike are not.
    [InlineData("var a = { n: 1 }; var b = { n: 1 }; var m = {}; m[3] = a; report(a == a, a === a, a == b, m[3] == a, a != b, [] == []);", "true,true,false,true,true,false")]
    [InlineData("var d = new Date(2026, 10, 27, 21, 4, 9); report(d.getFullYear(), d.getMonth(), d.getDate(), d.getDay(), d.getHours(), d.getMinutes(), d.getSeconds());", "2026,10,27,5,21,4,9")]
    [InlineData("var d = new Date(2026, 0, 31, 23, 59); var e = new Date(d.getTime() + 60000); report(e.getMonth(), e.getDate(), e.getHours(), e.getMinutes());", "1,1,0,0")]
    [InlineData("var r = report('first'); report(r, report('second') + 10);", "first|second|1,12")]
    // A function gets this and arguments only when it names them; a nested one gets its own.
    [InlineData("function count() { return arguments.length; } function plain(a) { return a; }"
        + " function outer() { var inner = function() { return arguments.length; }; return inner(1, 2, 3); }"
        + " var o = { n: 4, get: function() { return this.n; }, none: function() { return 'n'; } };"
        + " report(count(1, 2), plain('p'), outer(), o.get(), o.none());", "2,p,3,4,n")]
    // A clip's own property reads back as the action wrote it (Green's song select depends on it), not as stored
    // (alpha and scale go through floats and the clip's matrix).
    [InlineData("clip._alpha = 33.3; clip._xscale = 41.7; clip._rotation = 12.5; report(clip._alpha, clip._xscale, clip._rotation);", "33.3,41.7,12.5")]
    public void ScriptsRun(string script, string expected)
    {
        var (_, reports) = run(script);
        Assert.Equal(expected, string.Join("|", reports));
    }

    [Fact]
    public void AFailedActionStillPlacesTheClipsItMade()
    {
        // The loop never ends: the action stops at the instruction limit, after attachMovie.
        var (player, reports) = run("var made = this.attachMovie('Clip', 'made', 50); report('attached'); while (true) { }", clean: false);
        Assert.Equal(["attached"], reports);
        Assert.NotNull(player.ReadScriptValue("made"));
        Assert.Contains(player.Diagnostics, diagnostic => diagnostic.Code == "LUM_ACTION_LIMIT");
    }

    [Fact]
    public void ClassesBindToClipsAndCallbacksReachTheirMethods()
    {
        const string classes = """
            import flash.external.ExternalInterface;
            class game.Base {
                var steps = 0;
                static var made = 0;
                function Base(start) { steps = start; made++; }
                function step(by) { steps += by; return steps; }
            }
            class Counter extends Base {
                var label = "counter";
                function Counter() { super(10); }
                function step(by) { return super.step(by * 2) + Base.made; } // Inherited members are named in full.
                static function describe(c) { return c.label + ":" + c.steps; }
            }
            class ClipClass extends MovieClip {
                var shown = 0;
                function onEnterFrame() { shown++; }
                function jump() { this.gotoAndStop("go"); return this._currentframe; }
            }
            Object.registerClass("Clip", ClipClass);
            """;
        var (player, reports) = run("""
            var c = new Counter();
            var first = c.step(1);
            var second = c.step(2);
            report(first, second, Counter.describe(c), Base.made);
            var self = this;
            import flash.external.ExternalInterface;
            ExternalInterface.addCallback("Jump", this, function(times) {
                return self.clip.jump() * times + self.clip.shown;
            });
            stop();
            """, classes);
        Assert.Equal("13,17,counter:16,1", Assert.Single(reports));
        player.Advance();
        player.Advance();
        Assert.True(player.TryInvokeCallback("Jump", [LumenHostValue.FromNumber(100)], out var result));
        Assert.Equal(302, result.AsNumber()); // Frame 3 (one-based) * 100 + two onEnterFrame calls.
        Assert.Equal(2, player.InstanceFrame("clip")?.Frame);
        Assert.Equal(0, player.CurrentFrame);
    }

    [Fact]
    public void ClipLabelsFollowTheirParentAndRefreshWhenOnlyTheStyleChanges()
    {
        const string movie = """
            {
              "format": 1, "root": "main",
              "texts": { "label": { "rect": [0, 0, 200, 40], "size": 32 } },
              "sprites": {
                "panel": { "frames": 1, "layers": [
                  { "character": "label", "name": "caption", "keys": [ { "frame": 0 } ] } ] },
                "main": { "frames": 2, "layers": [
                  { "character": "panel", "name": "first", "keys": [ { "frame": 0 } ] },
                  { "character": "panel", "name": "second", "keys": [ { "frame": 1 } ] } ] }
              }
            }
            """;
        var read = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(read.Value, 1280, 720);
        player.SetClipLabel("first", "caption", "A");
        player.SetClipLabel("second", "caption", "B");
        var initial = Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.True(Rendering.LumenTextSurface.TryParse(initial.NativeSurface!.Value, out _, out _, out _, out _, out _, out _, out var original));
        var style = Rendering.LumenTextSurface.SettingsId("""{"fit":"squeeze"}""");
        player.SetClipLabel("first", "caption", "A", style);
        player.Advance(LumenInputSnapshot.Empty);
        var labels = player.CreateRenderSnapshot().Quads.Select(quad =>
        {
            Assert.True(Rendering.LumenTextSurface.TryParse(quad.NativeSurface!.Value, out var text, out _, out _, out _, out _, out _, out var settings));
            return (text, settings);
        }).ToArray();
        Assert.Contains(("A", style), labels);
        Assert.NotEqual(original, style);
        Assert.Contains(("B", original), labels);
    }

    [Fact]
    public void HostReadsClipStateAndUpdatesTheNamedField()
    {
        const string movie = """
            {
              "format": 1, "root": "main",
              "texts": { "label": { "rect": [0, 0, 200, 40], "size": 24, "text": "Test",
                "layers": [{"grow":3,"color":"#000000"},{"color":"#ffffff"}] } },
              "sprites": {
                "panel": { "frames": 3, "layers": [
                  { "character": "label", "name": "caption", "keys": [ { "frame": 0 } ] } ] },
                "main": { "frames": 1, "layers": [
                  { "character": "panel", "name": "panel", "keys": [ { "frame": 0 } ] } ] }
              }
            }
            """;
        var read = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(read.Value, 1280, 720);
        Assert.Equal(1, player.InstanceFrameCount(""));
        Assert.Equal(3, player.InstanceFrameCount("panel"));
        Assert.Equal(0, player.InstanceFrameCount("absent"));
        Assert.True(player.IsInstanceVisible(""));
        player.SetInstanceHidden("panel", true);
        Assert.False(player.IsInstanceVisible("panel/caption"));
        player.SetInstanceHidden("panel", false);
        Assert.True(player.SetInstanceTextStyle("panel/caption", border: 0xff8800));
        Assert.True(player.SetInstanceTextStyle("panel", fill: 0x112233, size: 30));
        player.SetInstanceTransform("panel", 10, 20, scale: false);
        player.SetInstanceTransform("panel", 2, 1, scale: true);
        player.SetInstanceColour("panel", new(1, 1, 1, 0.5f), new(0, 0, 0.25f, 0));
        var quad = Assert.Single(player.CreateRenderSnapshot().Quads);
        Assert.Equal(0.5f, quad.MultiplyColor.Alpha);
        Assert.Equal(0.25f, quad.AddColor.Blue);
        Assert.Equal(400, quad.TopRight.X - quad.TopLeft.X);
        Assert.True(Rendering.LumenTextSurface.TryParse(quad.NativeSurface!.Value, out _, out _, out _, out var size, out _, out var rgb, out var settings));
        Assert.Equal(30, size);
        Assert.Equal(0x112233u, rgb);
        Assert.Contains("#ff8800", Rendering.LumenTextSurface.Settings(settings));
    }

    [Fact]
    public void ATextFieldShowsWhatAScriptSetsInIt()
    {
        var movie = Movie.Replace("CLASSES", "").Replace("\"shapes\":", "\"texts\": { \"label\": { \"rect\": [0, 0, 200, 40], \"size\": 32, "
            + "\"align\": \"center\", \"color\": \"#ff8800\" } }, \"shapes\":")
            .Replace("\"layers\": [ { \"character\": \"clip\"", "\"layers\": [ { \"character\": \"label\", \"name\": \"label\", "
            + "\"keys\": [ { \"frame\": 0, \"x\": 50, \"y\": 60 } ] }, { \"character\": \"clip\"");
        var read = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "this.label.text = 'Time ' + 42; stop();").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        Assert.Empty(read.Diagnostics);
        var player = new LumenPlayer(read.Value, 1280, 720);
        Assert.True(player.Diagnostics.IsEmpty, string.Join(" | ", player.Diagnostics.Select(static each => $"{each.Code}: {each.Message}")));
        var text = Assert.Single(player.CreateRenderSnapshot().Quads, static quad => quad.NativeSurface is not null);
        Assert.True(Rendering.LumenTextSurface.TryParse(text.NativeSurface!.Value, out var shown, out var width, out _, out var size, out var align, out var rgb));
        Assert.Equal(("Time 42", 200f, 32f, 'c', 0xFF8800u), (shown, width, size, align, rgb));
        Assert.Equal((50f, 60f), (text.TopLeft.X, text.TopLeft.Y));
    }

    // A package's field: its own text until something gives one, the Wd state it is bound to over that, a script's over
    // both; its settings ride in the key for the host's styles, and a styled field's quad grows by the style's reach.
    [Fact]
    public void AFieldShowsItsOwnTextThenItsBindThenAScripts()
    {
        LumenPlayer play(string script)
        {
            var movie = Movie.Replace("CLASSES", "").Replace("\"shapes\":", "\"texts\": { \"label\": { \"rect\": [0, 0, 200, 40], \"style\": \"title\", "
                + "\"text\": \"ソングセレクト\", \"bind\": \"song.title\", \"fit\": \"squeeze\" } }, \"shapes\":")
                .Replace("\"layers\": [ { \"character\": \"clip\"", "\"layers\": [ { \"character\": \"label\", \"name\": \"label\", "
                + "\"keys\": [ { \"frame\": 0, \"x\": 50, \"y\": 60 } ] }, { \"character\": \"clip\"");
            var read = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => script).Lmb),
                validationContext: new LmbSemanticValidationContext(0));
            return new LumenPlayer(read.Value, 1280, 720);
        }
        static (string Text, string? Settings, float Left) shown(LumenPlayer player)
        {
            var quad = Assert.Single(player.CreateRenderSnapshot().Quads, static quad => quad.NativeSurface is not null);
            Assert.True(Rendering.LumenTextSurface.TryParse(quad.NativeSurface!.Value, out var text, out _, out _, out _, out _, out _, out var settings));
            return (text, Rendering.LumenTextSurface.Settings(settings), quad.TopLeft.X);
        }
        Rendering.LumenTextSurface.Margin = static _ => 5;
        try
        {
            var player = play("stop();");
            var (text, settings, left) = shown(player);
            Assert.Equal(("ソングセレクト", 45f), (text, left));
            Assert.Contains("\"style\":\"title\"", settings);
            player.Publish("song.title", LumenHostValue.FromString("Senbonzakura"));
            Assert.Equal("Senbonzakura", shown(player).Text);
            Assert.Contains("song.title", player.ProviderNames);
            Assert.Equal("Time", shown(play("this.label.text = 'Time'; stop();")).Text);
        }
        finally
        {
            Rendering.LumenTextSurface.Margin = null;
        }
    }

    [Theory]
    [InlineData("\"bad\": 1", "\"bad\" is no text setting")]
    [InlineData("\"fit\": \"stretch\"", "\"fit\" is clip, shrink, squeeze, wrap or ellipsis")]
    [InlineData("\"layers\": [ { \"color\": \"red\" } ]", "colour like")]
    public void ATextFieldsSettingsAreChecked(string setting, string message)
    {
        var movie = Movie.Replace("CLASSES", "").Replace("\"shapes\":", "\"texts\": { \"label\": { \"rect\": [0, 0, 200, 40], " + setting + " } }, \"shapes\":");
        Assert.Contains(message, Assert.Throws<FormatException>(() => MoviePackage.Assemble(movie, _ => "stop();")).Message);
    }

    [Theory]
    [InlineData("var a = ;", "main.as(1,9): Unexpected ';'.")]
    [InlineData("\n  foo(1;", "main.as(2,8): Expected ',' but found ';'.")]
    [InlineData("for (var k in o) {}", "main.as(1,12): 'for..in' is not supported yet.")]
    [InlineData("try { } catch (e) { }", "main.as(1,1): 'try' is not supported yet.")]
    [InlineData("var s = 'open", "main.as(1,14): This string is never closed.")]
    [InlineData("break;", "main.as(1,1): 'break' is outside a loop.")]
    [InlineData("1 = 2;", "main.as(1,3): Only a variable or a member can be assigned to.")]
    public void MistakesNameTheirPlace(string script, string expected) =>
        Assert.Equal(expected, Assert.Throws<ActionScriptException>(() => run(script)).Message);

    private sealed class Host(Action<LumenHostContext> install) : ILumenHostBinding
    {
        public void Install(LumenHostContext context) => install(context);
    }

    [Fact]
    public void AMovieReadsAndHearsTheProvider()
    {
        var (player, reports) = run("""
            report("start", Wd.has("play.score"), Wd.get("play.score"));
            Wd.on("play.score", function(score) { report("score", score, Wd.get("play.score")); });
            Wd.on("note.judged", function(result, big) { report("judged", result, big); });
            report(Wd.get("play.scroe"));
            stop();
            """);
        Assert.True(player.UsesProvider);
        player.Publish("play.score", LumenHostValue.FromNumber(100));
        player.Publish("play.score", LumenHostValue.FromNumber(100)); // no change: not told again
        player.Emit("note.judged", LumenHostValue.FromString("good"), LumenHostValue.FromBoolean(true));
        player.Emit("combo.milestone", LumenHostValue.FromNumber(100)); // nobody listens
        Assert.Equal(["start,false,undefined", "score,undefined,undefined", "undefined", "score,100,100", "judged,good,true"], reports);
        Assert.Throws<ArgumentException>(() => player.Publish("play.scroe", LumenHostValue.FromNumber(1)));
        Assert.Throws<ArgumentException>(() => player.Emit("play.score"));
    }

    [Fact]
    public void ChangesCountsWhatThePublishedValuesChanged()
    {
        var (player, reports) = run("this.onEnterFrame = function() { report(Wd.changes()); }; stop();");
        player.Advance();
        player.Publish("play.score", LumenHostValue.FromNumber(100));
        player.Advance();
        player.Publish("play.score", LumenHostValue.FromNumber(100)); // the same value: no change
        player.Publish("music.energy", LumenHostValue.FromNumber(0.5)); // music.* changes every frame: not counted
        player.Advance();
        player.PublishItem("row.title", 3, LumenHostValue.FromString("Song"));
        player.Advance();
        Assert.Equal(["0", "1", "1", "2"], reports);
    }

    [Fact]
    public void AWheelEasesItsChildrenAlongThePathAndTellsWhenOneIsGone()
    {
        var (player, reports) = run("""
            var clip = this.clip;
            this.wheel({x: 100, y: 50, radius: 200, spacing: 200, ease: 0.5, fade: 0.5, out: 0.5});
            clip.wheelSet(0, 1, 40);
            clip.onGone = function() { report("gone", this._visible); };
            var tick = 0;
            this.onEnterFrame = function() {
                tick++;
                report(Math.round(clip._x), Math.round(clip._y), Math.round(clip._alpha));
                if (tick == 2) clip.wheelTo(200 * Math.PI / 2, 0); // a quarter turn: straight below the centre
            };
            stop();
            """);
        for (var tick = 0; tick < 12; tick++)
            player.Advance();
        // Set on the rim with 40 out, which halves each tick; then halfway to the quarter turn each tick, fading out.
        Assert.Equal("320,50,100", reports[0]);
        Assert.Equal("310,50,100", reports[1]);
        Assert.Contains("gone,false", reports);
        Assert.Equal("100,250,0", reports[^1]);
    }

    [Fact]
    public void TheProfilerNamesFunctionsByWhatCalledThem()
    {
        var (player, _) = run("this.onEnterFrame = function() { this.work(); }; this.work = function() { var t = 0; for (var i = 0; i < 50; i++) t += i; }; stop();");
        LumenScriptProfiler.Enable(); // ponytail: stays on for the rest of the test run (only timing changes)
        LumenScriptProfiler.Take(10);
        for (var tick = 0; tick < 3; tick++)
        {
            player.Advance();
            LumenScriptProfiler.EndTick();
        }
        var names = LumenScriptProfiler.Take(10).Select(static each => each.Name).ToList();
        Assert.Contains("onEnterFrame", names);
        Assert.Contains("work", names);
    }

    [Fact]
    public void ATweenMovesAClipThenCallsBack()
    {
        var (player, reports) = run("""
            var clip = this.clip;
            clip.tween({ _x: 100, _alpha: 0 }, 4, "linear", function() { report("done", this._x, this._alpha); });
            this.onEnterFrame = function() { report(clip._x); };
            stop();
            """);
        for (var tick = 0; tick < 5; tick++)
            player.Advance();
        // A tween takes its first step at the end of the tick it starts in (here the first frame); each listener sees the
        // tick before's: 25, 50, 75, then done at 100.
        Assert.Equal(["25", "50", "75", "done,100,0", "100", "100"], reports);
    }

    // Each loop alone stays under the per-action limit; together they multiply into a lock the shared budget stops.
    [Fact]
    public void AScriptThatLocksIsStoppedAndNamed()
    {
        LumenScriptWatchdog.Take();
        var (player, reports) = run("""
            function step() { for (var j = 0; j < 1000; j++) {} }
            function spin() { for (var i = 0; i < 100000; i++) step(); }
            this.onEnterFrame = function() { spin(); report("after"); };
            stop();
            """, limits: new LumenRuntimeLimits(maxInstructionsPerEntry: 1_000_000));
        Assert.Null(LumenScriptWatchdog.Take());
        var started = System.Diagnostics.Stopwatch.StartNew();
        player.Advance();
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(2), $"took {started.Elapsed}");
        var hang = LumenScriptWatchdog.Take();
        Assert.NotNull(hang);
        Assert.EndsWith("spin > step", hang.Calls);
        Assert.Null(LumenScriptWatchdog.Take());
    }

    [Fact]
    public void ACompoundAssignmentEvaluatesItsTargetOnce()
    {
        var (_, reports) = run("""
            var a = [10, 20, 30];
            var i = 0;
            a[i++] += 1;
            report(i, a[0], a[1], a[2]);
            var calls = 0;
            function at() { calls++; return a; }
            at()[1] *= 2;
            var used = (at()[2] -= 5);
            report(calls, a[1], a[2], used);
            function inside() { var b = [1, 2]; var j = 0; var old = b[j++]++; return [j, b[0], old]; }
            var r = inside();
            report(r[0], r[1], r[2]);
            stop();
            """);
        Assert.Equal(["1,11,20,30", "2,40,25,25", "1,2,1"], reports);
    }

    [Fact]
    public void WhatTheEngineKnowsIsThereOnTheFirstFrame()
    {
        var (_, reports) = run("""report(Wd.get("result.score", 1)); stop();""",
            beforeFirstFrame: player => player.Publish("result.score", LumenHostValue.FromNumber(1000), 1));
        Assert.Equal(["1000"], reports);
    }

    [Fact]
    public void AMovieReadsAListByIndex()
    {
        var (player, reports) = run("""
            import flash.external.ExternalInterface;
            report("start", Wd.has("dan.exam.value", 0), Wd.get("dan.exam.value", 0));
            Wd.on("dan.exam.value", function(index, value) { report("value", index, value, Wd.get("dan.exam.value", index)); });
            ExternalInterface.addCallback("Late", this, function() {
                Wd.on("dan.exam.value", function(index, value) { report("late", index, value); });
                report("p2", Wd.get("dan.exam.value", 0, 2));
            });
            stop();
            """);
        player.PublishItem("dan.exam.value", 1, LumenHostValue.FromNumber(5));
        player.PublishItem("dan.exam.value", 0, LumenHostValue.FromNumber(3));
        player.PublishItem("dan.exam.value", 0, LumenHostValue.FromNumber(3)); // no change: not told again
        player.PublishItem("dan.exam.value", 0, LumenHostValue.FromNumber(9), 2);
        Assert.True(player.TryInvokeCallback("Late", []));
        player.PublishItem("dan.exam.value", 1, LumenHostValue.Undefined); // gone
        Assert.Equal(["start,false,undefined", "value,1,5,5", "value,0,3,3", "late,0,3", "late,1,5", "p2,9",
            "value,1,undefined,undefined", "late,1,undefined"], reports);
        Assert.Throws<ArgumentException>(() => player.Publish("dan.exam.value", LumenHostValue.FromNumber(1)));
        Assert.Throws<ArgumentException>(() => player.PublishItem("play.score", 0, LumenHostValue.FromNumber(1)));
    }

    [Fact]
    public void ARequestIsTakenOrRefusedWithAReason()
    {
        var (player, reports) = run("""
            import flash.external.ExternalInterface;
            ExternalInterface.addCallback("Ask", this, function(mode) {
                report(Wd.request("session.start", mode));
            });
            ExternalInterface.addCallback("AskWrong", this, function() {
                report(Wd.request("play.combo"));
            });
            stop();
            """);
        Assert.True(player.TryInvokeCallback("Ask", [LumenHostValue.FromString("dan")])); // no screen takes it here
        var asked = new List<string>();
        new Waddamburo.Lumen.Provider.WdRequests("entry").Handle("session.start", arguments =>
        {
            asked.Add(arguments[0].AsString());
            return arguments[0].AsString() == "dan" ? null : "not that one";
        }).Install([player]);
        Assert.True(player.TryInvokeCallback("Ask", [LumenHostValue.FromString("dan")]));
        Assert.True(player.TryInvokeCallback("Ask", [LumenHostValue.FromString("nope")]));
        Assert.True(player.TryInvokeCallback("AskWrong", [])); // a state, not a request
        Assert.Equal(["false", "true", "false", "false"], reports);
        Assert.Equal(["dan", "nope"], asked);
        // A screen takes only its own requests.
        Assert.Throws<ArgumentException>(() => new Waddamburo.Lumen.Provider.WdRequests("song_select").Handle("session.start", static _ => null));
        Assert.Contains("request of entry", new Waddamburo.Lumen.Provider.WdRequests("song_select").Take("session.start", []));
    }

    [Fact]
    public void AListenerHearsAValueAlreadyThere()
    {
        var (player, reports) = run("""
            import flash.external.ExternalInterface;
            ExternalInterface.addCallback("Late", this, function() {
                Wd.on("play.combo", function(combo) { report(combo); });
            });
            stop();
            """);
        Assert.True(player.UsesProvider); // its scripts name Wd: one of ours before it has asked anything
        player.Publish("play.combo", LumenHostValue.FromNumber(7));
        Assert.True(player.TryInvokeCallback("Late", []));
        Assert.Equal(["7"], reports);
    }

    [Fact]
    public void AMovieAsksForItsOwnDrumOrAPlayerByNumber()
    {
        var (player, reports) = run("""
            Wd.on("play.score", function(score) { report("mine", score); });
            Wd.on("play.score", function(score) { report("p2", score, Wd.get("play.score", 2), Wd.get("play.score")); }, 2);
            Wd.on("drum.hit", function(side, part) { report("hit2", side, part); }, 2);
            stop();
            """);
        player.Publish("play.score", LumenHostValue.FromNumber(10));
        player.Publish("play.score", LumenHostValue.FromNumber(20), 2);
        player.Emit("drum.hit", LumenHostValue.FromString("left"), LumenHostValue.FromString("don"));
        player.EmitFor(2, "drum.hit", LumenHostValue.FromString("right"), LumenHostValue.FromString("ka"));
        Assert.Equal(["mine,undefined", "p2,undefined,undefined,undefined", "mine,10", "p2,20,20,10", "hit2,right,ka"], reports);
    }

    [Fact]
    public void AMovieOfNoDrumGetsPlayerOne()
    {
        var (player, reports) = run("""
            Wd.on("play.score", function(score) { report(score, Wd.get("play.score")); });
            stop();
            """);
        player.Publish("play.score", LumenHostValue.FromNumber(2), 2);
        player.Publish("play.score", LumenHostValue.FromNumber(1), 1);
        Assert.Equal(["undefined,undefined", "1,1"], reports);
    }

    [Fact]
    public void ClipShaderAndParamsFlowToRenderedQuads()
    {
        var (player, reports) = run("""
            this.clip._shader = "pulse";
            this.clip.setShaderParam(0, 1, 2, 3, 4);
            this.clip.setShaderParam(1, 5, 6, 7, 8);
            report(this.clip._shader);
            stop();
            """, beforeFirstFrame: static p => p.SetNativeFill("clip", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("box")));
        Assert.Equal(["pulse"], reports);
        var snapshot = player.CreateRenderSnapshot();
        Assert.NotEmpty(snapshot.Quads);
        Assert.All(snapshot.Quads, static quad =>
        {
            Assert.Equal("pulse", quad.Shader?.Name);
            Assert.Equal(new System.Numerics.Vector4(1, 2, 3, 4), quad.Shader?.Param0);
            Assert.Equal(new System.Numerics.Vector4(5, 6, 7, 8), quad.Shader?.Param1);
        });
    }

    [Fact]
    public void PooledCallArgumentsNeverReachWhatAScriptKept()
    {
        // Math and host calls hand their argument arrays back for reuse; what a script kept (arguments, an array
        // literal, a nested call's result) must not change when later calls of the same size reuse them.
        var (_, reports) = run("""
            function keep() { return arguments; }
            var kept = keep(1, 2);
            var list = [3, 4];
            var low = Math.min(Math.max(5, 6), Math.min(7, 8));
            for (var i = 0; i < 50; i++) Math.max(i, i + 1);
            report(kept[0] + "," + kept[1] + "," + list[0] + "," + list[1] + "," + low + "," + Math.abs(-9));
            stop();
            """);
        Assert.Equal(["1,2,3,4,6,9"], reports);
    }

    [Fact]
    public void ShaderParamsSetBeforeTheShaderAreKeptAndClearingDrawsDefault()
    {
        var (player, reports) = run("""
            this.clip.setShaderParam(0, 1, 2, 3, 4);
            this.clip._shader = "pulse";
            report(this.clip._shader);
            stop();
            """, beforeFirstFrame: static p => p.SetNativeFill("clip", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("box")));
        Assert.Equal(["pulse"], reports);
        Assert.All(player.CreateRenderSnapshot().Quads,
            static quad => Assert.Equal(new System.Numerics.Vector4(1, 2, 3, 4), quad.Shader?.Param0));
        var (cleared, _) = run("""
            this.clip._shader = "pulse";
            this.clip._shader = "";
            stop();
            """, beforeFirstFrame: static p => p.SetNativeFill("clip", new Waddamburo.Lumen.Rendering.LumenNativeSurfaceKey("box")));
        Assert.All(cleared.CreateRenderSnapshot().Quads, static quad => Assert.Null(quad.Shader));
    }
}
