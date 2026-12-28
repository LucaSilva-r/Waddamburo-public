using Tmds.DBus.Protocol;
using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Audio;

/// <summary>
/// The main menu's music player as a Linux desktop media player (MPRIS on the session bus): the desktop takes the
/// keyboard's media keys for itself and hands them to the players it knows, and shows the song in its media controls.
/// </summary>
/// <remarks>ponytail: Linux only; Windows hands media keys to the focused window (SDL's MediaKey), SMTC if that falls short.</remarks>
internal sealed class MprisPlayer : IMethodHandler, IDisposable
{
    private const string ObjectPath = "/org/mpris/MediaPlayer2";
    private const string RootInterface = "org.mpris.MediaPlayer2";
    private const string PlayerInterface = "org.mpris.MediaPlayer2.Player";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

    private readonly MenuJukebox _jukebox;
    private readonly Func<string?> _title;
    private Connection? _connection;
    private Timer? _poll;
    private (string Status, string? Title, string? Artist) _told;

    internal MprisPlayer(MenuJukebox jukebox, Func<string?> title, Connection? connection = null) =>
        (_jukebox, _title, _connection) = (jukebox, title, connection);

    /// <summary>Registers on the session bus in the background (null off Linux); a failure is printed, the game goes on.</summary>
    public static MprisPlayer? Start(MenuJukebox jukebox, Func<string?> title)
    {
        if (!OperatingSystem.IsLinux() || Address.Session is null)
            return null;
        var player = new MprisPlayer(jukebox, title);
        _ = Task.Run(player.connect);
        return player;
    }

