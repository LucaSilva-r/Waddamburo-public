using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;

namespace Waddamburo.Formats.Audio;

/// <summary>
/// Metadata for a single playable tone inside a <c>NUS3</c> (<c>.nus3bank</c>) sound bank. <c>Offset</c> and <c>Size</c>:
/// where its data is in the PACK chunk.
/// </summary>
public readonly record struct Nus3BankTone(
    string Name,
    uint StreamIndex,
    bool Loop,
    float GainDb,
    float PanDegrees,
    float PitchCents,
    uint SampleRate,
    uint Channels,
    uint TotalSamples,
    uint LoopStartSample,
    uint LoopEndSample,
    TimeSpan? PreviewStart,
    TimeSpan Delay = default,
    uint Offset = 0,
    uint Size = 0)
{
    /// <summary>One-based subsong for the audio decoder. Zero is reserved for its default stream.</summary>
    public uint Subsong => checked(StreamIndex + 1);

    /// <summary>Authored linear amplitude factor derived from <see cref="GainDb"/>.</summary>
    public float Gain => float.IsFinite(GainDb) && GainDb is >= -100f and <= 24f
        ? MathF.Pow(10f, GainDb / 20f)
        : 1f;
}

/// <summary>
/// Parses the <c>TOC </c> and <c>TONE</c> chunks of a <c>NUS3</c> (<c>.nus3bank</c>) sound bank
/// to map tone names to their 0-based playable stream index (matching vgmstream's subsong order)
/// and extract authored playback properties (loop flag/region, gain, pan, pitch, and song preview cue).
/// </summary>
public sealed class Nus3BankIndex
{
    private readonly ImmutableDictionary<string, Nus3BankTone> _tonesByName;
    private readonly ImmutableArray<Nus3BankTone> _playableTones;

    private Nus3BankIndex(
        ImmutableDictionary<string, Nus3BankTone> tonesByName,
        ImmutableArray<Nus3BankTone> playableTones)
    {
        _tonesByName = tonesByName;
        _playableTones = playableTones;
    }

    public uint PlayableStreamCount => (uint)_playableTones.Length;

    public ImmutableArray<Nus3BankTone> PlayableTones => _playableTones;

    public bool TryGetTone(string toneName, out Nus3BankTone tone)
    {
        if (string.IsNullOrEmpty(toneName))
        {
            if (_playableTones.Length > 0)
            {
                tone = _playableTones[0];
                return true;
            }
            tone = default;
            return false;
        }
        return _tonesByName.TryGetValue(toneName, out tone);
    }

    public bool TryGetStreamIndex(string toneName, out uint streamIndex)
    {
        if (TryGetTone(toneName, out var tone))
        {
            streamIndex = tone.StreamIndex;
            return true;
        }
        streamIndex = 0;
        return false;
    }

