using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Flow;

/// <summary>
/// The state every movie is told (GameShell.Publish): built once a tick, always in the same order, and passed on to a
/// movie only where it changed since that movie was last told. Asking each of some thirty gameplay movies about eighty
/// values that stayed the same cost more than all their scripts.
/// </summary>
internal sealed class AppState
{
    private struct Entry
    {
        public string Name;
        public int Index, Drum;
        public LumenHostValue Value;
        public bool Always;
        public long Changed;
    }

    private readonly List<Entry> _entries = [];
    private int _next;
    private long _version;

    /// <summary>The state is built anew from its first value; what changes from here on is newer than what any movie was told.</summary>
    public void Begin() => (_next, _version) = (0, _version + 1);

    /// <summary>The place in the order reached so far (<see cref="Tell"/>'s limits).</summary>
    public int Count => _next;

    /// <param name="name">A state of the provider.</param>
    /// <param name="value">Its value now.</param>
    /// <param name="drum">The player's number, or 0.</param>
    /// <param name="always">Other code tells some movies this name too: told every tick, so the app's word stays the last one.</param>
    public void Set(string name, LumenHostValue value, int drum = 0, bool always = false) => set(name, -1, value, drum, always);

    /// <summary>One place of a list.</summary>
    public void SetItem(string name, int index, LumenHostValue value) => set(name, index, value, 0, false);

    private void set(string name, int index, LumenHostValue value, int drum, bool always)
    {
        if (_next == _entries.Count)
            _entries.Add(new Entry { Name = name, Index = index, Drum = drum, Value = value, Always = always, Changed = _version });
        else
        {
            var entries = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_entries);
            ref var entry = ref entries[_next];
            if (entry.Name != name || entry.Index != index || entry.Drum != drum)
                throw new InvalidOperationException($"The app's state is built in one order: '{name}' where '{entry.Name}' was.");
            if (entry.Value != value)
                (entry.Value, entry.Changed) = (value, _version);
        }
        _next++;
    }

    /// <summary>Tells <paramref name="movie"/> the values from <paramref name="first"/> to before <paramref name="end"/> that are news to it.</summary>
    public void Tell(LumenPlayer movie, int first, int end)
    {
        // By index: a listener may not change the state, but nothing here should hold a span over a script's run.
        for (var i = first; i < end; i++)
        {
            var entry = _entries[i];
            if (!entry.Always && entry.Changed <= movie.AppStateTold)
                continue;
            if (entry.Index >= 0) movie.PublishItem(entry.Name, entry.Index, entry.Value);
            else movie.Publish(entry.Name, entry.Value, entry.Drum);
        }
    }

    /// <summary><paramref name="movie"/> has been told everything up to now.</summary>
    public void Told(LumenPlayer movie) => movie.AppStateTold = _version;
}
