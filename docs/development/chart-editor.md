# Chart editor

A TJA editor in a window of its own, made to feel like PeepoDrumKit. Experimental.

```sh
dotnet run --project src/Waddamburo.App -- --chart            # a new chart
dotnet run --project src/Waddamburo.App -- --chart=song.tja   # or a song (ogg, mp3, wav...) to chart
```

It also opens osu!taiko (`.osu`, `.osz`) and Malody taiko (`.mc`, `.mcz`) charts as a new TJA, and folders and zips with
charts in them; a file can be dropped on the window.

`--data=/path/to/USRDIR` is the data folder the test play starts the game on. F1 is the usage guide; every key can be
changed in the settings (Ctrl + comma), which are kept with the panels' places in `chart-editor.json` in the user's
local application data folder (`~/.local/share/Waddamburo`, `%LOCALAPPDATA%\Waddamburo`).

## Parts

| Where | What |
|---|---|
| `Waddamburo.Providers.Tja/TjaDocument` | The file, written back byte for byte where it was not edited ([custom-tja.md](custom-tja.md)) |
| `Waddamburo.Providers.Tja/TjaTimeline` | One difficulty (and one branch route) as items on exact beats (`TjaBeat`), with the player's times |
| `Waddamburo.Providers.Tja/TjaBranches` | The bars with their three routes side by side: making, moving and removing branches |
| `Waddamburo.Editor/Charts/ChartEditing` | Cursor, grid, selection, undo and every editing operation; no ImGui, so it is tested directly. `.Transforms`: scaling. `.Generators`: range to #DELAY, bar line and JPOS effects |
| `Waddamburo.Editor/Charts/ChartImport` | osu! and Malody charts to a TJA, archives |
| `Waddamburo.Editor/Charts/TempoGuess` | Tempo and first beat from the song's sound |
| `Waddamburo.Editor/Charts/ChartEditorSettings` | What is kept between runs |
| `Waddamburo.Editor/Charts/ChartClipboard` | Copies as PeepoDrumKit's text, so they paste between the two |
| `Waddamburo.Editor/Charts/Session/` | The window: `Session` (docking), `Commands` (what keys do), `Menu`, `Timeline`, `Preview`, `Playback`, `Files`, and the panels (`Events`, `Inspector`, `Properties`, `Tools`, `Windows`, `SettingsWindow`) |
| `Waddamburo.Platform.Sdl/Media/EditorPlayback` | The song at any speed with note sounds and metronome mixed in, sample exact |
| `Waddamburo.App/Tools/ChartEditor` | The window's host; the test play is the game started with `--play-test` |

All edits go through `TjaTimeline.Edit(remove, add)`: only the measures it touches are written again. A changed time
signature moves the bar lines and leaves the notes at their beats; measures it does not rewrite keep their text.

Unsaved changes are also written every few seconds to `<chart>.tja.recovered`, deleted once they are saved or given up.

## Limits

- Branches whose routes are incomplete, out of order or of different lengths can only be changed in the text editor.
- A time signature change in a branched chart is refused when a branch would no longer start on a measure line.
- Commands written between two branches that follow each other count for the last route on the timeline (as the game
  reads them); once the second branch is removed they count for the chart.
- Tempo analysis is for songs of one tempo.
- An imported chart's rolls end before the next note, and its difficulties and stars are guessed from their names.
- The preview draws notes as circles and has no background, jacket or video.
