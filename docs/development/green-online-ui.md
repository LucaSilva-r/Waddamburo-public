# Green UI design and implementation guide

**The TaikOnline screen (`online/don`) is the reference for menus, the Online home for choosing a
destination.** Settings, pause, questions, Devices and sign-in use the TaikOnline look through the
shared parts below. Search, scores, notices and pairing still have the older cream boards.

This guide describes the home implementation at `319f6f6`. The roadmap below is proposed work.
Start with the room browser and the host/guest room so the first action from home leads to a
consistent screen. Keep the existing actions and service contracts working throughout.

## What makes a screen fit Green

Choose a reference scene by what the player is doing. Compare the screen at rest, during a rim
press and after confirmation. A still frame misses the order of the flash, arrows and reveal.

| Player task | Reference | What to carry over |
|---|---|---|
| Choose between a few destinations | Player entry | Fixed central row, upright lettering, squared frames, diagonal highlights, blue directional arrows. The player stands behind the choices. |
| Browse a collection | Song select | Narrow neighboring choices, one expanded selection, category art and a stable player strip. Reveal the relevant illustration on focus. |
| Read or adjust several values | Course select and option panels | Keep labels and values aligned on a quiet field. Make the current row and the value being edited distinguishable. |
| Pause or answer a question during play | Gameplay | Preserve the lane, side and score context. Keep the question and its actions together on an opaque panel. |

Use the game's text style system. The lobby's local fields use `"font": "game"`, which follows
the player's title font including the installed DynaWare font or Mochiy fallback. The outlined
white heading has a red outer band and black edge. Start from `festivalTitle`, `letter` and
`expanded` in the lobby movie. Check the [movie editor](movie-editor.md) for layered text,
alignment and fitting. Check both installed and fallback fonts, long translations and Japanese.
Some shared parts and the Don room still use `green-menu` (M PLUS Rounded 1c Black). Review
their metrics before changing them globally.

Reserve rounded black strips for short instructions where the original uses them. Primary
choices get square corners, strong outlines and inset angled highlights. Keep art readable
against its background. Use the existing Green movie for a familiar element whenever practical,
especially when its animation, player data or input feedback matters.

## Shared menu parts

The TaikOnline screen's look lives in [skins/green/parts](../../skins/green/parts/movie.json). Build new menus from
these instead of copying art into a movie. `LobbyArtwork` swaps in the installed game's textures by file name for
every `online/` and `indicator/` package, the shared parts' files included.

| Part | Use |
|---|---|
| `sun`, `festivalBoard`, `field`, `bar` | Page background, yellow board, text field, scrollbar |
| `gold`, `cursor`, `arrow` | Item tile, the red ring of the chosen one, the blue arrow |
| `screenTitle` | The red-banded page title at the top left |
| `parts:bevel` | A choice or section bar: `setSize`, `setLabel`, `setPicked` |
| `parts:valueRow` | A setting: `setSize`, `setRow`, `setState`, `stepAt` |
| `parts:categoryTab`, `parts:pageBar` | Category name with its red line, black page capsule |
| `qBox`, `questionTitle` | The question box over a darkened screen |
| `parts:hints` | The controls strip at the bottom |

`indicator/settings` draws any `OverlayMenu` page: a new engine menu needs no movie of its own, only a way into
`HomeControls.SkinnedMenu` or `GameShell.PromptMenu`.

## Home reference implementation

The package is [online/lobby](../../skins/green/online/lobby/movie.json). Its
[script](../../skins/green/online/lobby/scripts/main.as) builds several pages. Only
`showHome` implements the festival layout. A prompt also uses it underneath the modal.
Home has no Connection or Back controls of its own. The first-visit disclosure asks for the
connection and Settings › Network changes it (Online: Relay Only). The engine's round back and
notices buttons leave the screen. They follow Green's gasha and shop discs: a thin black edge,
a white ring and a fill from near white down to the full colour.

### Geometry and composition

Measurements are in the 1280 × 720 movie coordinate system. These are Waddamburo layout
choices, with the player and scenery aligned to the installed entry movie.

| Element | Implementation and reason |
|---|---|
| Festival | Entry sky, tent, market, crowd, stalls and additive lanterns behind the controls. Both sides share the same composition. |
| Player | A 600 × 600 native `mascot` surface centered at (150, 425) or (1130, 425), over the corresponding entry drum. Keep the cards in front even when they cover part of the costume. |
| Row | Five 420-high cards at y = 132. Four closed widths of 116, one open width of 304 and four 31-unit gaps give a total width of 892. Start at x = 194 on either side. |
| Card surface | One full-size patterned song-select texture per choice. Center it behind a moving mask. Scale the nine-sliced frame with the hit area. Swapping between cropped and full textures mid-transition caused a visible jump. |
| Card contents | Closed cards use upright uppercase glyphs with shorter word spaces. On expansion the column fades quickly, revealing the illustration and a horizontal label underneath. Scale the label to the available width during the fade. |
| Player strip | Draw the native 1280 × 152 strip at (0, 575), scale 1. Its transparent top and bottom overhang are intentional. Stretching it to fill the remaining area distorts the pattern. |
| Guide and name | The entry guide sits on the joined side. The two name board origins are (60, 638) and (948, 638). Show only the joined player's board and place the status on the opposite half. |

