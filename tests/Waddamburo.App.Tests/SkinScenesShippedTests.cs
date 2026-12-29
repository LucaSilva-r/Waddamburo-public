using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Runtime;
using Waddamburo.App.Frontends;
using Waddamburo.Game.Scenes;

namespace Waddamburo.App.Tests;

public sealed partial class SkinScenesShippedTests
{

    [Fact]
    public void DrumheadHidesOnlyTheDecorativeRingsForFullScreenVideos()
    {
        var folder = Path.Combine(Movies(), "enso_system", "common", "lane_obi");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        foreach (var video in new[] { false, true, false })
        {
            player.Publish("play.fullScreenVideo", LumenHostValue.FromBoolean(video));
            player.Advance();
            foreach (var ring in new[] { "ring0", "ring1", "ring2" })
                Assert.Equal(!video, player.IsInstanceVisible(ring));
            Assert.True(player.IsInstanceVisible("disc"));
        }
    }

    [Theory]
    [InlineData("movies")]
    [InlineData("skins/starter")]
    public void GameplaySceneryIsSeparateFromTheLane(string skin)
    {
        var root = Path.Combine(Path.GetDirectoryName(Movies())!, skin);
        var scenes = SkinScenes.Find([root]);
        Assert.NotNull(scenes);
        var background = Assert.Single(scenes.Layers("gameplay")!, layer => layer.Role == LayerRoles.Background);
        Assert.True(File.Exists(Path.Combine(root, background.Movie, "movie.json")));

        var folder = Path.Combine(root, "enso_system", "common", "lane");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        player.Advance();
        Assert.True(player.TryInspectBounds("", out var strip));
        Assert.Equal(176f, strip.Height, 1);
    }

    [Fact]
    public void OptionalModalButtonsFollowThePublishedChoices()
    {
        var folder = Path.Combine(Path.GetDirectoryName(Movies())!, "samples", "modal", "indicator", "modal");
        var movie = assemble(folder);
        var read = LmbSemanticReader.Read(LmbFile.Parse(movie.Lmb),
            validationContext: new LmbSemanticValidationContext(movie.TextureFiles.Length));
        var player = new LumenPlayer(read.Value, 1280, 720);
        var calls = new List<string>();
        player.RequestHandler = (name, args) =>
        {
            calls.Add(name + " " + args[0].AsNumber());
            return null;
        };
        player.Publish("modal.title", LumenHostValue.FromString("Replay"));
        player.Publish("modal.message", LumenHostValue.FromString("Choose an action"));
        for (var i = 0; i < 3; i++)
            player.PublishItem("modal.label", i, LumenHostValue.FromString($"Choice {i}"));
        void show(int revision, int count)
        {
            player.Publish("modal.revision", LumenHostValue.FromNumber(revision));
            player.Publish("modal.count", LumenHostValue.FromNumber(count));
            player.Publish("modal.selected", LumenHostValue.FromNumber(count - 1));
            player.Advance();
        }
        void tap(int y)
        {
            player.SendPointer(new(LumenPointerKind.Down, 640, y));
            player.SendPointer(new(LumenPointerKind.Up, 640, y));
        }
        show(1, 3);
        tap(338);
        tap(408);
        tap(478);
        show(2, 1);
        tap(478);
        tap(408);
        show(3, 2);
        tap(373);
        tap(443);
        Assert.Equal(["modal.drawn 1", "modal.press 0", "modal.press 1", "modal.press 2",
            "modal.drawn 2", "modal.press 0", "modal.drawn 3", "modal.press 0", "modal.press 1"], calls);
    }

