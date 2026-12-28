using System.Collections.Immutable;
using Waddamburo.Formats.Lmb;
using Waddamburo.Lumen.Rendering;

namespace Waddamburo.Lumen.Runtime;

// From the display list to quads: placements applied, anchors and stretching, masks, interpolation, shapes and text.
public sealed partial class LumenPlayer
{
    private void applyPlacement(
        DisplayInstance parent,
        in LmbTimelineCommand placement,
        bool queueActions)
    {
        var depth = TimelineDepthBase + placement.Depth;
        parent.Children.TryGetValue(depth, out var instance);
        switch (placement.Mode)
        {
            case 1:
                if (parent.ReusableTimelineChildren is { } reusable
                    && reusable.TryGetValue(depth, out var reusableInstance)
                    && reusableInstance.CharacterId == placement.CharacterId
                    && reusableInstance.PlacementId == placement.PlacementId)
                {
                    reusable.Remove(depth);
                    reusableInstance.Removed = false;
                    parent.Children[depth] = reusableInstance;
                    applyPlacementFields(reusableInstance, placement, isNew: false);
                    break;
                }
                if (instance is not null)
                    instance.Removed = true;
                instance = new DisplayInstance(placement.CharacterId, parent.HierarchyDepth + 1, parent)
                {
                    Depth = depth,
                    PlacementId = placement.PlacementId,
                    FirstFrame = placement.FirstFrame,
                    FromTimeline = true,
                };
                parent.Children[depth] = instance;
                applyPlacementFields(instance, placement, isNew: true);
                if (!queueActions)
                    _gotoBorn?.Add(instance);
                if (_sprites.TryGetValue(instance.CharacterId, out var childTimeline))
                {
                    enterFrame(instance, 0, queueActions);
                    var exportName = childTimeline.ExportName;
                    if (exportName is not null && _classes.TryGetValue(exportName, out var registeredClass))
                        queueConstruction(instance, registeredClass);
                }
                else if (!_shapes.ContainsKey(instance.CharacterId) && !_texts.ContainsKey(instance.CharacterId))
                    reportOnce("LUM_CHARACTER_NOT_FOUND", instance.CharacterId, parent.Frame, "Placed character has no shape or sprite definition.");
                break;
            case 2 when instance is not null:
                applyPlacementFields(instance, placement, isNew: false);
                break;
            case 3 when instance is not null:
                if (instance.CharacterId != placement.CharacterId)
                {
                    instance.Removed = true;
                    var replacement = new DisplayInstance(placement.CharacterId, parent.HierarchyDepth + 1, parent)
                    {
                        Depth = depth,
                        Name = instance.Name,
                        PlacementId = placement.PlacementId,
                        FirstFrame = placement.FirstFrame,
                        FromTimeline = true,
                        Transform = instance.Transform,
                        Color = instance.Color,
                        BlendMode = instance.BlendMode,
                        ClipDepth = instance.ClipDepth,
                    };
                    parent.Children[depth] = instance = replacement;
                    applyPlacementFields(instance, placement, isNew: false);
                    if (_sprites.ContainsKey(instance.CharacterId))
                        enterFrame(instance, 0, queueActions);
                }
                else
                {
                    instance.PlacementId = placement.PlacementId;
                    instance.FirstFrame = placement.FirstFrame;
                    applyPlacementFields(instance, placement, isNew: false);
                }
                break;
            default:
                reportOnce(
                    "LUM_UNSUPPORTED_PLACEMENT",
                    parent.CharacterId,
                    parent.Frame,
                    $"Placement mode {placement.Mode} at depth {placement.Depth} has no supported target state.");
                break;
        }
    }

    private void hostOffset(DisplayInstance instance)
    {
        if (_hostOffsets.TryGetValue(instance, out var offset))
            instance.Transform = instance.Transform with
            {
                M11 = instance.Transform.M11 * offset.StretchX, M12 = instance.Transform.M12 * offset.StretchX,
                X = instance.Transform.X + offset.X, Y = instance.Transform.Y + offset.Y,
            };
    }

    private void applyPlacementFields(DisplayInstance instance, in LmbTimelineCommand placement, bool isNew)
    {
        if (placement.NameStringIndex != 0 && placement.NameStringIndex < _movie.Strings.Length)
            instance.Name = _movie.Strings[checked((int)placement.NameStringIndex)].Value;
        if (isNew || placement.ClipDepth != 0)
            instance.ClipDepth = placement.ClipDepth == 0 ? null : TimelineDepthBase + placement.ClipDepth;
        if (isNew || placement.BlendMode != 0)
            instance.BlendMode = placement.BlendMode;
        if (instance.BlendMode > 3 && instance.BlendMode is not (4 or 8))
        {
            reportOnce(
                "LUM_BLEND_MODE_DEFERRED",
                instance.CharacterId,
                0,
                $"Blend mode {instance.BlendMode} is currently rendered as normal.");
        }
        if (instance.ScriptTransformed)
            return;

        switch (placement.PositionKind)
        {
            case 0:
                if (placement.PositionIndex >= _movie.Matrices.Length)
                {
                    reportOnce("LUM_MATRIX_NOT_FOUND", instance.CharacterId, 0, $"Matrix {placement.PositionIndex} was left unchanged.");
                    break;
                }
                var matrix = _movie.Matrices[placement.PositionIndex];
                instance.Transform = new LumenMatrix(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.X, matrix.Y);
                hostOffset(instance);
                break;
            case 0x8000:
                if (placement.PositionIndex >= _movie.Translations.Length)
                {
                    reportOnce("LUM_TRANSLATION_NOT_FOUND", instance.CharacterId, 0, $"Translation {placement.PositionIndex} was left unchanged.");
                    break;
                }
                var translation = _movie.Translations[placement.PositionIndex];
                instance.Transform = LumenMatrix.Identity with { X = translation.X, Y = translation.Y };
                hostOffset(instance);
                break;
            case ushort.MaxValue:
                break;
            default:
                reportOnce(
                    "LUM_UNKNOWN_POSITION_KIND",
                    instance.CharacterId,
                    0,
                    $"Position kind 0x{placement.PositionKind:X4} was left unchanged.");
                break;
        }

        if (instance.ScriptColored) return;
        var color = instance.Color;
        if (placement.ColorMultiplyIndex < _movie.ColorTransforms.Length)
            color = color with
            {
                Multiply = _colorOverrides.TryGetValue(placement.ColorMultiplyIndex, out var multiply) ? multiply
                    : convertColor(_movie.ColorTransforms[checked((int)placement.ColorMultiplyIndex)]),
            };
        else if (placement.ColorMultiplyIndex != uint.MaxValue)
            reportOnce("LUM_COLOR_NOT_FOUND", instance.CharacterId, 0, $"Multiply color {placement.ColorMultiplyIndex} was left unchanged.");
        else if (isNew)
            color = color with { Multiply = LumenRenderColor.White };
        if (placement.ColorAddIndex < _movie.ColorTransforms.Length)
            color = color with
            {
                Add = _colorOverrides.TryGetValue(placement.ColorAddIndex, out var add) ? add
                    : convertColor(_movie.ColorTransforms[checked((int)placement.ColorAddIndex)]),
            };
        else if (placement.ColorAddIndex != uint.MaxValue)
            reportOnce("LUM_COLOR_NOT_FOUND", instance.CharacterId, 0, $"Add color {placement.ColorAddIndex} was left unchanged.");
        else if (isNew)
            color = color with { Add = LumenRenderColor.Transparent };
        instance.Color = color;
    }

