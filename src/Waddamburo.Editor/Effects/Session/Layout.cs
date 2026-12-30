using System.Collections.Immutable;
using ImGuiNET;
using Waddamburo.Catalog;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Editor;

/// <summary>Layout mode: the player's gameplay layout, every value constant (a single key at beat 0).</summary>
public sealed partial class EffectsEditorSession
{
    /// <summary>Where a game's 4:3 screen puts one element (without its *_p2): the factors on its height and size, and its move.</summary>
    public delegate (double Height, double Scale, double X, double Y) FourThreePlace(string element, bool twoPlayers, bool lower);

    private readonly FourThreePlace _fourThree;

    // The elements a layout can change: a two-player layout's second lane as *_p2 too.
    private readonly string[] _layoutTargets;
    private readonly bool _twoPlayerLayout;

    private static string[] layoutTargets(bool twoPlayers) => [.. ChartMods.Elements, "notes",
            .. twoPlayers ? ChartMods.Elements.Where(static t => t != "camera").Append("notes").Select(static t => t + ChartMods.SecondLane) : []];

    /// <summary>The editor's 4:3 adjustment applied to stock values, without a layout file.</summary>
    public static IReadOnlyDictionary<string, ImmutableArray<ChartModKeyframe>> FourThreePreset(bool twoPlayers, FourThreePlace? place = null) =>
        aspectValues(layoutTargets(twoPlayers), twoPlayers, place ?? GreenFourThree, true, key => ChartMods.Default(key[(key.IndexOf('.') + 1)..]))
            .ToImmutableDictionary(pair => pair.Key, pair => ImmutableArray.Create(new ChartModKeyframe(0, pair.Value)));

    private static Dictionary<string, double> aspectValues(string[] targets, bool twoPlayers, FourThreePlace place, bool fourThree,
        Func<string, double> current)
    {
        var values = new Dictionary<string, double> { ["camera.aspect"] = fourThree ? .75 : 1 };
        foreach (var target in targets)
        {
            var (height, scale, x, y) = place(ChartMods.BaseTarget(target), twoPlayers, target.EndsWith(ChartMods.SecondLane, StringComparison.Ordinal));
            if (height != 1)
                values[target + ".scaley"] = current(target + ".scaley") * (fourThree ? height : 1 / height);
            if (scale != 1)
                values[target + ".scale"] = current(target + ".scale") * (fourThree ? scale : 1 / scale);
            if (x != 0)
                values[target + ".x"] = current(target + ".x") + (fourThree ? x : -x);
            if (y != 0)
                values[target + ".y"] = current(target + ".y") + (fourThree ? y : -y);
        }
        return values;
    }

    /// <summary>Green's 4:3 screen. Nijiiro's starts from it (its module).</summary>
    public static (double Height, double Scale, double X, double Y) GreenFourThree(string element, bool twoPlayers, bool lower) =>
        (FourThreeHeight(element, twoPlayers), FourThreeScale(element), element is "board" or "playfield" ? -LaneShift : 0,
            FourThreeOffsetY(lower ? element + ChartMods.SecondLane : element, twoPlayers));

    // Extend the scenery past the lane seams. Two lanes meet in the middle, so the
    // top and bottom strips both have more space to cover than the solo top strip.
    internal static double FourThreeHeight(string target, bool twoPlayers) => ChartMods.BaseTarget(target) switch
    {
        "donbg" => twoPlayers ? 1.33 : 1.23,
        "background" when !twoPlayers => 1.10,
        "camera" or "background" or "fever" or "stage" or "notes" or "combo" or "timer"
            or "score" or "course" or "rollcounter" or "scoregain" or "balloon" or "kusudama" => 1,
        _ => .75
    };

    // Crop the score column at the left edge, keeping the drum and target the same distance apart.
    internal const int LaneShift = 207;

    // Extra uniform scaling after aspect compensation, shared by both lanes.
    internal static double FourThreeScale(string target) => ChartMods.BaseTarget(target) switch
    {
        "nameplate" => 1.15,
        "don" => 1.08,
        _ => 1
    };

    // Each 176-unit lane loses 44 units of height. Bring the two inner edges together.
    internal static int FourThreeOffsetY(string target, bool twoPlayers)
    {
        var lower = target.EndsWith(ChartMods.SecondLane, StringComparison.Ordinal);
        var inward = twoPlayers ? (lower ? -22 : 22) : 0;
        return ChartMods.BaseTarget(target) switch
        {
            "playfield" or "board" or "gauge" or "gogo" => inward,
            "songinfo" => -19,
            "nameplate" => lower ? 288 : -289,
            // Keep the emitted icons at face height as the character moves toward the lane.
            "don" or "runners" => inward + (lower ? -35 : 35),
            _ => 0
        };
    }

    // The layout's name (its file's), renamed by the app: null back when the name can't be used.
    private string _layoutName = "";
    private readonly Func<string, EffectEditorFiles?>? _renameLayout;

