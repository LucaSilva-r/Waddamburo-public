using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Waddamburo.Catalog;

namespace Waddamburo.Providers.Tja;

internal static partial class TjaPlayableChartReader
{
    private const decimal TicksPerSecond = TimeSpan.TicksPerSecond;

    public static PlayableChart Read(
        ReadOnlySpan<byte> bytes,
        ChartKey key,
        TjaChartLocator target,
        int maximumMeasures,
        int maximumNotes)
    {
        var text = TjaMetadataReader.Decode(bytes);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var course = string.Empty;
        var bpmText = string.Empty;
        var offsetText = string.Empty;
        var occurrences = new Dictionary<(TaikoCourse Course, string Player), int>();
        var active = false;
        var measureData = new StringBuilder();
        var commands = new List<(int Position, string Line)>();
        var balloons = new Queue<int>();
        var branchBalloons = new Dictionary<string, Queue<int>>();
        var longNotes = ImmutableArray.CreateBuilder<PlayableLongNote>();
        (TimeSpan Start, PlayableLongNoteKind Kind, int Hits, ChartBranch? Branch)? pendingLong = null;
        var hitObjects = ImmutableArray.CreateBuilder<PlayableHitObject>();
        var timingPoints = ImmutableArray.CreateBuilder<ChartTimingPoint>();
        var scrollPoints = ImmutableArray.CreateBuilder<ChartScrollPoint>();
        var effectPoints = ImmutableArray.CreateBuilder<ChartEffectPoint>();
        var barLines = ImmutableArray.CreateBuilder<ChartBarLine>();
        var measureCount = 0;
        var numerator = 4;
        var denominator = 4;
        var bpm = 0m;
        var scroll = new TjaScroll(1, 0, 0, null, null, 0);
        var drawn = new TjaEffectsBuilder(); // drawing-only commands (#JPOSSCROLL, beat count, #SENOTECHANGE)
        var isGoGo = false;
        var isBarlineVisible = true;
        var cursorSeconds = 0m;
        var maxSeconds = 0m; // latest event time; the chart ends no earlier
        int? level = null;
        int? scoreInit = null;
        int? scoreDiff = null;

        // 譜面分岐: every route is read with its notes tagged. The main route (#N, else the first one written)
        // gives the state the chart goes on with after the block; the other routes' control points and bar lines
        // go to scratch streams, kept per block for RouteControls.
        // A route a block lacks plays the main one's notes.
        var branch = false;
        var mainRoute = "#N";
        string? route = null;
        var routesSeen = new HashSet<string>();
        TjaState atBranch = default, afterMain = default;
        (int Notes, int Longs) mainFrom = default, mainTo = default;
        var checks = new List<TjaCheck>();
        var levelHold = new HashSet<ChartBranch>();
        var routeBlocks = new List<TjaRouteBlock>();
        var ownRoutes = new Dictionary<string, TjaRouteStreams>();
        var changedBefore = (Timing: false, Scroll: false, Effects: false);
        var timing = timingPoints;
        var scrolls = scrollPoints;
        var effects = effectPoints;
        var bars = barLines;
        bool onMain() => !branch || route == mainRoute;
        ChartBranch? tag() => branch && route is not null ? routeOf(route) : null;
        TjaState save() => new(numerator, denominator, bpm, scroll, isGoGo, isBarlineVisible, cursorSeconds, pendingLong);
        void restore(TjaState state) =>
            (numerator, denominator, bpm, scroll, isGoGo, isBarlineVisible, cursorSeconds, pendingLong) =
            (state.Numerator, state.Denominator, state.Bpm, state.Scroll, state.GoGo, state.Barline, state.Cursor, state.Pending);

        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = TjaMetadataReader.StripComment(lines[lineIndex]).Trim();
            if (line.Length == 0)
                continue;

            if (!active)
            {
                if (line.StartsWith("#START", StringComparison.OrdinalIgnoreCase))
                {
                    var player = normalizePlayer(line.AsSpan(6));
                    if (!TjaMetadataReader.TryParseCourse(course, out var parsedCourse))
                        continue;
                    var occurrenceKey = (parsedCourse, player);
                    occurrences.TryGetValue(occurrenceKey, out var occurrence);
                    occurrences[occurrenceKey] = ++occurrence;
                    if (parsedCourse == target.Course
                        && player == target.Player
                        && occurrence == target.Occurrence)
                    {
                        bpm = nonZeroNumber(bpmText, "BPM");
                        scroll = scroll with { BpmBack = bpm < 0 };
                        bpm = Math.Abs(bpm);
                        timingPoints.Add(new ChartTimingPoint(TimeSpan.Zero, (double)bpm, numerator, denominator));
                        scrollPoints.Add(scrollPoint(TimeSpan.Zero, scroll));
                        drawn.Start(scroll.BpmBack ? -bpm : bpm);
                        effectPoints.Add(new ChartEffectPoint(TimeSpan.Zero, isGoGo));
                        active = true;
                    }
                    continue;
                }

                var headerSeparator = line.IndexOf(':');
                var header = headerSeparator < 0 ? string.Empty : line[..headerSeparator].Trim().ToUpperInvariant();
                if (header == "LEVEL")
                    level = TjaMetadataReader.LeadingLevel(line[(headerSeparator + 1)..].Trim()) is { } stars && stars > 0 ? stars : null;
                if (header is "SCOREINIT" or "SCOREDIFF")
                {
                    // SCOREINIT may carry a second Shin-uchi term; Gen 3 uses the first.
                    var value = line[(headerSeparator + 1)..].Split(',', 2)[0].Trim();
                    int? parsed = int.TryParse(value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var amount) && amount >= 0 ? amount : null;
                    if (header == "SCOREINIT") scoreInit = parsed;
                    else scoreDiff = parsed;
                }
                // #HBSCROLL/#BMSCROLL before #START set the chart's scroll mode (TJAP3), until the next COURSE.
                if (line.Equals("#HBSCROLL", StringComparison.OrdinalIgnoreCase) || line.Equals("#BMSCROLL", StringComparison.OrdinalIgnoreCase))
                    scroll = scroll with { Mode = line.Equals("#HBSCROLL", StringComparison.OrdinalIgnoreCase) ? 1 : 2 };
                if (header == "COURSE" && course.Length != 0)
                {
                    scroll = scroll with { Mode = 0 };
                    balloons.Clear();
                    branchBalloons.Clear();
                    scoreInit = null;
                    scoreDiff = null;
                }
                if (header is "BALLOON" or "BALLOONNOR" or "BALLOONEXP" or "BALLOONMAS")
                {
                    var values = balloons;
                    if (header != "BALLOON")
                    {
                        var balloonRoute = header switch { "BALLOONNOR" => "#N", "BALLOONEXP" => "#E", _ => "#M" };
                        branchBalloons[balloonRoute] = values = new Queue<int>();
                    }
                    values.Clear();
                    foreach (var value in line[(headerSeparator + 1)..].Split(','))
                        values.Enqueue(int.TryParse(value.Trim(), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out var hits) && hits > 0 ? hits : 1);
                }
                readHeader(line, ref course, ref bpmText, ref offsetText);
                continue;
            }

            if (line.Equals("#END", StringComparison.OrdinalIgnoreCase))
            {
                if (measureData.Length != 0)
                    throw new InvalidDataException("The selected TJA chart ends with an unterminated measure.");
                foreach (var command in commands)
                    applyCommand(command.Line, ref numerator, ref denominator, ref bpm, ref scroll,
                        ref isGoGo, ref isBarlineVisible, ref cursorSeconds, timing, scrolls, effects, drawn, onMain());
                commands.Clear();
                closeBranch();
                closeLong(chartTime(cursorSeconds));
                var notes = hitObjects.OrderBy(static n => n.StartTime).ToImmutableArray();
                var longs = longNotes.OrderBy(static n => n.StartTime).ToImmutableArray();
                return new PlayableChart(
                    key,
                    authoredOffset(offsetText),
                    chartTime(Math.Max(cursorSeconds, maxSeconds)),
                    // A negative #DELAY can step back in time; OrderBy is stable, so ties keep file order.
                    notes,
                    timingPoints.ToImmutable(),
                    scrollPoints.ToImmutable(),
                    effectPoints.ToImmutable(),
                    barLines.OrderBy(static b => b.Time), longs)
                {
                    Level = level,
                    ScoreInit = scoreInit,
                    ScoreDiff = scoreDiff,
                    Branching = checks.Count == 0 ? null : branching(checks, notes, longs),
                    Effects = drawn.Build(byBeat: scrollPoints.Any(static point => point.ByBeat)),
                    Lyrics = [.. drawn.Lyrics.OrderBy(static lyric => lyric.Time)],
                    RouteControls = routeBlocks.Count == 0 ? [] : [.. ((string[])["#N", "#E", "#M"]).Select(name => new ChartRouteControls(
                        routeStream(timingPoints, routeBlocks, name, static own => own.Timing, static point => point.Time, static (point, at) => new ChartTimingPoint(at, point.BeatsPerMinute, point.BeatsPerMeasure, point.BeatUnit)),
                        routeStream(scrollPoints, routeBlocks, name, static own => own.Scroll, static point => point.Time, static (point, at) => point.At(at)))
                    {
                        Effects = ownEffects(effectPoints, routeStream(effectPoints, routeBlocks, name, static own => own.Effects, static point => point.Time, static (point, at) => point.At(at))),
                        Bars = ownBars(barLines, routeBlocks, name),
                    })],
                };
            }

            var commandName = line.Split([' ', '\t'], 2)[0].ToUpperInvariant();
            if (commandName == "#BRANCHSTART")
            {
                if (measureData.Length != 0)
                    throw new InvalidDataException("TJA branch must begin between measures.");
                closeBranch();
                // Commands between the last measure and the branch are every route's, not the first one's.
                var before = (timing[^1], scrolls[^1], effects[^1]);
                foreach (var command in commands)
                    applyCommand(command.Line, ref numerator, ref denominator, ref bpm, ref scroll,
                        ref isGoGo, ref isBarlineVisible, ref cursorSeconds, timing, scrolls, effects, drawn, true);
                commands.Clear();
                changedBefore = (timing[^1] != before.Item1, scrolls[^1] != before.Item2, effects[^1] != before.Item3);
                var start = chartTime(cursorSeconds);
                // Judged a measure before the branch, at the previous bar line (TJA: "calculated one measure
                // before #BRANCHSTART").
                var at = barLines.Count != 0 && barLines[^1].Time < start ? barLines[^1].Time : start;
                checks.Add(new TjaCheck(at, start, line[commandName.Length..].Trim(), [.. levelHold]));
                levelHold.Clear();
                branch = true;
                atBranch = afterMain = save();
                ownRoutes = [];
                routesSeen.Clear();
                route = null;
                mainRoute = string.Empty;
                for (var lookahead = lineIndex + 1; lookahead < lines.Length; lookahead++)
                {
                    var marker = TjaMetadataReader.StripComment(lines[lookahead]).Trim().ToUpperInvariant();
                    if (marker.StartsWith("#BRANCHSTART", StringComparison.Ordinal)
                        || marker is "#BRANCHEND" or "#END") break;
                    if (marker == "#N")
                    {
                        mainRoute = marker;
                        break;
                    }
                    if (mainRoute.Length == 0 && marker is "#E" or "#M")
                        mainRoute = marker;
                }
                continue;
            }
            if (commandName is "#N" or "#E" or "#M")
            {
                if (!branch) throw new InvalidDataException("TJA route outside a branch.");
                if (measureData.Length != 0)
                    throw new InvalidDataException("TJA route ends with an unterminated measure.");
                endRoute();
                restore(atBranch);
                route = commandName;
                routesSeen.Add(route);
                if (onMain())
                {
                    mainFrom = (hitObjects.Count, longNotes.Count);
                    (timing, scrolls, effects, bars) = (timingPoints, scrollPoints, effectPoints, barLines);
                }
                else
                {
                    // Seeded with the state at the branch, just before it: commands are placed after the last point,
                    // and the main route may already have gone past this route's. At the branch itself where a command
                    // right in front of it made that state: routeStream leaves the main route's point there out.
                    var start = chartTime(atBranch.Cursor);
                    TimeSpan seed(bool changed) => changed ? start : TimeSpan.FromTicks(Math.Max(start.Ticks - 1, 0));
                    timing = ImmutableArray.CreateBuilder<ChartTimingPoint>();
                    timing.Add(new ChartTimingPoint(seed(changedBefore.Timing), (double)atBranch.Bpm, atBranch.Numerator, atBranch.Denominator));
                    scrolls = ImmutableArray.CreateBuilder<ChartScrollPoint>();
                    scrolls.Add(scrollPoint(seed(changedBefore.Scroll), atBranch.Scroll));
                    effects = ImmutableArray.CreateBuilder<ChartEffectPoint>();
                    effects.Add(new ChartEffectPoint(seed(changedBefore.Effects), atBranch.GoGo));
                    bars = ImmutableArray.CreateBuilder<ChartBarLine>();
                }
                continue;
            }
            if (commandName == "#BRANCHEND")
            {
                if (!branch) throw new InvalidDataException("TJA #BRANCHEND outside a branch.");
                if (measureData.Length != 0)
                    throw new InvalidDataException("TJA route ends with an unterminated measure.");
                closeBranch();
                continue;
            }
            if (commandName == "#LEVELHOLD")
            {
                levelHold.Add(tag() ?? ChartBranch.Normal);
                continue;
            }
            if (branch && route is null && line[0] != '#')
                throw new InvalidDataException("TJA branch notes come before any route.");
            if (line[0] == '#')
            {
                commands.Add((measureData.Length, line));
                continue;
            }

            foreach (var character in line.Where(static character => !char.IsWhiteSpace(character)))
            {
                if (character != ',')
                {
                    measureData.Append(character);
                    continue;
                }
                if (++measureCount > maximumMeasures)
                    throw new InvalidDataException("The TJA chart exceeds the configured measure limit.");
                var count = Math.Max(1, measureData.Length);
                var commandIndex = 0;
                for (var index = 0; index <= count; index++)
                {
                    while (commandIndex < commands.Count && commands[commandIndex].Position == index)
                    {
                        applyCommand(commands[commandIndex++].Line, ref numerator, ref denominator,
                            ref bpm, ref scroll, ref isGoGo, ref isBarlineVisible, ref cursorSeconds,
                            timing, scrolls, effects, drawn, onMain());
                    }
                    if (index == count) break;
                    if (index == 0) bars.Add(new ChartBarLine(chartTime(cursorSeconds), isBarlineVisible));
                    var symbol = measureData.Length == 0 ? '0' : char.ToUpperInvariant(measureData[index]);
                    var time = chartTime(cursorSeconds);
                    // D: OpenTaiko's fuse roll, played as a balloon. ponytail: no damage when it is not popped.
                    if (symbol is '5' or '6' or '7' or '9' or 'D')
                    {
                        var closesKusudama = symbol == '9' && pendingLong?.Kind == PlayableLongNoteKind.Kusudama;
                        closeLong(time);
                        var kind = symbol switch
                        {
                            '5' => PlayableLongNoteKind.Roll,
                            '6' => PlayableLongNoteKind.BigRoll,
                            '7' or 'D' => PlayableLongNoteKind.Balloon,
                            _ => PlayableLongNoteKind.Kusudama,
                        };
                        if (!closesKusudama)
                        {
                            var hits = 0;
                            if (symbol is '7' or '9' or 'D')
                            {
                                // BALLOON is ordered by file appearance, every route's balloons included.
                                var values = branch && branchBalloons.Count != 0
                                    ? branchBalloons.GetValueOrDefault(route ?? mainRoute) : balloons;
                                hits = values is not null && values.TryDequeue(out var requiredHits) ? requiredHits : 1;
                            }
                            pendingLong = (time, kind, hits, tag());
                        }
                    }
                    else if (symbol == '8') closeLong(time);
                    else
                    {
                        var kind = symbol switch
                        {
                            // F ADLIB and C mine: left out (an ADLIB's bonus combo and a mine's penalty are not played).
                            // ponytail: playing them changes the chart's hash, so scores on these charts split then.
                            '0' or 'F' or 'C' => (PlayableNoteKind?)null,
                            '1' => PlayableNoteKind.Don,
                            '2' => PlayableNoteKind.Ka,
                            '3' or 'A' or 'G' => PlayableNoteKind.BigDon,
                            '4' or 'B' => PlayableNoteKind.BigKa,
                            _ => throw new NotSupportedException($"TJA note '{symbol}' is not supported (gimmick or invalid note)."),
                        };
                        if (kind is { } value)
                        {
                            checkNoteLimit();
                            var forcedText = drawn.TakeNoteText(value);
                            hitObjects.Add(new PlayableHitObject(time, value, isHand: symbol is 'A' or 'B') { Branch = tag(), Text = forcedText, IsKadon = symbol == 'G' });
                        }
                    }
                    maxSeconds = Math.Max(maxSeconds, cursorSeconds);
                    cursorSeconds = checked(cursorSeconds + 60m / bpm * 4m * numerator / denominator / count);
                    ensureTimeFits(cursorSeconds, "The TJA chart exceeds the supported time range.");
                }
                measureData.Clear();
                commands.Clear();
            }
        }

