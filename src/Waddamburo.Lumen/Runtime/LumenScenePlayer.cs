using System.Collections.Immutable;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

/// <summary>Lookups that keep "none" as null (a layer is a value: FirstOrDefault and GetValueOrDefault give an empty one).</summary>
public static class LumenSceneLayers
{
    public static LumenSceneLayer? Find(this IEnumerable<LumenSceneLayer> layers, Func<LumenSceneLayer, bool> match)
    {
        foreach (var layer in layers)
            if (match(layer))
                return layer;
        return null;
    }

    public static LumenSceneLayer? Layer<TKey>(this IReadOnlyDictionary<TKey, LumenSceneLayer>? layers, TKey key) =>
        layers is not null && layers.TryGetValue(key, out var layer) ? layer : null;
}

/// <summary>One movie on the stage this frame: a value (made per note per frame, so it allocates nothing).</summary>
public readonly record struct LumenSceneLayer(
    LumenPlayer Player,
    LumenMatrix Transform,
    uint TextureOffset,
    uint TextureCount)
{
    /// <summary>The whole movie's opacity on the stage (a host fade, e.g. a modchart's), over its own.</summary>
    public float Alpha { get; init; } = 1;

    /// <summary>Stretch a horizontal band in movie coordinates before placement. Both end caps retain their size.</summary>
    public (float Left, float Right, float Extra)? HorizontalBand { get; init; }

    /// <summary>Apply the band's displacement at each quad centre to all four vertices.</summary>
    public bool PreserveQuadWidth { get; init; }

    public float StretchX(float x) => HorizontalBand is { } band && band.Right > band.Left
        ? x + band.Extra * Math.Clamp((x - band.Left) / (band.Right - band.Left), 0, 1) : x;

    /// <summary>Where it holds on a stage wider or narrower than 1280 (LumenStage).</summary>
    public Rendering.LumenAnchor Anchor { get; init; }

    /// <summary>A scene's <c>"ui": [x, y]</c>: the whole movie grows with the interface size (ui.scale) about that stage
    /// point (as made for 1280, moved with its anchor). Layers sharing the point grow apart together.</summary>
    public (float X, float Y)? Ui { get; init; }

    /// <summary>Where the movie goes on the stage now: its anchor, then its interface size.</summary>
    public LumenMatrix Placed
    {
        get
        {
            var placed = Rendering.LumenStage.Anchored(Transform, Anchor);
            if (Ui is not { } about || Rendering.LumenStage.UiScale is var scale && scale <= 1)
                return placed;
            var (x, y) = (about.X + placed.X - Transform.X, about.Y + placed.Y - Transform.Y);
            return placed.Then(new LumenMatrix(scale, 0, 0, scale, (1 - scale) * x, (1 - scale) * y));
        }
    }
}

/// <summary>
/// Composes independently owned Lumen players into one depth-ordered stage.
/// Texture offsets give every child movie a disjoint scene texture namespace.
/// </summary>
public sealed class LumenScenePlayer
{
    private ImmutableArray<LumenSceneLayer> _layers;

    public LumenScenePlayer(
        float stageWidth,
        float stageHeight,
        IEnumerable<LumenSceneLayer> layers)
    {
        if (!float.IsFinite(stageWidth) || stageWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(stageWidth));
        if (!float.IsFinite(stageHeight) || stageHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(stageHeight));
        ArgumentNullException.ThrowIfNull(layers);

        StageWidth = stageWidth;
        StageHeight = stageHeight;
        _layers = layers.ToImmutableArray();
        foreach (var layer in _layers)
        {
            ArgumentNullException.ThrowIfNull(layer.Player);
            if (layer.Player.StageWidth != stageWidth || layer.Player.StageHeight != stageHeight)
                throw new ArgumentException("Every child player must use the scene's logical stage size.", nameof(layers));
            validateTransform(layer.Transform, nameof(layers));
            _ = checked(layer.TextureOffset + layer.TextureCount);
        }
    }

    public float StageWidth { get; }

    public float StageHeight { get; }

    public ImmutableArray<LumenSceneLayer> Layers => _layers;

