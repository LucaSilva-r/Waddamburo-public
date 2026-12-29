using System.Globalization;
using System.Text;

namespace Waddamburo.Skins.Nijiiro.Interpreter;

// ponytail: only what the Nijiiro scripts use (plus trivial neighbours). Missing ones fail as
// "attempt to call a nil value" with the script line, so add them when a script needs them.
public sealed partial class LuaState
{
    private readonly Dictionary<string, LuaValue> _loaded = new(StringComparer.Ordinal);
    private static readonly System.Buffers.SearchValues<char> patternSpecials = System.Buffers.SearchValues.Create("^$*+?.([%-");
    private Random _random = new();

    /// <summary>require(name) → bytecode, or null when there is no such module.</summary>
    public Func<string, byte[]?>? ModuleLoader { get; set; }

    /// <summary>print(...) output; null drops it.</summary>
    public Action<string>? Print { get; set; }

    private void openLibraries()
    {
        Register("print", c =>
        {
            var parts = new string[c.Count];
            for (var i = 0; i < c.Count; i++) parts[i] = c[i].ToString();
            Print?.Invoke(string.Join('\t', parts));
        });
        Register("type", c => c.Return(c[0].TypeName));
        Register("tostring", c => c.Return(c[0].ToString()));
        Register("tonumber", c =>
        {
            if (c[1].IsNil) c.Return(c[0].TryNumber(out var n) ? n : LuaValue.Nil);
            else c.Return(tryParseBase(c.String(0), c.Int(1), out var v) ? v : LuaValue.Nil);
        });
        Register("error", c => throw new LuaException(c[0].ToString()));
        Register("assert", c =>
        {
            if (!c[0].IsTruthy) throw new LuaException(c[1].IsNil ? "assertion failed!" : c[1].ToString());
            for (var i = 0; i < c.Count; i++) c.Return(c[i]);
        });
        var next = new LuaHostFunction("next", c =>
        {
            if (c.Table(0).Next(c[1], out var k, out var v)) { c.Return(k); c.Return(v); }
            else c.Return(LuaValue.Nil);
        });
        Globals["next"] = next;
        Register("pairs", c => { c.Return(next); c.Return(c.Table(0)); c.Return(LuaValue.Nil); });
        var ipairsStep = new LuaHostFunction("ipairs_iterator", c =>
        {
            var i = c.Int(1) + 1;
            var v = c.Table(0)[i];
            if (v.IsNil) c.Return(LuaValue.Nil);
            else { c.Return(i); c.Return(v); }
        });
        Register("ipairs", c => { c.Return(ipairsStep); c.Return(c.Table(0)); c.Return(0); });
        Register("require", c =>
        {
            var name = c.String(0);
            if (_loaded.TryGetValue(name, out var cached)) { c.Return(cached); return; }
            var bytes = ModuleLoader?.Invoke(name) ?? throw new LuaException($"module '{name}' not found");
            _loaded[name] = LuaValue.True; // cycles see true, like Lua's sentinel
            var result = c.State.Call(Load(bytes, name), name);
            var value = result.Length > 0 && !result[0].IsNil ? result[0] : LuaValue.True;
            _loaded[name] = value;
            c.Return(value);
        });

        var str = new LuaTable();
        Globals["string"] = str;
        str["format"] = new LuaHostFunction("format", c => c.Return(format(c)));
        str["sub"] = new LuaHostFunction("sub", c =>
        {
            var bytes = Encoding.UTF8.GetBytes(c.String(0));
            var (from, to) = (byteIndex(c.OptNumber(1, 1), bytes.Length), byteIndex(c.OptNumber(2, -1), bytes.Length));
            from = Math.Max(from, 1);
            to = Math.Min(to, bytes.Length);
            c.Return(from > to ? "" : Encoding.UTF8.GetString(bytes, from - 1, to - from + 1));
        });
        str["len"] = new LuaHostFunction("len", c => c.Return(Encoding.UTF8.GetByteCount(c.String(0))));
        str["upper"] = new LuaHostFunction("upper", c => c.Return(c.String(0).ToUpperInvariant()));
        str["lower"] = new LuaHostFunction("lower", c => c.Return(c.String(0).ToLowerInvariant()));
        str["rep"] = new LuaHostFunction("rep", c => c.Return(string.Concat(Enumerable.Repeat(c.String(0), Math.Max(0, c.Int(1))))));
        str["find"] = new LuaHostFunction("find", c =>
        {
            var s = c.String(0);
            var pattern = c.String(1);
            var init = c.OptNumber(2, 1);
            // ponytail: plain search only; Lua patterns throw until a script needs them.
            if (!c[3].IsTruthy && pattern.AsSpan().IndexOfAny(patternSpecials) >= 0)
                throw new LuaException($"string.find: Lua patterns are not supported ('{pattern}')");
            var bytes = Encoding.UTF8.GetBytes(s);
            var needle = Encoding.UTF8.GetBytes(pattern);
            var start = Math.Max(byteIndex(init, bytes.Length), 1) - 1;
            var at = start > bytes.Length ? -1 : bytes.AsSpan(start).IndexOf(needle);
            if (at < 0) { c.Return(LuaValue.Nil); return; }
            c.Return(start + at + 1);
            c.Return(start + at + needle.Length);
        });

        var math = new LuaTable();
        Globals["math"] = math;
        math["pi"] = Math.PI;
        math["huge"] = double.PositiveInfinity;
        math["floor"] = new LuaHostFunction("floor", c => c.Return(Math.Floor(c.Number(0))));
        math["ceil"] = new LuaHostFunction("ceil", c => c.Return(Math.Ceiling(c.Number(0))));
        math["abs"] = new LuaHostFunction("abs", c => c.Return(Math.Abs(c.Number(0))));
        math["sqrt"] = new LuaHostFunction("sqrt", c => c.Return(Math.Sqrt(c.Number(0))));
        math["sin"] = new LuaHostFunction("sin", c => c.Return(Math.Sin(c.Number(0))));
        math["cos"] = new LuaHostFunction("cos", c => c.Return(Math.Cos(c.Number(0))));
        math["fmod"] = new LuaHostFunction("fmod", c => c.Return(c.Number(0) % c.Number(1)));
        math["max"] = new LuaHostFunction("max", c =>
        {
            var m = c.Number(0);
            for (var i = 1; i < c.Count; i++) m = Math.Max(m, c.Number(i));
            c.Return(m);
        });
        math["min"] = new LuaHostFunction("min", c =>
        {
            var m = c.Number(0);
            for (var i = 1; i < c.Count; i++) m = Math.Min(m, c.Number(i));
            c.Return(m);
        });
        math["randomseed"] = new LuaHostFunction("randomseed", c => _random = new Random((int)(long)c.Number(0)));
        math["random"] = new LuaHostFunction("random", c =>
        {
            if (c.Count == 0) c.Return(_random.NextDouble());
            else if (c.Count == 1) c.Return(_random.Next(1, c.Int(0) + 1));
            else c.Return(_random.Next(c.Int(0), c.Int(1) + 1));
        });

        var table = new LuaTable();
        Globals["table"] = table;
        table["insert"] = new LuaHostFunction("insert", c =>
        {
            var t = c.Table(0);
            if (c.Count >= 3) t.Insert(c.Int(1), c[2]);
            else t[t.Length + 1] = c[1];
        });
        table["remove"] = new LuaHostFunction("remove", c =>
        {
            var t = c.Table(0);
            c.Return(t.RemoveAt(c.Count >= 2 ? c.Int(1) : t.Length));
        });
        table["concat"] = new LuaHostFunction("concat", c =>
        {
            var t = c.Table(0);
            var sep = c[1].IsNil ? "" : c.String(1);
            var parts = new string[t.Length];
            for (var i = 0; i < parts.Length; i++) parts[i] = t[i + 1].ToString();
            c.Return(string.Join(sep, parts));
        });

        var os = new LuaTable();
        Globals["os"] = os;
        os["time"] = new LuaHostFunction("time", c => c.Return(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        os["clock"] = new LuaHostFunction("clock", c => c.Return(Environment.TickCount64 / 1000.0));
    }

    /// <summary>Lua string index (1-based, negative from the end) clamped like string.sub.</summary>
    private static int byteIndex(double index, int length)
    {
        var i = (int)index;
        return i < 0 ? Math.Max(length + i + 1, 0) : i;
    }

    private static bool tryParseBase(string s, int radix, out double value)
    {
        try { value = Convert.ToInt64(s.Trim(), radix); return true; }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException) { value = 0; return false; }
    }

    /// <summary>string.format: %d %i %u %x %X %o %c %e %f %g %s %q-less subset with flags/width/precision.</summary>
    private static string format(LuaCall c)
    {
        var fmt = c.String(0);
        var sb = new StringBuilder();
        var arg = 1;
        for (var i = 0; i < fmt.Length; i++)
        {
            if (fmt[i] != '%') { sb.Append(fmt[i]); continue; }
            if (++i < fmt.Length && fmt[i] == '%') { sb.Append('%'); continue; }
            var specStart = i;
            while (i < fmt.Length && "-+ #0".Contains(fmt[i])) i++;
            while (i < fmt.Length && char.IsAsciiDigit(fmt[i])) i++;
            if (i < fmt.Length && fmt[i] == '.') { i++; while (i < fmt.Length && char.IsAsciiDigit(fmt[i])) i++; }
            if (i >= fmt.Length) throw new LuaException("invalid format string to 'format'");
            var spec = fmt[specStart..i];
            var flags = spec.TakeWhile(ch => "-+ #0".Contains(ch)).ToArray();
            var rest = spec[flags.Length..];
            var dot = rest.IndexOf('.');
            var width = dot == 0 ? 0 : int.Parse(dot < 0 ? (rest.Length == 0 ? "0" : rest) : rest[..dot], CultureInfo.InvariantCulture);
            int? precision = dot < 0 ? null : rest.Length == dot + 1 ? 0 : int.Parse(rest[(dot + 1)..], CultureInfo.InvariantCulture);
            var left = flags.Contains('-');
            var zero = flags.Contains('0') && !left;
            var body = fmt[i] switch
            {
                'd' or 'i' => withSign((long)c.Number(arg++), flags, precision),
                'u' => ((ulong)(long)c.Number(arg++)).ToString(CultureInfo.InvariantCulture),
                'x' => ((long)c.Number(arg++)).ToString("x", CultureInfo.InvariantCulture),
                'X' => ((long)c.Number(arg++)).ToString("X", CultureInfo.InvariantCulture),
                'o' => Convert.ToString((long)c.Number(arg++), 8),
                'c' => ((char)c.Int(arg++)).ToString(),
                'f' or 'F' => c.Number(arg++).ToString("F" + (precision ?? 6), CultureInfo.InvariantCulture),
                'e' or 'E' => cExponent(c.Number(arg++).ToString((fmt[i] == 'e' ? "e" : "E") + (precision ?? 6), CultureInfo.InvariantCulture)),
                'g' or 'G' => LuaValue.NumberToString(c.Number(arg++)),
                's' => c[arg++].ToString() is var s && precision is { } p && s.Length > p ? s[..p] : s,
                var other => throw new LuaException($"invalid option '%{other}' to 'format'"),
            };
            if (body.Length < width)
            {
                if (left) body = body.PadRight(width);
                else if (zero && fmt[i] is not ('s' or 'c'))
                {
                    var sign = body.Length > 0 && body[0] is '-' or '+' ? body[..1] : "";
                    body = sign + body[sign.Length..].PadLeft(width - sign.Length, '0');
                }
                else body = body.PadLeft(width);
            }
            sb.Append(body);
        }
        return sb.ToString();
    }

    private static string withSign(long value, char[] flags, int? precision)
    {
        var digits = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
        if (precision is { } p) digits = digits.PadLeft(p, '0');
        return value < 0 ? "-" + digits : flags.Contains('+') ? "+" + digits : flags.Contains(' ') ? " " + digits : digits;
    }

    /// <summary>.NET writes e+006; C writes e+06.</summary>
    private static string cExponent(string s)
    {
        var e = s.IndexOfAny(['e', 'E']);
        if (e < 0) return s;
        var exp = int.Parse(s.AsSpan(e + 1), CultureInfo.InvariantCulture);
        return $"{s[..(e + 1)]}{(exp < 0 ? '-' : '+')}{Math.Abs(exp):00}";
    }
}
