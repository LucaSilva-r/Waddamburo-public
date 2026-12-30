# Frontends and features

Choose a frontend under **System → Frontend**. The game restarts after confirmation.

- **Green's frontend**: Taiko Green's screens and flow, faithful to the game (attract, entry, credit, revival, game
  over, AI battle, Waiwai, the reward shop). Its movies are the game's (`Waddamburo.Skins.Green` drives them), or
  ours in their slots with `free_movies = true`.
- **Taiko Nijiiro** (`frontend = nijiiro`) uses the first configured Nijiiro installation for its movies and
  sound banks. The entry and Song Select run our own scripts on them (`games/nijiiro/skin`), at home and on a cabinet; the
  attract, the dan select, AI battle's story and all results still run the installation's Lua screens
  (`NijiiroLuaScreen`). At home the entry also has
  Online, which opens Waddamburo's lobby (online-mode-plan.md). Configure the installation and keys before switching. Both Home and Arcade modes
  are available. The selected Waddamburo skin is saved for when you switch back.
  In Home mode, press **P** on a song to toggle a machine-wide favorite. Song Select lists Favorites
  and Recently Played when the corresponding list contains installed songs. The folder list refreshes
  on entering Song Select. Difficulty sorting keeps catalog order within each crown priority group.
  The gameplay board displays active speed, Vanish, Inverse, Random and Note Position modifiers.
  Note Position shifts the notes one lane pixel per step and leaves judgement timing unchanged.
  With Skip Song enabled in solo play, alternate the unused drum's left and right rims ten times,
  starting on the left. A skip consumes the stage and saves no score.
  Its TaikOnline pages are the shared `online/don` package and its overlays the shared `indicator/` ones (`games/shared/skin`), both with Nijiiro's
  own parts (`games/nijiiro/skin/parts`: the same names and widget methods as `games/shared/skin/parts`; keep both in step). The
  lobby's choices and public rooms are boards of the entry's own list (`games/nijiiro/skin/entry/main.as`); its rooms,
  questions and prompts are a package over that screen (`games/nijiiro/skin/online/lobby`). Entry and lobby are the same
  movies, so the entry goes on as the lobby and back without loading (`IScreenCompositions.Continues`,
  `SceneSwitcher.Continue`).
  `games/nijiiro/skin/art.json` names the installed shape each texture of these packages stands for (`NijiiroArtwork`); the
  package's SVG shows where the installation lacks it. A small picture marked `sharp` is enlarged once by the upscaler's model,
  whatever the upscaling setting, and kept in its cache. Their texts use the installation's letters (`GameGlyphs`) when the
  style is flat: coloured layers with `grow` only. An offset, blur, gradient, slant or spacing keeps our own font.
  A nine-sliced board with a pattern is never cut from the art whole (its middle would stretch the pattern): its entry
  names our vector frame, drawn in the shape's own proportions, and one period of the pattern, which lies under it at its
  own size, repeated (`LumenPlayer.ShapeFills`). Plain pills are our own SVGs.
  Nijiiro has no costume icons: `SdlDonRenderer.Portrait` draws each once from its model.
- **Waddamburo's frontend** (`frontend = waddamburo` in `waddamburo/config.cfg`): home rules, no attract loop (boot,
  then the entry with nobody joined), and only the features it offers: no AI battle, Waiwai or reward shop. Two
  players play side by side. Home only for now. **Nothing of the game's**: its own screen compositions
  (`WaddamburoScreens`: only the layers its screens show), movies from packages only (a slot without a package of
  ours is a yellow `missing: <slot>` placeholder, `LumenMovieContent.Placeholder`), and sounds from our pack only (a
  name it lacks is silent; no game jingles, no Green screen sounds). No mascot: Don-chan is Green's
  (`Game/Don`: his presentation, costumes and motions; the player's look stays account data, `Game.Scores.DonLook`).
  Gameplay skins give a lane character or none (`IGameplaySkin.Character`). The GPU model renderer stays in
  `Platform.Sdl` (`SdlDonRenderer`) as a drawing capability.

No frontend owns a feature's rules. Those live in **`Waddamburo.Features`**, which references only `Game` and
`Services` (never a frontend, a movie or the platform; `DependencyRulesTests` checks it):

| Module | Owns |
| --- | --- |
| `ShopModule` | each drum's reward shop for the credit: goods, medals, owned items, buying (with the unlock) |
| `RewardsModule` | Don Medals at a credit's end and home's "New rewards": asking TaikOnline, paying, telling it they were shown |
| `AiBattleModule` | ranks and AI-don levels, each player's standing, what a battle earns, the last battle's results |
| `DanModule` | the dojo: every `IDanCourseProvider`'s series matched against the library, the credit's course, its result, bests, keeping a passed run |
| `EventsModule` | TaikOnline's running event (Song Select's event folder, on both frontends) |
| `RankingsModule` | the online top three per course of the song under the cursor; ours read them as `scores.*` |
| `ChartHashes` | chart key → canonical hash, remembered in the score store |

