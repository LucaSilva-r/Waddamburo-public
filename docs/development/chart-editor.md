# Chart editor

A TJA editor in a window of its own, made to feel like PeepoDrumKit. Experimental.

```sh
dotnet run --project src/Waddamburo.App -- --chart            # a new chart
dotnet run --project src/Waddamburo.App -- --chart=song.tja   # or a song (ogg, mp3, wav...) to chart
```

`--data=/path/to/USRDIR` is the data folder the test play starts the game on. F1 lists the keys.

## Parts

| Where | What |
|---|---|
| `Waddamburo.Providers.Tja/TjaDocument` | The file, written back byte for byte where it was not edited ([custom-tja.md](custom-tja.md)) |
| `Waddamburo.Providers.Tja/TjaTimeline` | One difficulty (and one branch route) as items on exact beats (`TjaBeat`), with the player's times |
| `Waddamburo.Editor/Charts/ChartEditing` | Cursor, grid, selection, undo and every editing operation; no ImGui, so it is tested directly |
| `Waddamburo.Editor/Charts/ChartClipboard` | Copies as PeepoDrumKit's text, so they paste between the two |
| `Waddamburo.Editor/Charts/Session/` | The window: `Timeline` (drawing, mouse), `Keys`, `Properties` (panels, preview lane), `Playback`, `Files` |
| `Waddamburo.Platform.Sdl/Media/EditorPlayback` | The song at any speed with note sounds and metronome mixed in, sample exact |
| `Waddamburo.App/Tools/ChartEditor` | The window's host; the test play is the game started with `--play-test` |

All edits go through `TjaTimeline.Edit(remove, add)`: only the measures it touches are written again. A changed time
signature moves the bar lines and leaves the notes at their beats; measures it does not rewrite keep their text.

Unsaved changes are also written every few seconds to `<chart>.tja.recovered`, deleted once they are saved or given up.

## Not there yet

- Time signatures in charts with branches; making and removing branches.
- Dragging a bar line to retune a tempo, scaling a selection, templates.
- The preview lane draws every chart as `#NMSCROLL`.
- Settings (volumes, keys) are not kept between runs.
