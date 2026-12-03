# Layout that reacts to the stage's width (plan, 2026-12-03)

Anchors move or stretch one clip. At 4:3 a block made for the 1280 stage needs more: its parts squeeze together, a
bar gets shorter, a whole panel shrinks. Today movies do that by script from `stage.width` (Drumhead's results, soul
gauge, counts, dan exam rows: uncommitted stopgaps). Instead, the sprite `layout` that already exists (a CSS flex box
subset, `MovieLayout`, `LumenPlayer.Layout.cs`, see free-movies.md) learns the stage, and a clip can `fit`. Only widths
change (the stage is always 720 tall). Skins are version 0 (user, 2026-12-03): no contract bump, no compatibility.

## What it must solve (4:3 sweep, 2026-12-03)

| Where | Problem at 4:3 | With |
| --- | --- | --- |
| Drumhead results (1P, 2P, dan) | drum and counts run off both edges | `fit` on one block clip |
| Drumhead soul gauge (song and dan copies) | bar and 魂 crest past the right edge | row: bar `shrink`s (min width), crest fixed, box's right side follows the stage |
| Drumhead counts (良 可 不可 連打) | last two cut | row whose gaps shrink (`gapMin`) |
| Drumhead dan exam rows | bar and values cut | row: name, bar (`shrink`), value + target |
| Drumhead between-songs card, settings sidebar | right side cut | row / `fit` |
| Starter dan exam panel, between-songs card | right side cut | row / `fit` |
| Gameplay, both skins (user, 2026-12-03) | the lane starts at Green's 413: little lane at 4:3 | the gap between score and drum shrinks and the lane slides in with the drum (phase 2) |

## The additions

Sprite `layout`, rows only (`"direction": "row"`):

- `"stage": "left" | "right" | "both"`: that side of the box follows its stage edge, keeping the margin it has on
  the 1280 stage (the box gets narrower at 4:3, wider at 21:9). Worked out from the movie's scene place (its anchor,
  x and scale), so it holds in any movie and any place.
- `"minWidth"`, `"maxWidth"`: the box's width is kept between them; when one holds, the side that follows the stage
  stays at its edge and the other moves.
- `"gapMin"`: when the children don't fit, the gaps shrink to this first (default: `gap`, they don't).

A layer in such a row:

- `"shrink": n` / `"grow": n` (weights, as flex-shrink / flex-grow) with `"minWidth"` / `"maxWidth"`: the child is
  narrowed or widened (its x scale; a 9-sliced shape keeps its corners). Children that don't fit after the gaps and
  the shrinking ones overflow by `justify`.

Any layer:

- `"fit": {"span": [x0, x1], "minScale": 0.6}`: drawn scaled evenly, never above 1, so `span` (in its parent's units,
  as made for 1280) fits on the stage, about the span's middle (and `"y"`, default 360), moved in if it would still
  cross an edge. Applied when drawing, like anchors: scripts see and set unscaled values.

At 16:9 every addition is a no-op for a layout whose children already fit its box.

## Where in the engine

- `Formats/Package/MoviePackage.cs`: the new `layout` keys on `MovieLayout`; `MovieFlex` (layer grow/shrink/min/max)
  and `MovieFit` recorded by sprite and depth (as `Anchors`), carried through `LumenMovieContent` to the player.
- `Lumen/Runtime/LumenPlayer.Layout.cs` `arrange`: the box from the stage, gap shrink, flex shrink/grow by x scale
  (the scale it applied undone before measuring next tick).
- `Lumen/Runtime/LumenPlayer.cs` `appendInstanceDrawn`: `fit`, next to `ClipAnchored`.
- Tests in `Waddamburo.Lumen.Tests/LayoutTests.cs` at stage widths 960 / 1280 / 1680.
- Lint, the editor's inspector fields, docs (free-movies.md, the starter README, the VS Code schema).

## Phases

1. The additions + tests. Drumhead: counts, soul gauge, results, dan exam rows on them; their script stopgaps
   deleted. Proof: the 4:3 / 16:9 / 21:9 screenshot sweep. Done 2026-12-03 (sweep by hand with `--flow-smoke`,
   `--window-size`, `--screenshot`; not kept as a script yet).
2. The gameplay slide: a scene layer may follow a clip's laid-out shift in another layer (`"follows":
   "lane_obi/drum"`), so the lane and everything on it slides in as lane_obi's score-to-drum gap shrinks; the engine's
   own drawing (`NoteGeometry`'s visible end, hit effects, flights) with it. Both skins.
3. The rest: between-songs cards, the settings sidebar, Starter's dan panel and between card. Lint, editor, docs.
4. User check in the window at 4:3, 16:10 and 21:9.