    // Asked twice for every clip drawn: kept on the clip for the depth it was worked out at (swapDepths moves it).
    private Rendering.LumenAnchor? anchorOf(DisplayInstance instance)
    {
        if (ClipAnchors is not { Count: > 0 } anchors)
            return null;
        if (instance.AnchorDepth != instance.Depth)
        {
            instance.Anchor = instance.Parent is { } holder
                && anchors.TryGetValue((holder.CharacterId, instance.Depth - TimelineDepthBase), out var anchor) ? anchor : null;
            instance.AnchorDepth = instance.Depth;
        }
        return instance.Anchor;
    }

    // What a clip draws, by its character (fixed for its life, as the player's slice table is): looked up once.
    private void resolveDrawing(DisplayInstance instance)
    {
        if (instance.DrawingResolved)
            return;
        instance.TextDrawing = _texts.GetValueOrDefault(instance.CharacterId);
        instance.ShapeDrawing = _shapes.GetValueOrDefault(instance.CharacterId);
        instance.SliceDrawing = ShapeSlices is { Count: > 0 } slices && slices.TryGetValue(instance.CharacterId, out var slice) ? slice : null;
        instance.FillDrawing = ShapeFills is { Count: > 0 } fills && fills.TryGetValue(instance.CharacterId, out var fill)
            ? fill with { Texture = checked(BaseTextureOffset + fill.Texture) } : null;
        instance.DrawingResolved = true;
    }

    // A stretched clip (a package's "anchor": "stretch") is drawn as it is, then its drawing is widened: each side to its
    // edge of the stage, a 9-sliced shape's corners and caps moved, not widened.
    private void appendInstance(
        DisplayInstance instance,
        LumenMatrix parentTransform,
        ColorState parentColor,
        LumenRenderBlend parentBlend,
        float interpolationFraction,
        ImmutableArray<LumenRenderQuad>.Builder quads,
        byte maskDepth = 0)
    {
        var start = quads.Count;
        // To an edge (stretch-right, stretch-left) at any width; keeping its margins (stretch) only on another one.
        if (anchorOf(instance) is { } stretched && Rendering.LumenStage.Stretches(stretched)
            && !(stretched == Rendering.LumenAnchor.Stretch && Rendering.LumenStage.Width == Rendering.LumenStage.BaseWidth))
        {
            appendInstanceDrawn(instance, parentTransform, parentColor, parentBlend, interpolationFraction, quads, maskDepth);
            stretch(quads, start, stretched);
        }
        else
        {
            appendInstanceDrawn(instance, parentTransform, parentColor, parentBlend, interpolationFraction, quads, maskDepth);
        }
        if (instance.Shader is { Name.Length: > 0 } clipShader)
        {
            for (var index = start; index < quads.Count; index++)
            {
                var quad = quads[index];
                if (quad.Shader is null && quad.MaskOperation == LumenRenderMaskOperation.Draw)
                    quads[index] = quad with { Shader = clipShader };
            }
        }
        if (_pickBuilder is not null)
            pickRange(instance, quads, start);
    }

    private void stretch(ImmutableArray<LumenRenderQuad>.Builder quads, int start, Rendering.LumenAnchor kind)
    {
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        for (var index = start; index < quads.Count; index++)
            foreach (var vertex in (ReadOnlySpan<LumenRenderVertex>)[quads[index].TopLeft, quads[index].TopRight, quads[index].BottomRight, quads[index].BottomLeft])
                (minX, maxX) = (MathF.Min(minX, vertex.X), MathF.Max(maxX, vertex.X));
        if (!(maxX > minX))
            return;
        var (from, to) = Rendering.LumenStage.StretchSpan(minX, maxX, SceneAnchor, kind, SceneScale, SceneX);
        var scale = (to - from) / (maxX - minX);
        float map(float x) => from + (x - minX) * scale;
        static LumenRenderVertex moved(LumenRenderVertex vertex, float by) => vertex with { X = vertex.X + by };
        for (var index = start; index < quads.Count;)
        {
            var quad = quads[index];
            if (quad.Slice == 0 || index + 9 > quads.Count)
            {
                LumenRenderVertex at(LumenRenderVertex vertex) => vertex with { X = map(vertex.X) };
                quads[index++] = quad with { TopLeft = at(quad.TopLeft), TopRight = at(quad.TopRight), BottomRight = at(quad.BottomRight), BottomLeft = at(quad.BottomLeft) };
                continue;
            }
            // Nine of a sliced shape: the left column moves with the shape's left side, the right with its right side,
            // the middle spans between them.
            float left = float.PositiveInfinity, right = float.NegativeInfinity;
            for (var piece = index; piece < index + 9; piece++)
                foreach (var vertex in (ReadOnlySpan<LumenRenderVertex>)[quads[piece].TopLeft, quads[piece].TopRight, quads[piece].BottomRight, quads[piece].BottomLeft])
                    (left, right) = (MathF.Min(left, vertex.X), MathF.Max(right, vertex.X));
            var (byLeft, byRight) = (map(left) - left, map(right) - right);
            for (var piece = index; piece < index + 9; piece++)
            {
                var sliced = quads[piece];
                var centre = (sliced.TopLeft.X + sliced.TopRight.X + sliced.BottomRight.X + sliced.BottomLeft.X) / 4;
                float by(LumenRenderVertex vertex) => sliced.Slice switch { 1 => byLeft, 3 => byRight, _ => vertex.X <= centre ? byLeft : byRight };
                quads[piece] = sliced with
                {
                    TopLeft = moved(sliced.TopLeft, by(sliced.TopLeft)), TopRight = moved(sliced.TopRight, by(sliced.TopRight)),
                    BottomRight = moved(sliced.BottomRight, by(sliced.BottomRight)), BottomLeft = moved(sliced.BottomLeft, by(sliced.BottomLeft)),
                };
            }
            index += 9;
        }
    }

