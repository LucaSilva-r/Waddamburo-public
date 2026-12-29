using System.Buffers.Binary;
using System.Text;

namespace Waddamburo.Skins.Nijiiro.Interpreter;

/// <summary>LuaJIT 2.0 opcodes, in bytecode order (lj_bc.h).</summary>
internal enum Op : byte
{
    ISLT, ISGE, ISLE, ISGT, ISEQV, ISNEV, ISEQS, ISNES, ISEQN, ISNEN, ISEQP, ISNEP,
    ISTC, ISFC, IST, ISF, MOV, NOT, UNM, LEN,
    ADDVN, SUBVN, MULVN, DIVVN, MODVN, ADDNV, SUBNV, MULNV, DIVNV, MODNV,
    ADDVV, SUBVV, MULVV, DIVVV, MODVV, POW, CAT,
    KSTR, KCDATA, KSHORT, KNUM, KPRI, KNIL,
    UGET, USETV, USETS, USETN, USETP, UCLO, FNEW,
    TNEW, TDUP, GGET, GSET, TGETV, TGETS, TGETB, TSETV, TSETS, TSETB, TSETM,
    CALLM, CALL, CALLMT, CALLT, ITERC, ITERN, VARG, ISNEXT,
    RETM, RET, RET0, RET1,
    FORI, JFORI, FORL, IFORL, JFORL, ITERL, IITERL, JITERL, LOOP, ILOOP, JLOOP, JMP,
}

/// <summary>One function prototype of a LuaJIT 2.0 bytecode dump.</summary>
internal sealed class LuaProto
{
    public required string Chunk { get; init; }
    public required int FirstLine { get; init; }
    public required byte NumParams { get; init; }
    public required byte FrameSize { get; init; }
    public required uint[] Code { get; init; }
    /// <summary>Upvalue descriptors: 0x8000 set = parent local slot (low byte), else parent upvalue index.</summary>
    public required ushort[] Upvalues { get; init; }
    /// <summary>GC constants by operand D: strings as LuaValue, child protos and table templates in <see cref="Objects"/>.</summary>
    public required LuaValue[] Strings { get; init; }
    public required object?[] Objects { get; init; }
    public required double[] Numbers { get; init; }
    /// <summary>Line offset per instruction (relative to <see cref="FirstLine"/>), empty when stripped.</summary>
    public required int[] Lines { get; init; }

    public int Line(int pc) => (uint)pc < (uint)Lines.Length ? FirstLine + Lines[pc] : FirstLine;
}

/// <summary>Reads LuaJIT 2.0 bytecode dumps ("\x1bLJ\x01", lj_bcread.c layout).</summary>
internal static class LuaJitBytecode
{
    private const int FlagBigEndian = 1, FlagStrip = 2, FlagFfi = 4;

    public static LuaProto Load(ReadOnlySpan<byte> data, string chunkName)
    {
        if (data.Length < 5 || data[0] != 0x1b || data[1] != (byte)'L' || data[2] != (byte)'J')
            throw new LuaException($"{chunkName}: not LuaJIT bytecode");
        if (data[3] != 1)
            throw new LuaException($"{chunkName}: LuaJIT bytecode version {data[3]} (only 2.0 = version 1 is supported)");
        var r = new Reader(data, 4);
        var flags = r.Uleb();
        if ((flags & FlagFfi) != 0) throw new LuaException($"{chunkName}: FFI bytecode is not supported");
        var bigEndian = (flags & FlagBigEndian) != 0;
        var stripped = (flags & FlagStrip) != 0;
        if (!stripped)
        {
            var nameLength = (int)r.Uleb();
            var embedded = Encoding.UTF8.GetString(r.Bytes(nameLength)).TrimStart('@', '=');
            if (embedded.Length > 0) chunkName = embedded;
        }

        var protos = new Stack<LuaProto>();
        while (true)
        {
            var length = (int)r.Uleb();
            if (length == 0) break;
            var end = r.Position + length;
            protos.Push(readProto(ref r, protos, chunkName, bigEndian, stripped));
            r.Position = end;
        }
        if (protos.Count != 1) throw new LuaException($"{chunkName}: {protos.Count} top-level prototypes");
        return protos.Pop();
    }

