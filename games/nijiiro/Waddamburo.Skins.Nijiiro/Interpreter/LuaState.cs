namespace Waddamburo.Skins.Nijiiro.Interpreter;

internal sealed class LuaUpvalue(int index)
{
    /// <summary>Stack slot while open, -1 once closed.</summary>
    public int Index = index;
    public LuaValue Closed;
}

internal sealed class LuaClosure(LuaProto proto, LuaUpvalue[] upvalues) : LuaFunction
{
    public LuaProto Proto { get; } = proto;
    public LuaUpvalue[] Upvalues { get; } = upvalues;
    public override string Name => $"{Proto.Chunk}:{Proto.FirstLine}";
}

/// <summary>
/// Interpreter for LuaJIT 2.0 bytecode (the opcodes a Lua 5.1 parser emits; no JIT, no FFI, no
/// metatables). One Lua call is one C# call of <see cref="execute"/>; frames share one value stack.
/// </summary>
public sealed partial class LuaState
{
    // ponytail: fixed stack, plenty for menu scripts; grow it (and re-read open upvalues) if a script overflows.
    private readonly LuaValue[] _stack = new LuaValue[1 << 16];
    private readonly List<LuaUpvalue> _open = [];
    private readonly List<LuaValue> _hostResults = [];
    private int _top;
    private int _depth;

    public LuaTable Globals { get; } = new();

    public LuaState() => openLibraries();

    /// <summary>Loads a LuaJIT 2.0 bytecode dump as a function (not run yet).</summary>
    public static LuaFunction Load(ReadOnlySpan<byte> bytecode, string chunkName)
        => new LuaClosure(LuaJitBytecode.Load(bytecode, chunkName), []);

    public void Register(string name, LuaHostCallback callback) => Globals[name] = new LuaHostFunction(name, callback);

    /// <summary>Calls a Lua or host function from the host.</summary>
    public LuaValue[] Call(LuaValue function, params ReadOnlySpan<LuaValue> args)
    {
        var argBase = _top + 1;
        ensure(argBase + args.Length);
        args.CopyTo(_stack.AsSpan(argBase));
        var count = call(function, argBase, args.Length, argBase - 1);
        var results = _stack.AsSpan(argBase - 1, count).ToArray();
        _stack.AsSpan(argBase - 1, count + args.Length + 1).Clear();
        return results;
    }

    private void ensure(int top)
    {
        if (top + 256 >= _stack.Length) throw new LuaException("stack overflow");
    }

    /// <summary>Calls <paramref name="function"/> with stack[argBase..+nargs); results go to stack[resultBase..]. Returns their count.</summary>
    private int call(LuaValue function, int argBase, int nargs, int resultBase)
    {
        if (function.Function is LuaClosure closure)
            return execute(closure, argBase, nargs, resultBase);
        if (function.Function is LuaHostFunction host)
        {
            var saved = _hostResults.Count;
            host.Callback(new LuaCall(this, _stack.AsSpan(argBase, nargs), _hostResults, host.Name));
            var count = _hostResults.Count - saved;
            for (var i = 0; i < count; i++) _stack[resultBase + i] = _hostResults[saved + i];
            _hostResults.RemoveRange(saved, count);
            return count;
        }
        if (function.Table is { CallHook: { } hook } table)
        {
            var saved = _hostResults.Count;
            var args = new LuaValue[nargs + 1];
            args[0] = table;
            _stack.AsSpan(argBase, nargs).CopyTo(args.AsSpan(1));
            hook(new LuaCall(this, args, _hostResults, "__call"));
            var count = _hostResults.Count - saved;
            for (var i = 0; i < count; i++) _stack[resultBase + i] = _hostResults[saved + i];
            _hostResults.RemoveRange(saved, count);
            return count;
        }
        throw new LuaException($"attempt to call a {function.TypeName} value");
    }

