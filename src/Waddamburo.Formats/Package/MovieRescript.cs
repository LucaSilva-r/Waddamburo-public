using Waddamburo.Formats.Lmb;

namespace Waddamburo.Formats.Package;

/// <summary>
/// Runs our own script on a game movie's timelines in place of the game's code. The movie stays the player's own (read
/// from their install, never written anywhere); only its code changes, in memory:
/// <list type="bullet">
/// <item>The root timeline's first-frame scripts, where Lumen compiled every class definition and registerClass
/// (#initclip), become empty, and the last of them runs <paramref name="source"/> instead: our classes register under the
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
        ArgumentNullException.ThrowIfNull(movie);
        if (movie.Properties?.RootCharacterId is not { } rootId
            || movie.Sprites.FirstOrDefault(sprite => sprite.CharacterId == rootId) is not { } root)
            throw new FormatException($"{file}: the movie has no root timeline to run a script on.");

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
        if (firstFrame.Count == 0)
            throw new FormatException($"{file}: the movie's root has no first-frame script to replace.");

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

        var actions = movie.Actions.ToArray();
        System.Collections.Immutable.ImmutableArray<byte> empty = [0x00];
        foreach (var action in firstFrame.SkipLast(1))
            actions[action] = actions[action].WithBytecode(empty);
        actions[firstFrame[^1]] = actions[firstFrame[^1]].WithBytecode([.. code]);
        return movie with { Strings = [.. strings], Actions = [.. actions] };
    }
}