    public static Nus3BankIndex Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(ReadHeader(path));
    }

    /// <summary>What comes before the sound data (the PACK chunk): a bank is megabytes, its index a few KiB. A bank of
    /// these bytes alone still loads.</summary>
    public static byte[] ReadHeader(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> start = stackalloc byte[0x18 + 64 * 8];
        start = start[..stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false)];
        var length = stream.Length;
        if (start.Length >= 0x18)
        {
            var at = 0x14L + BinaryPrimitives.ReadUInt32LittleEndian(start[0x10..]);
            var chunks = BinaryPrimitives.ReadUInt32LittleEndian(start[0x14..]);
            for (var entry = 0x18; entry < 0x18 + Math.Min(chunks, 64) * 8 && entry + 8 <= start.Length; entry += 8)
            {
                if (start.Slice(entry, 4).SequenceEqual("PACK"u8))
                {
                    length = Math.Min(length, at);
                    break;
                }
                at += 8L + BinaryPrimitives.ReadUInt32LittleEndian(start[(entry + 4)..]);
            }
        }
        var index = new byte[checked((int)length)];
        stream.Position = 0;
        stream.ReadExactly(index);
        return index;
    }

    public static Nus3BankIndex Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 0x18
            || data[0] != (byte)'N' || data[1] != (byte)'U' || data[2] != (byte)'S' || data[3] != (byte)'3'
            || data[8] != (byte)'B' || data[9] != (byte)'A' || data[10] != (byte)'N' || data[11] != (byte)'K'
            || data[12] != (byte)'T' || data[13] != (byte)'O' || data[14] != (byte)'C' || data[15] != (byte)' ')
        {
            throw new InvalidDataException("Not a valid NUS3 BANKTOC sound bank.");
        }

        var tocSize = BinaryPrimitives.ReadUInt32LittleEndian(data[0x10..]);
        var chunkCount = BinaryPrimitives.ReadUInt32LittleEndian(data[0x14..]);
        var tocEnd = 0x14L + tocSize;
        if (chunkCount > 64 || tocEnd > data.Length || 0x18L + (long)chunkCount * 8 > data.Length)
            throw new InvalidDataException("NUS3 TOC header is truncated or invalid.");

        var cursor = tocEnd;
        long toneOffset = -1;
        uint toneSize = 0;
        for (var i = 0; i < chunkCount; i++)
        {
            var entryPos = 0x18 + i * 8;
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data[(entryPos + 4)..]);
            if (data[entryPos] == (byte)'T' && data[entryPos + 1] == (byte)'O'
                && data[entryPos + 2] == (byte)'N' && data[entryPos + 3] == (byte)'E')
            {
                toneOffset = cursor;
                toneSize = size;
            }
            cursor += 8L + size;
        }

        if (toneOffset < 0 || toneOffset + 8L + toneSize > data.Length || toneSize < 4)
            return new Nus3BankIndex(ImmutableDictionary<string, Nus3BankTone>.Empty, []);

        var toneBody = data.Slice(checked((int)(toneOffset + 8)), checked((int)toneSize));
        var entryCount = BinaryPrimitives.ReadUInt32LittleEndian(toneBody);
        if (entryCount > 65_536 || 4L + (long)entryCount * 8 > toneBody.Length)
            throw new InvalidDataException("NUS3 TONE table is truncated.");

        var byName = ImmutableDictionary.CreateBuilder<string, Nus3BankTone>(StringComparer.OrdinalIgnoreCase);
        var playable = ImmutableArray.CreateBuilder<Nus3BankTone>();
        var containerNames = new List<string>();

        for (var i = 0; i < entryCount; i++)
        {
            var eOff = BinaryPrimitives.ReadUInt32LittleEndian(toneBody[(4 + i * 8)..]);
            var eSize = BinaryPrimitives.ReadUInt32LittleEndian(toneBody[(8 + i * 8)..]);
            if (eSize <= 13 || (long)eOff + eSize > toneBody.Length)
                continue;

            var entry = toneBody.Slice((int)eOff, (int)eSize);
            var metaHeader = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);

            // A sound's low 16 bits are 0xFFFF, or 0xBFFF (11 songs of version 39 and a few effects). Container /
            // random-selector entries have others (0x007F) and store their name at +8; they carry no PACK stream and
            // are skipped by vgmstream.
            if ((metaHeader & 0xBFFF) != 0xBFFF)
            {
                if (entry.Length > 9)
                {
                    var cNameLen = entry[8];
                    if (cNameLen > 0 && 9 + cNameLen <= entry.Length)
                    {
                        var cName = readUtf8(entry.Slice(9, cNameLen));
                        if (!string.IsNullOrEmpty(cName))
                            containerNames.Add(cName);
                    }
                }
                continue;
            }

            var flags = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            var nameLen = entry[12];
            if (nameLen == 0 || 13 + nameLen > entry.Length)
                continue;

            var name = readUtf8(entry.Slice(13, nameLen));
            var afterName = (13 + nameLen + 3) & ~3;
            if (afterName + 16 > entry.Length)
                continue;

            var packMetaSize = BinaryPrimitives.ReadUInt32LittleEndian(entry[(afterName + 4)..]);
            var packOffset = BinaryPrimitives.ReadUInt32LittleEndian(entry[(afterName + 8)..]);
            var packSize = BinaryPrimitives.ReadUInt32LittleEndian(entry[(afterName + 12)..]);
            if (packMetaSize != 8 || packSize == 0)
                continue;

            var gainDb = 0f;
            var panDegrees = 0f;
            var pitchCents = 0f;
            if (afterName + 28 <= entry.Length)
            {
                var g = BinaryPrimitives.ReadSingleLittleEndian(entry[(afterName + 16)..]);
                var p = BinaryPrimitives.ReadSingleLittleEndian(entry[(afterName + 20)..]);
                var pi = BinaryPrimitives.ReadSingleLittleEndian(entry[(afterName + 24)..]);
                if (float.IsFinite(g) && g is >= -100f and <= 24f)
                    gainDb = g;
                if (float.IsFinite(p) && p is >= -90f and <= 90f)
                    panDegrees = p;
                if (float.IsFinite(pi) && pi is >= -2400f and <= 2400f)
                    pitchCents = pi;
            }
            // How long after its call the tone starts (se_daniodai's intro: 700 ms, its doors' sound on the doors' frame).
            var delay = TimeSpan.Zero;
            if (afterName + 60 <= entry.Length && BinaryPrimitives.ReadUInt32LittleEndian(entry[(afterName + 56)..]) is < 60_000 and var ms)
                delay = TimeSpan.FromMilliseconds(ms);

            var loop = (flags & 0x80) != 0;
            uint sampleRate = 0, channels = 0, totalSamples = 0, loopStart = 0, loopEnd = 0;
            TimeSpan? previewStart = null;

            // Locate the stream descriptor block following the 0xFFFFFFFF sentinel in the TONE tail:
            // [previewMs?], 0xFFFFFFFF, sampleRate, channels, totalSamples, loopStart, loopEnd, loopFlag
            var searchStart = afterName + 0x80;
            var searchEnd = entry.Length - 28;
            for (var pos = searchStart; pos <= searchEnd; pos += 4)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(entry[pos..]) != 0xFFFF_FFFF)
                    continue;
                var sr = BinaryPrimitives.ReadUInt32LittleEndian(entry[(pos + 4)..]);
                var ch = BinaryPrimitives.ReadUInt32LittleEndian(entry[(pos + 8)..]);
                var tot = BinaryPrimitives.ReadUInt32LittleEndian(entry[(pos + 12)..]);
                if (sr is < 8_000 or > 192_000 || ch is 0 or > 8 || tot == 0)
                    continue;

                sampleRate = sr;
                channels = ch;
                totalSamples = tot;
                loopStart = BinaryPrimitives.ReadUInt32LittleEndian(entry[(pos + 16)..]);
                loopEnd = BinaryPrimitives.ReadUInt32LittleEndian(entry[(pos + 20)..]);
                var loopFlag = BinaryPrimitives.ReadUInt32LittleEndian(entry[(pos + 24)..]);
                if (loopFlag != 0)
                    loop = true;

                // Song preview cue (ms) sits immediately before the 0xFFFFFFFF sentinel when present.
                if (pos >= afterName + 0x94)
                {
                    var cueMs = BinaryPrimitives.ReadUInt32LittleEndian(entry[(pos - 4)..]);
                    if (cueMs is > 0 and < 3_600_000)
                        previewStart = TimeSpan.FromMilliseconds(cueMs);
                }
                break;
            }

            var tone = new Nus3BankTone(
                name,
                (uint)playable.Count,
                loop,
                gainDb,
                panDegrees,
                pitchCents,
                sampleRate,
                channels,
                totalSamples,
                loopStart,
                loopEnd,
                previewStart,
                delay,
                packOffset,
                packSize);
            byName[name] = tone;
            playable.Add(tone);
        }

        // Map container aliases (e.g. "costume_decide_c") to their first matching wave variant
        // ("costume_decide_1_c") if not already present.
        foreach (var container in containerNames)
        {
            if (byName.ContainsKey(container))
                continue;
            var suffix = "";
            var stem = container;
            if (container.Length > 2 && container[^2] == '_' && (container[^1] is 'c' or 'l' or 'r'))
            {
                suffix = container[^2..];
                stem = container[..^2];
            }
            if (byName.TryGetValue($"{stem}_1{suffix}", out var variant)
                || byName.TryGetValue($"{stem}_1a{suffix}", out variant))
            {
                byName[container] = variant;
            }
        }

        return new Nus3BankIndex(byName.ToImmutable(), playable.ToImmutable());
    }

    private static string readUtf8(ReadOnlySpan<byte> bytes)
    {
        var nul = bytes.IndexOf((byte)0);
        if (nul >= 0)
            bytes = bytes[..nul];
        return Encoding.UTF8.GetString(bytes);
    }
}
