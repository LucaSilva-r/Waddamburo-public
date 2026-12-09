using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Ssbh;

/// <summary>
/// One animated property: keys of 1, 3 or 4 floats, either one per frame or at sparse key frames
/// (linear between them; rotations are normalised after blending).
/// </summary>
public sealed class SsbhCurve
{
    internal SsbhCurve(int components, float[] values, int[]? frames)
    {
        Components = components;
        Values = values;
        Frames = frames;
    }

    public int Components { get; }

    public int KeyCount => Values.Length / Components;

    /// <summary>Key values, <see cref="Components"/> floats per key.</summary>
    public float[] Values { get; }

    /// <summary>The frame of each key, or null when key i is frame i.</summary>
    public int[]? Frames { get; }

    public Vector4 Key(int key)
    {
        key = Math.Clamp(key, 0, KeyCount - 1);
        var at = key * Components;
        return Components switch
        {
            1 => new Vector4(Values[at], 0, 0, 0),
            3 => new Vector4(Values[at], Values[at + 1], Values[at + 2], 0),
            _ => new Vector4(Values[at], Values[at + 1], Values[at + 2], Values[at + 3]),
        };
    }

    /// <summary>The value at a (fractional) frame, linear between keys; held before the first and after the last.</summary>
    public Vector4 Sample(float frame)
    {
        if (KeyCount == 1)
            return Key(0);
        float position;
        if (Frames is null)
            position = Math.Clamp(frame, 0, KeyCount - 1);
        else
        {
            var next = 0;
            while (next < Frames.Length && Frames[next] <= frame)
                next++;
            if (next == 0)
                return Key(0);
            if (next == Frames.Length)
                return Key(Frames.Length - 1);
            var span = Frames[next] - Frames[next - 1];
            position = next - 1 + (span > 0 ? (frame - Frames[next - 1]) / span : 0);
        }
        var low = (int)MathF.Floor(position);
        var t = position - low;
        var a = Key(low);
        if (t <= 0)
            return a;
        var b = Key(low + 1);
        if (Components == 4 && Vector4.Dot(a, b) < 0)
            b = -b;
        return Vector4.Lerp(a, b, t);
    }

    /// <summary>The key in effect at a frame, without blending (integer channels such as the face).</summary>
    public int Step(float frame)
    {
        if (Frames is null)
            return (int)Key((int)MathF.Floor(frame)).X;
        var key = 0;
        while (key + 1 < Frames.Length && Frames[key + 1] <= frame)
            key++;
        return (int)Key(key).X;
    }
}

public sealed record SsbhBoneTrack(string Bone, SsbhCurve? Translate, SsbhCurve? Rotate, SsbhCurve? Scale, bool CompensateScale);

/// <summary>
/// A .nuanmb animation (ANIM 1.2): per-bone transform tracks whose properties each point at one
/// curve buffer, plus Taiko's face track ("FaceAnim", nfCustomInteger0 = expression index).
/// </summary>
public sealed class SsbhAnimation
{
    private SsbhAnimation(int frameCount, ImmutableArray<SsbhBoneTrack> tracks, SsbhCurve? face)
    {
        FrameCount = frameCount;
        Tracks = tracks;
        Face = face;
    }

    public int FrameCount { get; }

    public ImmutableArray<SsbhBoneTrack> Tracks { get; }

    public SsbhCurve? Face { get; }

    private Dictionary<string, SsbhBoneTrack>? _byBone;

    public SsbhBoneTrack? Track(string bone) =>
        (_byBone ??= Tracks.DistinctBy(static track => track.Bone).ToDictionary(static track => track.Bone, StringComparer.Ordinal)).GetValueOrDefault(bone);

    public static SsbhAnimation Parse(ReadOnlyMemory<byte> bytes)
    {
        var data = SsbhData.Open(bytes, "MINA", 1, 2);
        var at = SsbhData.Body;
        // +8 duration in seconds ((frames - 1) / rate), +12 frame rate (60; ssbh_lib calls it the final
        // frame), +16 the last frame index.
        var finalFrame = data.F32(at + 16);
        if (!float.IsFinite(finalFrame) || finalFrame < 0 || finalFrame > 100_000)
            throw new FormatReadException("ANIM final frame is out of range", at + 16);
        var (tracksStart, trackCount) = data.Array(at + 24, 32);
        var (buffersStart, bufferCount) = data.Array(at + 40, 16);
        var tracks = ImmutableArray.CreateBuilder<SsbhBoneTrack>();
        SsbhCurve? face = null;
        for (var t = 0; t < trackCount; t++)
        {
            var track = tracksStart + 32 * t;
            if (data.U64(track + 8) != 0) // 0 transform; 2 UV and 5 visibility are not used by Don
                continue;
            var name = data.String(track) ?? "";
            SsbhCurve? translate = null, rotate = null, scale = null;
            var compensate = false;
            var (propertiesStart, propertyCount) = data.Array(track + 16, 16);
            for (var p = 0; p < propertyCount; p++)
            {
                var property = propertiesStart + 16 * p;
                var buffer = data.U64(property + 8);
                if (buffer >= (ulong)bufferCount)
                    throw new FormatReadException("ANIM property buffer is out of range", property + 8);
                var curve = data.Bytes(buffersStart + 16 * (long)buffer).Span;
                switch (data.String(property))
                {
                    case "Translate": translate = SsbhCurves.Decode(curve); break;
                    case "Rotate": rotate = SsbhCurves.Decode(curve); break;
                    case "Scale": scale = SsbhCurves.Decode(curve); break;
                    case "nfCustomInteger0": face = SsbhCurves.Decode(curve); break;
                    case "CompensateScale":
                        compensate = curve.Length >= 6 && BinaryPrimitives.ReadUInt16LittleEndian(curve[4..]) != 0;
                        break;
                }
            }
            if (translate is not null || rotate is not null || scale is not null)
                tracks.Add(new SsbhBoneTrack(name, translate, rotate, scale, compensate));
        }
        return new SsbhAnimation((int)finalFrame + 1, tracks.ToImmutable(), face);
    }
}