    private void LayoutToolbar()
    {
        if (_renameLayout is not null)
        {
            ImGui.SetNextItemWidth(180);
            var name = _layoutName;
            if (ImGui.InputText("##layout name", ref name, 64, ImGuiInputTextFlags.EnterReturnsTrue) && name != _layoutName)
            {
                if (_renameLayout(name) is { } files) { _files = files; _layoutName = name.Trim(); _message = "Renamed"; _messageError = false; }
                else { _message = "That name can't be used (taken, or not a file name)"; _messageError = true; }
            }
            ImGui.SameLine();
        }
        ImGui.BeginDisabled(_files is null);
        if (ImGui.Button("Save (Ctrl+S)")) _saveRequested = true;
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!_history.CanUndo);
        if (ImGui.Button("Undo")) _undoRequested = true;
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!_history.CanRedo);
        if (ImGui.Button("Redo")) _redoRequested = true;
        ImGui.EndDisabled();
        ImGui.SameLine();
        // Back to the stock screen; undoable, and nothing changes on disk until Save.
        if (ImGui.Button("Reset layout")) Edit(EffectDocument.Empty, "Reset layout");
        ImGui.SameLine();
        // A 4:3 screen: songs draw the stage squeezed into 4:3 (camera.aspect 0.75); lay the elements out to fit.
        var fourThree = FourThree;
        if (ImGui.Checkbox("4:3 screen", ref fourThree))
        {
            var values = aspectValues(_layoutTargets, _twoPlayerLayout, _fourThree, fourThree, key => _preview.ValueAt(key, 0d));
            Edit(_history.Current.SetValuesAt(0, values, true), fourThree ? "4:3 screen" : "16:9 screen");
        }
    }

    // The scrubber: jump anywhere in the chart to see its notes under the layout.
    private void LayoutBar(EditorPanel rect)
    {
        if (Panel("Layout", rect, false))
        {
            var seconds = (float)_transport.Clock.Position.TotalSeconds;
            var end = (float)Math.Max(1, _sourceChart.Duration.TotalSeconds);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.SliderFloat("##scrub", ref seconds, 0, end, "%.1f s")) _transport.Seek(TimeSpan.FromSeconds(seconds));
            ImGui.TextColored(_messageError ? new(1, .4f, .35f, 1) : new(.6f, .68f, .75f, 1),
                _message ?? "Drag elements in the preview, or set values in the inspector. Save makes it your layout for songs without a modchart.");
        }
        ImGui.End();
    }

    private static string[] PropertiesOf(string target) => ChartMods.BaseTarget(target) switch
    {
        "score" or "course" => ["x", "y"],
        "notes" => [.. ChartMods.NoteProperties],
        "don" => [.. ChartMods.ElementProperties, .. ChartMods.DonModelProperties],
        _ => [.. ChartMods.ElementProperties],
    };

    // The selection's values: only the properties every selected element has (as Unity's inspector does); one that
    // differs between them shows "-", and setting it sets them all.
    private void LayoutValues(string target)
    {
        var targets = SelectedTargets.ToArray();
        if (targets.Length > 1) ImGui.TextWrapped($"{targets.Length} elements: {string.Join(", ", targets)}");
        var properties = targets.Skip(1).Aggregate((IEnumerable<string>)PropertiesOf(target), (shared, t) => shared.Intersect(PropertiesOf(t))).ToArray();
        foreach (var property in properties)
        {
            if (property == "depth")
            {
                LayoutDepth(targets, (float)_preview.ValueAt(target + ".depth", 0d));
                continue;
            }
            var values = targets.Select(t => _preview.ValueAt(t + "." + property, 0d)).ToArray();
            var mixed = values.Any(v => Math.Abs(v - values[0]) > 1e-6);
            var value = (float)values[0];
            ImGui.SetNextItemWidth(-64);
            var changed = ImGui.DragFloat(property, ref value, property is "x" or "y" or "rotation" or "yaw" or "pitch" or "roll" ? 1f : .01f,
                0, 0, mixed ? "-" : "%.3f");
            if (ImGui.IsItemActivated())
                BeginViewportDrag(GizmoMode.Slider, SelectedElement() ?? new(target, default, default, default, LumenMatrix.Identity),
                    EffectViewport.Fit(new(0, 0, 1280, 720)), default, property);
            if (changed && _viewportDrag is { Mode: GizmoMode.Slider })
                PreviewElementValues(targets.ToDictionary(t => t + "." + property, _ => (double)value));
            if (ImGui.IsItemDeactivated()) EndDrag();
        }
        ImGui.Separator();
    }

    // Draw order in whole steps: a higher depth is drawn in front, equals keep the game's order.
    // Several selected: each moves one step from its own depth.
    private void LayoutDepth(string[] targets, float value)
    {
        var depth = (int)Math.Round(value);
        void step(int by) => Edit(_history.Current.SetValuesAt(0, targets.ToDictionary(t => t + ".depth",
            t => Math.Round(_preview.ValueAt(t + ".depth", 0d)) + by), true), by < 0 ? "Send back" : "Bring forward");
        if (ImGui.Button("Send back")) step(-1);
        ImGui.SameLine();
        if (ImGui.Button("Bring forward")) step(1);
        ImGui.SameLine();
        ImGui.TextUnformatted(targets.Length > 1 ? "depth" : $"depth {depth}");
    }
}
