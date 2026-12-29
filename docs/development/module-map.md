# Module map: what is engine, what is Green, what is Nijiiro

A picture of where the split runs, as of 2026-12-29 (branch `frontend-modules`). The rules behind it are in
[frontends.md](frontends.md). Line counts are C# without tests, rounded.

## The whole picture

```
                        config.cfg: frontend = waddamburo | green | nijiiro
                                              |
+---------------------------------------------v------------------------------------------------+
| ENGINE  (src/, always built)                                                                 |
|                                                                                              |
|  GameShell ......... main loop, screen changes, pause, settings, publishes Wd values         |
|  Shared flows ...... entry, song select, gameplay, online lobby, calibration                 |
|  Rules ............. credits, scores, judgement, dan, AI battle, shop, rewards               |
|  Lumen ............. plays movies, runs ActionScript                                         |
|  File readers ...... movies, textures, models, archives, sounds                              |
|  Platform .......... window, drawing, audio, input, Don-chan's 3D renderer                   |
|  Songs ............. TJA, osu!, Green, Nijiiro, Wii, Wii U                                   |
|  Waddamburo's own frontend (App/Frontends) and skins (movies/, skins/starter)                |
+---------------------------------------------+------------------------------------------------+
                                              |
                      FrontendModule  <-- THE SPLIT: the only door between the two
                                              |
                     +------------------------+------------------------+
                     |                                                 |
+--------------------v--------------------+   +------------------------v-----------------------+
| games/green             ~5,500 lines    |   | games/nijiiro                    ~7,200 lines  |
|  app/                   module, attract |   |  app/                   module, screen flow,   |
|                         + credit end    |   |                         players, audio, files  |
|  Waddamburo.Skins.Green screens, art,   |   |  Waddamburo.Skins.Nijiiro  Lua screens, lanes, |
|                         sounds, notes   |   |                         art, sounds            |
|  skin/                  our scripts     |   |  skin/     our scripts, own buttons and lobby  |
+--------------------+--------------------+   +------------------------+-----------------------+
                     |                                                 |
                     +------------------------+------------------------+
                                              |  both show
                     +------------------------v------------------------+
                     | games/shared/skin   (ours, no C#)               |
                     |  settings, leaderboard, search, notices,        |
                     |  TaikOnline page, lobby, buttons, fonts         |
                     +-------------------------------------------------+
```

- Arrows go one way: the modules use the engine's code; the engine never names a type of a module.
- Each game's folder is its own repository (`waddamburo-green`, `waddamburo-nijiiro`), a git submodule here.
- Delete a game's folder and the build works without that game. Neither game needs the other.
- `games/shared/skin` belongs to the engine: the menus of ours that both games show (settings, leaderboard, search, notices,
  TaikOnline page, lobby), with their buttons and fonts.
- The games' own movies, sounds and charts are in neither: they come from the player's installation.

## What GameShell gave up

| Was in the engine | Now |
| --- | --- |
| Creating Green's screens (all their wiring) | `GreenModule.Hosts` |
| "Which flow runs this screen", one table per game | `GreenModule.Flows`, `NijiiroModule.Flows` |
| Where the entry can lead (AI battle, shop, back to attract) | `Routes` of each module |
| Choosing the sounds: Green's bank, Nijiiro's bank or silence | `GameSounds`, `Sounds`, `SetUpSounds` |
| Choosing the network icon, credit line and card icons | `Indicators` |
| Finding Don-chan's models | `DonRoot`, `SetUpDon` |
| Attract loop and end of a credit (Green) | `games/green/app/AttractFlow.cs`, `CreditEndFlow.cs` |
| Nijiiro's screen flow, players, results, rewards, audio | `games/nijiiro/app` |
| "Is this Green?" checks in the flows | named properties of `Frontend` (`TakesPointer`, `Layouts`, `FolderFirst`...) |

GameShell itself is still about 3,750 lines (it was 3,900): most of it runs the game whatever the frontend.

## Who runs each screen

| Screen | Waddamburo | Green | Nijiiro |
| --- | --- | --- | --- |
| Boot, attract | engine (boot only) | **module** | **module** (its Lua) |
| Entry | engine | engine | **module**, on the engine's entry flow |
| Song Select | engine | engine | **module**, on the engine's Song Select flow |
| Gameplay | engine | engine | engine |
| Results | engine | **module** | **module** (its Lua) |
| Revival, game over, shop | none | **module** | none |
| Dan select, AI battle's story | dan select only | engine | **module** (its Lua) |
| Online lobby | engine | engine | **module** |

