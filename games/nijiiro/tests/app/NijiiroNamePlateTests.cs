using Waddamburo.Formats.Lmb;
using Waddamburo.Formats.Package;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;

namespace Waddamburo.App.Tests;

public sealed class NijiiroNamePlateTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(0, 2, 2)]
    [InlineData(1, 3, 3)]
    [InlineData(0, 999, 0)]
    public void TitleAndPlayerStayOnTheirSelectedFrames(int side, int plate, int expected)
    {
        const string movie = """
            {
              "format": 1, "root": "root",
              "texts": { "label": { "rect": [0,0,100,30], "size": 20, "text": "" } },
              "sprites": {
                "background": { "frames": 4, "labels": {"wood":0,"rainbow":1,"gold":2,"purple":3}, "layers":[] },
                "board": { "frames": 4, "labels": {"1p_coin":0,"2p_coin":1,"1p_shougou":2,"2p_shougou":3},
                  "layers": [
                    {"character":"background","name":"title_instance","keys":[{"frame":0}]},
                    {"character":"label","name":"text_name","keys":[{"frame":0}]},
                    {"character":"label","name":"text_title","keys":[{"frame":0}]}
                  ] },
                "root": { "frames":1, "layers":[{"character":"board","name":"main","keys":[{"frame":0}]}] }
              }
            }
            """;
        var definition = LmbSemanticReader.Read(LmbFile.Parse(MoviePackage.Assemble(movie, _ => "").Lmb),
            validationContext: new LmbSemanticValidationContext(0));
        var player = new LumenPlayer(definition.Value, 1280, 720);
        player.Advance(LumenInputSnapshot.Empty);
        NijiiroGameplaySkin.SetNamePlate(player, side, "Sample", "Champion", plate);
        for (var frame = 0; frame < 17; frame++) player.Advance(LumenInputSnapshot.Empty);
        Assert.Equal((side + 2, false), player.InstanceFrame("main"));
        Assert.Equal((expected, false), player.InstanceFrame("main/title_instance"));
        var labels = player.CreateRenderSnapshot().Quads.Select(q => q.NativeSurface?.Value).ToArray();
        Assert.Contains(labels, key => key?.EndsWith(":Sample", StringComparison.Ordinal) == true);
        Assert.Contains(labels, key => key?.EndsWith(":Champion", StringComparison.Ordinal) == true);
        NijiiroGameplaySkin.SetNamePlate(player, side, "Guest", "", 0);
        Assert.Equal((side, false), player.InstanceFrame("main"));
        Assert.False(player.IsInstanceVisible("main/title_instance"));
    }
}