/// <summary>
/// ANIM 1.2 curve buffers. The u32 tag is 0xCKTT: C components (1, 3, 4); K 3 = sparse keys (u8
/// frame per key, times the header's float), otherwise one key per frame; TT 03 constant, 00 raw floats,
/// 08 one compressed block, 09 several blocks with a u16 word-offset table. Compressed blocks hold
/// up to 33 key intervals: keys lerp between per-block endpoints plus a per-component residual
/// (cosine basis with 16/8/4-bit coefficients). The residual step follows ssbh_lib (MIT); the
/// block layout was confirmed against every Don motion (each buffer is consumed exactly).
/// </summary>
public static class SsbhCurves
{
    private const int BlockKeys = 33;

    public static SsbhCurve Decode(ReadOnlySpan<byte> curve) => Decode(curve, out _);

    /// <param name="curve">The curve buffer.</param>
    /// <param name="consumed">Bytes the decode read (compressed curves end exactly at the buffer's end).</param>
    public static SsbhCurve Decode(ReadOnlySpan<byte> curve, out int consumed)
    {
        var tag = u32(curve, 0);
        var components = (int)(tag >> 12);
        var sparse = ((tag >> 8) & 0xF) == 3;
        var kind = tag & 0xFF;
        if (components is not (1 or 3 or 4) || kind is not (0 or 3 or 8 or 9) || (tag >> 16) != 0)
            throw new FormatReadException($"Unsupported ANIM curve 0x{tag:X4}", 0, 4, curve.Length);
        if (kind == 3)
        {
            var single = new float[components];
            for (var c = 0; c < components; c++)
                single[c] = f32(curve, 4 + 4 * c);
            consumed = 4 + 4 * components;
            return new SsbhCurve(components, single, null);
        }

        var keyCount = (int)u32(curve, 4);
        if (keyCount <= 0 || keyCount > 100_000)
            throw new FormatReadException("ANIM curve key count is out of range", 4, 4, curve.Length);
        var frameScale = f32(curve, 8);
        var at = 12;
        int[]? frames = null;
        if (sparse)
        {
            frames = new int[keyCount];
            for (var k = 0; k < keyCount; k++)
                frames[k] = (int)MathF.Round(byteAt(curve, at + k) * frameScale);
            at = align4(at + keyCount);
        }
        var values = new float[keyCount * components];
        if (kind == 0)
        {
            for (var i = 0; i < values.Length; i++)
                values[i] = f32(curve, at + 4 * i);
            consumed = at + 4 * values.Length;
            return new SsbhCurve(components, values, frames);
        }

        var baseScale = f32(curve, at);
        at += 4;
        var blocks = 1;
        var words = new int[1];
        if (kind == 9)
        {
            blocks = u16(curve, at);
            if (blocks < 1 || blocks != (keyCount - 2) / BlockKeys + 1 && blocks != (keyCount - 1) / BlockKeys + 1)
                throw new FormatReadException("ANIM curve block count does not match its keys", at, 2, curve.Length);
            words = new int[blocks];
            for (var b = 1; b < blocks; b++)
                words[b] = u16(curve, at + 2 * b);
            at = align4(at + 2 * blocks);
        }
        var endpoints = at;
        at += 4 * components * (blocks + 1);
        var residuals = at;
        var end = at;
        Span<float> residual = stackalloc float[4];
        for (var key = 0; key < keyCount; key++)
        {
            var block = Math.Min(key / BlockKeys, blocks);
            var local = key - BlockKeys * block;
            var intervals = Math.Min(BlockKeys, keyCount - 1 - BlockKeys * block);
            residual.Clear();
            if (block < blocks && intervals > 1)
            {
                var cursor = kind == 9 ? residuals + 4 * words[block] : residuals;
                for (var c = 0; c < components; c++)
                    residual[c] = decodeResidual(curve, ref cursor, baseScale, local, intervals);
                end = Math.Max(end, cursor);
            }
            var t = block < blocks && intervals > 0 ? (float)local / intervals : 0;
            for (var c = 0; c < components; c++)
            {
                var a = f32(curve, endpoints + 4 * (components * block + c));
                var b = block < blocks ? f32(curve, endpoints + 4 * (components * (block + 1) + c)) : a;
                values[key * components + c] = a + (b - a) * t + residual[c];
            }
        }
        // Every Don motion's compressed curve ends exactly here (4-byte aligned): anything else means
        // the layout was misread, so fail rather than animate garbage.
        if (align4(end) != curve.Length)
            throw new FormatReadException("ANIM curve size does not match its compressed keys", end, curve.Length - end, curve.Length);
        if (components == 4)
            normalizeKeys(values);
        consumed = end;
        return new SsbhCurve(components, values, frames);
    }

