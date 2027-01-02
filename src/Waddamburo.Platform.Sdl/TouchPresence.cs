namespace Waddamburo.Platform.Sdl;

/// <summary>Whether the touch controls show: after a touch, until keys or a controller play.</summary>
/// <param name="shown">They show before any touch (a phone).</param>
public sealed class TouchPresence(bool shown)
{
    /// <summary>How long after the last touch they stay with <see cref="OnlyTouched"/> (nanoseconds).</summary>
    public const ulong Lasts = 10_000_000_000;

    private bool _shown = shown;
    private ulong? _touchedAt;

    /// <summary>A cabinet: nothing shows before the first touch, and it goes again <see cref="Lasts"/> after the last one.</summary>
    public bool OnlyTouched { get; set; }

    /// <summary>They don't time out now (a song is played, a menu is open).</summary>
    public bool Holds { get; set; }

    /// <summary>Whether they show at this time (SDL nanoseconds).</summary>
    public bool Shown(ulong now) => OnlyTouched ? _touchedAt is { } at && (Holds || now < at + Lasts) : _shown;

    /// <summary>A finger went down or came up.</summary>
    public void Touch(ulong now) => (_shown, _touchedAt) = (true, now);

    /// <summary>Keys or a controller play: the controls get out of the way.</summary>
    public void Dismiss() => (_shown, _touchedAt) = (false, null);
}
