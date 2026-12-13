# Input and drum bindings

Every drum pad has an id, the key it has always been played with: player 1's left ka, left don,
right don and right ka are `D`, `F`, `J`, `K`; player 2's are `Z`, `X`, `C`, `V`
(`SdlInputBindings.Pads`). Gameplay, the menus, the movies' controls and `--press` all read those
ids from the keyboard snapshot.

Physical inputs become pad ids at the SDL boundary (`SdlApplication`), so nothing after it knows
what the player actually hit:

| Input | Written in `config.cfg` | Notes |
|---|---|---|
| Key | `d`, `semicolon`, `kp_1` | The key's place (SDL scancode name), so the pads stay under the same fingers on any keyboard layout. |
| Controller button | `pad1:dpad_left`, `pad2:south` | SDL gamepad button names. `pad1` is the first controller connected; a controller plugged in takes the lowest free number (up to `pad4`). |
| Controller trigger | `pad1:left_trigger` | Pressed past about half way, released a little under that. |
| MIDI note | `midi:36` | A note-on from any MIDI input device, any channel. |

`p1_left_ka` ... `p2_right_ka` in `config.cfg` each list any number of inputs, so a pad can have
two keys, or a key and a controller button. Every physical input presses on its own: a second key
of a pad hits while the first is still held. An input that is not bound keeps its meaning (Enter,
the arrows, a letter used as a shortcut); a pad's own letter, once unbound, does nothing. A
controller's Start is Escape.

Settings > Controls groups the options into Controller, Drum Pad Bindings, Button Bindings,
and (on mobile) Touch Drum. Drum Pad Bindings selects the player and device (Keyboard, Controller
or MIDI). Button Bindings selects the device for the home buttons or cabinet switches. Enter on a pad, then the next input of
that device is added to it (taken from the pad it was on, either player's; removed if the pad already
had it; a pad keeps eight keyboard keys at most, a ninth replacing the oldest); other
devices' inputs are ignored meanwhile. Set Up All Pads asks for the four pads in turn, each hit
replacing what the pad had on that device. `SdlApplication.BeginCapture` holds the input back from
the game. Escape cancels; Enter, the arrows and the other keys the menus need cannot be bound.
Reset to Default restores the player's defaults for that device.

## Drum debounce

Every press is a hit, judged at its own time: nothing limits how fast a pad can be hit. A drum
whose sensor bounces, or that answers one hit twice, then sends double hits, and in a dense stream
the second one takes the next note early. For those drums `drum_debounce_ms` (Settings > Controls > Drum
Debounce, off by default) makes a pad ignore a hit that soon after its last accepted one
(`DrumDebounce`). One value for every pad; the pads are independent, so one pad is limited to
1000 / value hits a second and a two-hand roll to twice that, which the setting shows. Dropped hits never reach judgement or the replay.
`WADDAMBURO_DRUM_TRACE=1` prints every drum hit with the time since the pad's last one, to see
what a drum sends and pick a value.

## Menus

The drum navigates every menu (rims move, centre picks), and so do the usual controls:

- Keyboard: outside a song, the arrows and Enter also act as the drum (`GameShell.menuKeys`):
  Left/Up and Right/Down are the rims, Enter the centre, of player 1's drum (player 2's when they
  play alone). The Escape menu reads the arrows and Enter itself.
- Controllers, `pad_menus = gamepad` (the default): outside a song and in the Escape menu
  (`SdlApplication.MenuInput`), the D-pad is the rims, the bottom button the centre, Start is Escape
  (the menu) and the right button goes back out of an overlay (settings, search, scores, an online room:
  `SdlApplication.OverlayOpen`), nothing on a game screen; `pad1` drives player 1's drum and `pad2`
  player 2's. The bound pads count on the gameplay lane only. On Android a controller's unhandled right
  button also arrives as the system Back key: while a controller is connected the system Back is ignored.
- `pad_menus = drum` (In Menus: Drum on the Controller page): for a drum that shows up as a
  controller, whose buttons are its pads: the bindings apply everywhere.

For a Taiko Force LV5 with the PS4 E-box, open Settings > Controls > Controller and set In Menus to Drum. The desktop default bindings already match
the four zones: left rim = D-pad Left, left centre = D-pad Right, right centre = Cross
(SDL South), and right rim = Circle (SDL East). If you previously changed the bindings,
Drum Pad Bindings > Set Up All Pads lets you tap the four zones in that order.

In the menus a mouse wheel notch is a press of its own (`WheelUp`/`WheelDown`): a row in the Escape
menu, a board in Song Select with fast scrolling on.

## Pointer (mouse and touch)

On the Waddamburo frontend, every screen off the lane takes the pointer (`SdlApplication.PointerInput`,
set in `GameShell.Tick`), except the boot screens and the attract, where any click or touch still
goes on to the entry. The movies receive the pointer as Flash button events (see `lumen-runtime.md`).
The mouse's left button, its position, and the wheel become pointer events, and the cursor shows as a
hand over a button. The first finger down is the pointer; touches on the back, search and notices
buttons and on a scene's touch keys still press those buttons. The touch drum appears only in a song.
The wheel also still sends its `WheelUp`/`WheelDown` presses, so lists scroll as before.
The settings and pause menus take the pointer too, in a song as well (`SdlApplication.OverlayPointer`):
`OverlayMenu` hit-tests the rows it drew (hovering selects a row unless the page scrolls, a click presses
it, an option steps to its next value), and the skin's settings movie asks for `item.point` /
`item.press` from its own rows' handlers. The mouse's back side button is Escape. The leaderboard (`board.press`) and the notices (`inbox.press`; a toast or task
pill opens the inbox, a press beside it closes it) are skin movies with their own buttons; the song search is the skin's
`indicator/search` movie (scope search: `search.press`, `search.close`; the built-in page when the skin has none or
it stops answering), opened by Tab or Song Select's search button (`search.open`); the online rooms are a built-in
menu whose rows take clicks as the settings' do. On the entry, the logo is DON; a face or mode beside the front one turns the dial to
it and the front one enters; in who's playing? each seat's ‹ › and disc are its drum's rims and DON
(`seat.press`), and the logo readies the 1P seat. Over the other
overlays (search, scores, rooms, notices) the old controls remain for now: the menu buttons for touch
and a click as a don. On Green's screens nothing changes until they have touch layouts of their own.

