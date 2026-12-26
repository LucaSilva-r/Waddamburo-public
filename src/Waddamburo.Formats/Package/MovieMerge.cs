using Waddamburo.Formats.Lmb;

namespace Waddamburo.Formats.Package;

/// <summary>
/// Puts movies the game loads into a movie's clips there for good, in memory: each named clip becomes the other movie's
/// root timeline. One script then drives them all by their own names, on one timeline order (Nijiiro's Song Select is
/// some forty small movies in one). For movies of timelines only, as Nijiiro's are: no classes, no functions.
/// </summary>
public static class MovieMerge
{
    /// <param name="movie">The movie with the clips to fill.</param>
    /// <param name="paths">The clips ("main/kanban/kanban_song_1"), from the root; every clip placed under that name counts.</param>
    /// <param name="child">The movie each of them becomes (kept once, however many clips show it).</param>
    /// <param name="textureOffset">Where the child's textures start in the merged movie's.</param>
    public static LmbMovieDefinition Mount(LmbMovieDefinition movie, IReadOnlyCollection<string> paths, LmbMovieDefinition child, int textureOffset)
    {
        ArgumentNullException.ThrowIfNull(movie);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(child);
        if (movie.Properties?.RootCharacterId is not { } root || child.Properties?.RootCharacterId is not { } childRoot)
            throw new FormatException("A movie without a root timeline can't be merged.");

        // The child's own numbers, moved past the movie's.
        var characters = movie.Sprites.Select(static each => each.CharacterId).Concat(movie.Shapes.Select(static each => each.CharacterId))
            .Concat(movie.Texts.Select(static each => each.CharacterId)).Append(root).Max() + 1;
        var (matrices, translations, colours) = (movie.Matrices.Length, movie.Translations.Length, (uint)movie.ColorTransforms.Length);
        var (bounds, actions) = ((uint)movie.Bounds.Length, (uint)movie.Actions.Length);
        if (matrices + child.Matrices.Length >= ushort.MaxValue || translations + child.Translations.Length >= ushort.MaxValue)
            throw new FormatException("The merged movie has too many positions.");

        var strings = movie.Strings.ToBuilder();
        var known = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var each in strings)
            known.TryAdd(each.Value, (uint)each.Index);
        uint text(uint index)
        {
            if (index >= child.Strings.Length)
                return index;
            var value = child.Strings[(int)index].Value;
            if (known.TryGetValue(value, out var at))
                return at;
            at = (uint)strings.Count;
            if (at > ushort.MaxValue) // an action names its string in 16 bits
                throw new FormatException("The merged movie has too many strings.");
            strings.Add(new LmbString((int)at, value, -1));
            return known[value] = at;
        }

        static uint moved(uint index, uint by) => index == uint.MaxValue ? index : index + by; // all ones: none
        LmbTimelineCommand command(LmbTimelineCommand each) => each.Kind switch
        {
            LmbCommandKind.FrameLabel => each with { StringIndex = text(each.StringIndex) },
            LmbCommandKind.DoAction => each with { ActionIndex = each.ActionIndex + actions },
            LmbCommandKind.RemoveObject => each with { CharacterId = moved(each.CharacterId, characters) },
            LmbCommandKind.PlaceObject => each with
            {
                CharacterId = moved(each.CharacterId, characters),
                NameStringIndex = text(each.NameStringIndex),
                PositionIndex = each.PositionKind switch
                {
                    0 => (ushort)(each.PositionIndex + matrices),
                    0x8000 => (ushort)(each.PositionIndex + translations),
                    _ => each.PositionIndex,
                },
                ColorMultiplyIndex = moved(each.ColorMultiplyIndex, colours),
                ColorAddIndex = moved(each.ColorAddIndex, colours),
            },
            _ => each,
        };

