using Waddamburo.App.Gameplay;
using Waddamburo.App.Home;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;

namespace Waddamburo.App.Tests;

public sealed class GreenVisualTests
{
    [Fact]
    public void EverySwitchDefaultsOnAndCanBeSavedIndependently()
    {
        var defaults = new ArcadeSettings();
        var rows = new[] { SettingsPage.Stage, SettingsPage.Lane, SettingsPage.Hud }
            .SelectMany(page => SettingsCatalog.On(page, defaults)).ToArray();
        var options = ArcadeSettings.GreenVisualOptions().ToArray();
        Assert.Equal(Enum.GetValues<GreenVisual>().Length - 1, rows.Length);
        Assert.Equal(rows.Length, options.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var (visual, key) = options[i];
            Assert.NotEmpty(row.Hint);
            Assert.Equal(1, row.Get(defaults));
            var changed = row.Set(defaults, row.Step(1, 1));
            Assert.Equal(visual, changed.HiddenGreenVisuals);
            Assert.Equal(visual, ArcadeSettings.Parse($"{key} = false").HiddenGreenVisuals);
            Assert.Equal(GreenVisualPreset.Custom, changed.VisualPreset);
            Assert.Equal(defaults with { VisualPreset = GreenVisualPreset.Custom }, row.Set(changed, 1));
        }
    }

    [Fact]
    public void PresetsChangeOnlyTheRequestedEffectsAndKeepCustomEdits()
    {
        var full = new ArcadeSettings();
        var preset = SettingsCatalog.On(SettingsPage.GreenVisuals, full).Single(row => row.Label == Strings.T("settings.green_visual_preset"));
        ArcadeSettings next(ArcadeSettings settings) => preset.Set(settings, preset.Step(preset.Get(settings), 1));
        Assert.Equal(GreenVisualPreset.Full, full.VisualPreset);
        var simple = next(full);
        var reduced = GreenVisual.HitRings | GreenVisual.Flights | GreenVisual.Great;
        Assert.Equal(reduced, simple.HiddenGreenVisuals);
        var super = next(simple);
        Assert.Equal(reduced | GreenVisual.Dancers | GreenVisual.Runners | GreenVisual.GoGo, super.HiddenGreenVisuals);
        var custom = SettingsCatalog.On(SettingsPage.Stage, super).First().Set(super, 0);
        Assert.Equal(GreenVisualPreset.Custom, custom.VisualPreset);
        Assert.Equal(super.HiddenGreenVisuals | GreenVisual.Background, custom.HiddenGreenVisuals);
        var restored = next(custom);
        Assert.Equal(GreenVisual.None, restored.HiddenGreenVisuals);
        Assert.Equal(custom, next(next(next(restored))));
    }

    [Theory]
    [InlineData("green_show_background = false\ngreen_visual_preset = simple")]
    [InlineData("green_visual_preset = simple\ngreen_show_background = false")]
    public void PresetAndCustomSwitchesLoadInEitherOrder(string config)
    {
        var settings = ArcadeSettings.Parse(config);
        Assert.True(settings.Shows(GreenVisual.Background));
        Assert.False(settings.Shows(GreenVisual.Great));
        Assert.Equal(GreenVisual.Background, (settings with { VisualPreset = GreenVisualPreset.Custom }).HiddenGreenVisuals);
    }

    [Theory]
    [InlineData("dance_b_10_01", GreenVisual.Dancers)]
    [InlineData("bg_normal_b_01", GreenVisual.Background)]
    [InlineData("chibi_dojo", GreenVisual.Runners)]
    [InlineData("gage_katsu_2p_easy", GreenVisual.Gauge)]
    [InlineData("gage_fire_2p", GreenVisual.Gauge | GreenVisual.GaugeFire)]
    [InlineData("score_add_katsu_2p", GreenVisual.ScorePopups)]
    [InlineData("ai_lane", GreenVisual.None)]
    [InlineData("lane_hit", GreenVisual.None)]
    [InlineData("onp_don", GreenVisual.None)]
    [InlineData("action_fusen_1p", GreenVisual.None)]
    public void StageVariantsAndBothLanesUseTheSameControls(string movie, GreenVisual expected) =>
        Assert.Equal(expected, GreenGameplayVisuals.ForRole(GameplaySceneComposition.Role(movie)));
}
