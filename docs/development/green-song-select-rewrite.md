# Green's song select, rewritten

Green's song select is the installed `song_select/song_select.lm` with the movie's own code switched off and our
script (`games/green/skin/song_select/main.as`) driving its timelines on the engine's song-select providers, the same
ones Waddamburo's skins use. Decided 2026-12-16: Bandai's compiled code imposed the list's limits (songs per
folder, four courses per song, awkward osu! sets) and blocked seamless online two-player, real touch/mouse and
controller back.

Nothing of the movie's code is copied: the behaviour is reimplemented from a private map of what it does. The art,
timelines and labels are read from the player's install at runtime.

## How it runs

- `MovieRescript` (Formats) replaces the root's first-frame scripts, where Lumen compiles every class and
  `registerClass`, with our compiled script, in memory. Every other timeline script stays: `stop()`, and the
  `FinishTween(label)` / `Startup(label)` calls the timelines make when an animation ends or a page shows. Small
  classes in our script, registered on the movie's linkage names (`CourseBoard[Easy]`, `CourseEffect`,
  `SessionOption`, …), take those calls.
- In the game: `GreenSongSelectRewrite` (Skins.Green) applies it when Green decodes `song_select.lm`, and
  `GreenScreenHosts` gives the layer a `ProviderSongSelect` (the provider's `SongSelectSession`). The flow then
  serves `select.*`, `rows.*`, `row.*`, `chart.*`, `player.*` as it does for any skin. The only song select since
  2026-12-20 (the old host and the movie's own code are gone; the `--skin-dev` folder's script is used first, so
  edits need no build).
- In the viewer: `--archive=<song_select ddp> --movie=song_select/song_select.lm --rescript=<script>`, with
  **Keys -> movie** on. `WADDAMBURO_AS_TRACE=1` prints `trace()`.

## Implemented

- At home the movie owns the top row of buttons. `select.toolbar` gives its right edge in stage pixels
  and reserves space for the FPS counter. Zero hides the row. The movie sets `songFocused` from the
  centre board because the provider can still hold the previous song on a Back board. Both keyboard
  shortcuts and button taps use that flag for Scores and Favourite.

- With the arcade countdown enabled, the title's entrance starts 100 seconds through
  `select.ready`. Green reads `timer.left` before each frame. At zero, the list finishes
  the current move, opens the highlighted folder or song, and moves right past empty
  folders and back boards. For guests alone it also passes the folders the game only lists with a card
  (by-difficulty, favourites, recently played) and おすすめ; we show those to guests on purpose. Home and frozen countdowns stay untimed.
- Entering difficulty with fewer than 30 seconds remaining raises the clock to 30 and
  locks Back. At expiry each undecided drum confirms its highlighted difficulty.
  Back, when available, returns to the list with a 30-second minimum.
- Unfinished settings close without committing edits. Once both drums settle, players
  still choosing move to the first playable course and get 10 seconds with settings
  locked. A partner's confirmed course stays selected. Both extensions use `select.extend`.

- The by-difficulty folder opens its own scene (`GreenStars` on the movie's `courseStar_`): a course, its ★ count,
  "this one?", or the おすすめ and 前回 boards, which decide at once (after "whose?" when both players have one).
  `stars.*` gives the counts, crowns and both boards' picks by index `course * 10 + ★ - 1`. `stars.choose` fills the
  closed folder, then the list opens it like any other. The scene shows on every decide of the folder. When the time
  is up it moves right to the first course and ★ with songs and confirms them. Deciding a board or ★ without songs, or
  an empty folder, plays the error sound in place of the drum's. The panels beside it also show in the list after two
  seconds at rest inside the folder.
- `random_song_folder` is one rolling song board at the top of the list (`row.rolls`), not a folder: other titles and
  stars every frame, no preview, ranking or favourite until the course select shows the song it stopped on.
- The 13-board list reads provider rows and requests spine and detail art. The movie drives slides, widening
  and folder opening. Library changes replace the list.
- At home, a tap starts the usual slide. Hold an arrow, D-pad direction or rim for 18 ticks
  to accelerate once that slide finishes. Wheel movement and horizontal drags use the same
  slide curve. Each spine interpolates between adjacent resting positions with quadratic
  ease-out. The centre pair travels 250 units while the others travel 100. A wheel notch
  takes eight ticks. Fast movement takes as few as three ticks per board, with one frame
  at every centre crossing. A swipe coasts (stopping at a spine when its speed cannot reach the next), then the nearest board finishes sliding and
  the movie widens it in place. The preview stops as scrolling starts (`song.stop`) and only the settled song
  requests a new one. A released hold finishes its slide in the held direction, never back.
- Page Up/Down skip ten boards inside a folder, stopping at its first or last song; from there, or among the
  folders, three (`PAGE_STEPS`, `PAGE_FOLDER_STEPS`). Only the last step slides.
- Tap a side board to centre it (folders also open), or the centre to confirm. Tap a course
  or settings board to choose it. In options, use the arrows to change values and the value
  to advance. Backspace, gamepad B in gamepad menu mode and right-click dismiss a panel
  without saving, leave difficulty selection or close a folder. Escape still opens settings.
- During discrete scrolling, the list keeps hits in order for 15 ticks including the hit tick. Consecutive
  Ka moves start at least five ticks apart. Don waits for the incoming row to settle. On a
  23-tick move, Don at offset 8 expires and Don at offset 9 confirms. A new scan or confirmation
  clears the queue. Folder transitions and difficulty selection keep their own input locks.
- The skip callback brings the cursor back. Chaining shifts the spines and folder
  edges. Only a completed stop starts the genre background transition. A synthetic movie test covers this
  distinction. The list requests `tween.cut` when it assigns the spines to new rows.
- The centre board resumes the incoming genre’s widening animation when the list stops. The folder
  counter reads `row.count` and hides counts above 999 because the movie has three digits.
- Event folders use the installed feature artwork through `row.art`. Each board owns its
  spine and icon. The centred folder supplies the illustrated detail and the header, which
  stays on the tab while browsing its songs. Folders without event art use drawn names.
- When crossing a folder boundary, the end board stretches its frame to the next board. On re-entry
  the frame widens over eight ticks and the folder title fades back in. The rising tab uses an
  approximation of the original motion.
- Choosing a song fades its detail and folder title over eight ticks while the list moves apart. The music
  title and widening panel each finish their own timeline before the course row fades in over ten ticks.
  The course title then plays, followed by a 30-tick input hold. The provider supplies `player.showOni`
  and `player.lastCourse` per drum. Character layers still need integration.
- The online top three fade in over ten ticks, starting 120 ticks after the list stops on a song.
  The first drum hit towards a song starts its preview and ranking lookup. A late reply restarts
  the wait once while the panel is hidden. A visible panel updates in place.
  The list cycles through available difficulties. In course select each panel follows its own cursor
  and hides on settings boards. The provider publishes `ranking.count` by course and `ranking.name`
  and `ranking.score` at `course * 3 + place`, both zero-based. Browsing these results leaves the
  gameplay chart selection alone. Missing ranks show a blank name and zero points.
- Song icons come from `row.icons` and cycle every 60 idle ticks. The spine supports the installed
  movie's icon labels. The detail omits the spine-only `entry2players` and `feature` labels.
  The latter needs separate event artwork. The popularity badge uses `row.songRank` (1–10).
  Its shine follows the song between slots. Icons and ranks are optional. Set
  `WADDAMBURO_ICON_GALLERY=1` to preview them with sample values in both versions.
- The song detail and difficulty boards play the branching indicator for charts with
  `HasBranches`. The bits in `row.branches` follow course order from easy (0) to ura (4).
  The hidden face of the Oni board reads the ura bit independently.
- Each joined drum reads its own `row.crowns` in course order. A spine shows the hardest cleared
  course. A solo spine centres the crown between the two drum slots. The song detail and
  difficulty boards show each course separately, including the ura face.
  A clear earns silver. Full combos and Dondaful earn gold.
- Course select (both players): settings boards (back, play options, drum sound), options panel (rows decided in
  turn), drum sound panel, oni opening on the row's animation, ura flip, per-player glow pages, cursor shapes.
  The list passes the selected row’s levels to the course boards.
- The song selection title enters with the list announcement. Returning from difficulty
  selection fades the course row, closes the panel, then brings the title back. Its fade-in
  completion starts the side boards moving back into place.
- Joined drums use Green’s native Don surfaces and the movie’s entrance animation. The right
  camera faces inward. Once the session accepts a song, each drum with a selected chart
  plays its own exit motion once under the rainbow cover.
- The other drum's hit joins a second player: back to the entry under the rainbow. In the arcade it joins them there; at
  home the entry opens on the player setup, the first player on their profile and the new drum on Guest
  (`PlayerSetupController.Rejoin`). Escape or back there returns to the songs. Not in an online room or AI battle.
- The movie plays its players' drums itself (`drum.sounds`), as the game does: a hit that does nothing is silent, as is a drum nobody joined on (its join sounds alone).
  In the list and the panels a KA sounds only when something moves, and the tone panel's rims play the tone alone; in
  course select every rim sounds, at the row's ends too. Continuous scrolling plays one KA per board
  crossing and suppresses SDL direction repeats while browsing. Pointer confirmations
  play DON, and panel arrows play KA on the choosing player's side. Back plays `ui.cancel`
  once when a panel, course selection or folder closes. Green announces the list on entry and return, the folder
  when scrolling settles, and the course choice when the boards begin fading in. The last
  joined drum's confirmation starts a 60-tick animation including the hit. The start voice
  and gameplay request follow together on its final tick.
- Play options and tones are available to both joined drums, including guests. Each drum edits a separate
  panel. The owner's Don moves above it (five rows up for options, four for tones) during slide-in and returns during slide-out,
  including cancellation and timeout. The movie cues the matching model motions.
  The last confirmation commits the options through `options.step`. The selector reads the actual
  multipliers from `options.speeds` and uses `player.speedIndex` for its initial position.
- The tone panel filters `tone.available` per drum and numbers the remaining choices. It passes the original
  tone ID to `tone.preview` while browsing and `tone.choose` on confirmation. Green draws the installed name
  art and routes previews to the matching side in two-player mode.
- Returning from gameplay lands on top of the closed category folder (matching Green's original
  flow) via `select.startFolder` / `select.startSong`, pre-seeding that folder's reopened position
  so opening it goes straight to the played song and starts its preview. `ProviderSongSelect.RememberCurrentSong`
  tracks both list hover and course select.
- Course select starts each drum on its last course (`player.lastCourse`), or in an osu! set on its last chart
  (`player.lastChart`): the set opens on that chart's page, the first drum's when the two differ. The end of a
  cabinet credit forgets the last song, courses and charts (`PlayerSession.ForgetLastPlay`).
- Screen-exit folders (`Tutorial`, `Mode Switch` to Waiwai, and `Dan Dojo` / series spines) publish
  `row.exitsList`. Top-level exit folders play `ジャンル決定（終了）` and hand off to the engine
  on `genre_decide_finish_end`; Dan Dojo series spines hand off directly. Tutorial and normal <->
  Waiwai mode switches transition behind the plain rainbow at normal speed.
- Waiwai song select (`waiwai_song_select/waiwai_song_select.lm`) uses the same rewritten script
  and provider host (`ProviderSongSelect`): filtered Waiwai song list, `JINGLE_WAIGENRE` music,
  `ワイワイあそびかた` tutorial folder (using the tutorial background), the `always` badge on the
  `To Normal` spine, `Msg1st` hidden, `VO_SELECT` cue 67 (`SELECT_WAI_BEGIN`) and 91-tick rainbow
  lead-in into Waiwai gameplay.
- AI Battle song select (`ghost_song_select/ghost_song_select.lm`) also uses the same rewritten
  script and `ProviderSongSelect`: `row.support` publishes per-course support-level counts
  (`easy,normal,hard,oni`), `GreenSupportMenu` (`support_menu`) previews and selects levels 1–13
  with `support_gray_filter`, `select.extend("support")` (10-second floor), and `select.support`
  feeding `ChartSimplifier` and AI Battle setup (Ura skips the support drawer), while `VO_AIBTL_SEL`
  cues 0, 1 and 2 announce list entry, the `課題曲` challenge folder, and song start.
  ghost_song_select has no music or course title clips (`modeTitle_`): the script notes that at init
  (`aiBattle()`) and hands off without waiting for their fades, and frames in both Dons (the other is AI-don).
  Differences kept on purpose: at home, back (B, Backspace, a tap outside) leaves the support level choice, which
  the original never allowed; `app.arcade` turns that off on a cabinet.
- For a local two-player check, `--start-scene=song-select-2p` joins both drums directly on the standard list.
  Normal two-player entry still opens Waiwai first.

## Library and utility folder artwork

Each library destination (`Stock`, `Nijiiro`, `Tja`, `OsuLazer`, `OsuStable`, `Wii`, `WiiU`) and
built-in utility folder (`Search`, `Group`, `Sort`) has a directory under
`games/green/skin/song_select/libraries/`. The return link to Original uses `Stock` and loads
its illustration from the player's installed Normal-mode artwork. No Stock illustration ships
in the skin. `pattern.svg`
(or `.png`, 460 × 448 aspect) overlays a subtle gradient and motif across the opening folder front
so these folders stand apart from regular genre categories. `illustration.png` or `illustration.svg`
(192 × 360 aspect) occupies the left panel. The catalog supplies the localized description, spine
title and tab title separately. Relaunch with `--skin-dev=games/green/skin` to preview edits. For the
osu! marks see [third-party notices](../../THIRD_PARTY_NOTICES.md).

These folders, and the player's own (TJA `box.def` folders, osu! groups, Wii discs), are the movie's J-POP frames in
another colour: that art is flat, one blue mixed with black and white. `row.style` is `#rrggbb` for them. The script
(`paintArt`, `tint`) puts `games/green/skin/shaders/recolour.slang` on the clips that hold nothing but folder art, hides the
baked names and pictures (`ownPicture`, by timeline depth) and shows the ones `row.art` draws. `GreenLibraryArt` says
each folder's colour and pictures (`FolderLook`). There is no limit to how many folders have a colour. Search results
use both colours on one board: the strip of the folder behind it (`base_.folder_`) is Search's, the spine
(`base_.expand_`) its library's.

The pattern lies over the front at half strength, under a `setMask` rectangle that follows the front's halves
(`revealPattern`), so opening the folder reveals it, never stretches it.

A custom TJA folder's `box.def` (TJAPlayer3/OpenTaiko) sets its folder: `#TITLE`, `#GENRE` (a known
genre uses the game's own art), `#BACKCOLOR`/`#BOXCOLOR`, `#FORECOLOR` (name outline),
`#BOXEXPLANATION1-3`, and event-folder style pictures in place of the drawn names, relative to the
folder: `#SPINEIMAGE` (56x400), `#HEADERIMAGE` (256x56), `#BOXIMAGE` (192x360, open folder). Pictures
are 8-bit RGB/RGBA PNG.

## Decisions

- **Rows, not Bandai's model.** The list reads the engine's library rows: no songs-per-folder limit, any number
  of charts per song (an osu! set's `chart.count`).
- **Library changes** keep the Green scene running. Library links and Group or Sort options set
  `row.replacesList`. Deciding one sends `row.open` even when the row has no songs. On
  `rows.rebuilt(true)` the old boards drop from the edges inward, then the new list rises from the
  centre outward. Search updates dynamically in place without dropping the list (`rows.rebuilt(false, true)`),
  moves the cursor directly to the Search folder, and opens it onto the first match (or stops on
  the folder when nothing matched). Mixed-library search results colour each song board by its
  source library while the open folder frame, tab and backdrop stay in Search's style. Ordinary
  genre folders still open in place.
- **Many charts** (user, 2026-12-16): the four course boards show four charts at a time; right ka past the last
  turns the page with the ura flip's light sweep, left past the first turns back. Each board shows the chart's
  name and stars.
- Kept from the game: back boards inside a folder every 15 songs and at its ends, double ka closes a folder, fast
  scrolling as chained skipped moves.
- The original's behaviour is the standard (user, 2026-12-18: 1 to 1), except where a line above says otherwise.
  The one thing left out on purpose is 2P's hit being lost when both drums hit in the same frame.

## Verification

Run these checks from the public repository after changing the script or row providers.

```sh
dotnet test tests/Waddamburo.App.Tests --no-restore --filter FullyQualifiedName~SkinScenesShippedTests
dotnet test tests/Waddamburo.Game.Tests --no-restore --filter FullyQualifiedName~LibraryRowsTests
```

The regular catalog supplies branching flags. Song icons and popularity ranks currently require
metadata from a caller or the diagnostic gallery. The gallery leaves branching flags unchanged.
Check ordinary rows with the gallery off as well, since reused slots must clear missing badges.

## Next

1. Finish the standard presentation. Check custom folder artwork. Listen for drum balance and voice overlap during rapid navigation.
2. Compare rapid reversals and input timing at both folder ends. Chained skips work. Green's
   fast scrolling still needs a dedicated comparison.
3. Done 2026-12-20: `SongSelectHostBinding`, `SongSelectScroll` and the patches that hooked the movie's code are removed.
4. Add online two-player selection with both cursors and the partner joining the chosen song.
