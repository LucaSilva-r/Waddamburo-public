using System.Numerics;
using ImGuiNET;
using Waddamburo.Providers.Tja;

namespace Waddamburo.Editor;

// "Chart Branches", the generators of "Utilities" and the range's conversion to a #DELAY.
public sealed partial class ChartEditorSession
{
    private static readonly (string Name, char Letter)[] Conditions = [("Roll", 'r'), ("Accuracy", 'p'), ("Score", 's')];

    private void branchesWindow()
    {
        var bar = _chart.BarIndex(_chart.Cursor);
        var branches = _chart.Branches;
        var items = branches?.Items ?? [];
        var all = _chart.Timeline.Bars.Length;
        if (table("commands"))
        {
            line("Section", "#SECTION", _chart.Timeline.BarAt(_chart.Cursor).Start, true);
            var start = items.FirstOrDefault(branch => branch.Start == bar);
            var inside = items.LastOrDefault(branch => branch.Start < bar && bar < branch.End);
            row("Branch Start");
            if (toggle("start", start is not null, branches is not null && (start is not null || bar < all)))
            {
                // In front of the next one; one that is still open ends here.
                var end = items.Where(branch => branch.Start > bar).Select(static branch => branch.Start).DefaultIfEmpty(all).Min();
                _chart.SetBranches(start is not null ? items.Remove(start)
                    : [.. items.Select(branch => branch == inside ? branch with { End = bar, Ended = false } : branch), new TjaBranch(bar, inside is { Ended: true } ? inside.End : end, inside is { Ended: true }, "p, 70, 80")],
                    start is not null ? "Remove Branch Start" : "Add Branch Start");
            }
            row("Branch End");
            var ended = items.FirstOrDefault(branch => branch.Ended && branch.End == bar);
            var open = items.LastOrDefault(branch => !branch.Ended && branch.Start < bar && bar <= branch.End);
            if (toggle("end", ended is not null, ended is not null || open is not null))
            {
                if (ended is not null)
                    _chart.SetBranches(items.Replace(ended, ended with { End = items.Where(branch => branch.Start >= bar).Select(static branch => branch.Start).DefaultIfEmpty(all).Min(), Ended = false }), "Remove Branch End");
                else _chart.SetBranches(items.Replace(open!, open! with { End = bar, Ended = true }), "Add Branch End");
            }
            line("Level Hold", "#LEVELHOLD", _chart.Timeline.BarAt(_chart.Cursor).Start, items.Any(branch => branch.Start <= bar && bar < branch.End));
            ImGui.EndTable();
        }
        if (branches is null)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextDisabled("The branches of this chart are written in a way that can only be changed as text: a route is missing, or they are not in the order #N, #E, #M with as many measures each.");
            ImGui.PopTextWrapPos();
            return;
        }
        if (_settings.ShowForcedBranches)
        {
            ImGui.Separator();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Forced branch");
            ImGui.BeginDisabled(bar >= all || items.Any(branch => branch.Start <= bar && bar < branch.End));
            // An accuracy nobody can reach, or everybody has.
            foreach (var (name, condition) in ((string, string)[])[("Normal", "p, 101, 102"), ("Expert", "p, -1, 101"), ("Master", "p, -2, -1")])
            {
                ImGui.SameLine();
                if (ImGui.Button(name)) _chart.SetBranches([.. items, new TjaBranch(bar, items.Where(branch => branch.Start > bar).Select(static branch => branch.Start).DefaultIfEmpty(all).Min(), false, condition)], "Add Forced Branch");
            }
            ImGui.EndDisabled();
        }
        for (var index = 0; index < items.Length; index++)
        {
            var branch = items[index];
            ImGui.PushID(index);
            ImGui.Separator();
            if (ImGui.Button($"Start: measure {branch.Start}")) go(_chart.BarStart(branch.Start));
            ImGui.SameLine();
            if (ImGui.Button(branch.Ended ? $"End: measure {branch.End}" : "Open end")) go(_chart.BarStart(branch.End));
            var parts = branch.Condition.Split("//")[0].Split(',', StringSplitOptions.TrimEntries);
            var kind = parts[0].Length > 0 ? Array.FindIndex(Conditions, condition => condition.Letter == char.ToLowerInvariant(parts[0][0])) : -1;
            double[] needs = [part(1), part(2)];
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##condition", kind < 0 ? branch.Condition : Conditions[kind].Name))
            {
                foreach (var (name, letter) in Conditions)
                    if (ImGui.Selectable(name, kind >= 0 && Conditions[kind].Letter == letter)) change(letter);
                ImGui.EndCombo();
            }
            var gap = ImGui.GetStyle().ItemInnerSpacing.X;
            ImGui.SetNextItemWidth((ImGui.GetContentRegionAvail().X - gap) / 2);
            var changed = spin("expert", ref needs[0], 1, 10, "Expert %.6g");
            ImGui.SameLine(0, gap);
            ImGui.SetNextItemWidth(-1);
            changed |= spin("master", ref needs[1], 1, 10, "Master %.6g");
            if (changed) change(kind < 0 ? 'p' : Conditions[kind].Letter);
            ImGui.BeginDisabled(_chart.FullRange is null);
            if (ImGui.Button("Use Selection") && _chart.FullRange is var (from, to))
            {
                var last = _chart.BarIndex(to);
                if (_chart.BarStart(last) < to) last++;
                _chart.SetBranches(items.Replace(branch, branch with { Start = _chart.BarIndex(from), End = Math.Min(all, last), Ended = true }), "Move Branch");
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Remove")) _chart.SetBranches(items.Remove(branch), "Remove Branch");
            ImGui.PopID();

            double part(int at) => parts.Length > at ? ChartValues.Number(parts[at]) ?? 0 : 0;
            void change(char letter) => _chart.Change(branches.With(items.Replace(branch, branch with { Condition = $"{letter}, {ChartValues.Number(needs[0])}, {ChartValues.Number(needs[1])}" })), merge: $"branch {index}", name: "Change Branch Condition");
        }

        void line(string name, string text, TjaBeat at, bool possible)
        {
            row(name);
            var there = _chart.Timeline.Items.FirstOrDefault(item => item.Row == TjaRow.Other && item.Start == at && item.Value.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (toggle(name, there is not null, there is not null || possible))
                _chart.Edit(there is null ? [] : [there], there is null ? [new(TjaRow.Other, at, text)] : [], name: $"{(there is null ? "Add" : "Remove")} {name}");
        }

        static bool toggle(string id, bool there, bool possible)
        {
            ImGui.BeginDisabled(!possible);
            var pressed = ImGui.Button($"{(there ? "Remove" : "Add")}##{id}", new(-1, 0));
            ImGui.EndDisabled();
            return pressed;
        }
    }

    // #DELAY

    private bool _askDelay, _mergeBars;

    private void delayDialog()
    {
        const string title = "Convert Selected Range to DELAY";
        if (_askDelay) ImGui.OpenPopup(title);
        _askDelay = false;
        var open = true;
        if (!ImGui.BeginPopupModal(title, ref open, ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 28);
        ImGui.TextUnformatted("Replaces an empty range with a DELAY: the notes after it keep the time they are hit at. A drumroll or balloon may go over the whole range.");
        var problem = _chart.RangeToDelay(_mergeBars, apply: false);
        if (problem is not null) ImGui.TextColored(new Vector4(1, .7f, .3f, 1), problem);
        else if (rangeSeconds() is { } seconds) ImGui.TextUnformatted($"Resulting DELAY: about {seconds:0.######} s");
        ImGui.PopTextWrapPos();
        ImGui.Checkbox("Merge the remaining parts of different measures", ref _mergeBars);
        ImGui.BeginDisabled(problem is not null);
        if (ImGui.Button("Convert"))
        {
            _message = _chart.RangeToDelay(_mergeBars, apply: true);
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel") || ImGui.IsKeyPressed(ImGuiKey.Escape)) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    // Utilities

    private static readonly string[] Motions = ["One way", "Round trip", "Shake", "Circle / ellipse", "Move with jumps", "Zigzag movement", "Polygon orbits", "Waypoint movement"],
        Easings = ["Linear", "Ease In", "Ease Out", "Ease In Out", "Ease Out In"];
    private int _utility;
    private JudgeMotion _motion = new(JudgeMotionKind.RoundTrip);
    private double _barLines = 60, _barFrom = 1, _barTo = 1;
    private bool _barScroll, _barHide = true;
    private string? _utilitySays;

    private void utilitiesWindow()
    {
        ImGui.Combo("Function", ref _utility, "JPOS Motion Generator\0Bar Line Gimmick Generator\0");
        ImGui.Separator();
        ImGui.TextUnformatted(_chart.FullRange is var (start, end) ? $"Selected range: {start.Value:0.###} - {end.Value:0.###} beats ({rangeSeconds():0.000} s)" : "Select a range with a start and an end on the timeline.");
        ImGui.PushItemWidth(ImGui.GetFontSize() * 11);
        if (_utility == 0) motionTool();
        else barLineTool();
        ImGui.PopItemWidth();
        if (_utilitySays is not null) ImGui.TextWrapped(_utilitySays);
    }

    private void motionTool()
    {
        var motion = _motion;
        var kind = (int)motion.Kind;
        if (ImGui.Combo("Motion", ref kind, Motions, Motions.Length)) motion = motion with { Kind = (JudgeMotionKind)kind };
        switch (motion.Kind)
        {
            case JudgeMotionKind.OneWay:
                motion = motion with { X = value("X movement", motion.X), Y = value("Y movement", motion.Y) };
                break;
            case JudgeMotionKind.RoundTrip:
                motion = motion with { X = value("Turning point X", motion.X), Y = value("Turning point Y", motion.Y), Cycles = count("Round trips"), Outbound = value("Outbound share", motion.Outbound * 100, "%.4g%%") / 100 };
                break;
            case JudgeMotionKind.Shake:
                motion = motion with { X = value("X amplitude", motion.X), Y = value("Y amplitude", motion.Y), Cycles = count("Shake cycles"), Damping = value("Damping strength", motion.Damping, "%.4g", .1) };
                break;
            case JudgeMotionKind.Ellipse:
                motion = motion with { X = value("Horizontal radius", motion.X), Y = value("Vertical radius", motion.Y), Cycles = count("Orbits"), Angle = value("Starting angle", motion.Angle, "%.4g deg") };
                break;
            case JudgeMotionKind.Bounce:
                motion = motion with { X = value("X movement", motion.X), Y = value("Y movement", motion.Y), Cycles = count("Jumps"), Height = value("Jump height", motion.Height), Damping = value("Damping strength", motion.Damping, "%.4g", .1) };
                break;
            case JudgeMotionKind.Zigzag:
                motion = motion with { X = value("X movement", motion.X), Y = value("Y movement", motion.Y), Cycles = count("Zigzag cycles"), Height = value("Lateral amplitude", motion.Height), Damping = value("Damping strength", motion.Damping, "%.4g", .1), Smooth = check("Smooth", motion.Smooth) };
                break;
            case JudgeMotionKind.Polygon:
                motion = motion with { Triangle = check("Triangle", motion.Triangle), X = value("Width", motion.X), Y = value("Height", motion.Y), Cycles = count("Orbits"), Angle = value("Rotation angle", motion.Angle, "%.4g deg") };
                break;
            case JudgeMotionKind.Waypoints:
                motion = motion with { Points = waypoints(motion.Points) };
                break;
        }
        if (motion.Kind is JudgeMotionKind.Ellipse or JudgeMotionKind.Polygon or JudgeMotionKind.Zigzag)
            motion = motion with { Clockwise = check(motion.Kind == JudgeMotionKind.Zigzag ? "Right side first" : "Clockwise", motion.Clockwise) };
        if (motion.Kind is JudgeMotionKind.Ellipse or JudgeMotionKind.Polygon) motion = motion with { EachCycle = check("Apply easing separately to each orbit", motion.EachCycle) };
        var easing = (int)motion.Easing;
        ImGui.Combo(motion.Kind == JudgeMotionKind.RoundTrip ? "Outbound easing" : "Easing", ref easing, Easings, Easings.Length);
        motion = motion with { Easing = (JudgeEasing)easing };
        if (easing > 0) motion = motion with { Strength = Math.Clamp(value("Easing strength", motion.Strength, "%.4g", .1), 0, 4) };
        if (motion.Kind == JudgeMotionKind.RoundTrip)
        {
            var back = (int)motion.BackEasing;
            ImGui.Combo("Return easing", ref back, Easings, Easings.Length);
            motion = motion with { BackEasing = (JudgeEasing)back };
            if (back > 0) motion = motion with { BackStrength = Math.Clamp(value("Return easing strength", motion.BackStrength, "%.4g", .1), 0, 4) };
        }
        _motion = motion = motion with { WholePixels = check("Integers only", motion.WholePixels, "Round the X and Y positions to whole pixels, for players that read nothing else.") };

        // The path, from the white dot on.
        var size = new Vector2(Math.Max(64, ImGui.GetContentRegionAvail().X), 130 * _ui);
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, Dark);
        var path = Enumerable.Range(0, 257).Select(step => motion.At(step / 256d)).Select(static place => new Vector2((float)place.X, (float)place.Y)).ToArray();
        if (path.All(static place => float.IsFinite(place.X) && float.IsFinite(place.Y)))
        {
            var (least, most) = (path.Aggregate(Vector2.Min), path.Aggregate(Vector2.Max));
            var scale = Math.Min((size.X - 20) / Math.Max(1, most.X - least.X), (size.Y - 20) / Math.Max(1, most.Y - least.Y));
            Vector2 place(Vector2 point) => at + size / 2 + (point - (least + most) / 2) * scale;
            for (var index = 1; index < path.Length; index++) draw.AddLine(place(path[index - 1]), place(path[index]), CursorColor, 2);
            draw.AddCircleFilled(place(path[0]), 4 * _ui, White);
        }
        ImGui.TextDisabled($"A command at each step of the timeline's grid: 1 / {_chart.Division}");
        ImGui.BeginDisabled(_chart.FullRange is null);
        if (ImGui.Button("Generate")) _utilitySays = _chart.MoveJudge(motion) ?? "Generated. Undo once to take it back before trying again.";
        ImGui.EndDisabled();

        int count(string name) => (int)Math.Clamp(value(name, motion.Cycles, "%.0f"), 1, 2048);
    }

    private static double value(string name, double value, string format = "%.6g px", double step = 1)
    {
        spin(name, ref value, step, step * 10, format);
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.TextUnformatted(name);
        return value;
    }

    private static (double Percent, double X, double Y)[] waypoints(IReadOnlyList<(double Percent, double X, double Y)> points)
    {
        var changed = points.ToList();
        if (!ImGui.BeginTable("waypoints", 4, ImGuiTableFlags.BordersInner)) return [.. changed];
        foreach (var name in (string[])["Arrival (%)", "X", "Y", ""]) ImGui.TableSetupColumn(name);
        ImGui.TableHeadersRow();
        int? remove = null, insert = null;
        for (var index = 0; index < changed.Count; index++)
        {
            var (percent, x, y) = changed[index];
            ImGui.PushID(index);
            ImGui.BeginDisabled(index == 0);
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1); ImGui.InputDouble("##percent", ref percent, 0, 0, "%.4g");
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1); ImGui.InputDouble("##x", ref x, 0, 0, "%.6g");
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1); ImGui.InputDouble("##y", ref y, 0, 0, "%.6g");
            ImGui.EndDisabled();
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(index == changed.Count - 1);
            if (ImGui.SmallButton("+")) insert = index;
            ImGui.SameLine();
            ImGui.BeginDisabled(index == 0);
            if (ImGui.SmallButton("-")) remove = index;
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            changed[index] = (percent, x, y);
            ImGui.PopID();
        }
        ImGui.EndTable();
        if (insert is { } after) changed.Insert(after + 1, ((changed[after].Percent + changed[after + 1].Percent) / 2, (changed[after].X + changed[after + 1].X) / 2, (changed[after].Y + changed[after + 1].Y) / 2));
        if (remove is { } gone) changed.RemoveAt(gone);
        return [.. changed];
    }

    private void barLineTool()
    {
        ImGui.TextWrapped("Splits the range into short measures. The notes and events keep their place in time.");
        _barLines = value("Bar lines per second", _barLines, "%.6g", 1);
        foreach (var rate in (int[])[30, 60, 120])
        {
            if (ImGui.Button($"{rate}")) _barLines = rate;
            ImGui.SameLine();
        }
        ImGui.NewLine();
        ImGui.Checkbox("Apply SCROLL", ref _barScroll);
        tooltip("Replaces the scroll speeds in the range. Notes keep the speed they had.");
        if (_barScroll) (_barFrom, _barTo) = (value("Start SCROLL value", _barFrom, "%.6gx", .1), value("End SCROLL value", _barTo, "%.6gx", .1));
        ImGui.Checkbox("Hide bar lines at note positions", ref _barHide);
        ImGui.BeginDisabled(_chart.FullRange is null);
        if (ImGui.Button("Generate")) _utilitySays = _chart.MakeBarLines(new(_barLines, _barScroll ? (_barFrom, _barTo) : null, _barHide)) ?? "Generated. Undo once to take it back.";
        ImGui.EndDisabled();
    }
}