    private LuaUpvalue findUpvalue(int index)
    {
        foreach (var uv in _open)
            if (uv.Index == index) return uv;
        var created = new LuaUpvalue(index);
        _open.Add(created);
        return created;
    }

    private void closeUpvalues(int from)
    {
        for (var i = _open.Count - 1; i >= 0; i--)
        {
            var uv = _open[i];
            if (uv.Index < from) continue;
            uv.Closed = _stack[uv.Index];
            uv.Index = -1;
            _open.RemoveAt(i);
        }
    }

    private LuaValue upvalue(LuaUpvalue uv) => uv.Index >= 0 ? _stack[uv.Index] : uv.Closed;

    private int execute(LuaClosure closure, int @base, int nargs, int resultBase)
    {
        var p = closure.Proto;
        var s = _stack;
        var savedTop = _top;
        if (++_depth > 200) { _depth--; throw new LuaException("stack overflow (recursion)"); }
        _top = @base + p.FrameSize;
        ensure(_top);
        for (var i = nargs; i < p.FrameSize; i++) s[@base + i] = LuaValue.Nil;

        var code = p.Code;
        var multres = 0;
        var pc = 0;
        try
        {
            while (true)
            {
                var ins = code[pc++];
                var a = (int)(ins >> 8) & 0xff;
                var d = (int)(ins >> 16);
                var b = (int)(ins >> 24);
                var c = d & 0xff;
                switch ((Op)(ins & 0xff))
                {
                    case Op.ISLT: branch(ref pc, code, lessThan(s[@base + a], s[@base + d])); break;
                    case Op.ISGE: branch(ref pc, code, !lessThan(s[@base + a], s[@base + d])); break;
                    case Op.ISLE: branch(ref pc, code, lessEqual(s[@base + a], s[@base + d])); break;
                    case Op.ISGT: branch(ref pc, code, !lessEqual(s[@base + a], s[@base + d])); break;
                    case Op.ISEQV: branch(ref pc, code, s[@base + a].Equals(s[@base + d])); break;
                    case Op.ISNEV: branch(ref pc, code, !s[@base + a].Equals(s[@base + d])); break;
                    case Op.ISEQS: branch(ref pc, code, s[@base + a].Equals(p.Strings[d])); break;
                    case Op.ISNES: branch(ref pc, code, !s[@base + a].Equals(p.Strings[d])); break;
                    case Op.ISEQN: branch(ref pc, code, s[@base + a].IsNumber && s[@base + a].Number == p.Numbers[d]); break;
                    case Op.ISNEN: branch(ref pc, code, !(s[@base + a].IsNumber && s[@base + a].Number == p.Numbers[d])); break;
                    case Op.ISEQP: branch(ref pc, code, s[@base + a].Equals(primitive(d))); break;
                    case Op.ISNEP: branch(ref pc, code, !s[@base + a].Equals(primitive(d))); break;
                    case Op.ISTC:
                        if (s[@base + d].IsTruthy) { s[@base + a] = s[@base + d]; branch(ref pc, code, true); }
                        else pc++;
                        break;
                    case Op.ISFC:
                        if (!s[@base + d].IsTruthy) { s[@base + a] = s[@base + d]; branch(ref pc, code, true); }
                        else pc++;
                        break;
                    case Op.IST: branch(ref pc, code, s[@base + d].IsTruthy); break;
                    case Op.ISF: branch(ref pc, code, !s[@base + d].IsTruthy); break;

                    case Op.MOV: s[@base + a] = s[@base + d]; break;
                    case Op.NOT: s[@base + a] = !s[@base + d].IsTruthy; break;
                    case Op.UNM: s[@base + a] = -arithNumber(s[@base + d]); break;
                    case Op.LEN: s[@base + a] = length(s[@base + d]); break;

                    case Op.ADDVN: s[@base + a] = arithNumber(s[@base + b]) + p.Numbers[c]; break;
                    case Op.SUBVN: s[@base + a] = arithNumber(s[@base + b]) - p.Numbers[c]; break;
                    case Op.MULVN: s[@base + a] = arithNumber(s[@base + b]) * p.Numbers[c]; break;
                    case Op.DIVVN: s[@base + a] = arithNumber(s[@base + b]) / p.Numbers[c]; break;
                    case Op.MODVN: s[@base + a] = mod(arithNumber(s[@base + b]), p.Numbers[c]); break;
                    case Op.ADDNV: s[@base + a] = p.Numbers[c] + arithNumber(s[@base + b]); break;
                    case Op.SUBNV: s[@base + a] = p.Numbers[c] - arithNumber(s[@base + b]); break;
                    case Op.MULNV: s[@base + a] = p.Numbers[c] * arithNumber(s[@base + b]); break;
                    case Op.DIVNV: s[@base + a] = p.Numbers[c] / arithNumber(s[@base + b]); break;
                    case Op.MODNV: s[@base + a] = mod(p.Numbers[c], arithNumber(s[@base + b])); break;
                    case Op.ADDVV: s[@base + a] = arithNumber(s[@base + b]) + arithNumber(s[@base + c]); break;
                    case Op.SUBVV: s[@base + a] = arithNumber(s[@base + b]) - arithNumber(s[@base + c]); break;
                    case Op.MULVV: s[@base + a] = arithNumber(s[@base + b]) * arithNumber(s[@base + c]); break;
                    case Op.DIVVV: s[@base + a] = arithNumber(s[@base + b]) / arithNumber(s[@base + c]); break;
                    case Op.MODVV: s[@base + a] = mod(arithNumber(s[@base + b]), arithNumber(s[@base + c])); break;
                    case Op.POW: s[@base + a] = Math.Pow(arithNumber(s[@base + b]), arithNumber(s[@base + c])); break;
                    case Op.CAT: s[@base + a] = concat(@base + b, @base + c); break;

                    case Op.KSTR: s[@base + a] = p.Strings[d]; break;
                    case Op.KSHORT: s[@base + a] = (short)d; break;
                    case Op.KNUM: s[@base + a] = p.Numbers[d]; break;
                    case Op.KPRI: s[@base + a] = primitive(d); break;
                    case Op.KNIL: s.AsSpan(@base + a, d - a + 1).Clear(); break;

                    case Op.UGET: s[@base + a] = upvalue(closure.Upvalues[d]); break;
                    case Op.USETV: setUpvalue(closure.Upvalues[a], s[@base + d]); break;
                    case Op.USETS: setUpvalue(closure.Upvalues[a], p.Strings[d]); break;
                    case Op.USETN: setUpvalue(closure.Upvalues[a], p.Numbers[d]); break;
                    case Op.USETP: setUpvalue(closure.Upvalues[a], primitive(d)); break;
                    case Op.UCLO:
                        closeUpvalues(@base + a);
                        pc += d - 0x8000;
                        break;
                    case Op.FNEW:
                        {
                            var child = (LuaProto)p.Objects[d]!;
                            var upvalues = new LuaUpvalue[child.Upvalues.Length];
                            for (var i = 0; i < upvalues.Length; i++)
                            {
                                var uv = child.Upvalues[i];
                                upvalues[i] = (uv & 0x8000) != 0 ? findUpvalue(@base + (uv & 0xff)) : closure.Upvalues[uv];
                            }
                            s[@base + a] = new LuaClosure(child, upvalues);
                            break;
                        }

                    case Op.TNEW: s[@base + a] = new LuaTable(); break;
                    case Op.TDUP: s[@base + a] = ((LuaTable)p.Objects[d]!).Clone(); break;
                    case Op.GGET: s[@base + a] = index(Globals, p.Strings[d]); break;
                    case Op.GSET: Globals[p.Strings[d]] = s[@base + a]; break;
                    case Op.TGETV: s[@base + a] = index(s[@base + b], s[@base + c]); break;
                    case Op.TGETS: s[@base + a] = index(s[@base + b], p.Strings[c]); break;
                    case Op.TGETB: s[@base + a] = index(s[@base + b], c); break;
                    case Op.TSETV: tableFor(s[@base + b], s[@base + c])[s[@base + c]] = s[@base + a]; break;
                    case Op.TSETS: tableFor(s[@base + b], p.Strings[c])[p.Strings[c]] = s[@base + a]; break;
                    case Op.TSETB: tableFor(s[@base + b], c)[c] = s[@base + a]; break;
                    case Op.TSETM:
                        {
                            // D: number constant whose low 32 bits (of the double's bits) are the first index.
                            var start = (int)BitConverter.DoubleToInt64Bits(p.Numbers[d]);
                            var t = tableFor(s[@base + a - 1], start);
                            for (var i = 0; i < multres; i++) t[start + i] = s[@base + a + i];
                            break;
                        }

                    case Op.CALLM:
                    case Op.CALL:
                        {
                            var nargs2 = (Op)(ins & 0xff) == Op.CALLM ? c + multres : c - 1;
                            var count = call(s[@base + a], @base + a + 1, nargs2, @base + a);
                            if (b == 0) multres = count;
                            else for (var i = count; i < b - 1; i++) s[@base + a + i] = LuaValue.Nil;
                            break;
                        }
                    case Op.CALLMT:
                    case Op.CALLT:
                        {
                            var nargs2 = (Op)(ins & 0xff) == Op.CALLMT ? d + multres : d - 1;
                            closeUpvalues(@base);
                            return call(s[@base + a], @base + a + 1, nargs2, resultBase);
                        }
                    case Op.ITERC:
                    case Op.ITERN:
                        {
                            s[@base + a] = s[@base + a - 3];
                            s[@base + a + 1] = s[@base + a - 2];
                            s[@base + a + 2] = s[@base + a - 1];
                            var count = call(s[@base + a], @base + a + 1, 2, @base + a);
                            for (var i = count; i < b - 1; i++) s[@base + a + i] = LuaValue.Nil;
                            break;
                        }
                    case Op.ISNEXT: pc += d - 0x8000; break; // ITERN is the generic ITERC here
                    case Op.VARG: throw new LuaException("varargs are not supported");

                    case Op.RETM: return ret(@base + a, d + multres, resultBase, @base);
                    case Op.RET: return ret(@base + a, d - 1, resultBase, @base);
                    case Op.RET0: return ret(0, 0, resultBase, @base);
                    case Op.RET1: return ret(@base + a, 1, resultBase, @base);

                    case Op.FORI:
                    case Op.JFORI:
                        {
                            var idx = forNumber(s[@base + a], "initial");
                            var stop = forNumber(s[@base + a + 1], "limit");
                            var step = forNumber(s[@base + a + 2], "step");
                            s[@base + a] = idx; s[@base + a + 1] = stop; s[@base + a + 2] = step;
                            if (step >= 0 ? idx <= stop : idx >= stop) s[@base + a + 3] = idx;
                            else pc += d - 0x8000;
                            break;
                        }
                    case Op.FORL:
                    case Op.IFORL:
                    case Op.JFORL:
                        {
                            var step = s[@base + a + 2].Number;
                            var idx = s[@base + a].Number + step;
                            s[@base + a] = idx;
                            if (step >= 0 ? idx <= s[@base + a + 1].Number : idx >= s[@base + a + 1].Number)
                            {
                                s[@base + a + 3] = idx;
                                pc += d - 0x8000;
                            }
                            break;
                        }
                    case Op.ITERL:
                    case Op.IITERL:
                    case Op.JITERL:
                        if (!s[@base + a].IsNil)
                        {
                            s[@base + a - 1] = s[@base + a];
                            pc += d - 0x8000;
                        }
                        break;
                    case Op.LOOP:
                    case Op.ILOOP:
                    case Op.JLOOP:
                        break;
                    case Op.JMP: pc += d - 0x8000; break;
                    default: throw new LuaException($"unsupported opcode {(Op)(ins & 0xff)}");
                }
            }
        }
        catch (LuaException e) when (!e.Located)
        {
            e.Located = true;
            throw new LuaException($"{p.Chunk}:{p.Line(pc - 1)}: {e.Message}") { Located = true };
        }
        finally
        {
            _top = savedTop;
            _depth--;
        }
    }

