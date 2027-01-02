using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.App.Presentation;
using Waddamburo.Game.Gameplay;

namespace Waddamburo.App.Flow;

// What the next frames draw, decided once a tick (never in the render pass): the touch controls and pointer modes,
// the cards being taken, the background work held back while a lane plays.
internal sealed partial class GameShell
{
    // When a key, button or drum was last hit.
    private long _pressedAt = -3000;

    private void publishFrameState()
    {
        if (SceneTextures.Upscaler is { } upscaler)
            upscaler.Paused = Scenes.OnLane || Bake?.Running == true;
        if (_libraries.MetadataCache is { } metadataCache)
            // Not during the attract demo: its notice shows there, and a held check stayed on screen the whole demo. Held
            // while the player moves through a menu too: on an SD card or a hard disk, the check's thousands of files come
            // between the screen and its art and letters.
            metadataCache.Paused = Scenes.OnLane && !_gameplay.Demo || Environment.TickCount64 - _pressedAt < 3000;
        if (_notices is not null)
            _notices.Toasts = Arcade.Notifications;
        tickCards();
        publishTouch();
    }

    /// <summary>The attract loop's screens are on (its demo play is <see cref="GameplayFlow.Demo"/>'s).</summary>
    public bool InAttract => flowOf(Active.Id).ScreenFor(Active.Id) is ScreenKind.Attract or ScreenKind.Title;

    // The startup screens (boot to title) of a skin: a touch anywhere goes on to the entry.
    private bool startupScene() => Active.Id == FlowScenes.Boot || Active.Id == FlowScenes.Logo || Active.Id == FlowScenes.Title
        || Active.Id == FlowScenes.Caution || Active.Id == FlowScenes.Movie;

    // The touch controls are on screen: at home always on a phone; in arcade mode after a touch (TouchPresence), or in a
    // phone's menus.
    private bool touchShows => Application.TouchActive || PlatformInfo.IsMobile && (Arcade.Home || Application.OverlayOpen);