    private void appendInstanceDrawn(
        DisplayInstance instance,
        LumenMatrix parentTransform,
        ColorState parentColor,
        LumenRenderBlend parentBlend,
        float interpolationFraction,
        ImmutableArray<LumenRenderQuad>.Builder quads,
        byte maskDepth = 0)
    {
        if (instance.Removed || !instance.Visible || instance.HiddenByHost)
            return;
        // A newly revealed or abruptly moved parent must show its children at the same tick.
        // Otherwise hidden child positions are interpolated under the parent's new opacity.
        var childInterpolationFraction = interpolationFraction < 1 && isInterpolationCut(instance)
            ? 1 : interpolationFraction;
        var local = interpolate(instance, interpolationFraction);
        var placement = AdjustClipPlacement?.Invoke(instance.Name, local.Transform) ?? local.Transform;
        var transform = placement.Then(parentTransform);
        if (instance.HostRenderScale != 1)
            transform = new LumenMatrix(instance.HostRenderScale, 0, 0, instance.HostRenderScale, 0, 0).Then(transform);
        var unanchored = transform;
        // A clip anchored to a stage edge (a package's "anchor"): it, and what it holds, moves with that edge.
        if (anchorOf(instance) is { } anchor)
            transform = Rendering.LumenStage.ClipAnchored(transform, anchor, SceneAnchor, SceneScale);
        // A clip fitted to the stage ("fit"): scaled evenly about its span's middle, moved in if it still crosses an edge.
        if (itemOf(instance)?.Fit is { } fit)
            transform = fitted(transform, parentTransform, fit, transform.X - unanchored.X, transform.Y - unanchored.Y);
        if (_pickBuilder is not null && ReferenceEquals(quads, _pickBuilder))
            _pickTransforms[instance] = transform;
        var color = local.Color.Then(parentColor);
        // Fully transparent: neither it nor anything in it shows (nothing in a clip lifts its parent's 0), and Nijiiro's soul
        // gauge holds hundreds of such clips. Not in a mask, whose shape counts whatever its colour.
        if (_visibleOnly && color.Multiply.Alpha == 0 && color.Add.Alpha == 0 && _maskLevel == 0 && instance.Shader is null)
            return;
        var blend = instance.BlendMode switch
        {
            3 => LumenRenderBlend.Multiply,
            4 => LumenRenderBlend.Screen,
            8 => LumenRenderBlend.Add,
            _ => parentBlend,
        };
        // A script's empty clip (createEmptyMovieClip) with a placed fill of its name: the host's surface at that
        // rectangle of the clip (a label drawn over art that has no placeholder of its own).
        if (instance.CharacterId == uint.MaxValue && instance.Name.Length > 0
            && _nativeFills.TryGetValue(instance.Name, out var emptyFill) && emptyFill.Placement is { } area)
        {
            LumenRenderVertex corner(float u, float v)
            {
                var at = transform.Transform(area.X + u * area.Width, area.Y + v * area.Height);
                return new LumenRenderVertex(at.X, at.Y, u, v);
            }
            quads.Add(new LumenRenderQuad(0, corner(0, 0), corner(1, 0), corner(1, 1), corner(0, 1),
                color.Multiply, color.Add, blend, NativeSurface: emptyFill.Surface, MaskDepth: maskDepth,
                Source: Inspect ? describe(instance, $"native fill '{instance.Name}'") : null));
        }
        resolveDrawing(instance);
        if (instance.TextDrawing is { } textField)
            appendText(instance, textField, transform, color, blend, maskDepth, quads);
        if (instance.ShapeDrawing is { } shape)
        {
            foreach (var geometry in shape.Geometry)
            {
                var hasIndices = !geometry.Indices.IsDefaultOrEmpty && geometry.Indices.Length >= 3;
                if (!hasIndices && geometry.Vertices.Length != 4)
                {
                    reportOnce("LUM_NON_QUAD_GEOMETRY", instance.CharacterId, instance.Frame, "Only four-vertex shape geometry is renderable.");
                    continue;
                }
                if ((geometry.Flags >> 16) == 0)
                {
                    // A mask of any other corner count too (four corners go on below: a host may fill them).
                    if ((SolidShapes || _maskLevel > 0 && geometry.Vertices.Length != 4) && geometry.TextureIndex < _movie.ColorTransforms.Length)
                    {
                        // Its colour stands in the texture's place: texture * 0 + the colour.
                        var own = _movie.ColorTransforms[(int)geometry.TextureIndex];
                        var solid = new LumenRenderColor(color.Multiply.Red * own.Red / 255f, color.Multiply.Green * own.Green / 255f,
                            color.Multiply.Blue * own.Blue / 255f, color.Multiply.Alpha * own.Alpha / 255f);
                        ReadOnlySpan<int> corners = hasIndices ? [] : [0, 1, 2, 0, 2, 3];
                        for (var i = 0; i + 2 < (hasIndices ? geometry.Indices.Length : corners.Length); i += 3)
                        {
                            var (a, b, c) = hasIndices ? (geometry.Indices[i], geometry.Indices[i + 1], geometry.Indices[i + 2])
                                : (corners[i], corners[i + 1], corners[i + 2]);
                            var last = transformVertex(geometry.Vertices[c], transform);
                            quads.Add(new LumenRenderQuad(checked(BaseTextureOffset), transformVertex(geometry.Vertices[a], transform),
                                transformVertex(geometry.Vertices[b], transform), last, last,
                                LumenRenderColor.Transparent, solid, blend, MaskDepth: maskDepth,
                                Source: Inspect ? describe(instance, "solid shape") : null));
                        }
                        continue;
                    }
                    if (geometry.Vertices.Length != 4)
                    {
                        reportOnce("LUM_NON_QUAD_GEOMETRY", instance.CharacterId, instance.Frame, "Only four-vertex native shape geometry is renderable.");
                        continue;
                    }
                    var slot = instance.Name.Length > 0 ? instance.Name : instance.Parent?.Name ?? "";
                    if (scopedFill(instance, slot) is { } nativeFill || _nativeFills.TryGetValue(slot, out nativeFill))
                    {
                        float minX = float.PositiveInfinity, minY = minX, maxX = float.NegativeInfinity, maxY = maxX;
                        foreach (var vertex in geometry.Vertices)
                        {
                            (minX, maxX) = (MathF.Min(minX, vertex.X), MathF.Max(maxX, vertex.X));
                            (minY, maxY) = (MathF.Min(minY, vertex.Y), MathF.Max(maxY, vertex.Y));
                        }
                        if (maxX <= minX || maxY <= minY)
                        {
                            reportOnce("LUM_NATIVE_FILL_EMPTY", instance.CharacterId, instance.Frame, "Fill-zero/native shape geometry has empty bounds.");
                            continue;
                        }
                        var placed = nativeFill.Placement is { UniformScale: true } ? uniformScale(transform) : transform;
                        var tint = color.Multiply;
                        // A shape without a texture names its colour in the texture's place.
                        if (nativeFill.ShapeColor && geometry.TextureIndex < _movie.ColorTransforms.Length)
                        {
                            var own = _movie.ColorTransforms[(int)geometry.TextureIndex];
                            tint = new(tint.Red * own.Red / 255f, tint.Green * own.Green / 255f, tint.Blue * own.Blue / 255f, tint.Alpha * own.Alpha / 255f);
                        }
                        quads.Add(new LumenRenderQuad(
                            0,
                            transformNativeVertex(geometry.Vertices[0], placed, minX, maxX, minY, maxY, nativeFill.Placement),
                            transformNativeVertex(geometry.Vertices[1], placed, minX, maxX, minY, maxY, nativeFill.Placement),
                            transformNativeVertex(geometry.Vertices[2], placed, minX, maxX, minY, maxY, nativeFill.Placement),
                            transformNativeVertex(geometry.Vertices[3], placed, minX, maxX, minY, maxY, nativeFill.Placement),
                            tint,
                            color.Add,
                            blend,
                            NativeSurface: nativeFill.Surface, MaskDepth: maskDepth,
                            Source: Inspect ? describe(instance, $"native fill '{slot}'") : null));
                        continue;
                    }
                    // A mask is its shape: one without a picture is solid (texture * 0 + opaque), or all it clips would vanish.
                    if (_maskLevel > 0)
                    {
                        quads.Add(new LumenRenderQuad(checked(BaseTextureOffset),
                            transformVertex(geometry.Vertices[0], transform), transformVertex(geometry.Vertices[1], transform),
                            transformVertex(geometry.Vertices[2], transform), transformVertex(geometry.Vertices[3], transform),
                            LumenRenderColor.Transparent, new LumenRenderColor(0, 0, 0, 1), LumenRenderBlend.Normal, MaskDepth: maskDepth));
                        continue;
                    }
                    reportOnce("LUM_NATIVE_FILL_DEFERRED", instance.CharacterId, instance.Frame, "Fill-zero/native shape '{0}' has no host surface yet.", slot);
                    continue;
                }

                if (instance.SliceDrawing is { } slice && geometry.Vertices.Length == 4)
                {
                    appendSliced(geometry, slice, instance.FillDrawing, instance.Transform, transform, color, blend, maskDepth, quads);
                    continue;
                }
                if (hasIndices)
                {
                    var source = Inspect ? describe(instance, $"texture {geometry.TextureIndex}") : null;
                    foreach (var (a, b, c, d) in ShapeQuads.Of(geometry))
                    {
                        quads.Add(new LumenRenderQuad(
                            checked(BaseTextureOffset + geometry.TextureIndex),
                            transformVertex(geometry.Vertices[a], transform), transformVertex(geometry.Vertices[b], transform),
                            transformVertex(geometry.Vertices[c], transform), transformVertex(geometry.Vertices[d], transform),
                            color.Multiply,
                            color.Add,
                            blend, geometry.PixelArt, MaskDepth: maskDepth,
                            Source: source));
                    }
                    continue;
                }
                quads.Add(new LumenRenderQuad(
                    checked(BaseTextureOffset + geometry.TextureIndex),
                    transformVertex(geometry.Vertices[0], transform),
                    transformVertex(geometry.Vertices[1], transform),
                    transformVertex(geometry.Vertices[2], transform),
                    transformVertex(geometry.Vertices[3], transform),
                    color.Multiply,
                    color.Add,
                    blend, geometry.PixelArt, MaskDepth: maskDepth,
                    Source: Inspect ? describe(instance, $"texture {geometry.TextureIndex}") : null));
            }
        }

        if (instance.LoadedMovie is { } loadedMovie)
        {
            // ponytail: the loaded movie's colour offsets ignore this clip's; multiply only.
            LumenRenderVertex place(LumenRenderVertex vertex)
            {
                var position = transform.Transform(vertex.X, vertex.Y);
                return vertex with { X = position.X, Y = position.Y };
            }
            var first = quads.Count;
            loadedMovie.Player.AppendRenderQuads(interpolationFraction, quads, _visibleOnly);
            for (var index = first; index < quads.Count; index++)
            {
                var quad = quads[index];
                quads[index] = quad with
                {
                    TextureIndex = quad.NativeSurface is null ? checked(loadedMovie.TextureOffset + quad.TextureIndex) : 0,
                    TopLeft = place(quad.TopLeft),
                    TopRight = place(quad.TopRight),
                    BottomRight = place(quad.BottomRight),
                    BottomLeft = place(quad.BottomLeft),
                    MultiplyColor = new LumenRenderColor(quad.MultiplyColor.Red * color.Multiply.Red,
                        quad.MultiplyColor.Green * color.Multiply.Green, quad.MultiplyColor.Blue * color.Multiply.Blue,
                        quad.MultiplyColor.Alpha * color.Multiply.Alpha),
                    MaskDepth = checked((byte)(maskDepth + quad.MaskDepth)),
                };
            }
        }

        if (_overlays.Count > 0 && instance.Name.Length > 0 && findOverlay(instance) is { } overlay)
        {
            var (x0, y0) = (overlay.Box.X, overlay.Box.Y);
            var (x1, y1) = (x0 + overlay.Box.Width, y0 + overlay.Box.Height);
            LumenRenderVertex corner(float x, float y, float u, float v)
            {
                var position = transform.Transform(x, y);
                return new LumenRenderVertex(position.X, position.Y, u, v);
            }
            quads.Add(new LumenRenderQuad(0, corner(x0, y0, 0, 0), corner(x1, y0, 1, 0), corner(x1, y1, 1, 1),
                corner(x0, y1, 0, 1), color.Multiply, color.Add, blend, NativeSurface: overlay.Surface, MaskDepth: maskDepth));
            if (overlay.Replace)
                return;
        }

        if (instance.Children.Count == 0) return;

        // Masks apply only to following siblings through the inclusive authored depth.
        // Scope each child separately so crossing depth ranges and nested sprites compose safely.
        var masks = _masks[_maskLevel];
        var firstMask = masks.Entries.Count;
        var firstMaskQuad = masks.Quads.Count;
        var children = instance.Children.Values;
        // The masks are pushed once for a run of siblings under the same masks, not once per child: each push and pop
        // draws the mask's whole shape into the stencil (a 14-card list behind one mask drew it 28 times a frame, ~6 ms
        // of GPU on an Adreno 505). Pushed holds the entries in force, popped when they change or the run ends.
        var pushed = masks.Pushed;
        var firstPushed = pushed.Count;
        // An index loop: drawing changes no children, and it allocates no enumerator.
        for (var childIndex = 0; childIndex < children.Count; childIndex++)
        {
            var child = children[childIndex];
            for (var index = masks.Entries.Count - 1; index >= firstMask; index--)
                if (masks.Entries[index].End < child.Depth)
                    masks.Entries.RemoveAt(index);
            if (child.ClipDepth is { } end && end > child.Depth)
            {
                var start = masks.Quads.Count;
                _maskLevel++; // masks inside the mask's own content go on the next level: this level's list is being written
                if (_maskLevel == _masks.Count)
                    _masks.Add(new MaskStack());
                appendInstance(child, transform, color, blend, childInterpolationFraction, masks.Quads);
                _maskLevel--;
                for (var index = start; index < masks.Quads.Count; index++)
                {
                    if (masks.Quads[index].MaskOperation == LumenRenderMaskOperation.Draw)
                        continue;
                    reportOnce("LUM_NESTED_MASK_SHAPE", child.CharacterId, child.Frame,
                        "A mask containing its own clipped content is not supported; its range is hidden.");
                    masks.Quads.Count = start;
                    break;
                }
                masks.Entries.Add((end, start, masks.Quads.Count - start));
                continue;
            }
            // Nothing of it to draw: its masks stay out of the stencil too.
            if (child.Removed || !child.Visible || child.HiddenByHost)
                continue;
            var active = masks.Entries.Count - firstMask;
            if (!samePushed(masks, firstMask, firstPushed))
            {
                popMasks(masks, firstPushed, maskDepth, quads);
                if (active > 0 && maskDepth + active <= byte.MaxValue)
                {
                    for (var index = 0; index < active; index++)
                    {
                        var entry = masks.Entries[firstMask + index];
                        pushed.Add(entry);
                        for (var quad = entry.Start; quad < entry.Start + entry.Count; quad++)
                            quads.Add(masks.Quads[quad] with { MaskOperation = LumenRenderMaskOperation.Push, MaskDepth = (byte)(maskDepth + index) });
                    }
                }
            }
            if (active == 0)
            {
                appendInstance(child, transform, color, blend, childInterpolationFraction, quads, maskDepth);
                continue;
            }
            if (maskDepth + active > byte.MaxValue)
            {
                reportOnce("LUM_MASK_DEPTH_LIMIT", child.CharacterId, child.Frame, "Mask nesting exceeds the stencil limit.");
                continue;
            }
            appendInstance(child, transform, color, blend, childInterpolationFraction, quads, (byte)(maskDepth + active));
        }
        popMasks(masks, firstPushed, maskDepth, quads);
        masks.Entries.RemoveRange(firstMask, masks.Entries.Count - firstMask);
        masks.Quads.Count = firstMaskQuad;
    }