    private static LuaProto readProto(ref Reader r, Stack<LuaProto> children, string chunk, bool bigEndian, bool stripped)
    {
        r.Byte(); // flags (child/vararg/ffi): not needed
        var numParams = r.Byte();
        var frameSize = r.Byte();
        var sizeUv = r.Byte();
        var sizeKgc = (int)r.Uleb();
        var sizeKn = (int)r.Uleb();
        var sizeBc = (int)r.Uleb();
        int sizeDbg = 0, firstLine = 0, numLine = 0;
        if (!stripped)
        {
            sizeDbg = (int)r.Uleb();
            if (sizeDbg != 0)
            {
                firstLine = (int)r.Uleb();
                numLine = (int)r.Uleb();
            }
        }

        var code = new uint[sizeBc];
        for (var i = 0; i < sizeBc; i++) code[i] = r.U32(bigEndian);
        var uv = new ushort[sizeUv];
        for (var i = 0; i < sizeUv; i++) uv[i] = r.U16(bigEndian);

        // Read order i is operand D = sizeKgc - 1 - i.
        var strings = new LuaValue[sizeKgc];
        var objects = new object?[sizeKgc];
        for (var i = 0; i < sizeKgc; i++)
        {
            var d = sizeKgc - 1 - i;
            var type = r.Uleb();
            switch (type)
            {
                case 0: objects[d] = children.Pop(); break;
                case 1: objects[d] = readTemplate(ref r); break;
                case 2 or 3 or 4: throw new LuaException($"{chunk}: 64-bit/complex constants (FFI) are not supported");
                default: strings[d] = r.String((int)type - 5); break;
            }
        }

        var numbers = new double[sizeKn];
        for (var i = 0; i < sizeKn; i++)
        {
            var isNumber = (r.Peek() & 1) != 0;
            var lo = r.Uleb33();
            numbers[i] = isNumber ? BitConverter.Int64BitsToDouble((long)((ulong)r.Uleb() << 32 | lo)) : (int)lo;
        }

        var lines = Array.Empty<int>();
        if (sizeDbg != 0)
        {
            var width = numLine < 256 ? 1 : numLine < 65536 ? 2 : 4;
            lines = new int[Math.Min(sizeBc, sizeDbg / width)];
            for (var i = 0; i < lines.Length; i++)
                lines[i] = width == 1 ? r.Byte() : width == 2 ? r.U16(bigEndian) : (int)r.U32(bigEndian);
        }

        return new LuaProto
        {
            Chunk = chunk, FirstLine = firstLine, NumParams = numParams, FrameSize = frameSize,
            Code = code, Upvalues = uv, Strings = strings, Objects = objects, Numbers = numbers, Lines = lines,
        };
    }

    private static LuaTable readTemplate(ref Reader r)
    {
        var table = new LuaTable();
        var arrayCount = (int)r.Uleb();
        var hashCount = (int)r.Uleb();
        // The array part starts at index 0 (t[0] is slot 0, usually nil).
        for (var i = 0; i < arrayCount; i++)
            if (readTableConstant(ref r) is { IsNil: false } v) table[i] = v;
        for (var i = 0; i < hashCount; i++)
        {
            var key = readTableConstant(ref r);
            table[key] = readTableConstant(ref r);
        }
        return table;
    }

    private static LuaValue readTableConstant(ref Reader r)
    {
        var type = r.Uleb();
        return type switch
        {
            0 => LuaValue.Nil,
            1 => LuaValue.False,
            2 => LuaValue.True,
            3 => (int)r.Uleb(),
            4 => BitConverter.Int64BitsToDouble((long)((ulong)r.Uleb() | (ulong)r.Uleb() << 32)),
            _ => r.String((int)type - 5),
        };
    }

    private ref struct Reader(ReadOnlySpan<byte> data, int position)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        public int Position = position;

        public byte Peek() => _data[Position];
        public byte Byte() => _data[Position++];
        public ReadOnlySpan<byte> Bytes(int n) { var s = _data.Slice(Position, n); Position += n; return s; }
        public string String(int n) => Encoding.UTF8.GetString(Bytes(n));
        public ushort U16(bool be) => be ? BinaryPrimitives.ReadUInt16BigEndian(Bytes(2)) : BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
        public uint U32(bool be) => be ? BinaryPrimitives.ReadUInt32BigEndian(Bytes(4)) : BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));

        public uint Uleb()
        {
            uint v = 0;
            for (var shift = 0; ; shift += 7)
            {
                var b = _data[Position++];
                v |= (uint)(b & 0x7f) << shift;
                if (b < 0x80) return v;
            }
        }

        /// <summary>33-bit ULEB whose low bit of the first byte is a flag (lj_bcread.c bcread_uleb128_33).</summary>
        public uint Uleb33()
        {
            var v = (uint)(_data[Position++] >> 1);
            if (v >= 0x40)
            {
                v &= 0x3f;
                var shift = -1;
                byte b;
                do
                {
                    b = _data[Position++];
                    v |= (uint)(b & 0x7f) << (shift += 7);
                } while (b >= 0x80);
            }
            return v;
        }
    }
}