Home has Quick play, Host a room, Find a room, Join with code and TaikOnline. The
TaikOnline card is pink.
The first card shows only the right arrow, the last only the left. Interior cards show
both. Suppress arrows during expansion and in prompts.
This is a visual boundary for the card row. Drum input wraps from the last card to the first.

### Motion and sound

[EntrySelection](../../src/Waddamburo.Skins.Green/EntrySelection.cs) reads display-list
tracks from the player's installed archive. [LobbyArtwork](../../src/Waddamburo.Skins.Green/LobbyArtwork.cs)
resolves local textures and installs the samples into the lobby script. The script adapts
the width progression to the lobby geometry. Interrupted transitions start from the current
widths so the row stays centered even during rapid reversals.

| Track | Observed on the reference installation |
|---|---|
| Opening | Eight frames of expansion. Finish before showing the border flash and arrows. |
| Flash | The original border texture fades over 25 samples. The artwork and text remain readable. |
| Arrows | Original blue sprite, mirrored for the other edge. Independent 30-frame travel and opacity cycle. Seeking the board also advances the nested arrows, so preserve the starting phase. |
| Lanterns | Play the nested entry scenery in the Lumen player to sample its ten-frame glow loop. Use additive blending and the original full-size placement. The brightest parts belong over the stall lamps. |

The frame counts describe one installation. Read the available samples at runtime. The lobby
has authored SVG and script fallbacks for missing artwork or tracks. This does not guarantee
that the full Green frontend can run without its required archives.

`OnlineFlow.Enter` applies the player's look, starts `don_entry_loop` and loops
`JINGLE_ENTRY.nub` when available. `Exit` stops the music. Keep `base.Advance(input)`
after publishing state so the renderer advances alongside the movies. Advancing only the
movie player froze Don-chan. Reinstall native fills and motion samples after a live swap.

### Ownership and reuse

- [GreenScenes](../../src/Waddamburo.Skins.Green/GreenScenes.cs) stacks the lobby package,
  the original indicator and two name boards. [OnlineFlow](../../src/Waddamburo.App/Online/OnlineFlow.cs)
  calls `SetScene` and `SetType` for the drum guide and `GuestNameBoard.Show` with the lobby
  profile. These layers are active on Home. Other pages currently have their own hints.
- The lobby script owns the cursor, row window, edit state and hit areas. The flow publishes
  `lobby.*`, `room.*`, `rooms.*`, `partner.*`, `match.*` and `pick.*`. It validates requests,
  owns text entry and handles navigation out of the scene. Check `build`, `hit`, `pick` and
  `pressable` together before changing the order or number of choices.
- The [Don room](../../skins/green/online/don/scripts/main.as) uses a different contract.
  `DonRoomFlow` owns the cursor. The movie reads `don.revision`, acknowledges with
  `don.drawn`, sends pointer actions through `don.press` and reports visible art slots with
  `don.window`. Keep the three-by-five grid and native preview bindings functional when
  changing layout. Check the signed-in player, renderer and server prerequisites in
  `DonRoomFlow.Available`.
- Check [shared parts](../../skins/green/parts/movie.json) and their
  [widget methods](../../skins/green/parts/scripts/widgets.as) before adding shapes.
  Declare script-attached parts in `uses`. Keep fixed colors in the movie and leave
  script-tinted layers untinted. Use nine-slicing for stretchable borders and unsliced
  shapes for circles. Check all consumers before changing a shared widget.
- Register provider names in [WdNames](../../src/Waddamburo.Lumen/Provider/WdNames.cs).
  Preserve contract 2 names. Keep domain rules in features, service calls in the client
  and Green-specific asset interpretation in the Green frontend.

## Remaining design work

The following passes are **proposals**. Preserve each screen's existing behavior while
reviewing its layout in the running game. The earlier tabs, pills, cream boards and
rounded cards should be evaluated against the reference scene for each task.