    // The masks in force while the display list is walked: a stack of their geometry kept between frames (an array per mask
    // per frame was most of Song Select's drawing garbage). One per nesting of masks inside a mask's own content.
    private sealed class MaskStack
    {
        public readonly List<(long End, int Start, int Count)> Entries = [];
        public readonly ImmutableArray<LumenRenderQuad>.Builder Quads = ImmutableArray.CreateBuilder<LumenRenderQuad>();
        public readonly List<(long End, int Start, int Count)> Pushed = [];
    }

    // Whether the stencil holds exactly the masks in force now (this walk's part of Pushed against its part of Entries).
    private static bool samePushed(MaskStack masks, int firstMask, int firstPushed)
    {
        var count = masks.Entries.Count - firstMask;
        if (masks.Pushed.Count - firstPushed != count)
            return false;
        for (var index = 0; index < count; index++)
            if (masks.Pushed[firstPushed + index] != masks.Entries[firstMask + index])
                return false;
        return true;
    }

    // Takes this walk's pushed masks back out of the stencil, innermost first.
    private static void popMasks(MaskStack masks, int firstPushed, byte maskDepth, ImmutableArray<LumenRenderQuad>.Builder quads)
    {
        for (var index = masks.Pushed.Count - firstPushed - 1; index >= 0; index--)
        {
            var (_, start, count) = masks.Pushed[firstPushed + index];
            for (var quad = start; quad < start + count; quad++)
                quads.Add(masks.Quads[quad] with { MaskOperation = LumenRenderMaskOperation.Pop, MaskDepth = (byte)(maskDepth + index + 1) });
        }
        masks.Pushed.RemoveRange(firstPushed, masks.Pushed.Count - firstPushed);
    }