    /// <summary>Puts another movie in a layer's place (a skin's package saved while its screen is up).</summary>
    public void ReplaceLayer(int index, LumenSceneLayer layer)
    {
        if (layer.Player.StageWidth != StageWidth || layer.Player.StageHeight != StageHeight)
            throw new ArgumentException("The player must use the scene's logical stage size.", nameof(layer));
        _layers = _layers.SetItem(index, layer);
    }

    /// <summary>
    /// A pointer event in stage coordinates (the 1280-wide stage): each movie gets it in its own, topmost first; the
    /// first with a button clip under the point takes it, the movies below see nothing there. True when one did.
    /// </summary>
    public bool SendPointer(LumenPointerEvent input, bool blocked = false)
    {
        for (var index = _layers.Length - 1; index >= 0; index--)
        {
            var layer = _layers[index];
            var placed = layer.Placed;
            var determinant = placed.M11 * placed.M22 - placed.M21 * placed.M12;
            if (determinant == 0)
                continue;
            float dx = input.X - placed.X, dy = input.Y - placed.Y;
            var local = input with
            {
                X = (placed.M22 * dx - placed.M21 * dy) / determinant,
                Y = (placed.M11 * dy - placed.M12 * dx) / determinant,
            };
            blocked |= layer.Player.SendPointer(local, blocked);
        }
        return blocked;
    }

    /// <summary>A button of one of the movies is at the stage point (each movie's own drawing pass).</summary>
    public bool ButtonAt(float x, float y)
    {
        for (var index = _layers.Length - 1; index >= 0; index--)
        {
            var placed = _layers[index].Placed;
            var determinant = placed.M11 * placed.M22 - placed.M21 * placed.M12;
            if (determinant == 0)
                continue;
            float dx = x - placed.X, dy = y - placed.Y;
            if (_layers[index].Player.ButtonAt((placed.M22 * dx - placed.M21 * dy) / determinant, (placed.M11 * dy - placed.M12 * dx) / determinant))
                return true;
        }
        return false;
    }

    /// <summary>One of the movies drew a button at its last pick.</summary>
    public bool HasButtons => _layers.Any(static layer => layer.Player.HasButtons);

    /// <summary>The pointer is over a button clip of one of the movies.</summary>
    public bool PointerOverButton => _layers.Any(static layer => layer.Player.PointerOverButton);

    public void Advance()
    {
        foreach (var layer in _layers)
            layer.Player.Advance();
    }

    public void Advance(LumenInputSnapshot inputSnapshot)
    {
        ArgumentNullException.ThrowIfNull(inputSnapshot);
        foreach (var layer in _layers)
            layer.Player.Advance(inputSnapshot);
    }

    public LumenRenderSnapshot CreateRenderSnapshot(float interpolationFraction = 1f,
        Func<LumenPlayer, float>? playerInterpolation = null, LumenQuadBuffer? buffer = null) =>
        Render(StageWidth, StageHeight, _layers.AsSpan(), interpolationFraction, playerInterpolation, buffer);

