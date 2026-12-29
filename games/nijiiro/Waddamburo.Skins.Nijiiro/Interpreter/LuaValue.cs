using System.Globalization;
using System.Runtime.CompilerServices;

namespace Waddamburo.Skins.Nijiiro.Interpreter;

#pragma warning disable CA1720 // String/Int mirror Lua's own type and argument names

public enum LuaType : byte { Nil, Boolean, Number, String, Table, Function }

/// <summary>A Lua 5.1 value. Strings are .NET strings (decoded from UTF-8 bytecode constants).</summary>
public readonly struct LuaValue : IEquatable<LuaValue>
{
    public static readonly LuaValue Nil;
    public static readonly LuaValue True = new(LuaType.Boolean, 1, null);
    public static readonly LuaValue False = new(LuaType.Boolean, 0, null);

    public LuaType Type { get; }
    private readonly double _number;
    private readonly object? _object;

    private LuaValue(LuaType type, double number, object? obj) => (Type, _number, _object) = (type, number, obj);

    public static implicit operator LuaValue(double n) => new(LuaType.Number, n, null);
    public static implicit operator LuaValue(bool b) => b ? True : False;
    public static implicit operator LuaValue(string? s) => s is null ? Nil : new(LuaType.String, 0, s);
    public static implicit operator LuaValue(LuaTable? t) => t is null ? Nil : new(LuaType.Table, 0, t);
    public static implicit operator LuaValue(LuaFunction? f) => f is null ? Nil : new(LuaType.Function, 0, f);

    public bool IsNil => Type == LuaType.Nil;
    public bool IsTruthy => Type > LuaType.Boolean || (Type == LuaType.Boolean && _number != 0);
    public bool IsNumber => Type == LuaType.Number;
    public double Number => _number;
    public string? String => _object as string;
    public LuaTable? Table => _object as LuaTable;
    public LuaFunction? Function => _object as LuaFunction;

    /// <summary>Number or numeric string (Lua arithmetic coercion).</summary>
    public bool TryNumber(out double n)
    {
        if (Type == LuaType.Number) { n = _number; return true; }
        if (_object is string s && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return true;
        if (_object is string h && h.Trim() is { } t && t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(t.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var l)) { n = l; return true; }
        n = 0;
        return false;
    }

    public string TypeName => Type switch
    {
        LuaType.Nil => "nil", LuaType.Boolean => "boolean", LuaType.Number => "number",
        LuaType.String => "string", LuaType.Table => "table", _ => "function",
    };

    public bool Equals(LuaValue other) => Type == other.Type && Type switch
    {
        LuaType.Nil => true,
        LuaType.Boolean or LuaType.Number => _number == other._number,
        LuaType.String => string.Equals((string)_object!, (string)other._object!, StringComparison.Ordinal),
        _ => ReferenceEquals(_object, other._object),
    };

    public static bool operator ==(LuaValue x, LuaValue y) => x.Equals(y);
    public static bool operator !=(LuaValue x, LuaValue y) => !x.Equals(y);
    public override bool Equals(object? obj) => obj is LuaValue v && Equals(v);
    public override int GetHashCode() => Type switch
    {
        LuaType.Nil => 0,
        LuaType.Boolean or LuaType.Number => _number.GetHashCode(),
        LuaType.String => StringComparer.Ordinal.GetHashCode((string)_object!),
        _ => RuntimeHelpers.GetHashCode(_object!),
    };

    public override string ToString() => Type switch
    {
        LuaType.Nil => "nil",
        LuaType.Boolean => _number != 0 ? "true" : "false",
        LuaType.Number => NumberToString(_number),
        LuaType.String => (string)_object!,
        LuaType.Table => $"table: 0x{RuntimeHelpers.GetHashCode(_object!):x8}",
        _ => $"function: 0x{RuntimeHelpers.GetHashCode(_object!):x8}",
    };

    /// <summary>Lua's "%.14g".</summary>
    public static string NumberToString(double n)
    {
        if (n == Math.Floor(n) && Math.Abs(n) < 1e15) return ((long)n).ToString(CultureInfo.InvariantCulture);
        if (double.IsNaN(n)) return "nan";
        if (double.IsInfinity(n)) return n > 0 ? "inf" : "-inf";
        var s = n.ToString("G14", CultureInfo.InvariantCulture);
        var e = s.IndexOf('E');
        if (e < 0) return s;
        // C prints at least two exponent digits with a sign: 1e+20, 1.5e-07.
        var exp = int.Parse(s.AsSpan(e + 1), CultureInfo.InvariantCulture);
        return $"{s[..e]}e{(exp < 0 ? '-' : '+')}{Math.Abs(exp):00}";
    }
}

public abstract class LuaFunction
{
    public abstract string Name { get; }
}

/// <summary>Host function: reads <see cref="LuaCall.Args"/>, pushes results with <see cref="LuaCall.Return"/>.</summary>
public delegate void LuaHostCallback(LuaCall call);

public sealed class LuaHostFunction(string name, LuaHostCallback callback) : LuaFunction
{
    public override string Name { get; } = name;
    public LuaHostCallback Callback { get; } = callback;
}

public readonly ref struct LuaCall
{
    private readonly List<LuaValue> _results;
    public LuaState State { get; }
    public ReadOnlySpan<LuaValue> Args { get; }
    public string FunctionName { get; }

    internal LuaCall(LuaState state, ReadOnlySpan<LuaValue> args, List<LuaValue> results, string name)
    {
        State = state;
        Args = args;
        _results = results;
        FunctionName = name;
    }

    public int Count => Args.Length;
    public LuaValue this[int index] => (uint)index < (uint)Args.Length ? Args[index] : LuaValue.Nil;
    public void Return(LuaValue value) => _results.Add(value);

    public double Number(int index) => this[index].TryNumber(out var n) ? n
        : throw new LuaException($"bad argument #{index + 1} to '{FunctionName}' (number expected, got {this[index].TypeName})");
    public int Int(int index) => (int)Number(index);
    public string String(int index) => this[index] switch
    {
        { Type: LuaType.String } v => v.String!,
        { Type: LuaType.Number } v => v.ToString(),
        var v => throw new LuaException($"bad argument #{index + 1} to '{FunctionName}' (string expected, got {v.TypeName})"),
    };
    public LuaTable Table(int index) => this[index].Table
        ?? throw new LuaException($"bad argument #{index + 1} to '{FunctionName}' (table expected, got {this[index].TypeName})");
    public double OptNumber(int index, double fallback) => this[index].IsNil ? fallback : Number(index);
}

public sealed class LuaException(string message) : Exception(message)
{
    /// <summary>Set once the innermost Lua frame added "chunk:line:".</summary>
    internal bool Located { get; set; }
}