    private readonly List<MaskStack> _masks = [new()];
    private int _maskLevel;

    // A walk that threw left its masks behind.
    private void resetMasks()
    {
        _maskLevel = 0;
        foreach (var level in _masks)
        {
            level.Entries.Clear();
            level.Quads.Clear();
            level.Pushed.Clear();
        }
    }

    private readonly record struct NativeFillBinding(
        LumenNativeSurfaceKey Surface,
        LumenNativeSurfacePlacement? Placement,
        bool ShapeColor = false);

    /// <summary>
    /// Shapes without a texture are drawn in their own colour. Off by default: most movies' are the host's places
    /// (characters, QR codes), drawn white if nothing filled them.
    /// </summary>
    public bool SolidShapes { get; set; }

    private void reportOnce(string code, uint characterId, int frame, string message) =>
        reportOnce(code, characterId, frame, message, null);

    // A message with one argument ({0}) is formatted only the first time: some are reported every frame (a fill the host
    // has not drawn yet).
    // format false: the message is final, argument only keys it.
    private void reportOnce(string code, uint characterId, int frame, string message, string? argument, bool format = true)
    {
        if (_diagnosticKeys.Add((code, characterId, frame, argument ?? message)))
        {
            _diagnostics.Add(new LumenRuntimeDiagnostic(
                LumenRuntimeDiagnosticSeverity.Warning,
                code,
                characterId,
                frame,
                argument is null || !format ? message : string.Format(System.Globalization.CultureInfo.InvariantCulture, message, argument)));
        }
    }

