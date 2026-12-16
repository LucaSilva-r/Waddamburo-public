# Green's song select, rewritten

Green's song select is the installed `song_select/song_select.lm` with the movie's own code switched off and our
script (`skins/green/song_select/main.as`) driving its timelines on the engine's song-select providers, the same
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
  `GreenScreenHosts` gives the layer a `ProviderSongSelect` (the provider's `SongSelectSession`) instead of
  `SongSelectHostBinding`. The flow then serves `select.*`, `rows.*`, `row.*`, `chart.*`, `player.*` as it does
  for any skin. Developer switch until the list is done: `WADDAMBURO_GREEN_SONG_SELECT=1` (the `--skin-dev`
  folder's script is used first, so edits need no build).
- In the viewer: `--archive=<song_select ddp> --movie=song_select/song_select.lm --rescript=<script>`, with
  **Keys -> movie** on. `WADDAMBURO_AS_TRACE=1` prints `trace()`.

## Implemented

- The 13-board list reads provider rows and requests spine and detail art. The movie drives slides, widening
  and folder opening. Library changes replace the list.
- The skip callback brings the cursor back and allows another move. Chaining shifts the spines and folder
  edges. Only a completed stop starts the genre background transition. A synthetic movie test covers this
  distinction. The list requests `tween.cut` when it assigns the spines to new rows.
- Choosing a song fades its detail and folder title over eight ticks while the list moves apart. The music
  title and widening panel each finish their own timeline before the course row fades in over ten ticks.
  The course title then plays, followed by a 30-tick input hold. The provider supplies `player.showOni`
  and `player.lastCourse` per drum. Ranking and character layers still need integration.
- Course select (both players): settings boards (back, play options, drum sound), options panel (rows decided in
  turn), drum sound panel, oni opening on the row's animation, ura flip, per-player glow pages, cursor shapes.
  The list passes the selected row’s levels to the course boards.
- Play options and tones are available to both joined drums, including guests. Each drum edits a separate
  panel. The last confirmation commits the options through `options.step`. The selector reads the actual
  multipliers from `options.speeds` and uses `player.speedIndex` for its initial position.
- The tone panel filters `tone.available` per drum and numbers the remaining choices. It passes the original
  tone ID to `tone.preview` while browsing and `tone.choose` on confirmation. Green draws the installed name
  art and routes previews to the matching side in two-player mode.
- For a local two-player check, `--start-scene=song-select-2p` joins both drums directly on the standard list.
  Normal two-player entry still opens Waiwai first.

## Decisions

- **Rows, not Bandai's model.** The list reads the engine's library rows: no songs-per-folder limit, any number
  of charts per song (an osu! set's `chart.count`).
- **Nested folders** (user, 2026-12-16): the top level is the library's genre folders plus the other libraries as
  folders. Opening a library folder replaces the whole list with its genres (spines drop, the new ones rise, as
  Green's library switch already looks); genre folders open in place as in the game. A back board returns to the
  top.
- **Many charts** (user, 2026-12-16): the four course boards show four charts at a time; right ka past the last
  turns the page with the ura flip's light sweep, left past the first turns back. Each board shows the chart's
  name and stars.
- Kept from the game: back boards inside a folder every 15 songs and at its ends, double ka closes a folder, fast
  scrolling as chained skipped moves.
- Dropped: the by-difficulty scene, the arcade timer's in-movie handling (the engine's), same-frame input drop
  for player 1.

## Next

1. Compare folder boundary crossings, rapid reversals and input timing against the reference. The folder
   frame pieces still need to span the gap when the centre moves past an end board.
2. Course select on real data (`chart.*`), paging for more than four charts, sounds (`sound.play`), crowns.
3. Switch on by default; retire `SongSelectHostBinding` and the Bandai-code patches for song select.
4. Online two-player on top (both cursors, partner dropped into the chosen song).
