using System.Text.Json;
using Waddamburo.Game.Gameplay;

namespace Waddamburo.App.Online;

// The two players' live cursors: the chooser's Song Select cursor for the other's lobby, and each one's course select
// cursor and options on the song agreed on. Shown only: nothing of the round waits for them.
internal sealed partial class OnlineMatch
{
    /// <summary>What the picker's Song Select cursor is on, as the other player's lobby shows it (live).</summary>
    internal sealed record Browse(string Kind, string Title, string? Subtitle, string? Levels, string? Path);

    // The cursor goes to the other player once it has rested this long (not while it scrolls).
    private static readonly TimeSpan PreviewSettle = TimeSpan.FromMilliseconds(250);
    private Browse? _previewSent, _previewDue;
    private long _previewDueSince;
    private (object? Rows, int Cursor) _browsed = (null, -1);

    /// <summary>The other player's Song Select cursor while they pick; null when they aren't browsing.</summary>
    public Browse? TheirBrowse { get; private set; }

    /// <summary>
    /// This player's Song Select cursor, each tick while it shows (null off Song Select): goes to the other player once it
    /// has settled for <see cref="PreviewSettle"/>.
    /// </summary>
    public void Browsing(Waddamburo.Game.Library.LibraryRows? rows)
    {
        // The same cursor as last tick: nothing to work out again.
        if (rows is not null && _browsed == (rows, rows.Cursor) && _previewDue is not null && MyTurn && _round.Mine is null)
            return;
        _browsed = (rows, rows?.Cursor ?? -1);
        Browse? now = null;
        if (rows?.Selected is { } node && connected() is not null && MyTurn && _round.Mine is null)
            now = new Browse(node.Kind switch
            {
                Waddamburo.Game.Library.LibraryNodeKind.Song => "song",
                Waddamburo.Game.Library.LibraryNodeKind.Course => "course",
                _ => "folder",
            }, clip(node.Title)!, clip(node.Subtitle ?? node.Artist), node.Levels is { } levels ? Waddamburo.Game.Library.LibraryRows.Levels(levels) : null,
                clip(rows.Path(rows.Cursor)));
        due(now);
    }

    private void due(Browse? now)
    {
        if (now == _previewDue)
            return;
        _previewDue = now;
        _previewDueSince = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    private static string? clip(string? text) => text is { Length: > 200 } ? text[..200] : text;

    private void sendPreview(OnlineSession session)
    {
        if (_previewDue == _previewSent || System.Diagnostics.Stopwatch.GetElapsedTime(_previewDueSince) < PreviewSettle)
            return;
        var browse = _previewSent = _previewDue;
        // A room message is at most 1 kB and Japanese text escapes to 6 bytes a character: the optional fields go
        // first, then the title is cut, so a long name never throws into the tick.
        Browse?[] tries = browse is null ? [null]
            : [browse, browse with { Path = null }, browse with { Path = null, Subtitle = null },
                browse with { Path = null, Subtitle = null, Title = browse.Title.Length > 40 ? browse.Title[..40] : browse.Title }];
        foreach (var attempt in tries)
        {
            try
            {
                session.Messages.Send(writer => writePreview(writer, attempt));
                return;
            }
            catch (ArgumentException)
            {
            }
        }
    }

    private static void writePreview(Utf8JsonWriter writer, Browse? browse)
    {
        writer.WriteString("kind", "preview");
        if (browse is null)
            return;
        writer.WriteString("node", browse.Kind);
        writer.WriteString("title", browse.Title);
        if (browse.Subtitle is { } subtitle) writer.WriteString("subtitle", subtitle);
        if (browse.Levels is { } levels) writer.WriteString("levels", levels);
        if (browse.Path is { } path) writer.WriteString("path", path);
    }

    // Their cursor: text only, each field capped (they could send anything).
    private static Browse? browse(JsonElement message)
    {
        string? field(string name) => message.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? clip(value.GetString()) : null;
        var kind = field("node") is "song" or "course" ? field("node")! : "folder";
        return field("title") is { } title ? new Browse(kind, title, field("subtitle"), field("levels"), field("path")) : null;
    }

    /// <summary>A player's course select cursor (its board, an osu! set's page, decided) and options, live.</summary>
    internal readonly record struct Hover(int Board, int Page, bool Decided, int Options);

    private (int Board, int Page, bool Decided, int Side)? _hovering;
    private Hover? _hoverSent;

    /// <summary>The other player's course select cursor and options while they choose (null off it).</summary>
    public Hover? TheirHover { get; private set; }

    /// <summary>This player's course select cursor (Song Select's select.hover), or null off the course select.</summary>
    public void Hovering(int board, int page, bool decided, int side) => _hovering = (board, page, decided, side);

    public void NotHovering()
    {
        _hovering = null;
        withdraw();
    }

    // Their options change under a cursor that stays: what goes is worked out each tick.
    private void sendHover(OnlineSession session)
    {
        Hover? now = _hovering is { } at ? new Hover(at.Board, at.Page, at.Decided, TaikoGuest.Options[at.Side].Bits) : null;
        if (now == _hoverSent)
            return;
        _hoverSent = now;
        session.Messages.Send(writer =>
        {
            writer.WriteString("kind", "hover");
            if (now is not { } hover)
                return;
            writer.WriteNumber("board", hover.Board);
            writer.WriteNumber("page", hover.Page);
            writer.WriteBoolean("decided", hover.Decided);
            writer.WriteNumber("options", hover.Options);
        });
    }

    // Their cursor: small numbers only (they could send anything); no board means off the course select.
    private static Hover? hover(JsonElement message)
    {
        int? number(string name, int max) => message.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var n) && n >= 0 && n <= max ? n : null;
        if (number("board", 16) is not { } board)
            return null;
        var options = message.TryGetProperty("options", out var bits) && bits.ValueKind == JsonValueKind.Number && bits.TryGetInt32(out var o) ? o : 0;
        return new Hover(board, number("page", 9999) ?? 0,
            message.TryGetProperty("decided", out var decided) && decided.ValueKind == JsonValueKind.True, options);
    }
}
