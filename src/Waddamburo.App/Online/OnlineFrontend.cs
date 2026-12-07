using Waddamburo.Catalog;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Flow;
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
            LeaveSongSelect();
        }
        else if (Shell.Active.Id == FlowScenes.SongSelect && Shell.PlayRequests.Pending is null)
            LeaveSongSelect();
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

    /// <summary>The chooser took their pick back: the lobby's course page goes by itself (OnlineMatch.TheirSong).</summary>
    public virtual void TheirPickTakenBack()
    {
    }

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
/// Green's frontend: online play works as on Waddamburo's (the lobby screen, the host choosing on Song Select, the other
/// player's course in the lobby), entered from the entry's Online board (EntryOnlinePatch). Its <see cref="RoomOverlay"/>
/// shows the partner's Don-chan and name board on the game's screens.
/// </summary>
internal sealed class GreenOnlineFrontend(GameShell shell) : OnlineFrontend(shell)
{
    public override IInputOverlay Overlay => Shell.Room;
}