    // The tree walks run every tick: only the branches marked for them (ClipMarks), by index loops (SortedList's enumerators are heap objects).
    private static void collectPlayingInstances(DisplayInstance instance, List<DisplayInstance> destination)
    {
        if (instance.Removed || (instance.Marks & ClipMarks.Animated) == 0)
            return;
        if (instance.Frame >= 0)
            destination.Add(instance);
        var children = instance.Children.Values;
        for (var index = 0; index < children.Count; index++)
            collectPlayingInstances(children[index], destination);
    }

    private static void collectInstancesPostOrder(DisplayInstance instance, List<DisplayInstance> destination)
    {
        if (instance.Removed || (instance.Marks & ClipMarks.Scripted) == 0)
            return;
        var children = instance.Children.Values;
        for (var index = children.Count - 1; index >= 0; index--)
            collectInstancesPostOrder(children[index], destination);
        destination.Add(instance);
    }

    // What is on screen becomes where the next motion starts. An unmarked branch has not changed since it was last asked.
    private static void snapshotInstances(DisplayInstance instance)
    {
        if (instance.Removed || (instance.Marks & ClipMarks.Moved) == 0)
            return;
        instance.Marks &= ~ClipMarks.Moved;
        instance.PreviousTransform = instance.Transform;
        instance.PreviousMultiply = instance.Color.Multiply;
        instance.PreviousVisible = instance.Visible;
        var children = instance.Children.Values;
        for (var index = 0; index < children.Count; index++)
            snapshotInstances(children[index]);
    }

    // A clip's children in depth order without SortedList's enumerator (a heap object per walk, per clip, per tick).
    private static Children childrenOf(DisplayInstance instance) => new(instance.Children);

    private readonly struct Children(SortedList<long, DisplayInstance> list)
    {
        public Enumerator GetEnumerator() => new(list);

        public struct Enumerator(SortedList<long, DisplayInstance> list)
        {
            private int _index = -1;

            public readonly DisplayInstance Current => list.GetValueAtIndex(_index);

            public bool MoveNext() => ++_index < list.Count;
        }
    }

    private static void clearChildren(DisplayInstance instance)
    {
        foreach (var child in childrenOf(instance))
            child.Removed = true;
        instance.Children.Clear();
    }

    private static InterpolatedState interpolate(DisplayInstance instance, float fraction)
    {
        if (fraction >= 1 || isInterpolationCut(instance))
        {
            return new InterpolatedState(instance.Transform, instance.Color);
        }

        var previousTransform = instance.PreviousTransform!.Value;
        var previousMultiply = instance.PreviousMultiply!.Value;
        var currentTransform = instance.Transform;

        return new InterpolatedState(
            new LumenMatrix(
                lerp(previousTransform.M11, currentTransform.M11, fraction),
                lerp(previousTransform.M12, currentTransform.M12, fraction),
                lerp(previousTransform.M21, currentTransform.M21, fraction),
                lerp(previousTransform.M22, currentTransform.M22, fraction),
                lerp(previousTransform.X, currentTransform.X, fraction),
                lerp(previousTransform.Y, currentTransform.Y, fraction)),
            instance.Color with
            {
                Multiply = new LumenRenderColor(
                    lerp(previousMultiply.Red, instance.Color.Multiply.Red, fraction),
                    lerp(previousMultiply.Green, instance.Color.Multiply.Green, fraction),
                    lerp(previousMultiply.Blue, instance.Color.Multiply.Blue, fraction),
                    lerp(previousMultiply.Alpha, instance.Color.Multiply.Alpha, fraction)),
            });
    }

    private static bool isInterpolationCut(DisplayInstance instance) =>
        instance.PreviousTransform is not LumenMatrix previousTransform
        || instance.PreviousMultiply is not LumenRenderColor previousMultiply
        || instance.PreviousVisible == false && instance.Visible
        || Math.Abs(instance.Transform.X - previousTransform.X)
            + Math.Abs(instance.Transform.Y - previousTransform.Y) > TranslationCutThreshold
        || colorDistanceExceeds(previousMultiply, instance.Color.Multiply, ColorCutThreshold);

    private static bool colorDistanceExceeds(
        LumenRenderColor previous,
        LumenRenderColor current,
        float threshold) =>
        Math.Abs(current.Red - previous.Red) > threshold
        || Math.Abs(current.Green - previous.Green) > threshold
        || Math.Abs(current.Blue - previous.Blue) > threshold
        || Math.Abs(current.Alpha - previous.Alpha) > threshold;

    private static float lerp(float from, float to, float fraction) =>
        from + ((to - from) * fraction);