`--click=X:Y@TICK[,X:Y@TICK...]` clicks at a point of the 1280x720 stage at a tick (headless tests).

## Song Select fast scrolling

`fast_song_scroll` (Settings > Gameplay > Song Select > Fast Song Scrolling, on by default) changes how the list in Song
Select takes input, without changing the movie (`SongSelectScroll`). The movie moves one board per
rim hit with an eased eight-frame slide and only reads the next hit once it is over, about six
boards a second; hits in between are lost. With the setting on:

- Rim hits during a slide and wheel notches are queued. While steps are queued, the list clip alone
  is run ahead (`LumenPlayer.TryFastForward`) so its slide takes 1 to 4 ticks at an even speed, and
  the next hit is handed to the movie as soon as it reads input again: 12 to 30 boards a second.
  The queue is cut to one step once no hit has come for 5 ticks, so the list stops with the wheel.
- Page Up/Down skip ten boards in a folder (three among the folders): the movie is advanced with a
  rim hit, inside the tick, until it has taken them; the last slide plays out. The steps' rim sounds
  are replaced by one costume-change cue.
- Three rim hits one way, each within 100 ms of the last, start skipping: from then each rim hit
  skips ten its way, at least 250 ms after the last skip (hits before that do nothing), until the
  drum is left alone for 750 ms.
- A single hit on a list at rest is the movie's own. Queued steps and skips inside a folder stop
  at its first or last song; the next hit from there moves on (a skip from there is a short one).

The by-difficulty folder uses a separate course/star panel. While that panel is visible, fast
scrolling clears its song-list queue and passes input through once per press, including during the
panel's fade-in. The panel never starts the list's slide, so waiting for that slide to acknowledge a
wheel notch would resend it until the cursor reached the end. The panel/list relationship was
checked through the public runtime with user-supplied movie data; synthetic fixtures cover the
queue behavior without including movie content or scripts.

The movie is never written to: it gets the same key presses and plays the same frames, sooner.

MIDI (`MidiInput`) uses no library: Linux reads the raw devices (`/dev/snd/midiC*D*`), Windows uses
winmm. Devices are looked for again every two seconds. Note-ons are stamped on arrival with SDL's
clock, like key presses, and are not "held": a MIDI pad gives presses only.

### Opening a replay page from the leaderboard

A skin's `indicator/scores` movie can open a listed play on TaikOnline. For row
`i`, use a separate button so the row's usual press still opens the in-game replay actions.

```actionscript
var id = Wd.get("board.replayId", i);
button._visible = id != undefined;
button.onRelease = function() { Wd.request("board.openReplay", id); };
```

Local-only plays have no replay ID here. The engine
accepts one listed UUID per pointer release and constructs the TaikOnline play
URL using the configured score server. The skin cannot supply a URL.

Green, Drumhead and the built-in leaderboard show an external-link icon at the
right of each eligible row. The rims and Up/Down step through each play and then
its link, skipping links for local plays. When `board.linkSelected` is true the
cursor is on the link for `board.selected`. Centre or Confirm opens the page
there. On an eligible solo row, it opens Watch, Challenge and Cancel.
Left/Right still change difficulty.

### Choice dialogs

Choice dialogs use the same centred page in `indicator/settings` as the pause
menu, with the same built-in fallback. To override just these dialogs, add
`indicator/modal/movie.json` to a Home skin. The engine discovers it by folder.
If the override fails to load or stops acknowledging revisions for half a
second, the pause menu style takes over. The replay dialog is one use of this movie.
Other callers can supply different text and actions.

Read `modal.title` and `modal.message` for the localized heading and body.
Draw `modal.count` buttons (one to three) with `Wd.get("modal.label", i)` for each
zero-based index. Highlight `modal.selected`. Hide any unused buttons when the
count shrinks. The engine reuses the movie and changes `modal.revision` on every
opening, selection change and countdown tick. After drawing, acknowledge that revision once.

Timed dialogs publish the whole seconds left as `modal.seconds` or `page.seconds`
in the settings movie. Both are undefined on ordinary dialogs. The localized
message already includes the countdown, so existing skins can display it unchanged.
Use the numeric value for optional decoration. The engine handles expiry and Back
by choosing the first action, even if the player has highlighted another button.

```actionscript
function bind(button, index) {
    button.onRelease = function() { Wd.request("modal.press", index); };
}
// After drawing the current revision
Wd.request("modal.drawn", Wd.get("modal.revision"));
```

The engine handles keyboard and drum navigation, confirmation, and Back.
It accepts one listed index per pointer release. Cancel is an ordinary labeled
choice when supplied. Back dismisses the dialog without invoking any choice.
See `samples/modal/indicator/modal/scripts/main.as` for a complete example.