    private void publishTouch()
    {
        // Touch screens: the menu's buttons while an overlay that takes the controls is open (settings, pause, search,
        // scores, an online room), else the drum and, in Song Select, the search button. The back button
        // always: touch_drum (auto: until a controller or keys play; off) governs the drum alone, so a player without a
        // controller still reaches every menu.
        Application.TouchDrumEnabled = Arcade.TouchDrum != TouchDrumMode.Off;
        Application.TouchDrumRight = !Arcade.Home && Arcade.FirstControllerP2;
        // The startup screens and the attract's demo play: a touch anywhere goes on to the entry.
        var startup = startupScene() || _gameplay.Demo && Scenes.OnLane;
        // A game's screens that only wait for a don: a tap anywhere is one, no drum over them. Retry, dan select, the reward
        // shop, the tutorials and the AI story (rims page, the face confirms) and the arcade's entry and song select need
        // both: they keep the drum. In arcade mode every screen does (publishCabinetTouch).
        Application.TapPad = !Arcade.Home ? null : startup ? 1 : flowOf(Active.Id).TakesPointer || Scenes.OnLane ? null
            : Active.Id == FlowScenes.Result || Active.Id == FlowScenes.GameOver || Active.Id == FlowScenes.AiRemind
                || Active.Id == FlowScenes.AiRankUp || Active.Id == FlowScenes.AiReward ? 1 : null;
        SdlDonRenderer.ResolutionScale = Arcade.DonResolution / 100f;
        TouchDrum.FaceRadius = .42f * Arcade.TouchDrumSize / 100;
        TouchDrum.Squash = 1 - Arcade.TouchDrumTilt / 100f;
        TouchDrum.Lower = TouchDrum.FaceRadius * TouchDrum.Squash * Arcade.TouchDrumLower / 100;
        TouchDrum.Opacity = Arcade.TouchDrumOpacity / 100f;
        TouchDrum.Split = Arcade.TouchDrumLayout == TouchDrumLayout.Split || TouchDrum.Editing;
        // A new array only when the settings move them (this runs every tick).
        if (!TouchDrum.Editing && (TouchDrum.Dons is not [var left, var right] || left != Arcade.TouchDonLeft || right != Arcade.TouchDonRight))
            TouchDrum.Dons = [Arcade.TouchDonLeft, Arcade.TouchDonRight];
        // Player setup is played with the drum itself (rims choose, the face picks): not an overlay here.
        Application.OverlayOpen = HomeMenuOpen || _service is { IsOpen: true } || _inputOverlays.Any(static overlay => overlay.IsOpen && overlay.TakesPointer)
            || _playerSetup is { SignInOpen: true };
        Application.DrumMenuCommands = !HomeMenuOpen && _service is not { IsOpen: true }
            && (_search.IsOpen || _scores.IsOpen || Room.Typing || DeviceTransfer.Typing);
        // Waddamburo's own screens draw their buttons (pause, search, notices, scores, an overlay's close): the touch ones
        // are Green's. They stay over a lane (the touch drum) and under an overlay that does not take the pointer.
        updatePointerModes();
        Application.TouchPresence.OnlyTouched = !Arcade.Home;
        Application.TouchPresence.Holds = Scenes.OnLane && !_gameplay.Demo || Application.OverlayOpen || Application.PointerInput;
        if (!Arcade.Home && !Application.OverlayOpen)
        {
            publishCabinetTouch();
            return;
        }
        // Green's song select and entry draw the top-right buttons in their movie (songTool_*: ResolveSurface).
        var movieTools = Frontend.CornerButtons && (greenListActive() || providerEntry()) && !Application.OverlayOpen;
        var taikOnline = taikOnlinePage();
        // The engine's buttons, in a row at the top right.
        var ours = !Frontend.TakesPointer || !Frontend.CornerButtons || taikOnline;
        var skinButtons = movieTools || !ours && (Application.PointerInput && (!Application.OverlayOpen || _skinOverlay) || startup && !Application.OverlayOpen);
        // Over a lane: the skin's own buttons (a pause button) take their touches, and Green's back button goes while it
        // has any. ponytail: whether it has any is looked at once a second (a drawing pass), not every frame.
        var lane = Scenes.OnLane && Frontend.TakesPointer && !Application.OverlayOpen;
        Application.TouchButtonAt ??= (x, y) => Scenes.OnLane && Frontend.TakesPointer && Active.Player.ButtonAt(x, y);
        if (lane && Tick - _laneButtonsTick >= 60)
        {
            _laneButtonsTick = Tick;
            Active.Player.ButtonAt(-1e6f, -1e6f);
        }
        // The attract (its demo play too) shows the settings button alone (touchKeys); an overlay over it keeps its back.
        var attract = startup && !Application.OverlayOpen;
        // In Green's top-right row, a skin's panel (notices, leaderboard) has its own close there: no back over it.
        Application.TouchBack = !skinButtons && !attract && !(lane && Active.Player.HasButtons)
            && !(ours && Application.OverlayOpen && _skinOverlay);
        Application.TouchSearch = !skinButtons && !Application.OverlayOpen && Active.Id == FlowScenes.SongSelect;
        Application.TouchFavourite = Application.TouchSearch && Arcade.Home; // favourites are home only
        // As the notices key: not over a lane (the attract's demo excepted), nor while search takes the letters.
        // E belongs to page navigation inside TaikOnline.
        Application.TouchNoticesKey = Active.Id == FlowScenes.DonRoom ? SdlKeyboardKey.F8 : GameActions.Key(GameAction.Notices);
        // The results have the song's title at the top right (AI battle's tutorial its text): only the back button, at the top centre.
        var results = (Active.Id == FlowScenes.Result || Active.Id == FlowScenes.AiTutorial) && !Application.OverlayOpen;
        Application.TouchNotices = !skinButtons && !attract && !results && !Application.OverlayOpen && _notices is not null && !Scenes.OnLane && !_search.IsOpen;
        Application.TouchKeyboard = PlatformInfo.IsMobile && _search.IsOpen && !_search.Skinned; // the skin's is in the field
        // Green and Nijiiro at home: their buttons show on a desktop too, clicked with the mouse (an arcade cabinet has its own); not
        // over a lane, where Escape pauses (the back arrow there is for touch).
        // Nor over the results, whose top right they covered (an overlay opened there has them).
        Application.MouseTouchButtons = ours && Arcade.Home && Arcade.GreenMouseButtons && !Scenes.OnLane
            && (Active.Id != FlowScenes.Result || Application.OverlayOpen);
        var buttons = touchShows || Application.MouseTouchButtons;
        Application.TouchKeys = !skinButtons && buttons ? touchKeys() : [];
        // Green: its screens' titles are at the top left, so the corner buttons go in one row at the top right, left of
        // the scene's key there (Scores); the notices' toasts move down under it. Over a lane the song's title is at the
        // top right: the back button (all there is there) goes to the top left.
        TouchDrum.TopRightRow = ours && !Scenes.OnLane;
        // Over a lane the corners get hit by mistake while drumming: the back button goes to the top centre.
        TouchDrum.BackCentred = Scenes.OnLane || results;
        TouchDrum.RowRight = ours && Application.TouchKeys is [{ Y: < .05f } corner, ..] ? corner.X - 4 / 1280f
            : _performance.Visible ? toolbarEdge(true) / 1280f : 1; // left of the FPS box
        TouchDrum.TopTaken = TouchDrum.TopRightRow && buttons
            && (movieTools || Application.TouchBack && !results || Application.TouchSearch || Application.TouchNotices) ? 80 : 0;
        // A review's lane drags (not while practice plays live: the drum is played there).
        Application.TouchDragArea = _gameplay.Reviewing && !_gameplay.Attempting && !Application.OverlayOpen
            ? new System.Drawing.RectangleF(0, 150f / 720, 1, 200f / 720) : null;
    }

