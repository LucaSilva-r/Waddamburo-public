using Waddamburo.App.Gameplay;
using Waddamburo.Game.Flow;
using Waddamburo.App.Home;
using static Waddamburo.App.Gameplay.TaikoGameplayPresentation;

namespace Waddamburo.App.Tests;

public sealed class VideoLaneTests
{
    private static readonly GameplayVideoLayer Full = new(16f / 9, false, .2f, Bottom: true, LaneOpacity: .6f);

    [Fact]
    public void VideoPercentagesStepOnePointAtATime()
    {
        var settings = new ArcadeSettings { BackgroundVideoDim = 43, VideoLaneOpacity = 63, VideoUiOpacity = 37 };
        var rows = SettingsCatalog.On(SettingsPage.Video, settings).ToArray();
        foreach (var value in new[] { 43, 63, 37 })
        {
            var row = Assert.Single(rows, r => r.Get(settings) == value);
            Assert.Equal(value + 1, row.Step(value, 1));
            Assert.Equal(value - 1, row.Step(value, -1));
        }
    }

    [Theory]
    [InlineData("lane_obi", true)]
    [InlineData("player_name", true)]
    [InlineData("song_info", true)]
    [InlineData("gage_fire_1p", true)]
    [InlineData("gage_don_1p_normal", true)]
    [InlineData("score_add_don_1p", true)]
    [InlineData("lane", false)]
    [InlineData("lane_hit", false)]
    [InlineData("lane_hit_effect", false)]
    [InlineData("onp_don", false)]
    [InlineData("action_fusen_1p", false)]
    public void UiOpacityLeavesTheLaneAndPlayableCuesIndependent(string role, bool fades) =>
        Assert.Equal(fades, (GreenGameplayVisuals.ForRole(role) & VideoHud) != 0);

    [Fact]
    public void FullVideoKeepsItsLaneThroughPreRollAndFades()
    {
        Assert.Equal((372f, .6f), VideoLayout(Full, 1));
        Assert.Equal((366f, .6f), VideoLayout(Full, 1, 354));
        Assert.Equal((388f, .6f), VideoLayout(Full with { Squeezed = true }, 1, 332));
        Assert.Equal((372f, .6f), VideoLayout(Full with { Shown = false, Fade = 0 }, 1));
        Assert.Equal((0f, .6f), VideoLayout(Full with { Bottom = false }, 1));
        Assert.Equal((372f, 1f), VideoLayout(Full with { LaneOpacity = 1 }, 1));
    }

    [Fact]
    public void OtherCompositionsKeepTheDefaultField()
    {
        Assert.Equal((0f, 1f), VideoLayout(null, 1));
        Assert.Equal((0f, 1f), VideoLayout(Full, 2));
        Assert.Equal((0f, 1f), VideoLayout(Full with { UnderLane = true }, 1));
        Assert.Equal((0f, 1f), VideoLayout(Full with { Area = (20, 20, 320, 180) }, 1));
        Assert.Equal((0f, 1f), VideoLayout(Full with { HidesDancers = true }, 1));
    }

    [Theory]
    [InlineData(960, false, 160, 90, .125f, 0)]
    [InlineData(1280, true, 0, 90, .125f, 0)]
    [InlineData(1280, false, 0, 0, 0, 0)]
    [InlineData(1680, false, -200, 0, 0, .11904762f)]
    [InlineData(2560, false, -640, 0, 0, .25f)]
    public void ScalingUsesTheVisibleStage(float width, bool squeezed, float left, float fitTop, float u, float v)
    {
        var video = Full with { Squeezed = squeezed };
        var cover = VideoQuad(video, width);
        Assert.Equal(left, cover.TopLeft.X);
        Assert.Equal(0f, cover.TopLeft.Y);
        Assert.Equal(u, cover.TopLeft.U, 5);
        Assert.Equal(v, cover.TopLeft.V, 5);

        var fit = VideoQuad(video with { Scaling = VideoScaling.Fit }, width);
        Assert.Equal(Math.Max(0, left), fit.TopLeft.X, 3);
        Assert.Equal(fitTop, fit.TopLeft.Y, 3);
        Assert.Equal(1280f - Math.Max(0, left), fit.BottomRight.X, 3);
        Assert.Equal(720f - fitTop, fit.BottomRight.Y, 3);
        Assert.Equal((0f, 0f), (fit.TopLeft.U, fit.TopLeft.V));

        var stretch = VideoQuad(video with { Scaling = VideoScaling.Stretch }, width);
        Assert.Equal((left, 0f, 0f, 0f), (stretch.TopLeft.X, stretch.TopLeft.Y, stretch.TopLeft.U, stretch.TopLeft.V));
        Assert.Equal((1280 - left, 720f, 1f, 1f), (stretch.BottomRight.X, stretch.BottomRight.Y, stretch.BottomRight.U, stretch.BottomRight.V));
    }

    [Fact]
    public void FitRespectsTheLaneAndAuthoredBoxes()
    {
        var video = Full with { Scaling = VideoScaling.Fit, UnderLane = true };
        var below = VideoQuad(video, 1280);
        Assert.Equal(348f, below.TopLeft.Y);
        Assert.Equal(720f, below.BottomRight.Y);
        Assert.Equal(372 * video.Aspect, below.BottomRight.X - below.TopLeft.X, 3);
        var box = VideoQuad(video with { Area = (20, 30, 320, 180) }, 1680);
        Assert.Equal((20f, 30f, 340f, 210f), (box.TopLeft.X, box.TopLeft.Y, box.BottomRight.X, box.BottomRight.Y));
    }
}
