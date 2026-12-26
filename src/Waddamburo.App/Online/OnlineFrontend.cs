using Waddamburo.Catalog;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Online;

/// <summary>
/// How a frontend fits online play: the engine's own way is the lobby screen (<see cref="OnlineFlow"/> over
/// <see cref="OnlineLobby"/> and <see cref="OnlineMatch"/>), where the waiting player also picks their course. A frontend
/// whose own Song Select does it adapts here (<see cref="SongSelectOnlineFrontend"/>); the flows never ask which frontend runs.
/// </summary>
internal class OnlineFrontend(GameShell shell)
{
    protected GameShell Shell { get; } = shell;

    /// <summary>The chooser's song arrived and this player has it: the lobby shows it (OnlineMatch.TheirSong) for their course.</summary>
    public virtual void TheirSongArrived(SongKey song)
    {
    }

    /// <summary>Song Select's way out while in a room: back to the lobby. Null when it goes, else why not.</summary>
    public virtual string? LeaveSongSelect()
    {
        ToLobby();
        return null;
    }

    /// <summary>The lobby again (the room stays), without asking.</summary>
    protected void ToLobby() => Shell.Reload.Start(static () => { }, FlowScenes.Online, Shell.Screens.Fade);

    /// <summary>The pause menu's Leave room off a song: out of the room, Song Select lays itself out again.</summary>
    public virtual void LeaveRoom()
    {
        Shell.Room.Leave();
        Shell.SelectMemory.ShowOnlineSong(null);
    }

    /// <summary>Escape gives up the wait for the other player's course (the pick taken back).</summary>
    public virtual bool EscapeCancelsWait => true;

    /// <summary>The chooser's song is asked about and agreed on first, both players then choosing their courses on it.</summary>
    public virtual bool ProposesSong => false;

    /// <summary>
    /// The other player went: a player picking on Song Select goes back to the lobby, and so does one whose pick is made
    /// (waiting for theirs, or the song loading under the rainbow): there is nobody to play it with. A song under way ends.
    /// </summary>
    public virtual void Alone()
    {
        // Mid-song the song ends for this player too (AfterAbandon: back to the lobby).
        if (Shell.Active.Id == FlowScenes.Gameplay)
        {
            // The room may be gone already (the host left: OnlineLobby.watchRoom), the lobby comes back all the same.
            _alone = true;
            Shell.GameplayFlow.Abandon();
            _alone = false;
        }
        else if (Shell.Match.MyPick is not null || Shell.Match.InSong)
        {
            Shell.Match.Cancel();
            Shell.PlayRequests.CancelPending();
            ToLobby();
        }
        else if (Shell.Active.Id == FlowScenes.SongSelect && Shell.PlayRequests.Pending is null)
        {
            Shell.SelectMemory.ShowOnlineSong(null);
            ToLobby();
        }
    }

    /// <summary>Where a song left early goes: the lobby while in a room, else Song Select.</summary>
    public virtual SceneId AfterAbandon => _alone || Shell.Lobby.Session is not null ? FlowScenes.Online : FlowScenes.SongSelect;

    private bool _alone;

    /// <summary>
    /// Song Select's pick went to the other player, whose course is still to come: true when the wait is the lobby's (the
    /// screen goes there, the pick kept pending), false to wait under the rainbow.
    /// </summary>
    public virtual bool WaitsInLobby()
    {
        if (!Shell.Match.WaitingForTheirCourse)
            return false;
        if (!Shell.Reload.Busy && Shell.Active.Id == FlowScenes.SongSelect)
            Shell.Reload.Start(static () => { }, FlowScenes.Online, Shell.Screens.Fade);
        return true;
    }

    /// <summary>The chooser took their pick back: the lobby's course page goes by itself (OnlineMatch.TheirSong). True
    /// when this moves to another screen (then nothing else may start a reload).</summary>
    public virtual bool TheirPickTakenBack() => false;

    private LobbyTyping? _typing;

    /// <summary>The overlay that takes the keyboard for online play: on the lobby screen only its prompt (the movie draws it).</summary>
    public virtual IInputOverlay Overlay => _typing ??= new LobbyTyping(Shell.Lobby, Shell);

    // The lobby's prompt takes the keyboard while it's up; the skin's movie draws it (lobby.field).
    private sealed class LobbyTyping(OnlineLobby lobby, GameShell shell) : IInputOverlay
    {
        // Only on the lobby: a prompt left up off it (one opened by a late answer) took every key and drum from the
        // next screen, the mouse still working.
        public bool IsOpen => lobby.Typing && shell.Active.Id == FlowScenes.Online;

        public bool Tick(SdlKeyboardSnapshot keys, bool escape)
        {
            if (!IsOpen)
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
/// Green's and Nijiiro's frontends: the lobby screen, entered from the entry's Online board, and the song agreed on in
/// Song Select itself: the chooser's decided course stays on screen while the other player is dropped into the course select
/// of that song (the chooser's cursor and options shown as the second drum's); when both have decided, the rainbow. Back
/// out of Song Select leaves the room, once confirmed. Its <see cref="RoomOverlay"/> shows the partner's Don-chan and name
/// board on the game's screens.
/// </summary>
internal sealed class SongSelectOnlineFrontend(GameShell shell) : OnlineFrontend(shell)
{
    public override IInputOverlay Overlay => Shell.Room;

    // The chooser's song: straight into its course select (a one-song list that decides itself, select.forced).
    // ponytail: a reload already under way (rare: a fade from the results) drops it; the lobby still shows the song.
    public override void TheirSongArrived(SongKey song)
    {
        Shell.SelectMemory.ShowOnlineSong(song);
        if (!Shell.Reload.Busy)
            Shell.Reload.Start(static () => { }, FlowScenes.SongSelect, Shell.Screens.Fade);
    }

    // The chooser waits where they decided: Song Select stays still (the drum's back trill opens the pause menu).
    public override bool WaitsInLobby() => Shell.Match.WaitingForTheirCourse;

    public override bool EscapeCancelsWait => false;

    public override bool ProposesSong => true;

    public override string? LeaveSongSelect()
    {
        Shell.Modal.Open(T("online.leave_title"), T("online.leave_confirm"),
            (T("online.leave"), LeaveRoom), (T("menu.cancel"), static () => { }));
        return null;
    }

    // Out of the room, to the lobby's first page (a pick waiting in Song Select goes with it).
    public override void LeaveRoom()
    {
        Shell.Room.Leave();
        Shell.PlayRequests.CancelPending();
        Shell.SelectMemory.ShowOnlineSong(null);
        ToLobby();
    }

    // The chooser took the pick back: off its course select.
    public override bool TheirPickTakenBack()
    {
        if (Shell.Active.Id != FlowScenes.SongSelect)
            return false;
        ToLobby();
        return true;
    }
}