    private int ret(int from, int count, int resultBase, int @base)
    {
        closeUpvalues(@base);
        Array.Copy(_stack, from, _stack, resultBase, count);
        return count;
    }

    private void setUpvalue(LuaUpvalue uv, LuaValue value)
    {
        if (uv.Index >= 0) _stack[uv.Index] = value;
        else uv.Closed = value;
    }

    /// <summary>Comparison followed by its JMP: taken when <paramref name="condition"/> holds.</summary>
    private static void branch(ref int pc, uint[] code, bool condition)
    {
        if (condition) pc += 1 + (int)(code[pc] >> 16) - 0x8000;
        else pc++;
    }

    private static LuaValue primitive(int d) => d switch { 0 => LuaValue.Nil, 1 => LuaValue.False, _ => LuaValue.True };

    private static double mod(double x, double y) => x - Math.Floor(x / y) * y;

    private static double arithNumber(LuaValue v) => v.TryNumber(out var n) ? n
        : throw new LuaException($"attempt to perform arithmetic on a {v.TypeName} value");

    private static double forNumber(LuaValue v, string what) => v.TryNumber(out var n) ? n
        : throw new LuaException($"'for' {what} value must be a number");

    private static bool lessThan(LuaValue x, LuaValue y)
    {
        if (x.IsNumber && y.IsNumber) return x.Number < y.Number;
        if (x.String is { } xs && y.String is { } ys) return string.CompareOrdinal(xs, ys) < 0;
        throw new LuaException($"attempt to compare {x.TypeName} with {y.TypeName}");
    }

