namespace Waddamburo.Lumen.Runtime;

/// <summary>
/// The register file and operand stack of one AVM1 execution, reused: every frame action and enter-frame handler
/// used to allocate a fresh 256-entry register array and stack, most of a song select tick's garbage. Registers and
/// the stack live only for their execution (AVM1 closures capture scopes, not registers), so a nested call rents its
/// own and each goes back when its execution ends.
/// </summary>
internal static class Avm1ScratchPool
{
    // One pool per register count (each script's register file is sized to what it references).
    [ThreadStatic] private static Stack<Avm1Value[]>?[]? s_registers; // by count: a register file holds at most 256
    [ThreadStatic] private static Stack<Avm1Stack>? s_stacks;

    public static RegisterLease RentRegisters(int count)
    {
        // Cleared when it came back, and a cleared value is undefined.
        var registers = pool(count).TryPop(out var reused) ? reused : new Avm1Value[count];
        return new RegisterLease(registers);
    }

    private static Stack<Avm1Value[]> pool(int count)
    {
        var pools = s_registers ??= new Stack<Avm1Value[]>?[257];
        return pools[count] ??= new();
    }

    // Call arguments. A popped call's array is rented here; it comes back only when the callee said it copied what it
    // needed and kept nothing (MarkConsumed: host calls, Math's included, about 140 a song select tick). Any other callee
    // (a script function, an array literal, a builtin that may store it) keeps the array, as if it were new.
    [ThreadStatic] private static Dictionary<int, Stack<Avm1Value[]>>? s_arguments;
    [ThreadStatic] private static Avm1Value[]? s_consumed;

    public static Avm1Value[] RentArguments(int count)
    {
        var pools = s_arguments ??= [];
        if (!pools.TryGetValue(count, out var pool))
            pools[count] = pool = new();
        return pool.TryPop(out var reused) ? reused : new Avm1Value[count];
    }

    /// <summary>The callee is done with these arguments and kept no reference to the list.</summary>
    public static void MarkConsumed(IReadOnlyList<Avm1Value> arguments)
    {
        if (arguments is Avm1Value[] { Length: > 0 } array)
            s_consumed = array;
    }

    /// <summary>After the call: the popped array back to the pool when its callee marked it consumed.</summary>
    public static void ReleaseArguments(IReadOnlyList<Avm1Value> arguments)
    {
        if (arguments is not Avm1Value[] array || !ReferenceEquals(array, s_consumed))
            return;
        s_consumed = null;
        Array.Clear(array); // keep nothing alive from the finished call
        s_arguments![array.Length].Push(array);
    }

    public static StackLease RentStack() => new((s_stacks ??= new()).TryPop(out var reused) ? reused : new Avm1Stack());

    public readonly struct RegisterLease(Avm1Value[] registers) : IDisposable
    {
        public Avm1Value[] Registers { get; } = registers;

        public void Dispose()
        {
            Array.Clear(Registers); // keep nothing alive from the finished call
            pool(Registers.Length).Push(Registers);
        }
    }

    public readonly struct StackLease(Avm1Stack stack) : IDisposable
    {
        public Avm1Stack Stack { get; } = stack;

        public void Dispose()
        {
            Stack.Clear();
            (s_stacks ??= new()).Push(Stack);
        }
    }
}

/// <summary>
/// The operand stack: an array and a count. A pop only moves the count (no slot cleared: each clear of a value holding a
/// reference is a GC write barrier, tens of nanoseconds on the Switch); the lease clears the used part once at the end.
/// </summary>
internal sealed class Avm1Stack
{
    private Avm1Value[] _items = new Avm1Value[32];
    private int _high; // the highest count reached since the last clear: what Clear has to wipe

    public int Count;

    public Avm1Value this[int index]
    {
        get => _items[index];
        set => _items[index] = value;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void Add(Avm1Value value)
    {
        if (Count == _items.Length)
            Array.Resize(ref _items, _items.Length * 2);
        _items[Count++] = value;
        if (Count > _high)
            _high = Count;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Avm1Value Pop() => _items[--Count];

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Avm1Value Peek() => _items[Count - 1];

    public void Clear()
    {
        Array.Clear(_items, 0, _high);
        Count = _high = 0;
    }
}