    // The repository's movies/, found up from the test's own folder (a CI build maps source paths to /_/).
    private static string Movies()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "Waddamburo.slnx")))
                return Path.Combine(folder.FullName, "movies");
        throw new DirectoryNotFoundException("The repository root (Waddamburo.slnx) was not found.");
    }

    private static string[] Describe(SceneDefinition scene) =>
        [scene.Id.ToString()!, .. scene.Layers.Select(static layer => $"{layer.ArchiveId} {layer.MovieId} {layer.HostId} {layer.Transform.X},{layer.Transform.Y}")];

    // The skin's scenes.json was written from the built-in screens: until a skin changes it, the screens are the same.
    [Fact]
    public void TheShippedScenesAreTheBuiltInScreens()
    {
        var scenes = SkinScenes.Find([Movies()]);
        Assert.NotNull(scenes);
        var builtIn = new WaddamburoScreens();
        var skinned = new WaddamburoScreens { Skin = scenes };
        foreach (var screens in new Func<WaddamburoScreens, SceneDefinition>[]
        {
            static screens => screens.SongSelect([0]), static screens => screens.SongSelect([1, 0]), static screens => screens.DaniSelect(1),
            static screens => screens.Results, static screens => screens.DaniResults, static screens => screens.Rainbow,
            static screens => screens.Shutter, static screens => screens.Fade, static screens => screens.DanCover,
            static screens => screens.DanExitCover, static screens => screens.DanShutter,
        })
            Assert.Equal(Describe(screens(builtIn)), Describe(screens(skinned)));
        Assert.Equal(builtIn.Initial([]).SelectMany(Describe), skinned.Initial([]).SelectMany(Describe));
    }
    // As the game reads a skin's movie: its shared parts ("parts:name") copied in, their scripts read from the parts folder.
    private static Waddamburo.Formats.Package.MoviePackage.Assembled assemble(string folder)
    {
        var parts = Waddamburo.Formats.Package.MovieParts.FolderOf(folder);
        var json = Waddamburo.Formats.Package.MovieParts.Resolve(File.ReadAllText(Path.Combine(folder, "movie.json")),
            () => parts is null ? null : File.ReadAllText(Path.Combine(parts, "movie.json")));
        return Waddamburo.Formats.Package.MoviePackage.Assemble(json, file => file.StartsWith(Waddamburo.Formats.Package.MovieParts.Prefix, StringComparison.Ordinal)
            ? File.ReadAllText(Path.Combine(parts!, file[Waddamburo.Formats.Package.MovieParts.Prefix.Length..]))
            : File.ReadAllText(Path.Combine(folder, file)));
    }
}

public sealed class SkinPlaceTests
{
    // An ensolayout.bin as Green's: every point at (0, 184).
    private static byte[] greenLike()
    {
        const string signature = "serialization::archive";
        var data = new byte[0x35 + 28 * 12];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data, (uint)signature.Length);
        System.Text.Encoding.ASCII.GetBytes(signature).CopyTo(data, 4);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0x31), 28);
        for (var index = 0; index < 28; index++)
        {
            var record = data.AsSpan(0x35 + index * 12, 12);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(record, index);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleBigEndian(record[4..], 0);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleBigEndian(record[8..], 184);
        }
        return data;
    }

    // A place moves that movie alone: the lane moves, its gauge stays at the layout's place; the second lane keeps its own.
    [Fact]
    public void ThePlacesMoveEachGameplayMovieOnItsOwn()
    {
        var screens = new WaddamburoScreens
        {
            Skin = SkinScenes.Parse("""{ "format": 1, "scenes": { "gameplay": { "layers": [], "places": { "lane": { "x": 300, "y": 280, "rotation": 5 } } } } }"""),
        };
        var layout = WaddamburoScreens.Layout; // the standard one, the lane at the left edge as Green's data has it
        var scene = screens.Gameplay(Waddamburo.Game.Scenes.FlowScenes.Gameplay, new Random(1), layout);
        var lane = scene.Layers.Single(static layer => layer.MovieId == "lane/lane.lm");
        Assert.Equal((300f, 280f), (lane.Transform.X, lane.Transform.Y));
        Assert.NotEqual(0, lane.Transform.M12);
        var gauge = scene.Layers.First(static layer => layer.MovieId.StartsWith("gage_don_1p_", StringComparison.Ordinal));
        Assert.Equal((layout[14].X, layout[14].Y), (gauge.Transform.X, gauge.Transform.Y));
        // The game data's own ensolayout.bin (Green's puts the lane's point at 0, 184) moves nothing of ours: our movies
        // are made for Waddamburo's layout.
        var green = Waddamburo.Formats.Layout.EnsoLayout.Parse(greenLike());
        var onGreen = screens.Gameplay(Waddamburo.Game.Scenes.FlowScenes.Gameplay, new Random(1), green);
        var greenGauge = onGreen.Layers.First(static layer => layer.MovieId.StartsWith("gage_don_1p_", StringComparison.Ordinal));
        Assert.Equal((layout[14].X, layout[14].Y), (greenGauge.Transform.X, greenGauge.Transform.Y));
        var two = screens.Gameplay(Waddamburo.Game.Scenes.FlowScenes.Gameplay, new Random(1), layout, twoPlayers: true);
        Assert.Single(two.Layers, static layer => layer.MovieId == "lane/lane.lm" && layer.Transform.X == 300);
    }
}