    // A 9-sliced shape (a package's "slice": insets from each side, in its own units): nine quads, row by row, their
    // columns marked (LumenRenderQuad.Slice) so a stretch moves the corners and caps and widens only the middle.
    // A 9-sliced shape: its corners and caps keep their size when the shape itself is scaled (as Flash's scale9Grid; a
    // parent's scale scales them too), and when a stretch anchor widens it (stretch).
    private static void appendSliced(LmbShapeGeometry geometry, (float Left, float Top, float Right, float Bottom) slice,
        ShapeFill? fill, LumenMatrix own, LumenMatrix transform, ColorState color, LumenRenderBlend blend, byte maskDepth, ImmutableArray<LumenRenderQuad>.Builder quads)
    {
        // Drawn insets shrink by the shape's own scale; the texture's stay as authored (the corners sample the whole cap).
        var drawn = slice;
        // One walk, no LINQ or arrays: drawn for every sliced shape every frame.
        var vertices = geometry.Vertices;
        if (vertices.Length == 0)
            return;
        float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
        LmbVertex topLeft = vertices[0], bottomRight = vertices[0];
        foreach (var vertex in vertices)
        {
            (x0, x1, y0, y1) = (Math.Min(x0, vertex.X), Math.Max(x1, vertex.X), Math.Min(y0, vertex.Y), Math.Max(y1, vertex.Y));
            if (vertex.X + vertex.Y < topLeft.X + topLeft.Y)
                topLeft = vertex;
            if (vertex.X + vertex.Y > bottomRight.X + bottomRight.Y)
                bottomRight = vertex;
        }
        float scaleX = MathF.Sqrt(own.M11 * own.M11 + own.M12 * own.M12), scaleY = MathF.Sqrt(own.M21 * own.M21 + own.M22 * own.M22);
        float fit = 1;
        if (scaleX > 0 && scaleY > 0)
        {
            // Squeezed below its corners (a thin pill): every corner shrinks by the same factor, so round stays round.
            if (slice.Left + slice.Right > 0)
                fit = Math.Min(fit, (x1 - x0) * scaleX / (slice.Left + slice.Right));
            if (slice.Top + slice.Bottom > 0)
                fit = Math.Min(fit, (y1 - y0) * scaleY / (slice.Top + slice.Bottom));
            drawn = (slice.Left * fit / scaleX, slice.Top * fit / scaleY, slice.Right * fit / scaleX, slice.Bottom * fit / scaleY);
        }
        float width = x1 - x0, height = y1 - y0;
        if (width <= 0 || height <= 0)
            return;
        // The picture under the frame, before it: as much of it as shows at its own size, never stretched.
        if (fill is { Width: > 0, Height: > 0 } under && scaleX > 0 && scaleY > 0
            && width * scaleX - 2 * under.Inset * fit is > 0 and var shownWidth && height * scaleY - 2 * under.Inset * fit is > 0 and var shownHeight)
        {
            var grown = under.Repeats ? 1 : Math.Max(1, Math.Max(shownWidth / under.Width, shownHeight / under.Height));
            float tileWidth = under.Width * grown, tileHeight = under.Height * grown;
            // From the tile holding the shown part's corner (one lies in the shape's middle), each cut to that part.
            float left = tiled(shownWidth, tileWidth), top = tiled(shownHeight, tileHeight);
            static float tiled(float shown, float tile) => (shown - tile) / 2 - MathF.Ceiling(Math.Max(0, (shown - tile) / 2 / tile)) * tile;
            float originX = x0 + under.Inset * fit / scaleX, originY = y0 + under.Inset * fit / scaleY;
            for (var y = top; y < shownHeight - 0.01f; y += tileHeight)
                for (var x = left; x < shownWidth - 0.01f; x += tileWidth)
                {
                    float fromX = Math.Max(0, x), toX = Math.Min(shownWidth, x + tileWidth), fromY = Math.Max(0, y), toY = Math.Min(shownHeight, y + tileHeight);
                    quads.Add(new LumenRenderQuad(under.Texture, corner(fromX, fromY), corner(toX, fromY), corner(toX, toY), corner(fromX, toY),
                        color.Multiply, color.Add, blend, MaskDepth: maskDepth));

                    LumenRenderVertex corner(float atX, float atY)
                    {
                        var (px, py) = transform.Transform(originX + atX / scaleX, originY + atY / scaleY);
                        return new(px, py, (atX - x) / tileWidth, (atY - y) / tileHeight);
                    }
                }
        }
        Span<float> xs = [x0, x0 + Math.Min(drawn.Left, width / 2), x1 - Math.Min(drawn.Right, width / 2), x1];
        Span<float> ys = [y0, y0 + Math.Min(drawn.Top, height / 2), y1 - Math.Min(drawn.Bottom, height / 2), y1];
        // The texture's columns and rows: the authored insets, as a share of the shape mapped onto its UVs.
        float du = (bottomRight.U - topLeft.U) / width, dv = (bottomRight.V - topLeft.V) / height;
        Span<float> us = [topLeft.U, topLeft.U + du * Math.Min(slice.Left, width / 2), topLeft.U + du * (width - Math.Min(slice.Right, width / 2)), topLeft.U + du * width];
        Span<float> vs = [topLeft.V, topLeft.V + dv * Math.Min(slice.Top, height / 2), topLeft.V + dv * (height - Math.Min(slice.Bottom, height / 2)), topLeft.V + dv * height];
        Span<LumenRenderVertex> at = stackalloc LumenRenderVertex[16];
        for (var row = 0; row < 4; row++)
            for (var column = 0; column < 4; column++)
            {
                var (px, py) = transform.Transform(xs[column], ys[row]);
                at[row * 4 + column] = new LumenRenderVertex(px, py, us[column], vs[row]);
            }
        for (var row = 0; row < 3; row++)
            for (var column = 0; column < 3; column++)
                quads.Add(new LumenRenderQuad(geometry.TextureIndex,
                    at[row * 4 + column], at[row * 4 + column + 1], at[(row + 1) * 4 + column + 1], at[(row + 1) * 4 + column],
                    color.Multiply, color.Add, blend, MaskDepth: maskDepth) { Slice = (byte)(column + 1) });
    }

    private static LumenRenderVertex transformVertex(LmbVertex vertex, LumenMatrix transform)
    {
        var position = transform.Transform(vertex.X, vertex.Y);
        return new LumenRenderVertex(position.X, position.Y, vertex.U, vertex.V);
    }

    // A text field's own settings (a package's field: its style, its text, its bind), read once per field.
    // A field's fixed drawing facts, read once from its package (its HTML's alignment and colour need a regex each).
    private readonly record struct FieldText(int Settings, string? Text, string? Bind, char Align, uint Colour,
        string? Format = null, string? Empty = null);
    private readonly Dictionary<LmbTextDefinition, FieldText> _fieldTexts = [];

    // What a field shows: a script's text, else its bind's Wd state (as its "format" says; its "empty" while there is
    // none), else its own text.
    private string? shownText(DisplayInstance instance, FieldText own)
    {
        if (instance.Variables.TryGetValue("text", out var value))
            return toAvmString(value);
        if (own.Bind is not { } bind)
            return own.Text;
        var (name, drum) = splitName(bind);
        return Provided(name, drum) is { Kind: not LumenHostValueKind.Undefined } given
            ? LumenFormat.Apply(own.Format, given, toAvmString(fromHostValue(given))) : own.Empty ?? own.Text;
    }

