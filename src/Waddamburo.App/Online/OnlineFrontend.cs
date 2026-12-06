using Waddamburo.Catalog;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Scenes;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Online;

/// <summary>
/// How a frontend fits online play: the engine's own way is the lobby screen (<see cref="OnlineFlow"/> over
/// <see cref="OnlineLobby"/> and <see cref="OnlineMatch"/>), where the waiting player also picks their course. A frontend
/// whose movies can't do that adapts here (<see cref="GreenOnlineFrontend"/>); the flows never ask which frontend runs.
/// </summary>
internal class OnlineFrontend(GameShell shell)
{
    protected GameShell Shell { get; } = shell;

    /// <summary>The lobby is a screen of its own, opened from the entry (session.start "online").</summary>
    public virtual bool LobbyScreen => true;

    /// <summary>The chooser's song arrived and this player has it: the lobby shows it (OnlineMatch.TheirSong) for their course.</summary>
    public virtual void TheirSongArrived(SongKey song)
    {
    }

    /// <summary>Song Select's way out while in a room: back to the lobby. Null when it goes, else why not.</summary>
    public virtual string? LeaveSongSelect()
    {
        Shell.Reload.Start(static () => { }, FlowScenes.Online, Shell.Screens.Fade);
        return null;
    }

    /// <summary>
    /// The other player went: a player picking on Song Select goes back to the lobby. A pick already made plays alone
    /// (the rainbow is up; OnlineMatch.Together), and a song under way goes on.
    /// </summary>
    public virtual void Alone()
    {
        if (Shell.Active.Id == FlowScenes.SongSelect && Shell.PlayRequests.Pending is null)
            LeaveSongSelect();
    }

    private LobbyTyping? _typing;

    /// <summary>The overlay that takes the keyboard for online play: on the lobby screen only its prompt (the movie draws it).</summary>
    public virtual IInputOverlay Overlay => _typing ??= new LobbyTyping(Shell.Lobby);

    // The lobby's prompt takes the keyboard while it's up; the skin's movie draws it (lobby.field).
    private sealed class LobbyTyping(OnlineLobby lobby) : IInputOverlay
    {
        public bool IsOpen => lobby.Typing;

        public bool Tick(SdlKeyboardSnapshot keys, bool escape)
        {
            if (!lobby.Typing)
                return false;
            lobby.Type(keys, escape);
            return true;
        }

        public IEnumerable<RenderQuad> Quads() => [];

        // The skin's modal is on screen: its OK and Cancel take clicks and touches.
        public bool TakesPointer => false;
    }
}

/// <summary>
/// Green's frontend: the game's Song Select has the Online spine with <see cref="RoomOverlay"/> over it, and the chooser's
/// song opens on Song Select, listed alone, for the course (the game's movies can't be told otherwise).
/// ponytail: goes once Green has lobby movies of its own (they would read the same names as ours).
/// </summary>
internal sealed class GreenOnlineFrontend(GameShell shell) : OnlineFrontend(shell)
{
    public override bool LobbyScreen => false;

    public override void TheirSongArrived(SongKey song)
    {
        // Song Select shows only that song, to pick a course on; the lobby makes way.
        Shell.Room.ClosePanel();
        Shell.Reload.Start(() => Shell.SelectMemory.ShowOnlineSong(song));
    }

    public override string? LeaveSongSelect() => "leave the online room first";

    // Song Select lays itself out again without the partner (RoomOverlay).
    public override void Alone()
    {
    }

    /// <summary>The lobby over Song Select, its Online spine and the room's banner.</summary>
    public override IInputOverlay Overlay => Shell.Room;
}
