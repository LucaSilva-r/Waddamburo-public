using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Gameplay;

/// <summary>
/// The notes' faces follow the combo. Traced (session1, 18, 20, 26): the game sends every note on
/// screen to <c>level01</c> .. <c>level04</c> by the lane's combo, the next label once the combo passes
/// 50, 150 and 300 (combo 50 still sent level01, 51 level02), whatever Go-Go; a miss drops back to
/// level01. It re-sends the label every quarter beat. The face movies (onp_don and kin, read from the
/// assets): level01 a still closed mouth; level02 a 40-frame closed/open loop; level03 and level04
/// 20-frame loops (level04 with the fierce face), all switching on 10-frame steps. Beat-synced movies
/// run about 40 frames a beat, so a tier is shown here at its beat phase: level02 opens once a beat,
/// level03/04 twice.
/// </summary>
public static class TaikoNoteFaces
{
    /// <summary>The authored frames of one beat (a level02 loop).</summary>
    private const int FramesPerBeat = 40;

    public static string Label(int combo) =>
        combo > 300 ? "level04" : combo > 150 ? "level03" : combo > 50 ? "level02" : "level01";

    /// <summary>
    /// Long notes (rolls, balloons): jumps to the tier's label only when it changes; the movie then loops it,
    /// moved on by <see cref="LongNoteSteps"/> (seeking a roll every tick rebuilt its stretched tail: flicker).
    /// </summary>
    public static void ShowTier(LumenPlayer note, int combo)
    {
        ArgumentNullException.ThrowIfNull(note);
        var label = Label(combo);
        if (!note.Labels.ContainsKey(label))
            return;
        string? current = null;
        var at = -1;
        foreach (var (name, frame) in note.Labels)
            if (frame <= note.CurrentFrame && frame > at)
                (current, at) = (name, frame);
        if (current != label)
            note.TryGotoLabel("", label);
    }

    /// <summary>
    /// How many frames a long note's looping movie must play on to show its tier at <paramref name="beat"/>'s
    /// phase, like the other notes (none when the beat stands still, more when it runs fast).
    /// </summary>
    public static int LongNoteSteps(LumenPlayer note, int combo, double beat)
    {
        ArgumentNullException.ThrowIfNull(note);
        var label = Label(combo);
        if (label == "level01" || !note.Labels.TryGetValue(label, out var start))
            return 0;
        var end = labelEnd(note, start);
        return LoopSteps(start, end, note.CurrentFrame, beat);
    }

    // Where the label starting at start ends: the next label's frame, or the movie's end (a loop, every tick: no LINQ).
    private static int labelEnd(LumenPlayer note, int start)
    {
        var end = note.FrameCount;
        foreach (var (_, frame) in note.Labels)
            if (frame > start && frame < end)
                end = frame;
        return end;
    }

    /// <summary>
    /// Frames to play on from <paramref name="current"/> in the loop [<paramref name="start"/>, <paramref name="end"/>)
    /// to reach <paramref name="beat"/>'s phase (0 when outside the loop: not on that tier yet, or a frame ahead).
    /// </summary>
    public static int LoopSteps(int start, int end, int current, double beat)
    {
        var length = end - start;
        if (length <= 0 || current < start || current >= end)
            return 0;
        var target = (int)Math.Floor(((beat * FramesPerBeat % length) + length) % length);
        // Forward only, to the beat's phase: a movie a frame ahead waits instead of playing the loop round.
        var behind = ((target - (current - start)) % length + length) % length;
        return behind <= length / 2 ? behind : 0;
    }

    /// <summary>Puts a note movie on its tier's frame for <paramref name="beat"/> (beats since the chart's first timing point).</summary>
    public static void Show(LumenPlayer note, int combo, double beat)
    {
        ArgumentNullException.ThrowIfNull(note);
        var label = Label(combo);
        if (!note.Labels.TryGetValue(label, out var start) && !note.Labels.TryGetValue(label = "level01", out start))
            return;
        var frame = start;
        if (label != "level01")
        {
            var end = labelEnd(note, start);
            var length = end - start;
            frame += (int)Math.Floor(((beat * FramesPerBeat % length) + length) % length);
        }
        if (note.CurrentFrame != frame && (uint)frame < (uint)note.FrameCount)
            note.GotoFrame(frame, play: false);
    }
}