        var spriteById = movie.Sprites.ToDictionary(static each => each.CharacterId);
        foreach (var path in paths)
        {
            var holders = new HashSet<uint> { root };
            var names = path.Split('/');
            foreach (var name in names[..^1])
                holders = [.. holders.SelectMany(id => placed(id, name)).Select(static each => each.CharacterId)];
            var found = false;
            foreach (var id in holders)
            {
                if (!spriteById.TryGetValue(id, out var holder) || placed(id, names[^1]).ToArray() is not { Length: > 0 } places)
                    continue;
                found = true;
                // The same placement again on later frames (a tween's steps) may leave the name out.
                var slots = places.Select(static each => (each.Depth, each.CharacterId)).ToHashSet();
                spriteById[id] = holder with
                {
                    Timeline = [.. holder.Timeline.Select(each => each.Kind == LmbCommandKind.PlaceObject
                        && slots.Contains((each.Depth, each.CharacterId)) ? each with { CharacterId = childRoot + characters } : each)],
                };
            }
            if (!found)
                throw new FormatException($"The movie has no clip '{path}' to fill.");
        }

        return movie with
        {
            Sprites =
            [
                .. movie.Sprites.Select(each => spriteById[each.CharacterId]),
                .. child.Sprites.Select(each => each with
                {
                    CharacterId = each.CharacterId + characters,
                    UninterpretedHeaderWords = each.ExportStringIndex is { } export
                        ? each.UninterpretedHeaderWords.SetItem(1, text(export)) : each.UninterpretedHeaderWords,
                    Timeline = [.. each.Timeline.Select(command)],
                }),
            ],
            Shapes =
            [
                .. movie.Shapes,
                .. child.Shapes.Select(each => each with
                {
                    CharacterId = each.CharacterId + characters,
                    Geometry = [.. each.Geometry.Select(quad => quad with
                    {
                        // (A shape without a texture names its colour there.)
                        TextureIndex = quad.TextureIndex + (quad.Flags >> 16 == 0 ? colours : (uint)textureOffset),
                    })],
                }),
            ],
            Texts =
            [
                .. movie.Texts,
                .. child.Texts.Select(each => each with
                {
                    CharacterId = each.CharacterId + characters,
                    HtmlStringIndex = text(each.HtmlStringIndex),
                    BoundsIndex = each.BoundsIndex + bounds,
                }),
            ],
            Actions = [.. movie.Actions, .. child.Actions.Select(each => action(each, text) with { Index = each.Index + (int)actions })],
            Matrices = [.. movie.Matrices, .. child.Matrices],
            Translations = [.. movie.Translations, .. child.Translations],
            ColorTransforms = [.. movie.ColorTransforms, .. child.ColorTransforms],
            Bounds = [.. movie.Bounds, .. child.Bounds],
            Strings = strings.ToImmutable(), // last: everything above adds to it
        };

        IEnumerable<LmbTimelineCommand> placed(uint id, string name) => !spriteById.TryGetValue(id, out var sprite) ? []
            : sprite.Timeline.Where(each => each.Kind == LmbCommandKind.PlaceObject && each.NameStringIndex < movie.Strings.Length
                && movie.Strings[(int)each.NameStringIndex].Value == name);
    }

    // stop(), play() and "go to label", whose operand is a string's number: all that timelines without classes hold.
    private static LmbAction action(LmbAction action, Func<uint, uint> text)
    {
        byte[]? changed = null;
        foreach (var instruction in action.Code.Instructions)
        {
            if (instruction.Operand is null or Avm1FrameOperand)
                continue;
            if (instruction.Operand is not Avm1StringIndexOperand)
                throw new FormatException($"A movie with scripts of its own can't be merged (action {action.Index}, 0x{instruction.Opcode:X2}).");
            changed ??= [.. action.Bytecode];
            var at = instruction.Offset + 3;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(changed.AsSpan(at),
                (ushort)text(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(changed.AsSpan(at))));
        }
        return changed is null ? action : action.WithBytecode([.. changed]);
    }
}
