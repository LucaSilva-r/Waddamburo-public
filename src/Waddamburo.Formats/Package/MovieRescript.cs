using Waddamburo.Formats.Lmb;

namespace Waddamburo.Formats.Package;

/// <summary>
/// Runs our own script on a game movie's timelines in place of the game's code. The movie stays the player's own (read
/// from their install, never written anywhere); only its code changes, in memory:
/// <list type="bullet">
/// <item>The root timeline's first-frame scripts, where Lumen compiled every class definition and registerClass
/// (#initclip), become empty, and the last of them runs our source instead: our classes register under the
/// movie's own linkage names, and our code runs as the root's frame script.</item>
/// <item>Every other timeline script is kept: the timelines' own stop() calls and the callbacks they make when an
/// animation reaches a label (FinishTween("slidein_end") and the like) then land in our classes.</item>
/// </list>
/// </summary>
public static class MovieRescript
{
    /// <param name="movie">The game's movie.</param>
    /// <param name="source">Our script (ActionScript 2, as skin movies use).</param>
    /// <param name="file">Its name, for error messages.</param>
    public static LmbMovieDefinition Apply(LmbMovieDefinition movie, string source, string file)
    {
        var root = rootOf(movie, file);
        var rootId = root.CharacterId;
        // The root's first frame: its commands up to the second frame.
        var firstFrame = new List<uint>();
        var frame = 0u;
        foreach (var command in root.Timeline)
        {
            if (command.Kind == LmbCommandKind.ShowFrame)
                frame = command.Frame;
            else if (command.Kind == LmbCommandKind.DoAction && frame == 0)
                firstFrame.Add(command.ActionIndex);
        }
        // A root without a script there (Nijiiro's entry) gets one, last in its first frame.
        if (firstFrame.Count == 0)
        {
            movie = withAction(movie, root, first: false, file);
            firstFrame.Add((uint)movie.Actions.Length - 1);
        }

        // Timelines may share one action (a bare stop()): the root's are its own, or our script would run on the others too.
        var uses = movie.Sprites.SelectMany(static each => each.Timeline).Where(static each => each.Kind == LmbCommandKind.DoAction)
            .CountBy(static each => each.ActionIndex).ToDictionary();
        var own = new List<LmbAction>();
        var timelineNow = movie.Sprites.First(each => each.CharacterId == rootId).Timeline.ToArray();
        var at0 = 0u;
        for (int i = 0, n = 0; i < timelineNow.Length; i++)
        {
            if (timelineNow[i].Kind == LmbCommandKind.ShowFrame)
                at0 = timelineNow[i].Frame;
            else if (timelineNow[i].Kind == LmbCommandKind.DoAction && at0 == 0)
            {
                if (uses[firstFrame[n]] > 1)
                {
                    own.Add(movie.Actions[(int)firstFrame[n]] with { Index = movie.Actions.Length + own.Count });
                    firstFrame[n] = (uint)own[^1].Index;
                    timelineNow[i] = timelineNow[i] with { ActionIndex = firstFrame[n] };
                }
                n++;
            }
        }
        if (own.Count > 0)
            movie = movie with
            {
                Actions = [.. movie.Actions, .. own],
                Sprites = [.. movie.Sprites.Select(each => each.CharacterId == rootId ? each with { Timeline = [.. timelineNow] } : each)],
            };

        (movie, var code) = compile(movie, source, file);

        var actions = movie.Actions.ToArray();
        System.Collections.Immutable.ImmutableArray<byte> empty = [0x00];
        foreach (var action in firstFrame.SkipLast(1))
            actions[action] = actions[action].WithBytecode(empty);
        actions[firstFrame[^1]] = actions[firstFrame[^1]].WithBytecode([.. code]);
        return movie with { Actions = [.. actions] };
    }

    /// <summary>
    /// Runs our script in front of the movie's own code, all of which stays and runs: a translator. It gives the movie
    /// the functions it calls (its globals, <c>flash.external.ExternalInterface.call</c>) in terms of the provider's
    /// names, and calls the movie's callbacks (<c>Wd.call</c>) with what the engine knows.
    /// </summary>
    /// <param name="movie">The game's movie.</param>
    /// <param name="source">Our script. It shares the root timeline with the movie: keep its variables inside a function.</param>
    /// <param name="file">Its name, for error messages.</param>
    public static LmbMovieDefinition Translate(LmbMovieDefinition movie, string source, string file)
    {
        movie = withAction(movie, rootOf(movie, file), first: true, file);
        // Once: a root that loops comes back to its first frame. On the script's first line, so its line numbers stay.
        // Each of a movie's translators has its flag.
        var once = "this._translated" + (movie.Actions.Length - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        (movie, var code) = compile(movie, $"if (!{once}) {{ {once} = true; " + source + "\n}", file);
        return movie with { Actions = movie.Actions.SetItem(movie.Actions.Length - 1, movie.Actions[^1].WithBytecode([.. code])), Translated = true };
    }

    private static LmbSpriteDefinition rootOf(LmbMovieDefinition movie, string file)
    {
        ArgumentNullException.ThrowIfNull(movie);
        return movie.Properties?.RootCharacterId is { } rootId
            && movie.Sprites.FirstOrDefault(sprite => sprite.CharacterId == rootId) is { } root ? root
            : throw new FormatException($"{file}: the movie has no root timeline to run a script on.");
    }

    // An empty action (the movie's last) run by the root's first frame, before or after its other commands.
    private static LmbMovieDefinition withAction(LmbMovieDefinition movie, LmbSpriteDefinition root, bool first, string file)
    {
        var added = new LmbAction(movie.Actions.Length, [0x00], -1) { Code = new Avm1CodeBlock(0, 0, []) };
        var timeline = root.Timeline.ToList();
        var start = timeline.FindIndex(static each => each.Kind == LmbCommandKind.ShowFrame);
        if (start < 0)
            throw new FormatException($"{file}: the movie's root has no frame to run a script on.");
        var end = first ? start + 1
            : timeline.FindIndex(start + 1, static each => each.Kind is LmbCommandKind.ShowFrame or LmbCommandKind.FrameKey);
        timeline.Insert(end < 0 ? timeline.Count : end, LmbTimelineCommand.DoAction((uint)added.Index, 0, timeline[start].RawRecord));
        timeline[start] = timeline[start] with { DeclaredCommandCount = timeline[start].DeclaredCommandCount + 1 };
        return movie with
        {
            Actions = [.. movie.Actions, added],
            Sprites = [.. movie.Sprites.Select(each => each.CharacterId == root.CharacterId ? each with { Timeline = [.. timeline] } : each)],
        };
    }

    private static (LmbMovieDefinition Movie, byte[] Code) compile(LmbMovieDefinition movie, string source, string file)
    {
        var strings = movie.Strings.ToList();
        var index = new Dictionary<string, ushort>(StringComparer.Ordinal);
        for (var i = 0; i < strings.Count; i++)
            index.TryAdd(strings[i].Value, (ushort)i);
        ushort intern(string text)
        {
            if (index.TryGetValue(text, out var at))
                return at;
            if (strings.Count > ushort.MaxValue)
                throw new FormatException($"{file}: too many strings for the movie's pool.");
            at = (ushort)strings.Count;
            strings.Add(new LmbString(at, text, -1));
            index[text] = at;
            return at;
        }
        var code = ActionScript.Compile(source, file, intern);
        return (movie with { Strings = [.. strings] }, [.. code]);
    }
}