A frontend calls a module's verbs and shows its state: Green's hosts turn the game's movie callbacks into module
calls; our movies reach the same verbs through the provider (`Wd`, [free-movies.md](free-movies.md)). Online rules
therefore exist once, in the module.

Dan courses come from providers like songs do from catalog providers: `OnlineDanCourses` (TaikOnline's official
catalogue, saved beside the scores) and `TjaDanCourses` (the player's own `Dani` folder in the TJA library,
[custom-tja.md](custom-tja.md)).

## Modules

A picture of the split, with what each side holds: [module-map.md](module-map.md).

A game's frontend is a **module**: code the build may leave out, with nothing of it named by the engine. Green's and
Nijiiro's are modules; Waddamburo's is the engine's own.

- `FrontendModule` (`App/Frontends`) is everything the shell asks of a frontend: its screens, hosts, skin, sounds, art,
  Don-chan, indicators, scene routes, flows and why it cannot start. `GameShell.Module` is the running one (null:
  Waddamburo's).
- A module is one folder and a repository of its own, here as a git submodule: `games/green`
  ([waddamburo-green](https://github.com/LucaSilva-r/waddamburo-green)) and `games/nijiiro`
  ([waddamburo-nijiiro](https://github.com/LucaSilva-r/waddamburo-nijiiro)). A change there is a commit in the submodule, pushed
  first, then the engine's commit that moves to it. In it `app` is its app-side code and `tests/app` that code's
  tests (compiled into `Waddamburo.App` and its tests), `Waddamburo.Skins.*` its skin project, `skin` its packages (they
  ship as `skins/green` and `skins/nijiiro` beside the program). The app side registers itself through a partial method of
  `FrontendModules`: without the folder the call compiles to nothing, so there is no reflection and no `#if`.
- A build has a module when its folder is there, on every platform; `-p:WaddamburoGreen=false` and
  `-p:WaddamburoNijiiro=false` (or the environment variables) leave one out anyway. The settings menu does not offer a
  missing frontend, and a config set to it starts Waddamburo's.
- `games/shared/skin` is no module: the menus both games' frontends show and the games never had (settings, leaderboard, search,
  notices, card prompt, the TaikOnline page, the lobby), with the parts, fonts and text styles they are made of. It is ours, stays
  with the engine and ships as `skins/shared` with either module. A module's own packages come first: Nijiiro has its own parts
  and lobby.
- What a flow needs of a frontend is asked through the shared interfaces (`IScreenCompositions.AiResults`,
  `IScreenHosts.ShowNameBoard`, `IGameArt`...) or a flag of `Frontend`, never by its type.
  CI builds without both modules, so a new reference from the engine fails there.
- Don-chan is shared: `Game/Don` (the lane character, what he wears, the movie binding) and the app's
  `DonPresentationController`; a module says where his models are.
- Not part of a module: the **songs** (the stock and Nijiiro providers, their settings, the Green import and the song sync),
  which every frontend plays. A module's own import is its own (`FrontendModule.Import`: Nijiiro's).

## Translators

A game's movie calls functions its game gave it and waits to be told things. A **translator** is a script of ours that does
that in ActionScript instead of a C# host: `games/green/skin/<screen>/translate.as`, run in front of the movie's own code, all of
which stays and runs (`MovieRescript.Translate`, in memory). `GreenSkin.Translated` lists the movies that have one (since
2026-12-28: the results, AI battle's results and standing screens, the dan and Waiwai results, the revival, the game overs, the system indicators, the boot, the attract loop, the tutorials, the name boards, the timer, the drums' legend, the message band, AI battle's panels, the reward shop, the dan course list and the gameplay lanes); each
replaced its C# binding and sound table with the same calls, sounds and pictures.

No Green screen is answered by C# functions of the game's any more. The entry and Song Select are not translated: their
whole code is ours (`games/green/skin/entry`, `games/green/skin/song_select`), on the installed movies' timelines, and asks through
`Wd` too. Only the movie viewer still gives a game's movie a `Lumen` object, one that writes its calls to the console.

- `games/green/skin/shared/translate.as` runs before each: the game's one numbering of Don-chan's motions, the name board.
- The system indicators (network, card prompt, credit line) have no C# of their own: `SystemIndicators` only advances and draws
  the movies a frontend lists (`FrontendIndicators`); the scripts read the app's state at `screen.told`, each tick before they move.
- `GreenScreenHosts.translated` is the C# side of the screens': Don-chan on stage, what the screen knows as `Wd` names, the
  requests it takes, then the event `screen.ready`, at which the translator calls the movie. A screen is over when
  `_global.isAllEnd` is set: a movie that calls its host instead has its translator set it.

- It defines what the movie calls (`_global.LumenMethod`, `flash.external.ExternalInterface.call`) in terms of `Wd.request`,
  and tells the movie with `Wd.call(name, ...)`, one of its own callbacks. A callback the movie lacks
  (a typo, a damaged install) is said once and skipped in the game; the tests and `eng/flow-smoke.sh` fail on it.
  One that only some of the game's skins have is asked for first: `Wd.callable(name)`.
- The engine side publishes `Wd` names and takes requests; it knows none of the movie's functions. What it lacks is a new
  name in `WdNames`, useful to any skin, not one for the movie.
- A bank's cue plays as `Wd.request("sound.play", "SE_RESULT#3")` (Green's sound set), a music track
  as `Wd.request("screen.music", "JINGLE_RENDA")`.
- The gameplay lanes' translators are in `games/green/skin/enso`, listed by role (`GreenSkin.TranslatedLane`: every side's,
  character's and mode's variant of a movie is told alike). They hear what the lane publishes for any skin (`play.*`,
  `note.shown`, `kusudama.*`); `screen.ready` comes once a lane is built, and again when it is built again on the same movies
  (a seek back): set the movie up again, but listen once. The notes, their flights and the hidden visuals stay in C#: the
  engine makes and steps many of them a frame.
- A clip a callback creates runs its own code when the listener ends: what that code exports is called from a second
  listener (`enso/score_add`).
- An `onEnterFrame` of ours runs after the frame's clips have moved: a call there shows its first step a frame later.
- Keep its variables inside a function: it shares the root timeline with the movie. It runs once, also when the root loops.
- One translator, `games/green/skin/intermission`, covers the screen with the rainbow, the fade, the dan covers and the shutters
  (`transition.*`). `IntermissionOverlay` plays a movie's first frame as it loads it, so its listeners (and the shutters'
  `Close`) are there before it is told to cover.
- Nijiiro's gameplay movies have theirs in `games/nijiiro/skin/enso`, its indicators in `common` and all its loading screens one in
  `loading`, in a folder named after the movie
  (`NijiiroGameplaySkin.TranslatorOf`; the backdrops, dancers and crowds, whose movies are many, share one each and tell which
  they are by `_root._url`), with `games/nijiiro/skin/shared` before each. Its movies have neither code nor callbacks (the game drove
  them from its program), so these scripts play the movies' own labels. The notes, their flights and the roll pictures stay in
  C#, as Green's do, and so does the name plate, which its menus share.
- `LumenPlayer.Translated` tells such a movie from one of ours where the engine must (drum presses tick on our screens).
- To check one: `WADDAMBURO_EDGE_LOG=file` before and after, comparing the movie's `in` lines, `don` and the sounds.

## How it stands

- Flows: each frontend has its own flow table. Waddamburo's has its own boot (`WaddamburoBootFlow`: to who's playing
  and the entry) and results (`WaddamburoResultFlow`: results, then the next song or the course list); the entry, Song
  Select and gameplay flows are the engine's and shared. What differs is asked of `Shell.Frontend` (`Frontend`: game
  movies, game sounds, mascot, attract loop, Waiwai, AI battle, rewards), never of the setting. The results' provider
  names are the engine's (`Game.Flow.ResultNames`).
