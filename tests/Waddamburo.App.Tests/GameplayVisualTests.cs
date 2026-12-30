using Waddamburo.App.Gameplay;
using Waddamburo.App.Home;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;

namespace Waddamburo.App.Tests;

public sealed class GameplayVisualTests
{
    [Fact]
    public void EverySwitchDefaultsOnAndCanBeSavedIndependently()
    {
        var defaults = new ArcadeSettings();
        var rows = new[] { SettingsPage.Stage, SettingsPage.Lane, SettingsPage.Hud }
            .SelectMany(page => SettingsCatalog.On(page, defaults)).ToArray();
        var options = ArcadeSettings.VisualOptions().ToArray();
        Assert.Equal(Enum.GetValues<GameplayVisual>().Length - 1, rows.Length);
        Assert.Equal(rows.Length, options.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var (visual, key) = options[i];
            Assert.NotEmpty(row.Hint);
            Assert.Equal(1, row.Get(defaults));
            var changed = row.Set(defaults, row.Step(1, 1));
            Assert.Equal(visual, changed.HiddenVisuals);
            Assert.Equal(visual, ArcadeSettings.Parse($"{key} = false").HiddenVisuals);
            Assert.Equal(GameplayVisualPreset.Custom, changed.Visuals.Preset);
            Assert.Equal(defaults with { GreenVisuals = new(GameplayVisualPreset.Custom, GameplayVisual.None) }, row.Set(changed, 1));
        }
    }

    [Fact]
    public void PresetsChangeOnlyTheRequestedEffectsAndKeepCustomEdits()
    {
        var full = new ArcadeSettings();
        var preset = SettingsCatalog.On(SettingsPage.Visuals, full).Single(row => row.Label == Strings.T("settings.green_visual_preset"));
        ArcadeSettings next(ArcadeSettings settings) => preset.Set(settings, preset.Step(preset.Get(settings), 1));
        Assert.Equal(GameplayVisualPreset.Full, full.Visuals.Preset);
        var simple = next(full);
        var reduced = GameplayVisual.HitRings | GameplayVisual.Flights | GameplayVisual.Great;
        Assert.Equal(reduced, simple.HiddenVisuals);
        var super = next(simple);
        Assert.Equal(reduced | GameplayVisual.Dancers | GameplayVisual.Runners | GameplayVisual.GoGo, super.HiddenVisuals);
        var custom = SettingsCatalog.On(SettingsPage.Stage, super).First().Set(super, 0);
        Assert.Equal(GameplayVisualPreset.Custom, custom.Visuals.Preset);
        Assert.Equal(super.HiddenVisuals | GameplayVisual.Background, custom.HiddenVisuals);
        var restored = next(custom);
        Assert.Equal(GameplayVisual.None, restored.HiddenVisuals);
        Assert.Equal(custom, next(next(next(restored))));
    }

    [Theory]
    [InlineData("green_show_background = false\ngreen_visual_preset = simple")]
    [InlineData("green_visual_preset = simple\ngreen_show_background = false")]
    public void PresetAndCustomSwitchesLoadInEitherOrder(string config)
    {
        var settings = ArcadeSettings.Parse(config);
        Assert.True(settings.Shows(GameplayVisual.Background));
        Assert.False(settings.Shows(GameplayVisual.Great));
        Assert.Equal(GameplayVisual.Background, settings.GreenVisuals.CustomHidden);
    }

    [Fact]
    public void EachGameKeepsItsOwnVisualsAndLayouts()
    {
        var green = ArcadeSettings.Parse("frontend = green\ngreen_show_dancers = false\nnijiiro_show_gauge = false\nlayout = a\nnijiiro_layout = b\nnijiiro_layout_2p = c");
        var nijiiro = green with { Frontend = FrontendKind.Nijiiro };
        Assert.Equal(GameplayVisual.Dancers, green.HiddenVisuals);
        Assert.Equal(GameplayVisual.Gauge, nijiiro.HiddenVisuals);
        Assert.Equal(("a", (string?)null), (green.ActiveLayout(false), green.ActiveLayout(true)));
        Assert.Equal(("b", "c"), (nijiiro.ActiveLayout(false), nijiiro.ActiveLayout(true)));
        var changed = nijiiro.WithVisibility(GameplayVisual.Bars, false).WithActiveLayout(true, "d") with { Frontend = FrontendKind.Green };
        Assert.Equal(green.HiddenVisuals, changed.HiddenVisuals);
        Assert.Equal((green.Layout, green.Layout2P, "d"), (changed.Layout, changed.Layout2P, changed.NijiiroLayout2P));
    }

    [Theory]
    [InlineData("dance_b_10_01", GameplayVisual.Dancers)]
    [InlineData("bg_normal_b_01", GameplayVisual.Background)]
    [InlineData("chibi_dojo", GameplayVisual.Runners)]
    [InlineData("gage_katsu_2p_easy", GameplayVisual.Gauge)]
    [InlineData("gage_fire_2p", GameplayVisual.Gauge | GameplayVisual.GaugeFire)]
    [InlineData("score_add_katsu_2p", GameplayVisual.ScorePopups)]
    [InlineData("ai_lane", GameplayVisual.None)]
    [InlineData("lane_hit", GameplayVisual.None)]
    [InlineData("onp_don", GameplayVisual.None)]
    [InlineData("action_fusen_1p", GameplayVisual.None)]
    public void StageVariantsAndBothLanesUseTheSameControls(string movie, GameplayVisual expected) =>
        Assert.Equal(expected, GameplayVisuals.ForRole(GameplaySceneComposition.Role(movie)));
}