    private static bool lessEqual(LuaValue x, LuaValue y)
    {
        if (x.IsNumber && y.IsNumber) return x.Number <= y.Number;
        if (x.String is { } xs && y.String is { } ys) return string.CompareOrdinal(xs, ys) <= 0;
        throw new LuaException($"attempt to compare {x.TypeName} with {y.TypeName}");
    }

    private static LuaValue length(LuaValue v) => v.Type switch
    {
        LuaType.String => System.Text.Encoding.UTF8.GetByteCount(v.String!),
        LuaType.Table => v.Table!.Length,
        _ => throw new LuaException($"attempt to get length of a {v.TypeName} value"),
    };

    private LuaValue concat(int from, int to)
    {
        var parts = new string[to - from + 1];
        for (var i = from; i <= to; i++)
        {
            var v = _stack[i];
            parts[i - from] = v.Type is LuaType.String or LuaType.Number ? v.ToString()
                : throw new LuaException($"attempt to concatenate a {v.TypeName} value");
        }
        return string.Concat(parts);
    }

    private LuaValue index(LuaValue target, LuaValue key)
    {
        if (target.Table is { } t)
        {
            var value = t[key];
            return value.IsNil && t.MissingIndex is { } missing ? missing(t, key) : value;
        }
        // s:sub(...) and friends: strings index the string library.
        if (target.Type == LuaType.String && Globals["string"].Table is { } lib) return lib[key];
        throw new LuaException($"attempt to index a {target.TypeName} value (key '{key}')");
    }

    private static LuaTable tableFor(LuaValue target, LuaValue key) => target.Table
        ?? throw new LuaException($"attempt to index a {target.TypeName} value (key '{key}')");
}
