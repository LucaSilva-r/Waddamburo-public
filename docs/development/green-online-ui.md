# Green online UI: how the lobby and the TaikOnline screen were designed

Start here when building more of Green's own screens (gacha, title builder, medal shop, settings, search...). This
records the process and the conventions the online lobby (`skins/green/online/lobby`) and the TaikOnline screen
(`skins/green/online/don`) settled on, so a new screen starts from them instead of rediscovering them.

## Why these screens exist

- Green's movies have no online mode and no costume/shop screens fit for it. The engine's systems are designed
  Waddamburo-first; Green adapts through its frontend (`src/Waddamburo.Skins.Green`), never with frontend checks in
  shared flows.
- TaikOnline must host **no game art**. Everything that shows art (costume editor, profile picture, Katsu shop, event
  shop, gacha, titles, medal shop) moves into the game, where the art comes from the player's own files.
- Never edit the player's game files. Game movies are patched in memory (the entry's Online board) or read for their
  textures at runtime (the lobby scenery).

## What is built

| Screen | Scene / flow | Movie | Scope |
|---|---|---|---|
| Online lobby: home (festival cards, connection switch), room, lists, prompt | `GreenScenes` Online / `OnlineFlow` | `skins/green/online/lobby` | `lobby.*`, `room.*`, `partner.*`, `match.*`, `pick.*` |
| TaikOnline (lobby's big purple button): sections Don-chan, Picture, Katsu Shop, Event | `FlowScenes.DonRoom` / `DonRoomFlow` (+ `DonRoomFlow.Shops.cs`) | `skins/green/online/don` | `don.*` |

The lobby also stacks real Green movies over its own: `indicator/indicator.lm` (drum guide, `SetScene`/`SetType`)
and `player_name/player_name.lm` twice (name boards), as extra layers in the scene definition. Its scenery textures
are resolved from the installed `entry` and `song_select` movies (`LobbyArtwork`, through
`DirectoryLumenMovieContentSource.FrontendTextures`); the SVGs in `textures/` are the fallback for other releases.
Don-chan is drawn by the engine into a native fill slot (`mascot` in the lobby, the preview in the TaikOnline screen).
The lobby plays `JINGLE_ENTRY.nub` while open.

Still to do: Gacha + title builder, Medal shop, then strip TaikOnline's web pages and deploy both together
(TaikOnline API: `WaddamburoDonController`, routes under `api/wdb/`).

## The process that worked

1. **Mockup first, approved before code.** An HTML canvas artifact with every page of the screen (approved
   TaikOnline mockup: section tabs, currency pills, ink hint bar; shops = section list + goods grid + detail panel +
   confirm dialog; event = banner + ticket songs + goods with progress; titles = gacha banners x1/x10 + builder
   word1 + joiner + word2). Iterate there; building starts on "we can go with this".
2. **Data next.** Check the API returns what the mockup shows (curl the local server with the token from the test
   install's `waddamburo/accounts.json`, `https://localhost/api/wdb/...`, `-k`). Extend the API before the screen
   rather than faking data in the client. Client: `src/Waddamburo.Services/Scores/DonRoomClient.cs` (records
   registered in `ScoreJson`).
3. **Logic outside the flow when it has rules.** e.g. `Features/DonRoom/ShopBrowser.cs` (cursor, tabs, ask/confirm,
   owned-last ordering) with one small test; the flow only wires input, network and publishing.
4. **Build, then the user drives it.** Launch the game in the background (`--no-crash-screen`), ask the user to open
   the screen and report with screenshots. Don't script long `--press` navigation.
5. **Small fix rounds, commit when the user says so.** Each round: fix exactly what the screenshot shows, rebuild,
   relaunch. Before committing: App + Architecture tests, `--lint-skin=skins/green` (0 errors).

## Architecture of a screen

- **Scene**: a `SceneDefinition` in `GreenScenes` (layers: our package movie + any real Green movies, each with a
  host id). A flow class owns it (`FlowScene`): `Enter`/`Exit` own everything the screen needs (Don-chan slot,
  music, previews; the screen tears down what it starts — song select's background is not kept running under it).
- **Engine → movie**: the flow publishes state each frame (`movie.Publish("don.cursor", ...)`); the script reads it
  with `Wd.get`. A `*.revision` number tells the script when to redraw. Every name is registered in
  `src/Waddamburo.Lumen/Provider/WdNames.cs` (contract 2 is frozen: adding names is fine, removing/renaming is not).
- **Movie → engine**: `Wd.request("don.press", kind, slot)` for every pointer action; the flow interprets it the same
  way as keys, pad and drum. The engine keeps the cursor; the movie only draws it.
- **Art the movie can't own** (Don-chan, costume icons, the profile picture) is drawn by the engine into named native
  fills (`SetNativeFill`). The movie asks which items are visible (`don.window`) so only those get drawn.
- **Async work** (purchases, saves) runs off the frame; results go through a queue drained in `Advance`, then a
  notice line (`don.message` / shop notices).

## Movie and script conventions

- `movie.json` (format 2) starts with `//` comment lines; edit it by parsing the non-comment part and rewriting with
  `json.dumps(indent=1, ensure_ascii=False)`. Later layers draw on top. Remember skin edits need a build before a
  `--no-build` run.
- `scripts/main.as` opens with a comment describing what the engine publishes and what the page does; colours as
  named constants (`INK 0x1a1a1a, WHITE, CREAM 0xfff6e0, RED 0xef3d2b, KA 0x4cb6c6, YELLOW 0xffd21a, PURPLE 0x7a3fd0`,
  course colours).
- **Widgets, not one-off art**: `skins/green/parts` (white art tinted per use) and its classes in
  `parts/scripts/widgets.as`: `parts:button` (setSize, setLabel → width, setColour, setFocus), `parts:itemCard`
  (setItem, setTag, setLocked, setFocus, setSelected), `parts:currency`, `parts:progress`, `parts:hints`,
  `parts:dialog` (setText, setChoices, setFocus, yes/no). List script-attached parts in `"uses"`. Add a widget only
  when a second screen needs it.
- A layer's `tint` in movie.json overrides a script tint: set fixed tints in movie.json, leave scripted clips untinted.
- Sizes come from measuring the mockup's CSS; size pills/tabs from `textWidth`, never trust a fixed width to fit a
  label (English and Japanese both). Font: M PLUS Rounded 1c Black (`text.json` "green-menu"), outlined.

## Look (from the mockups the user approved)

- Taiko look: black outline + white inner rim, chunky drop, cream boards, outlined rounded kana/latin.
- Header: the screen's name on its own coloured bar (TaikOnline = purple, centred in its container); section pills
  beside it, the **selected section is red**; Back on the left.
- Currency (medals, tickets) lives in the content panel, not in the header row (it overlapped the tabs).
- Ink hint bar along the bottom with the last device's glyphs.
- Lists: owned/unlocked items first; three rows of cards, a thick rounded scrollbar; locked = white-filled lock
  with black outline; tags on cards: yellow = can buy, grey = too dear, blue = owned.
- Shops show the thing: costume goods on a plain Don-chan trying them on, songs play their preview while focused.

## Input rules

- Every screen works with drum, keyboard, pad, mouse and touch.
- Keyboard moves sound like the real drum (the same don/ka sounds as DFJK).
- Settings rows work like the game's settings: **don locks into a row, ka left/right changes it**, don again leaves.
  A pointer press on `<`/`>` changes the value at once (no "select the label first").
- Lists: drag anywhere (also between cards and on the scrollbar), mouse wheel scrolls, a drag is not a click.
- Draggable things (the puchi) hit-test their visible sprite bounds, not bones.
- Q/E cycle sections (Q backwards); Escape closes a question first, then the screen.

## Art rules (lessons)

- SVGs: keep ~2 px clear inside the viewBox for soft/rounded art (lint warns when art touches the edge — fix the
  art, no engine margin hacks). Flat fills may run to the edge.
- 9-slice (`parts:round`, pills) only for things that stretch. A true circle gets its own unsliced shape
  (`textures/dot.svg`, `circle.svg`).
- Don-chan render targets clamp UVs (costume parts bled across the texture's wrap otherwise).
- Never upscale/re-render art at runtime to fix a look problem.

## Files to copy from

- Movie + script: `skins/green/online/don/` (tabs, grid, settings rows, shop panel, dialog) and
  `skins/green/online/lobby/` (pages, cursor over choices, modal prompt, festival backdrop).
- Flow: `src/Waddamburo.App/Flow/DonRoomFlow.cs` (+ `.Shops.cs`), `src/Waddamburo.App/Online/OnlineFlow.cs`.
- Scene registration: `src/Waddamburo.Skins.Green/GreenScenes.cs`; names: `WdNames.cs`.
- Branch: Green frontend work goes on `staging`.
