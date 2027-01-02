namespace Waddamburo.Platform.Sdl;

/// <summary>A finger pulled down from the top of the window: the menu (Escape), on every screen. Places are window fractions.</summary>
public sealed class TopSwipe
{
    /// <summary>It starts in this much of the window's top (more than the phone's own edge gesture takes), and goes this far down.</summary>
    public const float Start = .1f, Travel = .3f;

    /// <summary>Within this time (nanoseconds): a slower pull is a drag of what is there.</summary>
    public const ulong Within = 700_000_000;

    private readonly Dictionary<ulong, (float X, float Y, ulong At)> _fingers = [];

    public void Down(ulong finger, float x, float y, ulong now)
    {
        if (y <= Start)
            _fingers[finger] = (x, y, now);
    }

    /// <summary>The finger moved; true once, when the swipe is complete. <paramref name="aspect"/>: the window's width over its height.</summary>
    public bool Move(ulong finger, float x, float y, ulong now, float aspect)
    {
        if (!_fingers.TryGetValue(finger, out var from))
            return false;
        if (now > from.At + Within)
            _fingers.Remove(finger);
        else if (y - from.Y >= Travel)
            return _fingers.Remove(finger) && Math.Abs(x - from.X) * aspect < y - from.Y;
        return false;
    }

    public void Up(ulong finger) => _fingers.Remove(finger);

    public void Clear() => _fingers.Clear();
}
