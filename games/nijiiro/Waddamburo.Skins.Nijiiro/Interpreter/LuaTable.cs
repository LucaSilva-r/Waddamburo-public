namespace Waddamburo.Skins.Nijiiro.Interpreter;

/// <summary>
/// Lua table: array part for keys 1..n, insertion-ordered hash part for the rest (so next() is
/// stateless and pairs() order is stable). No metatables: the Nijiiro scripts never use them.
/// </summary>
public sealed class LuaTable
{
    /// <summary>
    /// Host-only stand-in for an __index function: asked for keys the table does not have (scripts
    /// reading t.k). Raw access through the indexer never consults it.
    /// </summary>
    public Func<LuaTable, LuaValue, LuaValue>? MissingIndex { get; set; }

    /// <summary>Host-only stand-in for __call: lets scripts call this table (args include the table first).</summary>
    public LuaHostCallback? CallHook { get; set; }

    private readonly List<LuaValue> _array = [];
    private readonly Dictionary<LuaValue, int> _slots = [];
    private readonly List<LuaValue> _keys = [];
    // ponytail: a key set to nil keeps its slot (stable next() during traversal); tables with heavy key churn grow.
    private readonly List<LuaValue> _values = [];

    public LuaValue this[string key]
    {
        get => this[(LuaValue)key];
        set => this[(LuaValue)key] = value;
    }

    public LuaValue this[LuaValue key]
    {
        get
        {
            if (arrayIndex(key) is var i and >= 0 && i < _array.Count) return _array[i];
            return _slots.TryGetValue(key, out var slot) ? _values[slot] : LuaValue.Nil;
        }
        set
        {
            var i = arrayIndex(key);
            if (i >= 0 && i < _array.Count)
            {
                _array[i] = value;
                while (_array.Count > 0 && _array[^1].IsNil) _array.RemoveAt(_array.Count - 1);
                return;
            }
            if (i == _array.Count && !value.IsNil)
            {
                _array.Add(value);
                removeHash(key);
                // Keys n+2... already in the hash part move over.
                while (_slots.Count > 0 && _slots.TryGetValue(_array.Count + 1, out var next) && !_values[next].IsNil)
                {
                    _array.Add(_values[next]);
                    removeHash(_array.Count);
                }
                return;
            }
            if (key.IsNil) throw new LuaException("table index is nil");
            if (key.IsNumber && double.IsNaN(key.Number)) throw new LuaException("table index is NaN");
            if (_slots.TryGetValue(key, out var slot)) _values[slot] = value;
            else if (!value.IsNil)
            {
                _slots[key] = _keys.Count;
                _keys.Add(key);
                _values.Add(value);
            }
        }
    }

    /// <summary>The border #t.</summary>
    public int Length => _array.Count;

    /// <summary>next(t, key): false at the end.</summary>
    public bool Next(LuaValue key, out LuaValue nextKey, out LuaValue value)
    {
        int arrayStart, hashStart;
        if (key.IsNil) (arrayStart, hashStart) = (0, 0);
        else if (arrayIndex(key) is var i and >= 0 && i < _array.Count) (arrayStart, hashStart) = (i + 1, 0);
        else if (_slots.TryGetValue(key, out var slot)) (arrayStart, hashStart) = (_array.Count, slot + 1);
        else throw new LuaException("invalid key to 'next'");
        for (var a = arrayStart; a < _array.Count; a++)
            if (!_array[a].IsNil) { (nextKey, value) = (a + 1, _array[a]); return true; }
        for (var h = hashStart; h < _keys.Count; h++)
            if (!_values[h].IsNil) { (nextKey, value) = (_keys[h], _values[h]); return true; }
        (nextKey, value) = (LuaValue.Nil, LuaValue.Nil);
        return false;
    }

    /// <summary>table.insert(t, pos, v) on the array part.</summary>
    public void Insert(int position, LuaValue value)
    {
        if (position < 1 || position > _array.Count + 1) throw new LuaException("bad argument #2 to 'insert' (position out of bounds)");
        if (value.IsNil) return;
        _array.Insert(position - 1, value);
    }

    /// <summary>table.remove(t, pos).</summary>
    public LuaValue RemoveAt(int position)
    {
        if (_array.Count == 0) return LuaValue.Nil;
        if (position < 1 || position > _array.Count) return LuaValue.Nil;
        var value = _array[position - 1];
        _array.RemoveAt(position - 1);
        return value;
    }

    public LuaTable Clone()
    {
        var copy = new LuaTable();
        copy._array.AddRange(_array);
        foreach (var (k, slot) in _slots) copy._slots[k] = slot;
        copy._keys.AddRange(_keys);
        copy._values.AddRange(_values);
        return copy;
    }

    private static int arrayIndex(LuaValue key)
    {
        if (!key.IsNumber) return -1;
        var n = key.Number;
        return n >= 1 && n <= int.MaxValue && n == Math.Floor(n) ? (int)n - 1 : -1;
    }

    private void removeHash(LuaValue key)
    {
        if (_slots.TryGetValue(key, out var slot)) _values[slot] = LuaValue.Nil;
    }
}
