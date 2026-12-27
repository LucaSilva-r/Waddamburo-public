using Waddamburo.Formats.Lmb;
using Waddamburo.Game;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// The pictures a roll sends over the backdrop (renda_effect): each hit plays one of the movie's effectparts, picked at
/// random, from a random spot of the lane's area. The movie holds one set of them; it is given as many as can be out at once.
/// </summary>
internal sealed class NijiiroRollEffect
{
    private const int Copies = 25;

    // Where they start, by movie: in solo play over the whole stage, for two players in each one's strip (the movie's pixels, both ends included).
    private readonly record struct Area(int Left, int Top, int Right, int Bottom);
    private static readonly Dictionary<string, (Area Solo, Area Duet)> Areas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["renda_effect_chidori"] = (new(0, 1100, 960, 1100), new(0, 300, 1500, 300)),
        ["renda_effect_hamaya"] = (new(0, 1100, 960, 1100), new(0, 300, 1500, 300)),
        ["renda_effect_shuriken"] = (new(-50, 100, -50, 1000), new(-50, 70, -50, 200)),
        ["renda_b_001"] = (new(1900, 600, 1980, 780), new(1900, 0, 1980, 180)),
        ["renda_b_002"] = (new(600, 450, 1320, 480), new(600, -45, 1320, -30)), // its effect clip is drawn 1.5 times larger, its spots with it
        ["renda_b_003"] = (new(1900, 600, 1980, 780), new(1900, 0, 1980, 180)),
        ["renda_b_004"] = (new(1900, 600, 1980, 780), new(1900, 0, 1980, 180)),
        ["renda_b_005"] = (new(-150, 1080, 1350, 1230), new(-150, 300, 1350, 342)),
        ["renda_b_006"] = (new(0, 1080, 640, 1180), new(0, 600, 640, 700)),
        ["renda_b_010"] = (new(-150, 1080, 1350, 1230), new(-150, 300, 1350, 342)),
        ["renda_b_013"] = (new(-150, 1080, 1350, 1230), new(-150, 300, 1350, 342)),
        ["renda_b_014"] = (new(0, 1080, 640, 1180), new(0, 600, 640, 700)),
        ["renda_b_019"] = (new(100, 720, 1800, 1020), new(100, 0, 1800, 300)),
        ["renda_b_020"] = (new(0, 1080, 640, 1180), new(0, 600, 640, 700)),
    };

    private readonly Area _area;
    private readonly string[][] _parts; // by copy: its parts' paths
    private readonly int[] _playing = new int[Copies]; // by copy: the part under way, -1 none
    private readonly int[] _frame = new int[Copies];
    private int _next;

    public LumenPlayer Movie { get; }

    public NijiiroRollEffect(LumenPlayer movie, bool duet)
    {
        Movie = movie;
        var (solo, strip) = Areas.GetValueOrDefault(Path.GetFileNameWithoutExtension(movie.Archive) ?? "", Areas["renda_effect_chidori"]);
        _area = duet ? strip : solo;
        movie.TryGotoLabel("", duet ? "mask_2p" : "mask_1p", play: false);
        var parts = Enumerable.Range(1, 99).TakeWhile(part => movie.InstanceFrame($"effect0/effectparts_{part}") is not null).Count();
        _parts = [.. Enumerable.Range(0, Copies).Select(copy => (string[])[.. Enumerable.Range(1, parts).Select(part => $"effect{copy}/effectparts_{part}")])];
        for (var copy = 0; copy < Copies; copy++)
        {
            _playing[copy] = -1;
            foreach (var part in _parts[copy])
            {
                movie.TryGotoFrame(part, 0, play: false);
                movie.SetInstanceHidden(part, true);
            }
        }
    }

    public void Hit()
    {
        var copy = _next;
        if (_parts[copy].Length == 0) return;
        _next = (copy + 1) % Copies;
        stop(copy);
        var part = Random.Shared.Next(_parts[copy].Length);
        Movie.SetInstanceOffset($"effect{copy}", Random.Shared.Next(_area.Left, _area.Right + 1), Random.Shared.Next(_area.Top, _area.Bottom + 1));
        Movie.SetInstanceHidden(_parts[copy][part], false);
        Movie.TryGotoFrame(_parts[copy][part], 0, play: true);
        _playing[copy] = part;
        _frame[copy] = 0;
    }

    /// <summary>Once a tick: a picture that has played to its end goes.</summary>
    public void Tick()
    {
        for (var copy = 0; copy < Copies; copy++)
        {
            if (_playing[copy] < 0 || Movie.InstanceFrame(_parts[copy][_playing[copy]]) is not { Frame: var frame, Playing: var playing })
                continue;
            if (frame < _frame[copy] || !playing)
                stop(copy);
            else
                _frame[copy] = frame;
        }
    }

    private void stop(int copy)
    {
        if (_playing[copy] < 0) return;
        var part = _parts[copy][_playing[copy]];
        Movie.SetInstanceHidden(part, true);
        Movie.TryGotoFrame(part, 0, play: false);
        _playing[copy] = -1;
    }

    /// <summary>The decoded movie's one "effect" clip becomes effect0..24, over each other.</summary>
    public static void Decoded(LumenMovieContent content)
    {
        var definition = content.Definition;
        var strings = definition.Strings.ToList();
        var first = (uint)strings.Count;
        for (var copy = 0; copy < Copies; copy++)
            strings.Add(new LmbString(strings.Count, "effect" + copy, -1));
        var sprites = definition.Sprites.Select(sprite => sprite with
        {
            Timeline = [.. sprite.Timeline.SelectMany(command => command.Kind == LmbCommandKind.PlaceObject && command.CharacterId != 0
                && command.NameStringIndex < definition.Strings.Length && definition.Strings[(int)command.NameStringIndex].Value == "effect"
                ? Enumerable.Range(0, Copies).Select(copy => command with
                {
                    NameStringIndex = first + (uint)copy, PlacementId = command.PlacementId + (uint)copy, Depth = (ushort)(command.Depth + copy),
                }) : [command])],
        }).ToArray();
        content.Replace(definition with { Strings = [.. strings], Sprites = [.. sprites] }, content.Textures);
    }
}