    // One component of one key: an 8-byte header (amplitude, slope, coefficient counts per
    // precision, weights), then the coefficients. Always reads the whole component; the value is 0
    // at the block's ends (local 0 and the last), where the endpoints are exact.
    private static float decodeResidual(ReadOnlySpan<byte> curve, ref int at, float baseScale, int local, int intervals)
    {
        var word0 = u16(curve, at);
        var word1 = u16(curve, at + 2);
        var amplitudeByte = byteAt(curve, at + 4);
        var counts = byteAt(curve, at + 5);
        var counts2 = byteAt(curve, at + 6);
        var weights = byteAt(curve, at + 7);
        at += 8;
        var shorts = counts >> 4;
        var bytes = counts & 0xF;
        var zeros = counts2 & 0xF;
        var nibbles = counts2 >> 4;
        var groups = shorts + bytes + zeros + nibbles;
        if (groups is 0 or > 8)
            throw new FormatReadException("ANIM curve residual has an invalid size", at - 3, 2, curve.Length);
        var leading = weights >> 4;
        var middle = weights & 0xF;
        if (leading + middle > 8)
            throw new FormatReadException("ANIM curve residual has invalid weights", at - 1, 1, curve.Length);

        var amplitude = word0 / 65536f * baseScale;
        var slope = word1 / 65536f * amplitude;
        float weight(int group) => group % 8 < leading ? amplitude
            : group % 8 < leading + middle ? slope
            : slope * (amplitudeByte / 255f);

        var evaluate = local > 0 && local < intervals;
        var dimension = groups * 4;
        var row = local - 1;
        var scale = MathF.Sqrt(2f / dimension);
        float basis(int column) => MathF.Cos((column + 0.5f) * (row + 0.5f) * MathF.PI / dimension) * scale;

        var sum = 0f;
        var group = 0;
        for (var i = 0; i < shorts; i++, group++, at += 8)
            if (evaluate)
                for (var c = 0; c < 4; c++)
                    sum += basis(4 * group + c) * (BinaryPrimitives.ReadInt16LittleEndian(slice(curve, at + 2 * c, 2)) / 32767f) * weight(group);
        for (var i = 0; i < bytes; i++, group++, at += 4)
            if (evaluate)
                for (var c = 0; c < 4; c++)
                    sum += basis(4 * group + c) * ((sbyte)byteAt(curve, at + c) / 127f) * weight(group);
        for (var i = 0; i < nibbles >> 1; i++, at += 4)
        {
            if (evaluate)
            {
                for (var c = 0; c < 4; c++)
                    sum += basis(4 * group + c) * (((byteAt(curve, at + c) >> 4) - 8) / 7f) * weight(group);
                for (var c = 0; c < 4; c++)
                    sum += basis(4 * (group + 1) + c) * (((byteAt(curve, at + c) & 0xF) - 8) / 7f) * weight(group + 1);
            }
            group += 2;
        }
        return evaluate ? sum : 0;
    }

    private static void normalizeKeys(float[] values)
    {
        for (var at = 0; at < values.Length; at += 4)
        {
            var q = new Vector4(values[at], values[at + 1], values[at + 2], values[at + 3]);
            var length = q.Length();
            q = length > 0 ? q / length : Vector4.UnitW;
            (values[at], values[at + 1], values[at + 2], values[at + 3]) = (q.X, q.Y, q.Z, q.W);
        }
    }

    private static int align4(int value) => (value + 3) & ~3;

    private static ReadOnlySpan<byte> slice(ReadOnlySpan<byte> curve, int at, int length) =>
        at >= 0 && at + length <= curve.Length ? curve.Slice(at, length)
            : throw new FormatReadException("ANIM curve is truncated", Math.Max(0, at), length, curve.Length);

    private static byte byteAt(ReadOnlySpan<byte> curve, int at) => slice(curve, at, 1)[0];
    private static ushort u16(ReadOnlySpan<byte> curve, int at) => BinaryPrimitives.ReadUInt16LittleEndian(slice(curve, at, 2));
    private static uint u32(ReadOnlySpan<byte> curve, int at) => BinaryPrimitives.ReadUInt32LittleEndian(slice(curve, at, 4));
    private static float f32(ReadOnlySpan<byte> curve, int at) => BinaryPrimitives.ReadSingleLittleEndian(slice(curve, at, 4));
}