Gameplay is one flow for all three. Each frontend only supplies how a lane looks.

## Translators: what the scripts do

A game's movie calls functions its program gave it, and waits to be told things. A translator is a small script of ours put
in front of the movie, in memory:

```
engine (C#)                       translate.as (ours)                 the game's movie (untouched)
  publishes  Wd "play.combo" = 50  ->  calls the movie's function  ->  plays its animation
  takes      Wd "sound.play"       <-  answers the movie's call    <-  asks for a sound
```

| | Green | Nijiiro |
| --- | --- | --- |
| Translators | 62 files, ~1,500 lines | 42 files, ~1,100 lines |
| Cover | gameplay lanes, results, dan, Waiwai, AI battle, shop, attract, transitions, indicators | gameplay lanes, loading screens, indicators |
| Whole screens on our own script | entry, Song Select | entry, Song Select |
| Still the game's own code | everything inside its movies | attract, dan select, AI story, results (Lua) |

They replaced C# classes that did the same, and the patches we used to make to Green's movies.

## What stays C# in the modules

| Green | Lines | | Nijiiro | Lines |
| --- | --- | --- | --- | --- |
| Screens: data for each screen, its requests | 2,100 | | Screen flow, players, results, rewards | 2,000 |
| Art and sounds from its files | 1,300 | | Bridge to its Lua screens | 1,700 |
| Setup, screen lists | 750 | | Files, art and audio | 1,300 |
| Attract and its videos, end of a credit | 800 | | Lua interpreter (its scenes are LuaJIT bytecode) | 1,100 |
| Notes, flying notes, hit effects | 500 | | Notes, lanes, effects | 800 |
| | | | Setup | 400 |

## What remains in the regular build

This is compiled in even with **both games left out**.

### Used by Waddamburo itself

| Part | Where |
| --- | --- |
| Lumen player and ActionScript interpreter | `Waddamburo.Lumen` |
| Movie, texture and `.ddp` archive readers | `Waddamburo.Formats` (`Lmb`, `Nut`, `Ddp`, `Package`) |
| Drawing, shaders, text, audio, video | `Waddamburo.Platform.Sdl` |
| Gameplay rules, judgement, scoring, replays | `Waddamburo.Game` |
| Dan, AI battle, shop and rewards rules | `Waddamburo.Features` |
| Scores, TaikOnline, song sync | `Waddamburo.Services`, `App/Sync` |

### Songs of the games (on purpose: any skin can play them)

| Part | Where |
| --- | --- |
| Green, Nijiiro, Wii and Wii U song libraries and chart reader | `Waddamburo.Providers.Stock` |
| Reading Nijiiro's encrypted files, with the player's own keys | `Providers.Stock/NijiiroCatalogProvider.cs` |
| Playing Nijiiro's music through the player's own vgmstream (WebAssembly) | `Platform.Sdl/Media/Vgmstream.cs`, `VgmstreamModule.cs`, `VgmstreamFiles.cs` |
| Importing Green's data, sending Nijiiro's songs to a phone | `App/Cli/GreenImport.cs`, `App/Sync/NijiiroSync.cs` |
| Settings for both games | `Game/Flow/Arcade.cs`, `ArcadeSettings.Keys.cs` |

### Only the games need it, but it is still in the engine

| Part | Lines | Used by | Could it move? |
| --- | --- | --- | --- |
| Don-chan's 3D renderer (`SdlDonRenderer`) | 1,850 | both games | hard: it draws with the platform's GPU code |
| Don-chan's model and animation readers (`Formats/Nud`, `Don`, `Ssbh`) | 1,400 | the renderer | only together with it |
| Don-chan's motions and outfits (`Game/Don`, `DonPresentationController`) | 550 | both games | yes, but both need it, so it needs a shared place |
| Green's hidden visuals (`GreenVisual`) and song themes (`GameplaySkinResolver`) | 250 | Green | partly: settings and gameplay read them |
| Gameplay screen layout (`GameplaySceneComposition`) | 450 | everyone | no: Waddamburo's gameplay uses the same places |

## Check it yourself

| Question | Look at |
| --- | --- |
| Everything the engine asks of a game | `src/Waddamburo.App/Frontends/FrontendModule.cs` |
| Every place GameShell asks it | search `Module?.` in `src/Waddamburo.App/Flow` |
| What a game answers | `games/green/app/GreenModule.cs`, `games/nijiiro/app/NijiiroModule.cs` |
| Does the engine stand alone? | `dotnet build src/Waddamburo.App -p:WaddamburoGreen=false -p:WaddamburoNijiiro=false` |