    // "result.score@2": the name and the drum (0: the movie's own).
    private static (string Name, int Drum) splitName(string name) =>
        name.Length > 2 && name[^2] == '@' && name[^1] is '1' or '2' ? (name[..^2], name[^1] - '0') : (name, 0);

    private FieldText fieldText(LmbTextDefinition field, string html)
    {
        if (_fieldTexts.TryGetValue(field, out var known))
            return known;
        var made = new FieldText(0, null, null, LumenTextSurface.Align(html), LumenTextSurface.Colour(html));
        if (LumenTextSurface.SettingsOf(html) is { } json)
            try
            {
                using var settings = System.Text.Json.JsonDocument.Parse(json);
                string? read(string key) => settings.RootElement.TryGetProperty(key, out var value)
                    && value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : null;
                made = made with { Settings = LumenTextSurface.SettingsId(json), Text = read("text"), Bind = read("bind"),
                    Format = read("format"), Empty = read("empty") };
                // A bound field reads the provider as a script would (the editor's live link mirrors what was read).
                if (made.Bind is { } bind)
                {
                    _providerAsked.Add(splitName(bind).Name);
                    UsesProvider = true;
                }
            }
            catch (System.Text.Json.JsonException)
            {
            }
        return _fieldTexts[field] = made;
    }

    // A text field shows what a script put in its `text`; else what the engine gives the Wd name it is bound to; else
    // its package's own text (the authored placeholder of a game's movie is not drawn): one quad over its box whose
    // native surface key carries everything the host needs to rasterize it.
    private void appendText(DisplayInstance instance, LmbTextDefinition field, LumenMatrix transform, ColorState color,
        LumenRenderBlend blend, byte maskDepth, ImmutableArray<LumenRenderQuad>.Builder quads)
    {
        if (field.BoundsIndex >= _movie.Bounds.Length)
            return;
        var html = field.HtmlStringIndex < _movie.Strings.Length ? _movie.Strings[(int)field.HtmlStringIndex].Value : "";
        var own = fieldText(field, html);
        string? text;
        if (_clipLabels is not null && instance.Parent is { } parent && _clipLabels.TryGetValue((parent.Name, instance.Name), out var label))
        {
            text = label.Text;
            if (label.Settings is { } settings)
                own = own with { Settings = settings };
        }
        else
            text = shownText(instance, own);
        if (text is not { Length: > 0 })
            return;
        var bounds = _movie.Bounds[(int)field.BoundsIndex];
        var box = fieldBox(instance, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, own.Align);
        if (instance.TextStyle is { } style)
            own = own with { Settings = style, Colour = instance.TextFill ?? own.Colour };
        // Keep the last key until the text or its style changes.
        if (instance.TextKeySettings != own.Settings || instance.TextKeyText != text)
        {
            instance.TextKey = LumenTextSurface.Key(text, box.Right - box.Left, box.Bottom - box.Top, instance.TextSize ?? field.FontSize, own.Align, own.Colour, own.Settings);
            instance.TextKeySettings = own.Settings;
            instance.TextKeyText = text;
        }
        var key = instance.TextKey;
        LumenRenderVertex corner(float x, float y, float u, float v)
        {
            var position = transform.Transform(x, y);
            return new LumenRenderVertex(position.X, position.Y, u, v);
        }
        // A styled field's borders and shadow reach out of its box.
        var margin = LumenTextSurface.Margin?.Invoke(own.Settings) ?? 0;
        quads.Add(new LumenRenderQuad(0, corner(box.Left - margin, box.Top - margin, 0, 0), corner(box.Right + margin, box.Top - margin, 1, 0),
            corner(box.Right + margin, box.Bottom + margin, 1, 1), corner(box.Left - margin, box.Bottom + margin, 0, 1), color.Multiply, color.Add, blend,
            NativeSurface: key, MaskDepth: maskDepth));
    }

    // A text field's box: its package's, or as wide as a script set its _width (Flash: the box changes, not the letters),
    // kept to the side its text is aligned to.
    private static (float Left, float Top, float Right, float Bottom) fieldBox(DisplayInstance instance, float left, float top,
        float right, float bottom, char align)
    {
        if (instance.BoxWidth is not { } width)
            return (left, top, right, bottom);
        var middle = (left + right) / 2;
        return align switch
        {
            'r' => (right - width, top, right, bottom),
            'c' => (middle - width / 2, top, middle + width / 2, bottom),
            _ => (left, top, left + width, bottom),
        };
    }

    private static LumenRenderVertex transformNativeVertex(
        LmbVertex vertex,
        LumenMatrix transform,
        float minX,
        float maxX,
        float minY,
        float maxY,
        LumenNativeSurfacePlacement? placement)
    {
        var u = (vertex.X - minX) / (maxX - minX);
        var v = (vertex.Y - minY) / (maxY - minY);
        var position = placement is { } nativePlacement
            ? transform.Transform(
                nativePlacement.X + u * nativePlacement.Width,
                nativePlacement.Y + v * nativePlacement.Height)
            : transform.Transform(vertex.X, vertex.Y);
        return new LumenRenderVertex(
            position.X,
            position.Y,
            u,
            v);
    }

    private static LumenRenderColor convertColor(LmbColorTransform color) =>
        new(color.Red / 256f, color.Green / 256f, color.Blue / 256f, color.Alpha / 256f);

    /// <summary>A clip's children by depth; every change counts in <see cref="Version"/> (DisplayInstance.ChildNamed).</summary>
    private sealed class ChildList(DisplayInstance owner) : SortedList<long, DisplayInstance>
    {
        public int Version;

        public new DisplayInstance this[long depth]
        {
            get => base[depth];
            set
            {
                base[depth] = value;
                Version++;
                owner.Mark(value.Marks);
            }
        }

        public new void Add(long depth, DisplayInstance child)
        {
            base.Add(depth, child);
            Version++;
            owner.Mark(child.Marks);
        }

        public new bool Remove(long depth)
        {
            Version++;
            return base.Remove(depth);
        }

        public bool Remove(long depth, out DisplayInstance child)
        {
            Version++;
            return TryGetValue(depth, out child!) && base.Remove(depth);
        }

        public new void RemoveAt(int index)
        {
            base.RemoveAt(index);
            Version++;
        }

        public new void Clear()
        {
            base.Clear();
            Version++;
        }
    }
}