        // The route being read ends; the main route's end state is what the chart goes on from.
        void endRoute()
        {
            if (route is null) return;
            // Commands after a route's last measure are that route's, not the next one's.
            foreach (var command in commands)
                applyCommand(command.Line, ref numerator, ref denominator, ref bpm, ref scroll,
                    ref isGoGo, ref isBarlineVisible, ref cursorSeconds, timing, scrolls, effects, drawn, onMain());
            commands.Clear();
            if (!onMain())
            {
                ownRoutes[route] = new TjaRouteStreams(timing, scrolls, effects, bars);
                return;
            }
            afterMain = save();
            mainTo = (hitObjects.Count, longNotes.Count);
        }

        void closeBranch()
        {
            if (!branch) return;
            endRoute();
            // A route the block lacks plays the main route's notes.
            if (routesSeen.Contains(mainRoute))
                foreach (var missing in (string[])["#N", "#E", "#M"])
                {
                    if (routesSeen.Contains(missing)) continue;
                    var copy = routeOf(missing);
                    for (var index = mainFrom.Notes; index < mainTo.Notes; index++)
                        hitObjects.Add(hitObjects[index] with { Branch = copy });
                    for (var index = mainFrom.Longs; index < mainTo.Longs; index++)
                        longNotes.Add(longNotes[index] with { Branch = copy });
                }
            if (ownRoutes.Count != 0)
                routeBlocks.Add(new TjaRouteBlock(chartTime(atBranch.Cursor), chartTime(afterMain.Cursor), ownRoutes));
            restore(afterMain);
            (timing, scrolls, effects, bars) = (timingPoints, scrollPoints, effectPoints, barLines);
            branch = false;
            route = null;
        }

