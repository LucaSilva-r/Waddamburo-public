# Free movies: the engine as provider, movies as presentation

Waddamburo must run with no Bandai file, scripts included (user, 2026-11-10). Every screen is a movie; the game's
movies are the user's Lumen files, ours are **packages** (JSON, PNG/SVG, ActionScript 2) in `movies/`, the
[waddamburo-skin](https://github.com/LucaSilva-r/waddamburo-skin) repository as a submodule.
Our movies are not drop-in copies of the game's: they read the engine through a **provider** (`Wd`), and the game's
movies are driven from the same data by an **adapter** in `Waddamburo.Skins.Green`. This is the final design (user,
2026-11-12, confirmed 2026-11-14). The movie editor has its own page: [movie-editor.md](movie-editor.md).

## State (2026-11-15)

Runs on our movies alone, on an empty data directory, and in arcade on the real data with `free_movies = true`:
boot → attract → entry (mode menu: normal, dan) → song select → rainbow → song → results → revival / next song /
game over → attract; the dan dojo (dan select, course, between-songs card, dan gauge and panel, dan results). Art is
placeholder (SVG boxes, text fields, synthesised sounds). User-checked at home and in arcade (credits, card pairing,
revival, a real course).

| Part | State |
| --- | --- |
| Gameplay screen | on the provider; the game's movies behind the adapter, every mode (normal, dan, Waiwai, AI battle) |
| Entry, song select (rows), dan select, results, revival, game over, dan results | ours, on the provider with requests |
| Intermissions | rainbow, fade, shutter, dan covers on the transition protocol |
| Indicators: `msg_coins`, `network_icon`, `time_counter`, `msg_banapass`, `player_name` | ours, on the provider |
| Sounds | engine names → skin sets (`GreenSoundSet`, `SoundPack` / `sounds.json`), drums by the engine |
| Boot, logo, title, notice, tutorial | small callback-era packages (`_global.is_end`, `Command("End")`, `isAllEnd`) |
| Waiwai, AI battle screens | names published, no movie of ours yet (stand-ins) |
| Everything else (the `indicator` legend, themed backgrounds, ...) | an empty **stand-in** (below) |

**Next: [Zero Bandai dependency](#zero-bandai-dependency-the-skin-interface)** (steps 1-4 done, 5 started: see its
Progress). Then song select
step 2 (big panel `selected.*`, the course panel with a cursor per drum and `tone.choose`), `tree.search/sort/group/
filter`, images (`Wd.fill`), rankings (`scores.*`); our Waiwai and AI battle movies; the boot movies on the provider.

## The line

**The engine owns truth. Movies own presentation.**

| The engine, never a movie | A movie |
| --- | --- |
| Rules: judgement, score, gauge, timing, what counts as a clear | How any of it looks, moves and sounds |
| State: who plays, which song and course, credits, options | Layout and animation; which sounds to ask for |
| Files, network, accounts, the audio clock | Navigation *inside* a screen: a cursor, a list, a dialog |
| What happens next: it decides on every request | Asking: "start this song", "go back", "join this drum" |

Not a matter of taste: server rescoring, replays and online play each need a play to mean the same whatever was on
screen. A movie that could change a score breaks all three, so no movie can. Also:

- A movie cannot read files or reach the network. A skin is something people download.
- Notes stay drawn by the engine through the note movies' clips: timing-critical, too hot for the script VM.
- Movies stay thin: AS2 is poor for large logic (the game's song select is 45,000 instructions). A script should be
  mostly "when this changes, show that".

## Decisions

- **Movies stay scripted** (user, 2026-11-10): behaviour lives in the movie, so artists change a screen without an
  engine build. **ActionScript 2**, compiled to the AVM1 the interpreter runs: one VM, so practice seeking and state
  restore keep working (`modchart-design`'s reason for no second VM).
- **Bandai movies are never converted to files**; they load in memory. Packages hold original work only.
- **Every mix works**: any movie of ours among the game's and the reverse. The engine tells a movie of ours by
  capability: a movie whose string table names `Wd` (none of the game's 701 does) uses the provider from creation
  (`UsesProvider`); the adapter leaves it alone and the hosts skip the game's calls on it.
- **The game's movies' workarounds are frozen** (Lumen patches, by-name reaches, the key filter, the home setup
  overlay): Bandai-only, in `Skins.Green`. Our movies get the same features natively through the provider.
- **No skeleton packages** (2026-11-14). A movie with no package of ours is an empty stand-in. Generated callback
  skeletons encoded the game's contract and were removed; the lab's generator (`tools/contract/contract.py
  --skeleton`) makes one only when work on that movie starts, and it is then written on the provider.
- Later (user, 2026-11-11): Waddamburo in a folder of its own (same layout), and a skin setting that points at a Taiko
  Green USRDIR, making the game's movies an optional skin.

## The provider

Movies **pull**; the engine does not push to movies it knows by name.

1. **State**: values under stable names. `Wd.get(name)`; `Wd.on(name, fn)` is told the current value at once
   (undefined while there is none), then every change.
2. **Events**: things that happen at a moment (`note.judged`, `song.ended`). `Wd.on(name, fn)` gets the arguments.
   Events, not polling, are the main route.
3. **Requests**: `Wd.request(name, ...)` asks; the engine decides. Returns true when taken; a refusal is no error in
   the movie, and why is printed and edge-logged (unknown name, a state asked as a request, no screen taking requests
   from this movie, another screen's request, or the screen's own reason).
4. **Lists**: a name with a value per place (`WdKind.List`): `Wd.get(name, index)`, `Wd.on(name, fn(index, value))`.
   The length is its own state (`dan.exam.count`); a removed place is told as undefined, so a movie follows adds and
   removals from the same listeners. Engine side `PublishItem(name, index, value)`.
5. `Wd.has(name)`: whether a name has a value (e.g. a mode's extras).
6. `Wd.changes()`: a count of the changes to the values published to the movie (`music.*` left out: they change every
   frame). A screen that redraws only when something changed compares it with last frame's instead of reading every
   value it shows.

```actionscript
Wd.on("play.combo", function(combo) { self.number.text = combo > 9 ? "" + combo : ""; });
Wd.on("note.judged", function() { self.value.text = Math.round(Wd.get("play.accuracy") * 100) + "%"; });
Wd.request("song.start");
```

**Names**: `WdNames` (`src/Waddamburo.Lumen/Provider/WdNames.cs`) is the one list (name, kind, type, scope,
description), and the reference for skin makers; this page does not repeat it. A name not in it is reported once,
naming the movie; publishing one not in it is an engine error. A name cannot be both a list and a request
(`row.opened` vs `row.open`). Names under `library.` and `mode.` are avoided (translation-key prefixes the language
file tests scan for). Skin makers get as much current state as they may need (user, 2026-11-14).

**Two drums**: one set of names, optional last argument for the player. A movie gets its own drum's by default, so a
part made once serves either drum; `Wd.get(name, 2)` / `Wd.on(name, fn, 2)` name one (1 left, 2 right). A movie both
drums share gets player 1's. The second drum's and Katsu-chan's parts (`base2p`, `katsu1p`, `katsu2p`) load the first
drum's packages (2P art layout not done: the lower gauge overlaps the upper lane).

**Runtime extras** our movies have and Lumen never had: SVG textures, text fields drawn by the engine (no glyph
textures; no text colour yet), `attachMovie` / `removeMovieClip` / `getNextHighestDepth` (sprites need `export`:
spawn clips as needed, no fixed pools; gotcha: a `stop()` on frame 0 of an attached sprite runs after the caller's
`gotoAndPlay` and freezes it). Missing in the runtime: `String.toUpperCase`; AVM `trace()` output is discarded (test
scripts with `ReadScriptValue` unit tests, `FreeTimeCounterTests`).

**Drums** (2026-11-15): `drum.hit(side, part, drum)` is an event of every screen. In a song the lane tells it to its
drum's movies; on a menu screen of ours the shell tells every movie of the screen each drum's hits, per drum, and
plays their feedback itself (`ui.don`, `ui.ka`; the game's menus play their own). A drum's own movie hears its drum;
another movie hears player 1's with `Wd.on("drum.hit", fn)`, or each drum with `Wd.on("drum.hit", fn, 1)` and
`fn, 2`: a cursor per player (the course select). Our entry, song select, dan select and results read the drums
this way; none reads keys any more.

**App and session state** (2026-11-15): every tick the shell tells each movie of ours on stage (the screen, the
indicators, the intermission) `screen.name`, `credits.freePlay` / `count` / `service` / `toJoin` / `shown`,
`network.state`, and per drum `player.joined` and `player.name` (`GameShell.publishAppState`; a movie hears only
changes). Our `indicator/msg_coins` (the credit line, each drum's name or join prompt) and `indicator/network_icon`
read them; the game's indicator code (`IndicatorParts`) leaves a movie of ours alone and counts
it as ready, and the home setup's name tags are not drawn over our entry.

Then: `timer.left` / `timer.shown` (the entry's and song select's countdown as their hosts run it; the pause menu's
resume count), `song.stage` / `song.finalStage` (session scope) for song select's tab, `card.accepting` / `code` /
`codeSeconds` / `player` (a cabinet's website pairing). Our `time_counter` (rewritten on these), `msg_banapass` (the
pairing code or the paired player; the engine's own pill steps aside for it) and `player_name`: the engine tells each
front-end board its own drum's `player.name` / `player.joined` (it laid the boards out: `FlowScenes.BoardSide`; the
entry's centre board shows a paired card's player, and on Waddamburo's frontend a board's `avatar` fill slot gets the
account's avatar); in a song the lane does. The game's code leaves all three alone
(`GuestNameBoard`, `ResumeCountdown`). Fix on the way: an app-scope name no longer makes a movie a drum's own, and
reads of app names never redirect to player 1.

Cards on our entry (user-checked 2026-11-15): our entry has no card dialog, so the drum that joins takes the card
waiting (`EntrySession.ClaimCard`; Green's entry asks `card.take`), and the waiting card's player shows on the centre board
and the card prompt. To adjust later (user): how a card's player chooses their side; a card arriving after every drum
joined as a guest is not given to anyone.

**The end of a credit** (2026-11-15): the revival drum roll is the engine's rule now (`RevivalChallenge`, Game:
the player's hits against the norma in a time limit; ponytail: norma 40 and 10 s are guesses, the game's movie
timed it itself), told as `revival.norma` / `hits` / `timeLeft` / `result` (scope retry); a screen of ours asks
`revival.done` after showing the outcome. The end-of-credit screens (normal and dan) ask `gameover.done`. A dan
course's results get its totals as `result.*` under the player's drum, `dan.passed`, `dan.songsPlayed`, the
requirements' final values on the `dan.exam.*` lists and per-song lists (`dan.songTitle`, `dan.songGood` / `Ok` /
`Bad`), and end with `result.continue`. `screen.name` says `retry` and `gameover`. Ours: `enso_result/retry_game`,
`reward_shop/shop_gameover`, `dani_result/dani_gameover`. User-checked in arcade (2026-11-15): revival both ways, a real course's results.
Since 2026-12-01 (Drumhead dan dojo) a course's results are `enso_result/result` (it reads `dan.passed`: rank, 合格 /
金合格 / 不合格, exams and songs in its panel) and the dan transitions are the rainbow and the shutter. Dan select is
the song wheel (`song_select/song_select`, `screen.name` danSelect): series folders and their courses on its rings,
`row.rank` / `row.medal` (the player's best pass) on the spokes, the course's songs (`chart.*`) and exams in place of
the course crests, and a confirm prompt before `course.start`. The in-song panel reads `dan.songTitle` too.

**Waiwai and AI battle** (2026-11-15): their rules raise events (`WaiwaiVoltage`, `AiBattleProgress`), the game's
movies are told by `GameWaiwaiMovies` / `GameAiBattleMovies`, and every movie of ours on the lanes gets names:
Waiwai's `play.voltage`, `play.voltageNorma`, `waiwai.section` (together, solo), `waiwai.soloist`, event
`waiwai.normaReached`; AI battle's `ai.sections`, `ai.section`, `ai.progress`, `ai.needle`, `ai.emotion`, per side
(drum 1 the player, drum 2 AI-don) `ai.good` / `ok` / `bad` / `rolls`, the list `ai.won`, events `ai.sectionCue`,
`ai.sectionEnded`, `ai.result`. Their results: `result.waiwaiGauge`, `result.duet`, list `result.rareHit`;
`result.aiWon`, list `result.aiSectionWon`, `result.aiRank`, `result.aiRankAfter`, `result.aiWins`. No movie of ours
for these modes yet. With this the game's side is behind the adapter for every mode. Proof: the user's recorded
session (lab `captures/waiwai-ai/`) replays through both modes; its game-movie lines vary run to run with the play
itself (live autoplay and AI-don's bot are not frame-exact under replay), so the guarantee is the adapter ignoring
names it does not handle.

### Scopes

**A check, not a wall** (user, 2026-11-12). One API, every name always callable; a scope only says when a name has a
value. Outside it the name reads undefined, and the editor (and a planned language server, `Waddamburo --lsp` with a
thin VS Code extension) warns where it is written. A mistake shows an empty field, not a broken movie.

| Scope | Live | Holds (examples) |
| --- | --- | --- |
| `app` | always | clock, credits, network, `transition.*` |
| `session` | first join to the credit's end | `player.*`, the mode chosen |
| a screen: `entry`, `select`, `play`, `result`, ... | while that screen is up | `select.timeLeft`, `play.score`, `result.*` |
| `note` | one roll's own movie | `note.length`, `note.hit` |

**From the first line** (2026-11-29): what a screen knows when it opens is on its movies before their first frame
runs (`LumenGameSceneLoader.Prepare` → `GameShell.prepareMovie`: the app state, then `FlowScene.Prepare`, e.g. the
results), so a script reads it at the top of `main.as`; no waiting a frame. `screen.from` says which screen came
before (the song wheel grows from the results' drum). A live skin reload (`Swap`) carries the old movie's values the
same way. ponytail: song select's and the entry's name boards are still told on the screen's first tick.

Scopes nest: an inner one sees the outer ones. Modes **add** names to a screen, never multiply screens (`dan.*`,
later AI battle and Waiwai extras); a movie asks `Wd.has` for a mode's extras. Results are their own scope, filled
from the finished play. **Nesting**: the scope belongs to the movie the scene places; its child clips, attached
sprites and movies loaded into its clips ask the same. Not built: a package declaring its scope in `movie.json`
(`"for": "play"`, `"needs": ["player"]`), the editor's list of live names, the language server.

### Requests

`WdRequests(screen)` (`Waddamburo.Lumen.Provider`) is one screen's table: its flow says what each request does
(`Handle`) and installs it on the screen's movies; anything else is refused with the reason. Built:

- Entry: `player.join(drum)`, `session.start(mode)` (`normal`, `dan`); states `player.joined`, `entry.timeLeft`,
  `entry.setup`. What only one frontend's entry asks is taken by its screen (`IEntryScreen.Take`): Green's `timer.set` /
  `timer.run`, `legend.set`, `costume.wear`, `costume.icon`, `card.take`, `don.motion`.
- Results: `result.continue`; states `result.*` per drum.
- Select (dan select and song select): `rows.window`, `select.row`, `row.open`, `row.close`, `course.start`,
  `song.start`.

### Song select: one library tree

Song select as versatile as osu!'s (any number of charts per song, much data shown), and universal: the game's spine
carousel and an osu!-style list are two skins over the same data (user, 2026-11-14).

- **The tree**: folders (holding folders: library, genre, collection, search results), songs (holding their
  charts: a stock song's courses, an osu! set's difficulties), and dan courses as special songs (their charts are the
  course's songs; the rules from `dan.exam.*`). The dojo is a folder like any other, series as subfolders. How the
  tree is cut (group, sort, filter, search) is the engine's, on request.
- **What a movie reads**: one flat list of visible rows, osu!-style: a folder or song opens in place, its nodes under
  it one level deeper. `rows.count`; lists `row.kind`, `row.depth`, `row.opened`, `row.title`, ... (windowed); the
  cursor `select.row` and `selected.*` for the big panel; later rankings `scores.*`.
- **What a movie asks**: `rows.window(first, count)`, `select.row(i)`, `row.open(i)` / `row.close(i)`,
  `song.start()` / `course.start()`; later `tree.search/sort/group/filter` (not `library.`), `scores.scope`,
  `select.random`. Live library changes are the same list events.
- **Images** (proposed): an image name whose value is a key the engine can draw, `Wd.fill(clip, name[, index])`.
- Built: `LibraryRows` (`Waddamburo.Game.Library`) and our dan select on it (step 1, user-checked); our song select on
  the same rows over the whole library (step 2, awaiting check). The game's song select keeps its host and patches,
  frozen.

## The game's movies: the adapter (`Waddamburo.Skins.Green`)

Everything that drives the game's movies lives in `games/green/Waddamburo.Skins.Green` (`Screens/`, `Patching/`,
`Gameplay/`, `TaikoNoteFaces`, `TaikoDonPresentation`, the
flight pool), as stock songs live in `Providers.Stock`. Only the App references it (`DependencyRulesTests`). The
engine never names a game movie, callback or label; it publishes names, and the adapter subscribes like any movie
and translates, more and more of it in ActionScript in front of the movie (frontends.md, Translators): (`play.score` → `SetScore`, `drum.hit` → `SetTaikoHit`, `play.branch` → `SetBranch` / route bubble,
long-note events → the balloon's and kusudama's calls, `transition.phase` → the rainbow's labels, ...). The reverse
too: a game movie's `NotifyEndCourseSelect` becomes the same start one of ours requests.

Rule: new code driving a game movie goes in `Skins.Green` from the start. Unexpected game-movie calls are answered by
feeding it the game's data and order, never by filtering the call host-side.

Known awkward parts: state kept inside the game's movies (its song select's cursor and course) is read back by the
adapter; callbacks with no general meaning (costumes, cards, coins) stay adapter-only until one of ours needs them.
Still by name: whether the rainbow's title is on screen (`scene_change_song_name`, to stop the preview).

**Where the moves stand**: (1) gameplay: done, including dan panel, long notes, transitions, between card, board
setup, note faces, song info, lane label jumps, flight pool, Don-chan (the lane still calls Don directly). (2) menus,
one screen at a time as it gets requests: entry and results done, dan select done, song select in progress. (3) the
end check without `Skins.Green`: done, see "Zero Bandai dependency".

### Proof that nothing changed

Each move is proven by recording what crosses every movie's edge (`WADDAMBURO_EDGE_LOG=<file>`) before and after:

- `--play=<tja> [--play-players=2] [--screenshot=x.bmp]` (headless, ~12 s on "Test Charts/Note Kind Check"):
  compare `cut -f2-` per movie; `play.beat` differs run to run (audio thread, expected).
- The empty-directory benchmark (`WADDAMBURO_BENCHMARK_ATTRACT=2 Waddamburo <empty dir> --benchmark`, 1P and 2P): the
  free regression run.
- Dan, Waiwai, AI battle and transitions are not reached by either: recorded user sessions replayed with `--press`
  (lab `research/contracts/logs/`), or the user drives the window.
- Windowed hitch check: `WADDAMBURO_HITCH_TRACE=1` with `--play`, count "Frame hitch" lines.

## Sounds (user, 2026-11-14)

Three layers, split by what each knows:

1. **Decoding and playback: the engine, generic.** A codec is not a skin: ATRAC in NUB containers is needed by the
   stock Green songs and by libraries from other console versions (catalog providers), as are other old formats. The
   native decoder and vgmstream, the mixer and its buses, the voice and coin rules (`SoundBank`, App) take a
   **`SoundSource`**: a file or one stream of a container, plus its settings. Container readers stay format readers
   (`Waddamburo.Formats.Audio`: `NubCueDelay`, `NuSoundBankCatalog`).
2. **Which sound, as authored: the skin's `ISoundSet`** (`Waddamburo.Game.Sound`). `Describe(SoundRequest)` answers
   an engine name with zero or more `SoundCue`s (source + bus). A source's `SoundSettings` (gain, pan in degrees,
   pitch in cents, leading silence) are plain numbers the engine applies; the game's are read from each NUB bank's
   header (`GreenSoundSet`, in `Skins.Green`, read when first decoded, off the frame), a skin of ours writes them in a
   `sounds.json` beside its files (not built):

   ```json
   "drum.don":   { "file": "don.ogg" },
   "drum.don.2": { "file": "don.ogg", "pan": 30, "pitch": 20 }
   ```

3. **When it plays: the engine's rules, by name.** The engine asks for `drum.don`, `combo.voice`, `banner.clear`, ...
   with a `SoundRequest`: `Side` (0 left, 1 right when two players' sounds are kept apart; null centred, also when
   panning is off), `Tone`, `Variant` (a number the name takes: the combo), `Mode` (`waiwai` when the mode changes
   the sound). How a side or a tone sounds is the skin's: Green has `_L` / `_R` / `_C` banks and own cues per player
   (+1 / +2); a skin of ours may give the same file a pan or a pitch. Rules such as AI-don's silent lane, the muted
   demo and roll voices off stay in the engine (`GameplaySounds`).

**Player choices.** A player picks a drum sound in the course select: `ISoundSet.Tones` is the skin's list (names
for a selector, Green's six 音色), a player's tone is an index into it, kept per player for the session, and every
request for that player's drums carries it. Our movies: a list name for the tones and a select-scope request to
choose one (with its preview sound), to add with song select's course panel; `player.tone` already says the choice
during a song. The game's course select keeps choosing through its own calls; the adapter writes the same per-player
setting.

**Our movies** will ask for sounds with a request (`sound.play`, a name of the skin's set) once built; the game's
movies' `RequestSE(bank, cue)` is played as `GreenSoundSet.Cue(bank, cue)`.

Built (2026-11-14): the types (`SoundSource`, `SoundSettings`, `SoundCue`, `SoundRequest`, `ISoundSet`),
`GreenSoundSet` (bank cues with header settings, music, the gameplay names; `GreenSoundSetTests`), `SoundBank`
playing sources, gameplay's sounds asked by name. Then: `ISoundPlayer` (Game; `SoundBank` implements it), the game's
screens' sounds in `Skins.Green/Sound` (`GreenSounds`: bank cues and tracks as its movies ask for them; the attract,
entry and song select, results, retry, game over and Waiwai results controllers; `CountdownCues`), and every sound
the App plays by engine name (`GameSounds.Play`, `PlayMusic`, `PrepareMusic`, `Clip`, `PlayCoin`): `ui.don` /
`ui.ka`, `coin.insert` / `coin.service`, `select.join`, `select.dan`, `dan.finished`, `player.refused`,
`music.dan`, `music.tutorial(.waiwai/.ai)`, `music.result(.waiwai/.ai)`, `music.remind`, `attract.exit`, `click.accent` / `click.beat`. Sound names avoid the translation-key
prefixes (`menu.`, `setup.`, `calibration.`, ...: `LanguageFileTests`). No game bank or track name is left in the
App or the engine.

Then (2026-11-15):
- **Packs** (`SoundPack`, Game): a folder with `sounds.json` and its files. Lookup per request: `name@mode`,
  `name@tone{t}@side{s}`, `name@tone{t}`, `name@side{s}`, `name@{variant}`, `name`; an entry is one sound or a list
  played at once, with `file` (must stay inside the folder: skins are downloaded), `bus`, `gain`, `pan`, `pitch`,
  `delay`; `tones` lists the drum sounds. A name a pack lacks is asked of the next set down. The chain
  (`GameShell.createSounds`): the user's pack in `USRDIR/waddamburo/sounds`, the skin's (`movies/sounds/`, in the skin
  submodule, copied beside the executable; then the user's or in-development skin's) when `free_movies` is on or there is no game sound data, then the game's
  (`GreenSoundSet`), or silence. A source's cache key has a `Variant`, so one file with two settings decodes twice.
- **Our placeholder sounds**: `movies/sounds/*.wav` (in the skin), synthesised by `tools/sounds/placeholder_sounds.py` (drum don and ka,
  a second tone pitched up, menu ticks, coin, calibration clicks). Everything else is silent on our skin for now.
- **`sound.play(name[, drum])`**: the first request of scope `app` (`WdRequests.App`, asked by every movie whatever
  its screen): the skin's sound of that name, for that drum's side and tone, else centred.
- **Tones on our song select**: `tone.count`, the list `tone.name`, `player.tone` per drum (scope now `session`),
  and the request `tone.choose(tone, drum)` (sets the player's tone for the session and plays its `drum.don`). Our
  song select movie does not offer it yet: it comes with the course panel.

## Characters (proposal, 2026-11-15)

Goal (user, 2026-11-15): Waddamburo gets characters of its own; every skin draws characters through one engine API,
and every costume Don-chan has in Green stays available, so profiles carry over and skins have a stable interface.
Split as for sounds: the engine says **who** a player is and **what** their character does; the skin **draws** it.

1. **The look is engine data.** `CharacterLook`: a character id (`don` now; `katsu` and ours later), the costume
   slots Green has (whole costume / kigurumi, head, body, face paint, puchi), face/body/limb colours, the dan rank (the
   dan costume). Costume ids keep Green's numbering: profiles (and TaikOnline) already store them, so they are the
   stable catalogue. An engine `costumes.json` (id → slot, name) lets menus list costumes without any skin. Today's
   `DonLook` / `DonCostume` become this, renamed.
2. **What the character does is an engine vocabulary**, never a skin's motion name:
   - states (looped): normal, cleared (gauge past the clear line), soul (gauge full), Go-Go, holding a balloon or
     kusudama; on menus: waiting, chosen, results cleared / failed / full combo, revival, game over;
   - moments (one-shots): hit, combo milestone, balloon pumped / popped / failed, kusudama, full combo, cleared,
     failed; on menus: joined, decided, cancelled, costume changed.
   The engine publishes them per drum on the provider (`character.look.*`, `character.state`, the `character.moment`
   event), so a character movie of ours needs nothing else.
3. **The skin draws**: an `ICharacterSet` (like `ISoundSet`) says which characters and costumes it has and makes a
   view per player and screen (a layer to compose, tint, a modchart's turn). Green's: the don3d model (today's
   `DonPresentationController`, `TaikoDonPresentation`, `DonLumenBinding`), mapping the vocabulary to its motions
   (`don_full_combo`, ...). Ours: a character package (a movie per character, costume parts as variants keyed by
   costume id). A costume a skin lacks draws its default part, so any profile renders on any skin; packs chain as
   sounds do (the user's, ours, Green's).

Steps: (a) the gameplay lane talks to an engine `ILaneCharacter` with the vocabulary (with the lane move, 5c-6);
(b) the menus' Don calls (the bindings' `DonMot`) become moments; (c) the provider names; (d) the costume catalogue
and our first 2D Don. Open: our characters 2D (movies) or 3D; who draws the costume art and under what licence.

## Packages

```text
movies/<archive folder>/<movie>/     e.g. movies/indicator/time_counter/
  movie.json        frame rate, textures, shapes, texts, sprites, labels, scripts
  textures/*        PNG or SVG
  scripts/*.as      ActionScript 2
```

**Where a movie comes from** (`DirectoryLumenMovieContentSource`), first hit wins: the user's
`USRDIR/waddamburo/movies/…`; the engine's own `movies/` beside the executable (copied by the build: rebuild after
editing a package before a `--no-build` run) when `free_movies = true`; the game data's archive; the engine's own
when the game data has no such archive; else an empty **stand-in** (`LumenMovieContent.Empty`, `LumenPlayer.StandIn`)
named once in the log, which takes every callback and every label seek. Nothing of the game data is required to
start: no Don-chan data, he is not drawn; no sound data, silence; no `ensolayout.bin`, `EnsoLayout.Standard` (the
game's arrangement, so parts of ours and the game's mix; our movies are authored in each part's own coordinates).

**`movie.json`** (`Waddamburo.Formats.Package.MoviePackage`; comments and trailing commas allowed; sample in
`samples/movie-package/bounce`):

- `format` (2; 1 still loads), `frameRate`, `root`, `textures` (name → PNG or SVG file; an SVG is drawn once at load
  at its own size: author it at twice the shown size). Leave two clear pixels round soft-edged art inside the
  viewBox: art that touches the image edge loses its smoothing there (a flat side on a circle). Art meant to fill its
  image and be stretched (a flat square, a background) fills it to the edge. Lint warns about the first kind. Clear
  pixels take the art's colour when drawn (SvgTextures.Bleed), so light art gets no dark fringe.
- `texts`: name → `rect`, `size`, `align`, `color`: a box a script fills, drawn by the engine's text renderer.
- `shapes`: name → `rect`, `texture`, optional `uv`. One textured quad; without a texture a slot the host draws into.
  A shape and a sprite cannot share a name.
- `sprites`: name → `frames`, `labels`, `layers`, `scripts` (frame or label → file), `export` (linkage name for
  `registerClass` / `attachMovie`); the movie's `classes` run once before anything is placed.
- A layer: one character at one `depth`, instance `name`, `blend` (`normal`, `add`, `multiply`, `screen`), `masks`
  (n layers above it), `keys`, `from` / `until`.
- A key (format 2): `frame` and only the channels it names (`x`, `y`, `scaleX`, `scaleY`, `rotation`, `alpha`,
  `tint`); each channel runs between its own keys by the first one's `ease` (`in`, `out`, `inOut`, linear) or `hold`.
  Format 1 keys hold every channel; the editor upgrades on open.
- A sprite's `layout` (2026-11-29, `MovieLayout`, `LumenPlayer.Layout.cs`) places its children as CSS's flex box:
  `{"direction": "column" | "row", "box": [x, y, w, h], "justify": "start" | "center" | "end", "align": ...,
  "gap": 4, "background": "bubble", "padding": [l, t, r, b]}`. After each tick's scripts, children (in depth order) go
  one after another along the box, each at the start, centre or end across it; a hidden child or an empty text takes no
  room. A child's size is what it draws: a text field its text as laid out (`LumenTextSurface.Measure`, the native
  measure; its own box without one), a container its box. `background` names a child stretched behind the others
  (grown by `padding`), so a pill hugs its text. A script still moves the container; the layout owns its children's
  places. A row reacts to the stage's width (2026-12-03, [layout-plan.md](layout-plan.md)): `"stage": "left" |
  "right" | "both"` moves that side of the box with its stage edge (keeping its 1280 margin), the width kept between
  `minWidth` / `maxWidth` (the following side holds); when the children don't fit, the gaps shrink to `gapMin`, then
  children with a layer `"shrink": n` (to their `minWidth`) by their x scale; with room, children with `"grow": n`
  (to `maxWidth`). Any layer may `"fit": {"span": [x0, x1], "y": 360, "minScale": 0.5}`: drawn scaled evenly so the
  span fits the stage (never above 1), moved in if it still crosses an edge. ponytail: no wrapping rows, horizontal
  text only, an anchored ancestor's shift is not taken off a stage row's box.
- Interface size (2026-12-05): `ui.scale` (1 to 2; Settings › Display › Interface Size, Auto = from the window's
  height in points, about 1.5 on a phone). A layer's `"fit": {"ui": true}` draws it that much bigger about its own
  origin (a left-aligned text grows from its left edge, a right-aligned one from its right); with a `"span"` it grows
  as far as the span still fits (and `"height": [top, bottom]` the stage's 720). Rows are scripted: their heights and
  the words' places times `ui.scale` (Drumhead's settings). Overlay movies get `ui.scale` too. `"about": [x, y]` grows it about
  that point instead (its parent's units, moved with its anchor): layers sharing a point grow together, gaps included
  (a bar's left items about its bottom-left corner). `"shift": [dx, dy]` moves a layer by (ui.scale − 1) times it, out
  of the way of what grows (Drumhead's entry dial). A scenes.json layer's `"ui": [x, y]` grows the whole movie about
  that stage point (the name boards: both about the first one's corner, so the second moves aside). `"pin": "left"`
  (or `"right"`) with a span: it grows from that end and from `"y"` down, only as far as the stage's other edge (and
  `"height"`'s bottom) allows (Drumhead's results panel, right of its ring). A text field's `_width` set by a script
  is its box's, as Flash: a long name ends in "…" or wraps sooner, its letters keep their size. Left and right
  anchors keep clear of a phone's notch (SDL's safe area); stretched backgrounds still fill it.
- Declared instead of scripted (2026-11-29, `LumenPlayer.Layout.cs`, `MovieShow`, `MovieOn`): a bound field's
  `"format"` (`{}` the value, `{,}` grouped, `{%}` percent, `{.1}` decimals: `"+{,}"`, `"{} combo"`) and `"empty"` (shown
  while the state has none); a layer's `"show"` (`"play.goGo"`, `"!play.goGo"`, `{"play.branch": ["expert", "master"]}`);
  a layer's `"tint"` (a theme colour, `"#rrggbb"`, or `"course.{play.course}"`); a sprite's `"on"`
  (`{"transition.phase": {"cover": "close", "reveal": "open"}, "note.judged": {"good": "hit", "*": "miss"}}`: a
  state's change or an event, by its value or first argument, jumps the sprite to that label). Any Wd name may end in
  `@1` / `@2` for that drum. Shows, tints and layouts are applied after each tick's scripts; a state's "on" as it changes.
- Skin colours: `theme.json` (`Game/Scenes/SkinTheme`, `LumenTheme`): `{"colors": {"red": "#d6222b"}, "sets":
  {"course": {"oni": "#e0367a"}}}`, a colour may name another. Scripts: `Wd.color("course.oni")` (0xRRGGBB),
  `Wd.tint(clip, "genre.anime", alpha)` (a name, "#rrggbb", 0xRRGGBB or [r, g, b]), `Wd.format(value, "+{,}")`.
- Tweens: `clip.tween({_x: 360, _alpha: 0}, frames, "out", onDone)` (`linear`, `in`, `out`, `inOut`; cubic) moves
  `_x _y _xscale _yscale _rotation _alpha _width _height` from where they are, a step a tick after the scripts; a new
  tween of a property replaces the one under way; `clip.stopTweens()`. ponytail: no delay (chain with onDone).
- Wheels (lists, carousels; `LumenPlayer.Wheel.cs`): a layer's `"wheel": {"path": "arc", "center": [x, y], "radius":
  480, "spacing": 480, "rotate": true, "scale": 1, "ease": 0.8, "fade": 0.8, "out": 0.84, "focus": 50}` (or `"path":
  "line"`, `"origin"`, `"direction": [0, 1]`) runs its children (clips a script attaches) along a path in the engine,
  so a scrolling list costs no script per frame. A script gives a child its place when something changes:
  `child.wheelTo(s, alpha[, ease])` (s along the path from the centre, 0 = right of an arc's centre; angle s /
  spacing), `child.wheelSet(s, alpha, out)` jumps there (out: off the path, eased back to 0), `child.wheelAt()` is
  where it is now. Each tick the engine eases s, alpha and out (`ease`, `fade`, `out`: the share left after a tick),
  places, turns and scales the child. Calls back: `onFocus(f)` when its nearness to s = 0 changes (1 at 0, 0 past
  `focus`), `onGone()` once it has faded to 0 (it is hidden: free to reuse). `container.wheel({x, y, radius, spacing,
  scale, ease, fade, out, focus})` changes the path while running (a wheel that grows in). Drumhead's song wheel
  uses it (0.75 → 0.23 ms a tick while stepping through songs).
- A 9-sliced shape (`slice`) keeps its corners when the shape itself is scaled (as Flash's scale9Grid), not only when a
  stretch anchor widens it.
- Text rules (field or text.json style): `"fit": "ellipsis"` (one line, cut with "…"; shrinks to `minSize` first if
  set), `"maxLines": 2` with `wrap` (the last line cut), `"minSize"` (shrink, wrap and ellipsis go no smaller),
  `"collapse"` (default true: runs of spaces, tabs, no-break and ideographic spaces are one). Native ABI 1.11:
  `waddamburo_text_context_measure_styled` lays out as drawing does and returns size, lines, font size, cut.
- `MoviePackage.Assemble` turns it into the Lumen record stream in memory, so packages go through the same parser,
  validation and player as archive movies. Packages get no patches and no upscaling.
- ponytail: loose directories only (a single-file archive when packs are shared); textures decoded at every load,
  SVG at a fixed size (a cache and display-scale drawing when load time or 4K matter).

**Compiler** (`Waddamburo.Formats.Package.ActionScript`, one file): AS2 source → the Lumen AVM1 variant. Variables,
functions and closures, objects, arrays, `class` / `extends` / `super` / `static`, `import`, the usual control flow
and operators, `delete`, `trace`; type annotations read and ignored. Not yet (reported as errors): `for..in`, `try` /
`throw`, `with`, `typeof`, `instanceof`, getters / setters, interfaces: each added with its interpreter opcode when a
movie needs it. As in Flash, call arguments evaluate last to first; in a class, inherited members are written
`this.name`. Errors are `file(line,column): message`; the editor's lenient compile leaves failing scripts out and
lists them. Viewer: `--package=<folder>` reloads on save. ponytail: no optimisation (locals by name).

## Skin files (2026-11-27)

For the player workflow, see the [starter skin author guide](https://github.com/LucaSilva-r/waddamburo-starter-skin#readme).

A player skin lives in `waddamburo/skins/<folder>/` (the `waddamburo` folder next to the game, or in USRDIR). Missing packages come from the bundled Drumhead skin.
The default selection still checks the existing `USRDIR/waddamburo/movies/` overrides. A skin folder contains:

- `skin.json`: `format`, `name`, `author`, `version`, `contract` (the engine contract it was made for). The engine checks the contract when selecting an installed skin or starting a development preview.
- `skin.json` `"settings"` (optional): the skin's own options, a list of `{ "key", "label", "type", "default", "hint" }`
  with `type` `toggle`, `choice` (`"choices": [...]`) or `number` (`"min"`, `"max"`, `"step"`, `"unit"`). They get a
  page of their own in the settings (SKIN, Waddamburo’s frontend only); the player's values are kept in
  `waddamburo/skin_settings/<skin folder>.json`, so an update of the skin keeps them. Scripts read one with
  `Wd.setting("key")` (a bool, number or text; undefined for a key the skin does not declare). No listener: they only
  change in the settings menu, so read them when a screen starts. One key is the engine's: a `choice` `"screen"`: at `"4:3 everywhere"` the stage
  is 960 wide (4:3, bars at the sides), at `"4:3 in songs"` only in gameplay (menus keep the window's shape). The page is SKIN,
  under the skin picker. Drumhead and Starter declare `screen` and effect switches (`noteMotion`, `flights`, `goGo`, `comboSigns`, `points`, `gauge`, `counts`, `drumHit`, `judgement`). Taiko Green's own settings (random song folder, arcade HUD, texture language, Show Oni,
  fast song scroll, song skins, tutorials, timer freeze) are its frontend's page the same way (`HomeMenu.GreenSection`);
  the attract and Don-chan voice volumes stay in Sound, shown when the frontend has an attract loop or a mascot.
- `Wd.word("key")` reads a text of the player's own game installation (Nijiiro's word list), in the game's language;
  undefined without one. Only scripts for a game's own movies (`games/nijiiro/skin`) use it: a skin brings its own texts.
- `Wd.call(name, ...)` calls one of the movie's own callbacks (`ExternalInterface.addCallback`) and gives its answer. For
  translators in front of a game's movie (frontends.md, Translators); a skin's movie calls its functions directly.
- `scenes.json` (`Game/Scenes/SkinScenes.cs`): Waddamburo's frontend's screens as data, which movies make each screen
  and where. `{"format": 1, "scenes": {"<screen>": {"layers": [{"movie": "entry/entry", "role": "player-entry",
  "x": 0, "y": 0, "side": 0}]}}}`. `movie` is the package folder under the skin; `role` is the host that drives it
  (any other role is plain decoration, a movie nothing drives); `side` keeps a layer to the drum on that side where a
  screen is built per drum (Song Select, the dan list). The engine keeps each screen's required roles
  (`SkinScenes.Screens`): a screen missing one is refused with its name. Screens: boot, entry, song-select, tutorial,
  dani-select, result, dani-result, rainbow, shutter, fade, dan-cover, dan-exit-cover, dan-shutter, and gameplay, whose
  `background` layers draw behind the lane and disappear under full-screen videos. Keep stage artwork in these
  layers so the player's lane opacity affects only the strip. Use `decoration` for overlays above the lane.
  Use `play.fullScreenVideo` to hide scenery attached to moving elements, such as Drumhead’s rings.
  The boolean `play.laneBottom` lets the board put counters above a lowered lane. Gameplay's `"places": {"lane": {"x": 248, "y": 271, "rotation": 5}}` puts each of
  gameplay's own movies where the skin wants it (place, scale, turn; by movie name, the course gauges sharing
  `gage_don_1p`); one left out stays at the layout's place. Gameplay's `"narrow": "center"` keeps it centred on a stage
  narrower than 1280 (4:3: more lane shows, the 1280 box's left is cut and the skin's movies move what was there from
  `stage.width`; Drumhead stacks the score by the drum); without it gameplay keeps to the left edge and the lane is cut. The notes, bar lines and rolls follow the hit target's
  movie (`lane_hit`, the one with the `target` clip): worked out on a level lane, then put in its frame
  (`TaikoLumenPresentation` lane frame). With two players each lane has its own places:
  `"lane@1"` the top lane (else the one-player `"lane"`), `"lane@2"` the bottom one (its 2P movies are placed by their
  first player's names; a missing 2P package plays the 1P one, which reads its own lane's values). Lanes arrange their
  insides by `play.lane` (0 top, 1 bottom) and `play.lanes`. ponytail: the right drum's player alone (katsu1p movies)
  keeps the one-player places. A screen the file leaves out, or a
  file that does not read (printed at boot), is the built-in one (`WaddamburoScreens`). The user's folder's file wins
  whole over the bundled one. Green's frontend ignores it.
- `text.json` (`Game/Scenes/SkinText.cs`): the skin's fonts and text styles. `{"format": 1, "fonts": {"pop":
  "fonts/MochiyPopPOne-Regular.ttf"}, "styles": {"title": {"font": "pop", "size": 64, "spacing": -6, "slant": 0.12,
  "align": "center", "valign": "center", "fit": "squeeze", "layers": [{"grow": 17, "offset": [4, 5], "blur": 6,
  "color": "#000000b0"}, {"grow": 15, "color": "#101010"}, {"grow": 9, "color": "#e01818"}, {"color": ["#ffffff",
  "#c8c8d0"]}]}}}` (`Formats/Text/TextStyleJson.cs`). A style's look is its layers, back to front: the text's shape
  grown by `grow`, moved by `offset`, blurred, painted with a colour or a [top, bottom] gradient over each line
  (`"#rrggbb"` or `"#rrggbbaa"`; `"gradient": {"angle": 30, "from": 0.3, "to": 0.7, "over": "text"}` turns it (0
  top to bottom, 90 left to right), says where the top colour ends and the bottom one begins (0..1; equal: a hard
  edge), and runs it over the whole text instead of each line; more colours, `["#f00", "#0f0", "#00f"]` (up to 16), sit
  evenly between from and to, or where `"stops": [0, 0.2, 1]` in `gradient` puts them; `"wrap": true` grows the layers in front of it, as
  placed, instead of the text: a border that also wraps an offset highlight, the fake-3D titles); a top-level `color` paints the front layer. `fit`: clip, shrink, squeeze (along
  the line, as the game's titles) or wrap (then shrink); `vertical`: columns top to bottom, right to left, punctuation
  turned. The font `game` is the engine's own. A package's text field picks a style (`"style": "title"`), may set any
  setting over it, may carry its own `"text"` (shown, in the editor and the game, until a script or the engine gives
  one: a field's text is a script's, else its `"bind"`'s Wd state, else its own) and `"bind": "song.title"` (filled by
  the engine, no script). A field's size, align and colour stay its defaults under the style. The text fills the
  field's box; borders and shadows draw out of it. Drawn by the native styled text renderer
  (`waddamburo_text_context_render_styled_rgba8`, native/text/README.md); `--skin-dev` draws everything again when
  text.json or a font changes. Checked by the problems panel (unknown style, a bind that is no state, a missing font).
- `parts/` (`Formats/Package/MovieParts.cs`, 2026-12-15): the skin's shared parts, an ordinary movie package
  (`parts/movie.json` + its textures). Any other movie of the skin places one as `"character": "parts:pillShape"`; at
  load the engine copies the part, and the parts, textures and scripts it uses, into the movie under those `parts:`
  names (after the movie's own characters), so the player and scripts see one ordinary movie. Only what a movie places
  is copied. Inside `parts/` the names are plain (`pillShape`); its root sprite (`gallery`) only shows them all in the
  editor. A movie's own names never start with `parts:`. Additive: no contract change. Green overlays use it
  (games/shared/skin/parts: the panels' px, glow, pill, close button, tabs, rows). Widgets: a part sprite with an
  `export` (written `"parts:button"` in parts/movie.json) whose class the parts' `classes` register; a movie that
  copies one gets those classes too. A part only a script attaches is listed in the movie's `"uses": ["parts:button"]`.
  Green's (`parts/scripts/widgets.as`: button, itemCard, currency, progress, hints, dialog) are methods only (setSize,
  setLabel, setFocus, ...): methods work right after attachMovie, a constructor runs later. ponytail: the editor shows parts on stage
  but does not list them in its library or offer them when placing yet; lint does not warn about a part no movie uses.

## Screen shapes and anchors (2026-11-27)

Waddamburo's frontend is always 720 units tall and as wide as the window's shape asks: 960 at 4:3, 1280 at 16:9,
1680 at 21:9, any wider screen filled as osu! does (`Lumen/Rendering/LumenStage.cs`; narrower than 4:3, letterboxed). Everything is still made and placed on the
1280 stage: the game's frame is widened at the end (`GameShell.widen`: that box centred), touches mapped back
(`SdlApplication.stagePoint`). What should hold an edge says so with an anchor, `"anchor": "left" | "center" |
"right" | "stretch"` (height never changes, so only these): on a scenes.json layer or gameplay place (the whole movie;
`LumenScenePlayer` moves it) or on a movie.json sprite layer (that clip and what it holds; the assembler records it by
sprite and depth, `LumenPlayer` moves its world transform). Unanchored is centre: what was made for 1280 stays in the
middle. `stretch` keeps each side's distance to its edge (a background spans the stage; the lane's band, in the
left-anchored lane, keeps its left end at the judge and reaches the right edge); `cover` scales evenly to fill the stage,
the overflow cropped (a picture background, as osu!'s). A clip's anchor holds the stage's edges whatever its movie's
own (`LumenStage.ClipAnchored`, the player knows its scene anchor). A shape's `"slice": [left, top, right, bottom]`
(a 9-slice) is drawn in nine pieces when stretched: corners and caps keep their size, only the middle widens.
The reference is the 16:9 screen in the middle (user, 2026-11-27): on a wider stage things are placed against
it, and only what stretches reaches the real edges. Gameplay's own movies are `left-when-narrow` (the song's title
`right`) unless a place anchors them: wider, the judge circle is where Green's is in that middle 16:9 screen (413
from its left; Waddamburo's layout puts the lane at the left edge, as Green's data, and the skin's places draw it at
0.9, at Green's height), the panel (`stretch-left`) reaching the left edge and the lane (`stretch-right`) the right
one; narrower, all of it keeps to the left edge. `stretch-left` / `stretch-right` reach their edge at any width (a
movie drawn scaled or placed, too); `stretch` keeps its margins. The notes follow the lane. Note visibility follows osu!taiko: a narrower screen shows fewer notes, a wider one no more than 16:9
(they fade in at the 16:9 distance, `NoteGeometry.Place`). Green's frontend, and a player's squeezed 4:3 layout, stay
1280. The skin editor's scene view shows any width (its stage width picker) and edits a layer's anchor; the component
editor sets a clip's. The engine's own overlays fit (`GameShell.Fitted`): a centred one (menus, pause, settings,
search) shrinks to fit a narrower stage, one across the whole stage (dims, backdrops) spans it, a corner one (notices,
the pairing pill) holds its edge. ponytail: the touch drum and menu touch buttons stay in the 1280 box (cut at 4:3).

## Contracts (the game's side, private lab)

What crosses a game movie's edge (callbacks in, `Lumen.X()` calls out, clips / labels / fill slots the host
addresses, timing) is recorded per movie into contract pages in the private lab (`research/contracts/`, generator
`tools/contract/contract.py`, logs in `research/contracts/logs/`; asset-derived, so never in this repository). They
say what the adapter must feed a game movie and what a screen of ours must make possible; our movie itself is written
against provider names, not from the game's script.

## Zero Bandai dependency (the skin interface)

Goal (user, from the start; restated 2026-11-15): Waddamburo depends on no Bandai asset or Bandai-specific code
outside one optional project. The game's movies, sounds, textures and Don-chan become a **skin** the user points at
(a Green USRDIR, chosen in the settings); without it the engine runs on its own skin. The end check: the solution
builds and runs with `Skins.Green` removed (the empty-directory benchmark plays through), and with it in, the game
movies' edge logs are identical to before.

**Met 2026-12-28**: `-p:WaddamburoGreen=false` builds without `Skins.Green`, and the engine names nothing of it
(`frontends.md`, Modules). What follows is the history of getting there.

### Where things stand (inventory, 2026-11-15)

The engine libraries (`Game`, `Lumen`, `Formats`, `Catalog`, `Editor`, `Platform.Sdl`) reference no `Skins.Green`
type (`DependencyRulesTests`). The App does, in 24 of its 122 files, because the App holds the engine's flow logic as
well as the wiring, and that logic still talks to the game's bindings:

| App file | Green types it uses | Why |
| --- | --- | --- |
| `Hosting/LayerHostFactory` | `EntrySceneHost`, `SongSelectHostBinding`, `IndicatorParts`, every screen's `*HostBinding`, `SongSelectGenrePatch`, `GuestNameBoard`, `AiBattlePanels`, `SystemIndicators` | picks the game's host per movie layer by host id; builds the game's bindings |
| `Flow/GameShell` | `IndicatorScene` (9), `SystemIndicators`, `AiBattlePanels`, `GreenSoundSet` | the indicators overlay, screen kinds, the sound chain |
| `Flow/CreditEndFlow` | `RetryGameHostBinding`, `ResultHostBinding`, `DaniResultHostBinding`, `IndicatorScene` | the game's end-of-movie flags (`_global.isAllEnd`), slot fills |
| `Flow/GameplayFlow` | `TaikoSongInfoPresentation`, `GameAiBattleMovies`, `IndicatorScene` | creates the game's adapters |
| `Gameplay/TaikoGameplayPresentation` | `GameplayGameMovies`, `KadonNotePatch`, `TaikoHitFlights`, `TaikoDonPresentation`, `NameText`, `GuestNameBoard` | creates and feeds the gameplay adapters |
| `Audio/GameSounds` | `GreenSounds`, `GreenSoundSet`, the six screen sound controllers | the sound wiring |
| `Flow/SongSelectFlow`, `EntryFlow`, `AttractFlow` | `SongSelectHostBinding` (its `Own…` calls), `EntrySceneHost`, `AttractHostBinding`, `IndicatorScene` | **engine state kept in the game's hosts** (below) |
| `Flow/FlowScene`, `BenchmarkFlow`, `CalibrationFlow`, `Scenes/FlowScenes` | `IndicatorScene`, `IndicatorParts` | the screen kind enum is Green's; scene layouts use the parts' host id |
| `Presentation/*` (`EntrySetupOverlay`, `NameTextTextures`, `GameMovieContent`, `IntermissionOverlay`, `TextureBake`, `ToneArt`), `Home/*` (`PlayerSetupController`, `HomeControls`), `Online/DanCourses`, `Hosting/ConsoleServices`, `Tools/ViewerHostBinding` | `NameText`, `SpeedText`, `SongSelectGenrePatch`, `KadonNotePatch`, `GameIntermissions`, `ResumeCountdown`, `ToneSurfaces`, `DaniSelect*` records, the frontend sound types | drawing over the game's movies, patches at load, the dan select's board records |

Bandai assets the App reads itself, beyond movies:

- **Scene layouts**: `Scenes/FlowScenes` (57 Green archive / movie paths and positions), `GameplaySceneComposition`,
  `RainbowTransitionComposition`: the game's screens as lists of its movies.
- **Textures from `nutdata`** (`Presentation/NutData` and its users: `ToneArt`, `DanChallengeArt`, `CopyrightArt`,
  `CostumeIconTextures`, `WaiwaiResultTextures`; also `OptionIcons`, `FolderArtPainter`, `PixelArt`): art the host
  draws into the game's movies.
- **Don-chan's model** (`Game/Don`, `Presentation/DonPresentationController`, `data/don3d`), the gameplay layout
  (`ensolayout.bin` → `EnsoLayout`, already optional with `EnsoLayout.Standard`), jingles found in `bgm/nub`
  (`GameShell.FindJingle`).
- **Boot checks** that ask for the game's folders; `Cli/GameDataLayout` (where the game's files are).

Format readers stay engine code: LMB (our packages compile to it), NUT, NUB / ATRAC (stock songs and other consoles'
libraries need them), the don3d reader if Don-chan stays an engine feature. `Providers.Stock` stays an optional
library provider like the osu! ones.

### The root cause

Some engine state still lives inside the game's bindings, so engine code has to ask them:

- the entry's countdown, who joined, the pending card (`EntrySceneHost`: `TimeLeft`, `TryJoin`, `IsJoined`,
  `FirstJoin`, `Card`, `ClaimCard`);
- song select's countdown, folder cursor, preview, course select and choice folders (`SongSelectHostBinding.Own…`);
- the screen kind (`IndicatorScene`, a Green enum used by every flow and by `screen.name`);
- the results' end (`RetryGameHostBinding.IsEnd` reading the game movie's `_global.isAllEnd`);
- which host serves which movie layer (`LayerHostFactory`, keyed by the game's host ids).

### Progress (2026-11-15)

Done: steps 1-4 and the first part of 5 (commits e69dfd6..08b03f4 on `free-movies`).

- 1: `Game.Flow.ScreenKind`; `screen.name` reads it; Green's `SystemIndicators` maps retry / game over to its result state.
- 2: `Game.Flow.EntrySession` (countdown, joins with the coin bank, the waiting card, the setup's hold);
  `EntryFlow` uses only the session; `EntrySceneHost` follows its events. Proven on two sessions the user recorded in
  arcade (coins, refused joins, cards paired in the attract loop and at entry, a card already playing), replayed
  headless on the builds before and after: every entry and indicator movie gets the same calls (lab
  `captures/entry-coin-card/replay.sh`; cards recorded by the input trace and fed back by `WADDAMBURO_CARD_REPLAY`).
- 3: state added to the existing `Game.SongSelect.SongSelectSession` (no separate `SelectSession`): countdown, open
  folder, course select, the choices that lead elsewhere, the picked song, last courses. Our song select drives it;
  the `Own…` calls are gone but `OwnReady` (the indicator parts' readiness: goes with the skin's screen-ready in 5).
- 4: `Game.Flow.IScreenEnds`; `GameShell.ScreenEnded`; the host factory answers for the game's movies.
- 5a: `Skins.Green` may reference `Platform.Sdl` (user's answer to step 7's drawing question); the nutdata art moved
  to `Skins.Green/Art`. 5b: `Game.Scenes.LayerRoles`; the scene lists name no Green type.

Decisions (user, 2026-11-15): the game flow stays Taiko Green's for every skin (changing it would break the Green
skin); the scene lists keep the game's archive/movie paths as **slot names** shared by all skins (no package
renames). So `FlowScenes`, `GameplaySceneComposition`, `RainbowTransitionComposition` stay engine code.

- 5c-1: `Game.Flow.CreditState` (who plays where, mode, tutorials seen, entry trigger and card, the dan / Waiwai / AI
  battle results to show), owned by the shell. 5c-2: `App/Hosting/SongSelectSetup` (library, osu! browse, search,
  online song, folders offered, start cursor) builds the `SongSelectSession`, which carries the start and forced pick.

- 5c-3: the scene lists (`FlowScenes`, `GameplaySceneComposition`, `RainbowTransitionComposition`) moved to
  `Game.Scenes`; `LayerHostFactory` became `Skins.Green.GreenScreenHosts` behind `Game.Flow.IScreenHosts` (the
  layer factory, `IScreenEnds`, `Poll(screen)` / `TimeOut(screen)`, the dan list's choice, the revival's outcome,
  entry cards and coins) with views `IEntryScreen`, `ISongSelectScreen`, `ISongSelectScroll`. Its App inputs became
  delegates (session factory, dan boards, rankings); the attract and boot ends go through `Ended`; the screens' sound
  controllers are grouped in `GreenScreenSounds`. The App constructs it in `GameShell.createHosts` only (step 6
  replaces that with the skin).

- 5c-4: `GameSounds` is the engine's alone (player, sound set, gameplay sounds, one looped screen music slot). The
  music and cues the flows start are engine names the skin's set maps (`music.result`, `.waiwai`, `.ai`,
  `music.remind`, `attract.exit`); what the game's movies start themselves stops through `IScreenHosts.Left(screen)`,
  the attract's mute under the menu through `MuteAttract`. The composition root builds `GreenScreenSounds`; the trace
  fallbacks (`ViewerFrontendServices`, `TraceSoundController`) moved into Green and `GreenScreenHosts` makes them.

- 5c-5: `GameplayFlow` talks to `IGameplayScreen` (`IScreenHosts.Gameplay(scene)`: the panel's mode text, title,
  next song, visibility, a course's card, AI battle's start); Green's `GreenGameplayScreen` drives song_info, between
  and the battle movies.

- 5c-6: the lanes talk to `Game.Gameplay.IGameplaySkin` (Kadon copies, note flights, `ILaneMovies`, the lane's
  `ILaneCharacter` with `CharacterMoment`, Waiwai's stage, the long notes' host); they keep the slots by role. Green's
  `GreenGameplaySkin` / `GreenLaneMovies` wrap the existing adapters; `TaikoDonPresentation` is Green's
  `ILaneCharacter` (Characters step a). The composition root passes `GreenGameplaySkin`.

- 5c-7: `Game.ISkin` exists (`GreenSkin`; the composition roots make it): the gameplay side, the transitions
  (`ITransitionSkin`: cover, reveal, the rainbow's title), the movies' load-time patches with the upscales placed by
  the skin (`Decoded`; Green's genre check runs before them, it matches texture sizes), pixel art, the skin's own
  scenes for the texture bake, upscales for the art it draws.

Next: 10 App files still name Green types (two of them composition roots: `GameShell`, `TextureCacheBuilder`).
Then the art the host draws for the game's movies (`NameTextTextures`, `EntrySetupOverlay`'s name tags, the nutdata
art `GameShell` builds: one skin-side surface source), `HomeControls`,
`PlayerSetupController`, `DanCourses` (dan select records), `ViewerHostBinding`, `GameShell`. Proof per move: the
empty-directory and real-data benchmarks and scripted entry runs against a baseline worktree (edge logs per movie;
autoplay hit order, roll lengths and note-pool frame counts jitter run to run). User-recorded replays (lab `captures/`):
`entry-coin-card/replay.sh` (arcade coins and cards) and `waiwai-ai2/replay.sh` (home Waiwai song to results; record
with `dev_autoplay` and `dev_no_focus_pause` on). Their noise: attract demo backgrounds, the account profile's
arrival, live autoplay's rare notes, Waiwai's random results sentence.


Each step: move, prove (the game's movies unchanged, ours working), commit. Proof tools: `--play` (gameplay),
the empty-directory benchmark (`WADDAMBURO_BENCHMARK_ATTRACT=2 --benchmark`), the real-data benchmark compared before
and after (sounds and calls per movie, ticks dropped), the user's recorded sessions (`captures/` in the lab:
`waiwai-ai/replay.sh`; the dan session in `research/contracts/logs/dan-session`). AI battle and live autoplay replays
are not frame-exact: there, check by reading the adapter, or by hand.

1. **Screen kinds into the engine.** A `ScreenKind` enum in `Game` (boot, attract, title, demo, entry, select,
   tutorial, danSelect, play, result, retry, gameover) replaces `IndicatorScene` in the flows; `SystemIndicators`
   maps it to the game's indicator states. `screen.name` reads it. Small; unblocks the rest.
2. **Entry state into the engine.** An `EntrySession` (Game): the countdown, joins (with the coin bank's price), the
   pending card and its claim, the setup's hold on the drums. `EntryFlow` drives it; `EntrySceneHost` becomes the
   game entry's adapter reading it (its movie calls, voices, card dialog, name boards). Proof: the real-data
   benchmark and a card/coin session by the user.
3. **Song select state into the engine.** A `SelectSession` (Game): countdown, cursor (category / song), preview
   requests, course select, choice folders, the library switch, the dan dojo entry; `SongSelectHostBinding` keeps
   only the game movie's protocol and patches, reading the session. Largest step; split by feature, each proven with
   the benchmark (it goes through song select) and the user in the window (libraries, choice folders, dan, Waiwai and
   AI battle song selects).
4. **Results and end-of-screen signals.** The flows ask "is the screen done" through one interface the skin answers
   (the game's: `_global.isAllEnd`, `Ended`; ours: the requests already built), instead of reading the game's flags.
5. **The skin interface.** `ISkin` in `Game`: the scenes (screen → layers: archive, movie, position, role), a layer
   host per movie (`LayerHostFactory`'s switch moves into Green), the sound set and the screens' sound controllers,
   the per-screen adapters (gameplay, Waiwai, AI battle, dan card, intermissions, indicators), art surfaces it draws
   (the `nutdata` users), load-time patches (none left since 2026-12-28). `Skins.Green` implements it
   (`GreenSkin`), moving `FlowScenes`, `GameplaySceneComposition`, `RainbowTransitionComposition`, `NutData` and its
   users, the overlays drawn over the game's movies (`EntrySetupOverlay`'s name tags, `NameTextTextures`), there.
   Our skin (`FreeSkin`, in the App or its own project) implements it from the packages and `sounds.json`, with
   the same scene lists pointing at our packages.
6. **The App picks a skin.** The flows, the gameplay presentation and `GameSounds` talk to `ISkin` and the engine
   sessions only; the App's composition root chooses `GreenSkin` when a Green USRDIR is set (the settings' skin
   menu, user 2026-11-11) and `FreeSkin` otherwise. `free_movies` becomes "our skin over the game's data" (mixing
   stays: a skin may fall back to the other per movie, as packages do now).
7. **Drawing and Don-chan.** Decide (user) how the Green skin draws (needs `Platform.Sdl`: textures, the name text,
   Don-chan's model): let `Skins.Green` reference `Platform.Sdl`, or give `Game` small drawing interfaces the App
   implements. Don-chan's 3D model is Green data: its renderer moves behind the skin; our skin's character is a movie
   (`character` reading `play.*`, `balloon.*`, ...).
8. **The end check.** Remove `Skins.Green` from the solution: it builds, the empty-directory benchmark and `--play`
   run, the boot asks for no game folder. `DependencyRulesTests` pins: nothing but the composition root references
   `Skins.Green`, and the composition root only constructs `GreenSkin`.

Rules while doing it: a Bandai name (movie, clip, label, callback, bank, cue, texture path) appears only in
`Skins.Green` (and `Providers.Stock` for stock songs); new code goes on the right side from the start; the user's
real install is read-only (test in `captures/` copies).

## Open questions

1. What may a user's widget request? Reading is harmless; requests from an arbitrary package are not obviously so.
   Perhaps only movies a scene lists in a role.
2. Who lays out a scene: scene files a skin can replace, or fixed lists with **slots** (a named empty clip,
   `slot_nameplate_1p`, where the engine places a shared movie and follows its transform; preview data from a
   `preview.json` in the editor). Not built.
3. A shared **asset library** (glyphs, panels, palette copied into a movie's pool at load). Not built.
4. Versioning: one number for the whole provider, or per name. The names are a promise to skin makers: start small.
5. Performance budget for subscribers during a song.
6. `session` as a level, and where the home player setup belongs.

### Limits on what a movie may cost (to do with loading other people's skins)

- A ceiling on clips made by script per movie (around 1024), one warning naming the movie.
- A script budget per movie per tick in instructions run (repeatable, unlike time); over budget: the editor's Issues
  tab, and in the game the movie's scripts cut short for that tick.
- Measure first: flights at 128, 512 and 2048 on the slow test machine.

### Outside the movies

Art (who draws, a licence allowing redistribution), Don-chan's 3D model, sound banks (NUB) and a free font all need
free replacements. SWF import for artists only if asked for.

## History

- 2026-11-10/11: plan; edge recorder and contract tool; package format and loader; AS2 compiler; the free
  `time_counter` (user-checked in arcade); editor read side; game runs from an empty data directory.
- 2026-11-11: menus first: entry, song select, intermissions on game-style callbacks (`Wd…` extension callbacks),
  boot → song → results loop closed on our movies. Generated skeletons for the remaining screens.
- 2026-11-12: provider design accepted; `Wd.get/has/on`, `WdNames`, the gameplay parts on the provider. Editor write
  side, package format 2.
- 2026-11-13: adapter steps 1 and 2 (proof: 33,293 edge-log lines identical), lists, dan names and panel, note flights
  via `attachMovie`.
- 2026-11-14: `Skins.Green` split; long notes, note faces, lane label jumps, Don-chan, transitions behind the adapter;
  `--play`; `Wd.request`; entry and results on requests; library rows, dan select, song select on rows. The callback
  skeletons removed: stand-ins take every label seek.
- 2026-11-15: skeletons removed (stand-ins take every seek); the two docs merged here; the game's code moved into
  `Skins.Green` (Waiwai and AI battle split into engine rules and adapters); sounds by engine name (`ISoundSet`,
  `ISoundPlayer`, `SoundPack`, `sound.play`, drum tones); `drum.hit` on every screen; app state (credits, network,
  timer, card pairing, names) and our indicators; the end of a credit (revival rule in the engine, game over, dan
  results); Waiwai and AI battle names. Plan written: zero Bandai dependency.