    // Arcade mode: the drum everywhere, and CabinetTouch's buttons alone.
    private void publishCabinetTouch()
    {
        Application.TouchBack = Application.TouchSearch = Application.TouchFavourite = Application.TouchNotices = false;
        Application.TouchKeyboard = Application.MouseTouchButtons = false;
        Application.TouchDragArea = null;
        (TouchDrum.TopRightRow, TouchDrum.BackCentred, TouchDrum.RowRight, TouchDrum.TopTaken) = (false, false, 1, 0);
        if (!touchShows || Modal.IsOpen)
        {
            Application.TouchKeys = [];
            return;
        }
        var flow = flowOf(Active.Id);
        // Who can still pay to join: anyone before the credit, the second player up to the song being picked.
        var joins = flow.AcceptsCards || Active.Id == FlowScenes.Entry
            || Active.Id == FlowScenes.SongSelect && !Credit.AiBattle && PlayRequests.Pending is null;
        var cards = PlatformInfo.IsMobile && flow.AcceptsCards && Sync.Pairing?.TakesCards == true;
        Application.TouchKeys = CabinetTouch.Buttons(new(
            TakesCoins: PlatformInfo.IsMobile && Coins is not null && joins && Players.JoinedSides.Count < 2,
            Card1: cards && Arcade.Card1P is not null,
            Card2: cards && Arcade.Card2P is not null));
    }

    private void tickCards()
    {
        var pairing = Sync.Pairing;
        if (pairing is null && _cardReplay is null)
            return; // home: the player setup shows and hides the pill
        // The game takes cards in the attract loop (its demo play too) and in entry (not from song select on), one at
        // a time.
        var entry = flowOf(Active.Id) is EntryFlow;
        if (pairing is not null)
        {
            pairing.Accepting = flowOf(Active.Id).AcceptsCards;
            pairing.InEntry = Active.Id == FlowScenes.Entry;
            pairing.Allowed = (Arcade.PairingCode, Arcade.CardLinking);
        }
        if (entry && TakeCardFailure())
            Hosts.RejectEntryCard();
        if (entry && TakeCard() is { } card)
        {
            // A card already on a drum: the game reads it and refuses it (このデータはすでに読みこんでいます).
            if (TaikoGuest.Profiles.Any(profile => profile?.Baid == card.Baid))
            {
                Console.WriteLine($"Pairing: {card.Name} (baid {card.Baid}) is already playing; the card was refused.");
                Hosts.RefuseEntryCard();
            }
            else if (!Hosts.InsertEntryCard(card))
                Console.WriteLine("Pairing: the entry is busy with another card; this one was dropped.");
        }
        if (pairing is null)
            return;
        if (_cardMovie is { Failed: false } cardMovie)
        {
            var shown = pairing.Shown();
            // The game greets a card itself: the movie shows the code and a link, never the player.
            cardMovie.Show(shown.Player is null ? shown.Code : null, shown.Seconds, shown.Linking);
            if (DiagnosticSwitches.CardShow is { } preview)
                cardMovie.Show(preview == "code" ? "482-715" : null, preview == "code" ? 24 : 43,
                    preview == "linking" ? "わだ どん" : null);
        }
        // A card prompt of ours shows the code and the paired player itself.
        else if (!ownCardPrompt)
            pairing.UpdatePill(_pill);
    }
}