        void checkNoteLimit()
        {
            if (hitObjects.Count + longNotes.Count >= maximumNotes)
                throw new InvalidDataException("The TJA chart exceeds the configured note limit.");
        }

        void closeLong(TimeSpan end)
        {
            if (pendingLong is not { } note) return;
            checkNoteLimit();
            longNotes.Add(new PlayableLongNote(note.Start, end, note.Kind, note.Hits) { Branch = note.Branch });
            pendingLong = null;
        }

        throw new InvalidDataException(active
            ? "The selected TJA chart has no #END marker."
            : "The selected TJA chart section no longer exists.");
    }

    private readonly record struct TjaState(int Numerator, int Denominator, decimal Bpm, TjaScroll Scroll, bool GoGo,
        bool Barline, decimal Cursor, (TimeSpan Start, PlayableLongNoteKind Kind, int Hits, ChartBranch? Branch)? Pending);

    // The routes other than the main one, as written between Start and End.
    private sealed record TjaRouteBlock(TimeSpan Start, TimeSpan End, Dictionary<string, TjaRouteStreams> Routes);

    private sealed record TjaRouteStreams(ImmutableArray<ChartTimingPoint>.Builder Timing, ImmutableArray<ChartScrollPoint>.Builder Scroll,
        ImmutableArray<ChartEffectPoint>.Builder Effects, ImmutableArray<ChartBarLine>.Builder Bars);

    // A route's whole stream: the main route's points, but its own inside the blocks where it has some, back to
    // the main route's value when each ends. A scratch stream's seed comes before the block's Start.
    private static ImmutableArray<T> routeStream<T>(ImmutableArray<T>.Builder main, List<TjaRouteBlock> blocks, string route,
        Func<TjaRouteStreams, IEnumerable<T>> own,
        Func<T, TimeSpan> time, Func<T, TimeSpan, T> at)
    {
        var blocksOfRoute = blocks.Where(block => block.Routes.ContainsKey(route)).ToList();
        // Sorted stably: at one time the block's return comes first, then the main route's point, then a next block's.
        var returns = blocksOfRoute.SelectMany(block => main.Where(point => time(point) <= block.End).TakeLast(1).Select(point => at(point, block.End)));
        var outside = main.Where(point => !blocksOfRoute.Any(block => time(point) >= block.Start && time(point) < block.End));
        var inside = blocksOfRoute.SelectMany(block => own(block.Routes[route]).Where(point => time(point) >= block.Start));
        return [.. returns.Concat(outside).Concat(inside).OrderBy(time)];
    }

    // The route's Go-Go, only if it goes on and off differently from the main route's (repeated states don't count).
    private static ImmutableArray<ChartEffectPoint> ownEffects(ImmutableArray<ChartEffectPoint>.Builder main, ImmutableArray<ChartEffectPoint> route)
    {
        static IEnumerable<ChartEffectPoint> changes(IEnumerable<ChartEffectPoint> points)
        {
            var active = false;
            foreach (var point in points)
                if (point.IsGoGo != active)
                {
                    active = point.IsGoGo;
                    yield return point;
                }
        }
        return changes(route).SequenceEqual(changes(main)) ? [] : route;
    }

    // The route's bar lines, only if they differ from the main route's: its own in its blocks, the main ones elsewhere.
    private static ImmutableArray<ChartBarLine> ownBars(ImmutableArray<ChartBarLine>.Builder main, List<TjaRouteBlock> blocks, string route)
    {
        var blocksOfRoute = blocks.Where(block => block.Routes.ContainsKey(route)).ToList();
        ImmutableArray<ChartBarLine> own = [.. main.Where(bar => !blocksOfRoute.Any(block => bar.Time >= block.Start && bar.Time < block.End))
            .Concat(blocksOfRoute.SelectMany(block => block.Routes[route].Bars)).OrderBy(static bar => bar.Time)];
        return own.SequenceEqual(main.OrderBy(static bar => bar.Time)) ? [] : own;
    }

    // A #BRANCHSTART: judged At, its routes from Start; Condition "p,80,90" etc.; routes under #LEVELHOLD.
    private sealed record TjaCheck(TimeSpan At, TimeSpan Start, string Condition, ChartBranch[] Held);

    private static ChartBranch routeOf(string marker) => marker switch
    {
        "#N" => ChartBranch.Normal,
        "#E" => ChartBranch.Expert,
        _ => ChartBranch.Master,
    };

    /// <summary>
    /// The checks as fumen thresholds, the way tja2fumen converts them: <c>r,a,b</c> are roll hits;
    /// <c>p,a,b</c> percentages of the most points the route's notes and balloons since the previous check
    /// can earn (0 or less: always, over 100: never). Only rolls count when every condition is a roll
    /// count (or a p that is always/never met), only notes and balloons when none is.
    /// </summary>
    /// <remarks>
    /// ponytail: points reset at every check as in fumen, so a TJA counting on past one without #SECTION
    /// counts from the last check; <c>s</c> (score) conditions keep the route.
    /// </remarks>
    private static ChartBranching branching(List<TjaCheck> checks, ImmutableArray<PlayableHitObject> notes,
        ImmutableArray<PlayableLongNote> longNotes)
    {
        var parsed = checks.Select(static check =>
        {
            var parts = check.Condition.Split(',', StringSplitOptions.TrimEntries);
            var type = parts.Length > 0 ? parts[0].ToLowerInvariant() : string.Empty;
            double value(int index) => parts.Length > index
                && double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && double.IsFinite(number) ? number : 0;
            return (Check: check, Type: type, Expert: value(1), Master: value(2));
        }).ToArray();
        var always = (double percent) => percent <= 0 || percent > 100;
        var rollsOnly = parsed.All(item => item.Type == "r" || item.Type == "p" && always(item.Expert) && always(item.Master));
        var notesOnly = parsed.All(static item => item.Type != "r");
        var points = ChartBranchPoints.Default;
        if (rollsOnly)
            points = points with { Great = 0, Good = 0, BigGreat = 0, BigGood = 0, Balloon = 0, Kusudama = 0 };
        else if (notesOnly)
            points = points with { Roll = 0, BigRoll = 0 };
        var result = ImmutableArray.CreateBuilder<ChartBranchCheck>(parsed.Length);
        var since = TimeSpan.Zero;
        foreach (var (check, type, expert, master) in parsed)
        {
            ChartBranchThreshold row(ChartBranch route)
            {
                if (check.Held.Contains(route))
                    return route switch
                    {
                        ChartBranch.Normal => new(int.MaxValue, int.MaxValue),
                        ChartBranch.Expert => new(0, int.MaxValue),
                        _ => new(0, 0),
                    };
                if (type == "r")
                    return new(rolls(expert), rolls(master));
                if (type != "p")
                    return ChartBranchThreshold.Stay;
                var most = notes.Where(note => note.StartTime >= since && note.StartTime < check.At && PlayableChart.IsOn(note.Branch, route))
                        .Sum(note => (long)(note.IsStrong ? points.BigGreat : points.Great))
                    + longNotes.Where(note => note.IsBalloon && note.StartTime >= since && note.StartTime < check.At
                            && PlayableChart.IsOn(note.Branch, route))
                        .Sum(note => (long)(note.Kind == PlayableLongNoteKind.Balloon ? points.Balloon : points.Kusudama));
                int percentOf(double percent) => percent <= 0 ? 0 : percent > 100 ? int.MaxValue
                    : (int)Math.Min(int.MaxValue, Math.Floor(most * percent / 100));
                return new(percentOf(expert), percentOf(master));
            }
            result.Add(new ChartBranchCheck(check.At, check.Start, row(ChartBranch.Normal), row(ChartBranch.Expert), row(ChartBranch.Master)));
            since = check.At;
        }
        return new ChartBranching(result.MoveToImmutable(), points);

        static int rolls(double hits) => hits <= 0 ? 0 : (int)Math.Min(int.MaxValue, Math.Ceiling(hits));
    }

    private static void readHeader(string line, ref string course, ref string bpm, ref string offset)
    {
        var colon = line.IndexOf(':');
        if (colon <= 0)
            return;
        var name = line[..colon].Trim();
        var value = line[(colon + 1)..].Trim();
        if (name.Equals("COURSE", StringComparison.OrdinalIgnoreCase))
            course = value;
        else if (name.Equals("BPM", StringComparison.OrdinalIgnoreCase))
            bpm = value;
        else if (name.Equals("OFFSET", StringComparison.OrdinalIgnoreCase))
            offset = value;
    }

    private static void applyCommand(
        string line,
        ref int numerator,
        ref int denominator,
        ref decimal bpm,
        ref TjaScroll scroll,
        ref bool isGoGo,
        ref bool isBarlineVisible,
        ref decimal cursorSeconds,
        ImmutableArray<ChartTimingPoint>.Builder timingPoints,
        ImmutableArray<ChartScrollPoint>.Builder scrollPoints,
        ImmutableArray<ChartEffectPoint>.Builder effectPoints,
        TjaEffectsBuilder drawn,
        bool mainRoute)
    {
        var separator = line.IndexOfAny([' ', '\t']);
        var name = (separator < 0 ? line : line[..separator]).ToUpperInvariant();
        var argument = separator < 0 ? string.Empty : line[(separator + 1)..].Trim();
        switch (name)
        {
            case "#MEASURE":
                var parts = argument.Split('/');
                if (parts.Length != 2
                    || !int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out numerator)
                    || !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out denominator)
                    || numerator is 0 or int.MinValue
                    || denominator is 0 or int.MinValue)
                {
                    throw new InvalidDataException("TJA #MEASURE requires non-zero integer numerator/denominator values.");
                }
                // A negative measure goes with a negative tempo (#BPMCHANGE) so time still runs forward: it lasts as
                // long as its positive one. ponytail: a sign on one of the two alone is read the same way.
                (numerator, denominator) = (Math.Abs(numerator), Math.Abs(denominator));
                appendOrReplace(timingPoints, new ChartTimingPoint(controlTime(timingPoints, cursorSeconds), (double)bpm, numerator, denominator));
                break;
            case "#BPMCHANGE":
                bpm = nonZeroNumber(argument, "#BPMCHANGE");
                // A negative tempo (TJAP3/OpenTaiko/YataiDON, paired with a negative #MEASURE so time still runs
                // forward) keeps its pace and runs the scroll backwards: by time (#NMSCROLL) the notes come from the
                // other side; the beat count (#HBSCROLL/#BMSCROLL) counts down, so the lane slides back.
                if (scroll.BpmBack != (bpm < 0))
                {
                    scroll = scroll with { BpmBack = !scroll.BpmBack };
                    if (scroll.Mode == 0)
                        appendOrReplace(scrollPoints, scrollPoint(controlTime(scrollPoints, cursorSeconds), scroll));
                }
                bpm = Math.Abs(bpm);
                if (mainRoute)
                    drawn.TempoChanged(cursorSeconds, scroll.BpmBack ? -bpm : bpm);
                appendOrReplace(timingPoints, new ChartTimingPoint(controlTime(timingPoints, cursorSeconds), (double)bpm, numerator, denominator));
                break;
            case "#SCROLL":
                var (re, im) = complex(argument, "#SCROLL");
                scroll = scroll with { Re = re, Im = im };
                appendOrReplace(scrollPoints, scrollPoint(controlTime(scrollPoints, cursorSeconds), scroll));
                break;
            case "#JPOSSCROLL":
            {
                // #JPOSSCROLL <seconds> <pixels, maybe x+yi> [direction]: direction 0 moves the way the notes
                // travel (left for +x), 1 as written (OpenTaiko). ponytail: one list for every 譜面分岐 route.
                var fields = argument.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 2)
                    throw new InvalidDataException("TJA #JPOSSCROLL requires a duration and a distance.");
                var seconds = Math.Max(0, finiteDouble(fields[0], "#JPOSSCROLL"));
                var (x, y) = complex(fields[1], "#JPOSSCROLL");
                if (fields.Length < 3 || fields[2] == "0")
                    (x, y) = (0 - x, 0 - y); // 0 - x: no -0 for a move that does not go that way
                drawn.MoveTarget(cursorSeconds, seconds, x, y);
                break;
            }
            case "#DELAY":
                // Negative delays are legal: editors offset one note with #DELAY x … #DELAY -x.
                var delay = finiteDecimal(argument, "#DELAY");
                if (mainRoute)
                    drawn.Delayed(cursorSeconds, delay, scroll.BpmBack ? -bpm : bpm);
                cursorSeconds = checked(cursorSeconds + delay);
                ensureTimeFits(cursorSeconds, "TJA #DELAY places the chart outside the supported time range.");
                break;
            case "#GOGOSTART":
                isGoGo = true;
                appendOrReplace(effectPoints, new ChartEffectPoint(controlTime(effectPoints, cursorSeconds), true));
                break;
            case "#GOGOEND":
                isGoGo = false;
                appendOrReplace(effectPoints, new ChartEffectPoint(controlTime(effectPoints, cursorSeconds), false));
                break;
            case "#BARLINEON":
                isBarlineVisible = true;
                break;
            case "#BARLINEOFF":
                isBarlineVisible = false;
                break;
            case "#DIRECTION":
                // 0 from the right (default), 1 above, 2 below, 3 upper right, 4 lower right, 5 left, 6 upper left, 7 lower left.
                scroll = scroll with { Direction = int.TryParse(argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out var direction)
                    && direction is >= 0 and <= 7 ? direction : 0 };
                appendOrReplace(scrollPoints, scrollPoint(controlTime(scrollPoints, cursorSeconds), scroll));
                break;
            case "#SUDDEN":
            {
                // #SUDDEN <show> <wait>: notes appear show seconds early and stand still until wait seconds are left;
                // 0 turns either off (OpenTaiko: under a millisecond counts as 0).
                var fields = argument.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 2)
                    throw new InvalidDataException("TJA #SUDDEN requires an appear and a wait time.");
                TimeSpan? seconds(string value) => finiteDouble(value, "#SUDDEN") is var time && Math.Abs(time) >= 0.001
                    ? TimeSpan.FromSeconds(time) : null;
                scroll = scroll with { Show = seconds(fields[0]), Wait = seconds(fields[1]) };
                appendOrReplace(scrollPoints, scrollPoint(controlTime(scrollPoints, cursorSeconds), scroll));
                break;
            }
            case "#HBSCROLL":
            case "#BMSCROLL":
            case "#NMSCROLL":
                // Scroll by beats (#HBSCROLL), by beats ignoring #SCROLL (#BMSCROLL), or by time again (#NMSCROLL).
                scroll = scroll with { Mode = name switch { "#HBSCROLL" => 1, "#BMSCROLL" => 2, _ => 0 } };
                appendOrReplace(scrollPoints, scrollPoint(controlTime(scrollPoints, cursorSeconds), scroll));
                break;
            case "#CAMHOFFSET" or "#CAMVOFFSET" or "#CAMZOOM" or "#CAMROTATION" or "#CAMHSCALE" or "#CAMVSCALE" when mainRoute:
                // TJAPlayer3-Extended (YataiDON, OpenTaiko): the whole screen moves (stage pixels), zooms, turns
                // (degrees, clockwise) or stretches about its centre. A bad value skips the command.
                if (cameraProperty(name[4..]) is { } setProperty && double.TryParse(argument.Split(',')[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var setValue)
                    && double.IsFinite(setValue))
                    drawn.CameraSet(cursorSeconds, setProperty, setValue);
                break;
            case { } start when mainRoute && start.StartsWith("#CAM", StringComparison.Ordinal) && start.EndsWith("START", StringComparison.Ordinal)
                && cameraProperty(start[4..^5]) is { } startProperty:
            {
                // #CAM…START from,to[,IN|OUT|IN_OUT[,LINEAR|CUBIC|QUARTIC|QUINTIC|SINUSOIDAL|EXPONENTIAL|CIRCULAR]] … #CAM…END
                var fields = argument.Split(',', StringSplitOptions.TrimEntries);
                if (fields.Length >= 2
                    && double.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var from) && double.IsFinite(from)
                    && double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var to) && double.IsFinite(to))
                    drawn.CameraStart(cursorSeconds, startProperty, from, to,
                        cameraEase(fields.Length > 2 ? fields[2] : "IN", fields.Length > 3 ? fields[3] : "LINEAR"));
                break;
            }
            case { } end when mainRoute && end.StartsWith("#CAM", StringComparison.Ordinal) && end.EndsWith("END", StringComparison.Ordinal)
                && cameraProperty(end[4..^3]) is { } endProperty:
                drawn.CameraEnd(cursorSeconds, endProperty);
                break;
            case "#BORDERCOLOR" when mainRoute:
            {
                // #BORDERCOLOR r,g,b (0-255): the colour around the stage; #CAMRESET keeps it (YataiDON).
                var fields = argument.Split(',', StringSplitOptions.TrimEntries);
                var rgb = new double[3];
                if (fields.Length >= 3 && Enumerable.Range(0, 3).All(i => double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out rgb[i]) && double.IsFinite(rgb[i])))
                {
                    drawn.CameraSet(cursorSeconds, "borderred", rgb[0]);
                    drawn.CameraSet(cursorSeconds, "bordergreen", rgb[1]);
                    drawn.CameraSet(cursorSeconds, "borderblue", rgb[2]);
                }
                break;
            }
            case "#CAMRESET" when mainRoute:
                drawn.CameraReset(cursorSeconds);
                break;
            case "#LYRIC" when mainRoute:
                drawn.Lyric(cursorSeconds, argument);
                break;
            case "#SENOTECHANGE":
                drawn.NoteText(int.TryParse(argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out var text) ? text : 0);
                break;
            case "#GAMETYPE" when !argument.Equals("Taiko", StringComparison.OrdinalIgnoreCase):
                throw new NotSupportedException($"TJA #GAMETYPE {argument} (OpenTaiko) is not a taiko chart.");
            case "#NEXTSONG":
                throw new NotSupportedException("TJA #NEXTSONG (a dan course in one file) is not supported.");
            default:
                // #SECTION and anything else (OpenTaiko's object commands, #SPLITLANE, #BGAON,
                // typos): the chart plays as written without the effect.
                // ponytail: silently; a diagnostics list if users ask why an effect is missing.
                break;
        }
    }

    // The scroll state between commands: #SCROLL's speed, #DIRECTION, #SUDDEN.
    // The modchart camera property a TJAPlayer3-Extended camera command names (#CAM<name>, #CAM<name>START/END).
    private static string? cameraProperty(string name) => name switch
    {
        "HOFFSET" or "HMOVE" => "x",
        "VOFFSET" or "VMOVE" => "y",
        "ZOOM" => "scale",
        "ROTATION" => "rotation",
        "HSCALE" => "scalex",
        "VSCALE" => "scaley",
        _ => null,
    };

    // A camera ease's direction and curve (YataiDON's defaults: IN, LINEAR; unknown words fall back to them).
    private static ChartEase cameraEase(string direction, string curve)
    {
        var suffix = curve.ToUpperInvariant() switch
        {
            "CUBIC" => "Cubic", "QUARTIC" => "Quart", "QUINTIC" => "Quint", "SINUSOIDAL" => "Sine",
            "EXPONENTIAL" => "Expo", "CIRCULAR" => "Circ", _ => null,
        };
        var prefix = direction.ToUpperInvariant() switch { "OUT" => "Out", "IN_OUT" => "InOut", _ => "In" };
        return suffix is null ? ChartEase.Linear : Enum.Parse<ChartEase>(prefix + suffix);
    }

    // Mode: 0 by time, 1 by beat (#HBSCROLL), 2 by beat at speed 1 (#BMSCROLL).
    // BpmBack: a negative tempo is in force, reversing time scrolling (beat scrolling reverses through the beat count).
    private readonly record struct TjaScroll(double Re, double Im, int Direction, TimeSpan? Show, TimeSpan? Wait, int Mode,
        bool BpmBack = false)
    {
        public double Sign => Mode == 0 && BpmBack ? -1 : 1;
    }

    // #DIRECTION turns the real speed (OpenTaiko's table: diagonals keep the full speed on both axes); a complex
    // #SCROLL keeps its own vertical part (TJAP3).
    private static ChartScrollPoint scrollPoint(TimeSpan time, TjaScroll scroll)
    {
        // #BMSCROLL ignores #SCROLL and #DIRECTION (OpenTaiko: speed 1, no vertical part); the speed option still applies.
        if (scroll.Mode == 2)
            return new(time, scroll.Sign) { Show = scroll.Show, Wait = scroll.Wait, ByBeat = true };
        var (re, im) = scroll.Direction switch
        {
            1 => (0, -scroll.Re),
            2 => (0, scroll.Re),
            3 => (scroll.Re, -scroll.Re),
            4 => (scroll.Re, scroll.Re),
            5 => (-scroll.Re, 0),
            6 => (-scroll.Re, -scroll.Re),
            7 => (-scroll.Re, scroll.Re),
            _ => (scroll.Re, 0d),
        };
        return new(time, re * scroll.Sign) { Imaginary = (scroll.Im != 0 ? scroll.Im : im) * scroll.Sign, Show = scroll.Show, Wait = scroll.Wait, ByBeat = scroll.Mode == 1 };
    }

    /// <summary>A TJA real or complex number: <c>2</c>, <c>-1.5</c>, <c>3i</c>, <c>1+2i</c>, <c>0-100i</c>, <c>-i</c>.</summary>
    internal static (double Re, double Im) complex(string value, string field)
    {
        var text = value.Replace(" ", "");
        if (!text.EndsWith('i'))
            return (finiteDouble(text, field), 0);
        text = text[..^1];
        // The imaginary part starts at the last sign that is not the first character or an exponent's.
        var split = Math.Max(text.Length - 1, 0);
        while (split > 0 && !(text[split] is '+' or '-' && text[split - 1] is not ('e' or 'E')))
            split--;
        var (re, im) = (text[..split], text[split..]);
        if (im is "" or "+" or "-")
            im += "1";
        return (re.Length == 0 ? 0 : finiteDouble(re, field), finiteDouble(im, field));
    }

    // Control points stay in file order: one a negative #DELAY moves before the previous point takes
    // effect at that point's time, so the last command written still wins for the notes after it.
    private static TimeSpan controlTime<T>(ImmutableArray<T>.Builder points, decimal seconds)
        where T : struct
    {
        var time = chartTime(seconds);
        var previousTime = timeOf(points[^1]);
        return time > previousTime ? time : previousTime;
    }

    private static void appendOrReplace<T>(ImmutableArray<T>.Builder points, T point)
        where T : struct
    {
        if (timeOf(points[^1]) == timeOf(point))
            points[^1] = point;
        else
            points.Add(point);
    }

    private static TimeSpan timeOf<T>(T point) where T : struct => point switch
    {
        ChartTimingPoint value => value.Time,
        ChartScrollPoint value => value.Time,
        ChartEffectPoint value => value.Time,
        _ => throw new InvalidOperationException("Unsupported control point type."),
    };

    private static string normalizePlayer(ReadOnlySpan<char> value) => value.Trim().ToString().ToUpperInvariant() switch
    {
        "1P" => "P1",
        "2P" => "P2",
        var player => player,
    };

    private static decimal nonZeroNumber(string value, string field)
    {
        var number = finiteDecimal(value, field);
        return number != 0 ? number : throw new InvalidDataException($"TJA {field} must not be zero.");
    }

    private static decimal finiteDecimal(string value, string field) =>
        decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new InvalidDataException($"TJA {field} must be a finite decimal number.");

    private static double finiteDouble(string value, string field) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
        && double.IsFinite(number)
            ? number
            : throw new InvalidDataException($"TJA {field} must be a finite number.");

    private static TimeSpan authoredOffset(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return TimeSpan.Zero;
        var seconds = finiteDecimal(value, "OFFSET");
        if (Math.Abs(seconds) > (decimal)TimeSpan.MaxValue.TotalSeconds)
            throw new InvalidDataException("TJA OFFSET does not fit in a time span.");
        return TimeSpan.FromTicks(decimal.ToInt64(decimal.Round(seconds * TicksPerSecond)));
    }

    private static TimeSpan chartTime(decimal seconds)
    {
        ensureTimeFits(seconds, "The TJA chart exceeds the supported time range.");
        return TimeSpan.FromTicks(decimal.ToInt64(decimal.Round(seconds * TicksPerSecond)));
    }

    private static void ensureTimeFits(decimal seconds, string message)
    {
        if (seconds < 0 || seconds > (decimal)TimeSpan.MaxValue.TotalSeconds)
            throw new InvalidDataException(message);
    }
}