| Pass | Surface and code entry point | Design and acceptance checks |
|---|---|---|
| 1 | Room list and matchmaking · lobby `showList` | Give one room clear focus. Keep room names, lock state and scrolling readable. Check empty, refreshing, populated, searching, cancel and retry states. |
| 2 | Host and guest · lobby `showRoom` | Try mirrored player positions with a central room panel. Keep join code, connection state and whose turn it is visible. Check waiting, joining, host-only settings, song handoff, disconnect and leave. |
| 3 | Online decisions · `build`, `showModal`, `RoomOverlay` | Review direct/relay disclosure, sharing consent, name, password and code entry, chart choice and waiting. Preserve privacy wording, masked input, cancellation and keyboard focus. Check the guide behind modals. |
| 4 | TaikOnline · `online/don`, `DonRoomFlow.cs` | Review section navigation, costume preview, equipped and locked states, picture framing and saving. Keep the player's art visible. Test both sides, long names, missing art and failed saves. |
| 5 | Katsu Shop and Event · `DonRoomFlow.Shops.cs` | Review tabs, balances, goods grid, preview, progress and purchase confirmation. Keep currency in the content panel clear of the header. Check unaffordable, owned, unavailable and pending purchases. |
| 7 | Search and scores · `indicator/search`, `indicator/scores` | Keep song-select context. Review text composition, history, clearing, difficulty changes, leaderboard scrolling and replay links. Check keyboard, touch and narrow hit areas. |
| 8 | Pairing and notices · `indicator/card`, `indicator/notices` | Review code legibility, pairing states, toast stacking and task progress. Check collisions with global Back, notifications, network status and timers. |

The costume editor and shops intentionally have different ordering. `CostumeEditor` puts
locked items last. `ShopBrowser` puts owned goods last. Existing shop tags distinguish
available, unaffordable and owned items. Preserve preview cleanup, purchase confirmation
and success or failure feedback. See [ShopBrowser](../../src/Waddamburo.Features/DonRoom/ShopBrowser.cs)
and [its tests](../../tests/Waddamburo.App.Tests/ShopBrowserTests.cs).

**Future features** include gacha, the title builder and the medal shop. Earlier concepts
include single and ten-pull banners and a title assembled from two words and a joiner.
Verify the service contract in [DonRoomClient](../../src/Waddamburo.Services/Scores/DonRoomClient.cs)
and the server before implementing those flows. Keep web retirement and deployment as
separate release decisions.

## Iterating and verifying

Work from the public repository root. For a Green installation, launch directly into
Online with the source skin watched. Set `GREEN_USRDIR` to the local game-data directory.

```sh
dotnet build src/Waddamburo.App
dotnet run --no-build --project src/Waddamburo.App -- \
  --game-data="$GREEN_USRDIR" --start-scene=online --skin-dev="$PWD/skins/green"
```

Use sound for interactive play. For an automated Linux capture, use an isolated test
installation and mute only the launched process. Keep captures outside the public tree.

```sh
SDL_AUDIO_DRIVER=dummy dotnet run --no-build --project src/Waddamburo.App -- \
  --game-data="$GREEN_USRDIR" --start-scene=online --skin-dev="$PWD/skins/green" \
  --window-size=1280x720 --ticks=149 --screenshot=/tmp/green-lobby.png
```

A fresh profile may show the connection disclosure first. Let the player handle consent,
sign-in and longer navigation. Edit the source package while the game runs and check the
log for a successful swap. Rebuild for C# changes. A private layout sketch can help with
an unfamiliar flow. Use the running game for font, motion, layering and input decisions.

```sh
dotnet test tests/Waddamburo.App.Tests --filter "FullyQualifiedName~SkinScenesShippedTests|FullyQualifiedName~ShopBrowserTests"
dotnet test tests/Waddamburo.Architecture.Tests
dotnet run --no-build --project src/Waddamburo.App -- --lint-skin=skins/green
```

- Exercise both drum sides, first and last choices, fast reversals, pointer release after a
  drag, keyboard and pad input. Check that the selected visual, hit area and action agree.
- For settings, check Don to enter or leave editing and Ka to change a value where supported.
  Test direct pointer changes separately. Check that Back cancels the topmost question first.
- Check empty and busy states, long text, missing artwork and return from child scenes.
  Verify that a live swap restores the correct player, native fills, guide and animation.
- [SkinScenesShippedTests](../../tests/Waddamburo.App.Tests/SkinScenesShippedTests.cs)
  exercises both lobby sides with synthetic data. Local comparisons also checked arrow
  travel and opacity, border opacity and the lantern loop against the installed movie.
  The muted diagnostic confirmed the entry music file was read. Listen for looping and
  clean stops in interactive play. A known first-frame warning from the inactive indicator
  side remains to investigate. The guide rendered in the tested 1P capture.

## Asset and evidence boundary

TaikOnline supplies account and service data. Resolve game artwork, fonts, movies and
sound locally from the player's installation. Never modify the source archives.
`DirectoryLumenMovieContentSource.FrontendTextures` resolves package artwork for a load.
`LobbyArtwork` checks the expected texture dimensions before accepting a replacement.

Keep extracted art, screenshots, traces, account data and private paths outside this
repository. Use synthetic fixtures for public tests. Record only the behavior and
measurements needed for implementation. Follow the [evidence policy](../legal/evidence-policy.md),
[provenance rules](../legal/provenance.md) and [release policy](../legal/release-content-policy.md).