- `GameMovies` says only whether the game's movies may load. How a frontend's screens behave is declared beside it, with a
  skin of ours as the default: `TakesPointer` (their own buttons; else the engine's corner buttons, the touch drum, a click
  is a don), `LayoutRules` (layouts, the 4:3 squeeze, hidden visuals: a game's own layout folder, 4:3 numbers and visuals), `JoinsThroughEntry`, `FolderFirst`, `RollBoard`. A new
  difference between frontends is a new such property, never a second meaning of an old one.
- Screen hosts are the frontend's own: `GreenScreenHosts` (Skins.Green) for the game's movies, `WaddamburoScreenHosts`
  (App/Frontends) for ours: no bindings, only the engine's sessions (entry, Song Select) and when a screen ends.
- Waddamburo's "who's playing?" is the player setup per drum (`WaddamburoSetup`, `seat.*`).
- Green's traced compositions are `GreenScenes` (Skins.Green); Game's `FlowScenes` keeps the shared screen ids.
- Waddamburo's gameplay screen has the gameplay roles only (lane, gauge, every note kind, rolls, balloons, hit
  effects, combo, song info, name board) at the layout's places, none of Green's scenery
  (`GameplaySceneComposition.IsGreenDecoration`), no song skins. Its roles and places are still the game's gameplay
  contract (Green's composition filtered) until our movies need their own.

## Arcade rules: engine, frontend, skin (decided 2026-12-02, not built)

Who decides what, once Waddamburo gets an arcade mode of its own:

| Layer | Owns | Examples |
| --- | --- | --- |
| Engine (cabinet) | the arcade mechanics, set by the operator in the service menu | coins and credits, free play, songs per credit, timers running or frozen, the first-song-fail revival, no continues, bookkeeping |
| Frontend | which features exist and the starting values of the engine's rules | Green: AI battle, Waiwai, the shop, the game's timer lengths and stage counts; a Waddamburo arcade its own |
| Skin | presentation only: shows the engine's state, says what it can show | reads `credits.*`, `timer.*`; has an attract movie, a revival screen |

- A rule never comes from the skin. A skin lacking a screen a rule needs gets the engine's placeholder, or the feature
  is off and the service menu says why.
- Green-only behaviour is a Green starting value or a Green feature, never a skin setting (Show Oni is Green's Song
  Select; timer freeze is an engine rule both can use).
- Timer freeze and Arcade HUD sit on the TAIKO GREEN settings page for now only because Waddamburo has no arcade; they
  move to the cabinet pages when it does. The attract volume's check (`Frontend.Attract`) mixes the rule (attract when
  idle) with the skin's ability (an attract movie).

Not built yet on purpose (no Waddamburo arcade to shape it). When it starts:
1. Gather Green's arcade values (timer lengths, stages, revival, continues, attract when idle) into one `ArcadeRules`.
2. Each frontend gives its starting values (Green's = the game's); the service menu overrides them.
3. Each frontend runs its own flow table over the same rules, as the flows already do.
4. `skin.json` says which optional screens it provides (attract, revival, tutorial); the engine checks that against
   the rules.

## Open

- The resume countdown (`App/Home/ResumeCountdown`) is shared: Green's timer through its callbacks with Green's count
  cues, ours through timer.left, silent (Waddamburo has no sounds of its own yet).
- Waddamburo's art: every slot has a package of ours now, most with placeholder looks (boxes, plain text). Real art
  waits for the Lumen editor to be finished, so packages can be drawn rather than hand-written.
- Waiwai, revival and tutorials stay Green's (Waddamburo has none of them yet).
- Android builds (JDK 21) with SkiaSharp's natives in the APK (arm64, x86_64), not yet run on a phone; the iOS lock
  file is stale (needs the iOS workload, on the Mac).