    /// <summary>
    /// <see cref="CreateRenderSnapshot"/> of the given layers, without a scene player: a frame that lays its layers out
    /// anew (gameplay) renders them from its own reused list.
    /// </summary>
    public static LumenRenderSnapshot Render(float stageWidth, float stageHeight, ReadOnlySpan<LumenSceneLayer> layers,
        float interpolationFraction = 1f, Func<LumenPlayer, float>? playerInterpolation = null, LumenQuadBuffer? buffer = null)
    {
        foreach (ref readonly var layer in layers)
        {
            ArgumentNullException.ThrowIfNull(layer.Player);
            if (layer.Player.StageWidth != stageWidth || layer.Player.StageHeight != stageHeight)
                throw new ArgumentException("Every child player must use the scene's logical stage size.", nameof(layers));
            validateTransform(layer.Transform, nameof(layers));
        }
        if (!float.IsFinite(interpolationFraction) || interpolationFraction < 0 || interpolationFraction > 1)
            throw new ArgumentOutOfRangeException(nameof(interpolationFraction));
        // Gameplay builds a scene player per frame, so the reused builder is static (snapshots are made on one thread).
        // A caller's own buffer is the snapshot's too: no array per frame.
        var quads = buffer?.Reuse() ?? (t_quads ??= ImmutableArray.CreateBuilder<LumenRenderQuad>());
        quads.Clear();
        foreach (ref readonly var layer in layers)
        {
            // Each player appends to the scene's builder (no snapshot of its own), then its quads are placed in it.
            var start = quads.Count;
            var placed = layer.Placed;
            layer.Player.SceneAnchor = layer.Anchor; // its clips' anchors hold the stage's edges, not the movie's
            var scaleX = MathF.Sqrt(layer.Transform.M11 * layer.Transform.M11 + layer.Transform.M12 * layer.Transform.M12);
            layer.Player.SceneScale = scaleX > 0 ? scaleX : 1;
            layer.Player.SceneX = layer.Transform.X;
            layer.Player.AppendRenderQuads(playerInterpolation?.Invoke(layer.Player) ?? interpolationFraction, quads, visibleOnly: true);
            // A layer that moves, fades and offsets nothing (the screen's own movie, mostly) keeps its quads as made: a
            // quad holds references, so writing one back is a barriered copy of its ~150 bytes.
            if (layer.HorizontalBand is null && placed == LumenMatrix.Identity && layer.Alpha == 1 && layer.TextureOffset == 0)
            {
                for (var index = start; index < quads.Count; index++)
                {
                    ref readonly var made = ref quads.ItemRef(index);
                    if (made.NativeSurface is null && made.TextureIndex >= layer.TextureCount)
                        throw new InvalidOperationException(
                            $"Child snapshot texture {made.TextureIndex} exceeds its {layer.TextureCount}-texture namespace.");
                }
                continue;
            }
            for (var index = start; index < quads.Count; index++)
            {
                var quad = quads[index];
                if (quad.NativeSurface is null && quad.TextureIndex >= layer.TextureCount)
                {
                    throw new InvalidOperationException(
                        $"Child snapshot texture {quad.TextureIndex} exceeds its {layer.TextureCount}-texture namespace.");
                }
                var placement = placed;
                if (layer.PreserveQuadWidth && layer.HorizontalBand is not null)
                {
                    var centre = (quad.TopLeft.X + quad.TopRight.X + quad.BottomLeft.X + quad.BottomRight.X) / 4;
                    placement = (LumenMatrix.Identity with { X = layer.StretchX(centre) - centre }).Then(placed);
                }
                quads[index] = quad with
                {
                    MultiplyColor = layer.Alpha == 1 ? quad.MultiplyColor : quad.MultiplyColor with { Alpha = quad.MultiplyColor.Alpha * layer.Alpha },
                    AddColor = layer.Alpha == 1 ? quad.AddColor : quad.AddColor with { Alpha = quad.AddColor.Alpha * layer.Alpha },
                    TextureIndex = quad.NativeSurface is null
                        ? checked(layer.TextureOffset + quad.TextureIndex)
                        : 0,
                    TopLeft = transform(quad.TopLeft, placement, layer),
                    TopRight = transform(quad.TopRight, placement, layer),
                    BottomRight = transform(quad.BottomRight, placement, layer),
                    BottomLeft = transform(quad.BottomLeft, placement, layer),
                };
            }
        }
        return buffer is null ? new LumenRenderSnapshot(stageWidth, stageHeight, quads.ToImmutable())
            : LumenRenderSnapshot.Shared(stageWidth, stageHeight, buffer);
    }

    [ThreadStatic] private static ImmutableArray<LumenRenderQuad>.Builder? t_quads;

    private static LumenRenderVertex transform(LumenRenderVertex vertex, LumenMatrix matrix, in LumenSceneLayer layer)
    {
        var position = matrix.Transform(layer.PreserveQuadWidth ? vertex.X : layer.StretchX(vertex.X), vertex.Y);
        return vertex with { X = position.X, Y = position.Y };
    }

    private static void validateTransform(LumenMatrix transform, string parameterName)
    {
        if (!float.IsFinite(transform.M11) || !float.IsFinite(transform.M12)
            || !float.IsFinite(transform.M21) || !float.IsFinite(transform.M22)
            || !float.IsFinite(transform.X) || !float.IsFinite(transform.Y))
        {
            throw new ArgumentException("Scene transforms must contain finite values.", parameterName);
        }
    }
}