    private async Task connect()
    {
        try
        {
            var connection = new Connection(Address.Session!);
            await connection.ConnectAsync().ConfigureAwait(false);
            connection.AddMethodHandler(this);
            await connection.CallMethodAsync(requestName(connection)).ConfigureAwait(false);
            _connection = connection;
            _told = state();
            // The song and pause change from the game: told to the desktop as they change.
            _poll = new Timer(_ => Poll(), null, TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250));
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Media keys: no desktop media player (MPRIS): {error.Message}");
        }
    }

    private static MessageBuffer requestName(Connection connection)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "RequestName", "su", MessageFlags.None);
        // One per process: a second Waddamburo gets its own name.
        writer.WriteString($"org.mpris.MediaPlayer2.waddamburo.instance{Environment.ProcessId}");
        writer.WriteUInt32(4); // DBUS_NAME_FLAG_DO_NOT_QUEUE
        return writer.CreateMessage();
    }

    private (string Status, string? Title, string? Artist) state() =>
        (!_jukebox.Active || _jukebox.Song is null ? "Stopped" : _jukebox.Paused ? "Paused" : "Playing",
            _jukebox.Active ? _title() : null, _jukebox.Active ? _jukebox.Song?.Descriptor.Artist : null);

    // The bus may go away at any time (the session ending, the game closing between two polls); thrown on the timer's
    // thread, that would end the game.
    internal void Poll()
    {
        try
        {
            tell();
        }
        catch (Exception error)
        {
            _poll?.Dispose();
            Console.Error.WriteLine($"Media keys: the desktop media player (MPRIS) stopped: {error.Message}");
        }
    }

    private void tell()
    {
        var now = state();
        if (now == _told || _connection is not { } connection)
            return;
        _told = now;
        using var writer = connection.GetMessageWriter();
        writer.WriteSignalHeader(null, ObjectPath, PropertiesInterface, "PropertiesChanged", "sa{sv}as");
        writer.WriteString(PlayerInterface);
        writer.WriteDictionary(new Dictionary<string, VariantValue>
        {
            ["PlaybackStatus"] = now.Status,
            ["Metadata"] = metadata(now).AsVariantValue(),
        });
        writer.WriteArray(Array.Empty<string>());
        connection.TrySendMessage(writer.CreateMessage());
    }

    private static Dict<string, VariantValue> metadata((string Status, string? Title, string? Artist) now)
    {
        var data = new Dict<string, VariantValue> { ["mpris:trackid"] = new ObjectPath("/org/waddamburo/track") };
        if (now.Title is { } title)
            data["xesam:title"] = title;
        if (now.Artist is { } artist)
            data["xesam:artist"] = VariantValue.Array(new[] { artist });
        return data;
    }

    private Dictionary<string, VariantValue> properties(string face) => face == RootInterface
        ? new()
        {
            ["Identity"] = "Waddamburo",
            ["CanQuit"] = false,
            ["CanRaise"] = false,
            ["HasTrackList"] = false,
            ["SupportedUriSchemes"] = VariantValue.Array(Array.Empty<string>()),
            ["SupportedMimeTypes"] = VariantValue.Array(Array.Empty<string>()),
        }
        : face == PlayerInterface
            ? new()
            {
                ["PlaybackStatus"] = state().Status,
                ["Metadata"] = metadata(state()).AsVariantValue(),
                ["Rate"] = 1.0,
                ["MinimumRate"] = 1.0,
                ["MaximumRate"] = 1.0,
                ["Volume"] = 1.0,
                ["Position"] = 0L,
                ["CanGoNext"] = true, // read once by the desktop: always on (presses outside the menu do nothing)
                ["CanGoPrevious"] = true, // read once by the desktop: always on (presses outside the menu do nothing)
                ["CanPlay"] = true, // read once by the desktop: always on (presses outside the menu do nothing)
                ["CanPause"] = true, // read once by the desktop: always on (presses outside the menu do nothing)
                ["CanSeek"] = false,
                ["CanControl"] = true,
            }
            : [];

    public string Path => ObjectPath;

    public bool RunMethodHandlerSynchronously(Message message) => true;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var request = context.Request;
        var face = request.InterfaceAsString;
        var member = request.MemberAsString;
        if (face == PlayerInterface)
        {
            SdlMediaKey? key = member switch
            {
                "PlayPause" => SdlMediaKey.PlayPause,
                "Play" when _jukebox.Paused || _jukebox.Song is null => SdlMediaKey.PlayPause,
                "Pause" or "Stop" when !_jukebox.Paused && _jukebox.Song is not null => SdlMediaKey.PlayPause,
                "Next" => SdlMediaKey.Next,
                "Previous" => SdlMediaKey.Previous,
                _ => null,
            };
            if (key is { } pressed)
                _jukebox.Press(pressed);
            replyEmpty(context);
        }
        else if (face == RootInterface)
            replyEmpty(context); // Raise, Quit: not offered (CanRaise, CanQuit false)
        else if (face == PropertiesInterface && member is "Get" or "GetAll")
        {
            var reader = request.GetBodyReader();
            var asked = reader.ReadString();
            var all = properties(asked);
            if (member == "GetAll")
            {
                using var writer = context.CreateReplyWriter("a{sv}");
                writer.WriteDictionary(all);
                context.Reply(writer.CreateMessage());
            }
            else if (all.TryGetValue(reader.ReadString(), out var value))
            {
                using var writer = context.CreateReplyWriter("v");
                writer.WriteVariant(value);
                context.Reply(writer.CreateMessage());
            }
            else
                context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "No such property.");
        }
        else if (face == PropertiesInterface && member == "Set")
            replyEmpty(context); // Volume and Rate stay as they are
        else
            context.ReplyError("org.freedesktop.DBus.Error.UnknownMethod", $"{face}.{member} is not known.");
        return default;
    }

    private static void replyEmpty(MethodContext context)
    {
        if (context.NoReplyExpected)
            return;
        using var writer = context.CreateReplyWriter(null);
        context.Reply(writer.CreateMessage());
    }

    public void Dispose()
    {
        _poll?.Dispose();
        _connection?.Dispose();
    }
}
