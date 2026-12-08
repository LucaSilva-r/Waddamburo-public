# Skin authoring plan (for an implementing agent)

Goal: players can make their own Waddamburo skins from inside the skin editor (Lumen editor), without touching the
bundled skin or the command line: **New skin** from a template, **Open skin**, edit with the game running beside the
editor, pick the skin in the game's Settings. Decided with the user on 2026-11-30.

Read first: `AGENTS.md`/`CLAUDE.md` of this repo (conventions: `ponytail:` comments for deliberate shortcuts, minimal
diffs, one runnable check per non-trivial piece of logic), `docs/development/free-movies.md` (packages, "Skin files"),
`docs/development/movie-editor.md` ("Skin editor"), `movies/README.md`.

## Decisions (do not re-litigate)

1. **The editor owns the game**, not the other way round (like Unity's Play mode). The editor starts the game as a
   child process on the skin being edited, and kills/restarts it when the skin changes, the user asks, or it crashes.
   F7 in the game becomes a hand-off: the game launches the editor on its current skin and quits; the editor then
   starts the game again as its child.
2. **Installed skins live in `USRDIR/waddamburo/skins/<folder>/`**, one folder per skin, each a full skin folder
   (packages + `skin.json`, `scenes.json`, `text.json`, `theme.json`, `sounds/`, `fonts/`) laid out like `movies/`.
   The bundled skin (`movies/` beside the executable, "Drumhead") is read-only and the default.
3. **A starter template ships with the engine** as `skins/starter/` beside the executable (source: a new top-level
   `skins/starter/` folder in this repo, copied by the build like `movies/`). It is a small, readable skin: a plain
   vertical-list Song Select, a simple entry (main menu) and results; every other screen copied from Drumhead.
   New skins are copies of a template (starter or Drumhead); templates are never edited in place.
4. **Contract check**: the engine has a contract number (`WdNames.Contract`); `skin.json`'s `"contract"` must equal
   it, else the game refuses that skin with a clear message and falls back to the bundled one.
5. The Green frontend (game movies) is untouched by all of this.

## Current state (what exists, with paths)

- Movie lookup: `src/Waddamburo.Game/Scenes/DirectoryLumenMovieContentSource.cs` — `PackageRoot` (user folder, wins)
  then `BundledRoot` (engine `movies/`). Set in `src/Waddamburo.App/Flow/GameShell.cs` (~line 1037: `PackageRoot` =
  `USRDIR/waddamburo/movies`, or `--skin-dev` folder; ~1045 `BundledRoot`). `scenes.json`/`theme.json`/`text.json`
  are found the same way: `SkinScenes.Find`, `SkinTheme.Load`, `SkinText.Find` with `[PackageRoot, BundledRoot]`
  (GameShell ~1047-1052; again in `src/Waddamburo.App/Flow/SkinDevReload.cs` 59-82).
- `--skin-dev=<folder>` (`SkinDevReload.Folder`): the game plays that folder and reloads saved changes live.
- F7: `GameShell.openSkinEditor()` (~line 370) → `src/Waddamburo.App/Flow/SkinEditorLink.cs` `Launch()` starts
  `Waddamburo.App --skin=<root> --attach=<port>` (the game is the server). Closing the editor restarts the game
  (`RequestRestart`). While the editor runs, plays are voided (`GameShell.SkinEditing`).
- Editor: `Waddamburo.App --skin[=folder]` → `src/Waddamburo.App/Tools/MovieViewer.cs` `RunSkin` → `run(... skin:)`;
  `--attach=<port>` makes it a client (`Waddamburo.Editor.SkinLive`, `src/Waddamburo.Editor/Skin/SkinLink.cs`).
  Home page / scene views: `src/Waddamburo.Editor/Movies/Session/Skin.cs` (`ShowHome`, `FollowGame`).
  `SkinStage.FindRoot()` finds the nearest `movies/` with a `skin.json`.
- Lint: `src/Waddamburo.Editor/Skin/SkinLint.cs` (already reads `skin.json` name/author/version/contract);
  `Waddamburo.App --lint-skin=<folder>`.
- Settings: `src/Waddamburo.Game/Flow/ArcadeSettings.Keys.cs` (key table; e.g. `frontend`, `free_movies`),
  menu entries in `src/Waddamburo.App/Home/HomeMenu.cs` (`toggle(...)`, the gameplay skin choice is a model for a
  choice list).
- The bundled skin is the submodule `movies/` (repo `LucaSilva-r/waddamburo-skin`): a change there is a commit in
  the submodule plus a bump here. Song Select's script is `movies/song_select/song_select/scripts/main.as` (~1300
  lines, the drum wheel); the engine side of Song Select is `src/Waddamburo.App/Flow/SongSelect/SongSelectFlow.cs`
  (`tellSongSelect`, `songTree`), names in `src/Waddamburo.Lumen/Provider/WdNames.cs` (scope `select`).

## Phases

Each phase ends green: `dotnet build -c Release --no-incremental src/Waddamburo.App` (no IDE0005), all test projects
(`for t in tests/*/; do dotnet test $t; done`), `Waddamburo.App --lint-skin=<each skin folder touched>` 0 errors,
and, when WdNames changes, `Waddamburo.App --dump-wd=tools/vscode-waddamburo/wd-names.json`. Commit on `staging`
(skin repo: `main`), one commit per phase, ending with the repo's attribution line.

### Phase 1 — Contract number

- `WdNames.Contract` (int, start at 2: the names changed a lot since `movies/skin.json` said 1). Bump rule in its doc
  comment: bump when a name a movie may use is removed or changes meaning; adding names does not bump.
- Set `movies/skin.json` `"contract"` to it (skin repo commit + submodule bump).
- `SkinLint`: error when `contract` is missing or differs from `WdNames.Contract` ("made for contract N, this
  Waddamburo is M").
- Engine: a small `SkinInfo` reader (`src/Waddamburo.Game/Scenes/SkinInfo.cs`: name, author, version, contract from
  `skin.json`; null on a missing/bad file). Used by phases 2-4.
- Check: unit test for `SkinInfo` + lint message.

### Phase 2 — Installed skins and the Skin setting

- Setting `skin` (string, default `""` = bundled Drumhead) in `ArcadeSettings.Keys.cs`; saved like the others.
- Skin roots, in `GameShell` where `PackageRoot`/`BundledRoot` are set:
  - `--skin-dev=<folder>` wins (as now).
  - else `skin` names a folder under `USRDIR/waddamburo/skins/`: if it exists and its `SkinInfo.Contract ==
    WdNames.Contract`, it is the `PackageRoot`; otherwise log one line and add a notice ("Skin 'X' was made for another
    Waddamburo version; using the default skin") and use the old behaviour.
  - else the old behaviour (`USRDIR/waddamburo/movies` over bundled). Keep it: existing users' overrides still work.
  - `BundledRoot` stays the engine `movies/`: a skin folder may hold only the packages it changes; the rest fall back to
    Drumhead (this is how the starter template stays small, see phase 3).
- Settings menu (`HomeMenu.cs`, Waddamburo frontend only): "Skin" choice listing "Default (Drumhead)" + each folder
  in `skins/` by its `skin.json` name (folder name when none), incompatible ones shown but greyed with "(other
  version)". Changing it needs the screens rebuilt: simplest is the existing restart path (`RequestRestart`) after
  saving — `ponytail:` comment that a live swap could reuse `SkinDevReload.ReloadNow`.
- Check: unit test of the root choice (pure function: settings + folder listing + SkinInfo → roots + notice), no IO
  in the test beyond a temp folder.

### Phase 3 — Starter template

New folder `skins/starter/` in this repo (engine side, MIT, original work only), copied beside the executable by the
build exactly like `movies/` (find the existing copy step for `movies/` in `src/Waddamburo.App/Waddamburo.App.csproj`
and mirror it). Contents:

- `skin.json`: name "Starter", author "Waddamburo", version "1.0.0", contract = `WdNames.Contract`.
- `README.md`: one page for skin authors (see phase 6; can start as a stub).
- `song_select/song_select/` — **the main piece**: a plain vertical list, written to be read and changed.
  - Same engine contract as Drumhead's Song Select (scope `select` in WdNames): request `rows.window`, read
    `rows.count`, `selected.row`, `row.kind/title/subtitle/depth/opened/count/levels/folder`, `selected.path`,
    `chart.count/name/course/stars`, `scores.*`, `best.*`; requests `select.row`, `row.open`, `row.close`,
    `select.course`, `select.chart`, `song.start`, `select.menu`; events `drum.hit`, `select.back`, `rows.rebuilt`.
    Copy the behaviours, not the geometry, from `movies/song_select/song_select/scripts/main.as`: decide on folder →
    open/close; on song → chart picking (Ka steps charts, Don plays, a back choice), back row → close parent,
    wiggle optional (leave out), `select.back` → leave chart picking / close parent / `select.menu`, `rows.rebuilt` →
    forget row clips, `select.timeLeft` 0 → pick something.
  - Layout: ~12 rows on the left, indented by `row.depth`, cursor row highlighted, list scrolls to keep the cursor
    centred (no easing beyond a simple lerp); right side: title, subtitle, a row of chart buttons (name + stars) with
    "‹ n" / "n ›" when more than fit, best score, top-3 online scores; breadcrumb from `selected.path` at the top.
  - Target size ≤ 300 lines of script, commented for a reader who knows little ActionScript. Reuse `scenes.json`
    roles exactly as Drumhead uses them for this screen.
- `entry/entry/` — a simple main menu: logo, "Hit DON to join" / two modes (Play, Dan) chosen with rims, plus the music
  player line (`music.title/artist/category/paused`). Port the logic of `movies/entry/entry/scripts/main.as` that the
  contract needs (who's playing via `seat.*`/`account.*`, `player.join`, `session.start`), drop the orbit/drum
  animation. ≤ 200 lines.
- `enso_result/result/` — simple results: numbers in a column (score, good/ok/bad, combo, rolls, gauge, cleared),
  `result.continue` on Don. ≤ 120 lines.
- Everything else: **not copied** — the starter relies on the bundled fallback (phase 2). Its `scenes.json` only
  needs the screens whose layers differ; check `SkinScenes` merge rules (a user `scenes.json` "wins whole": if that
  makes partial files impossible, copy Drumhead's `scenes.json` into the starter unchanged and note it).
- Check: `--lint-skin=skins/starter` 0 errors; a headless run on a **scratch install** (see Testing) with
  `--skin-dev=skins/starter --start-scene=song-select --ticks=200 --screenshot=x.bmp` shows the list; add a movie test
  like `tests/Waddamburo.Game.Tests/FreeTimeCounterTests.cs` `TheSongSelectListsTheRowsAndPlaysTheChosenCourse` for the
  starter's Song Select (publish rows/charts, emit drum hits, assert the requests).

### Phase 4 — Editor: New / Open skin

In the editor home (`src/Waddamburo.Editor/Movies/Session/Skin.cs`, ImGui):

- Top bar: current skin name + folder, buttons **New skin…**, **Open skin…**.
- **New skin**: dialog with name (folder name = slug of it, unique under `skins/`), author, template (Starter |
  Drumhead copy). Copies the template folder recursively into `USRDIR/waddamburo/skins/<slug>/` (Drumhead copy = the
  bundled `movies/` minus `.git*`, `previews/` kept), rewrites its `skin.json` (name, author, version "0.1.0",
  contract), then opens it.
- **Open skin**: list of `skins/*` with name/author/version/contract status; the bundled Drumhead and the starter
  listed too but opened **read-only** (editing disabled, a banner "Read-only: Duplicate to edit" with a Duplicate
  button = New skin from it).
- The editor needs to know `USRDIR`: pass it to the editor process (`--data=<USRDIR>` or reuse the argument the game
  gets) — add it to the editor launch in phase 5 and to `RunSkin`.
- Opening a skin = reload the editor's skin root (the same path `RunSkin` takes) and restart the game child (phase 5).
- Check: unit test of the copy + `skin.json` rewrite (temp folders), including slug collision.

### Phase 5 — The editor owns the game

- New `src/Waddamburo.Editor/Skin/GameChild.cs` (or in App/Tools if it needs App types): starts
  `Environment.ProcessPath` with the game's normal arguments (USRDIR, `--no-crash-screen`) plus
  `--skin-dev=<skin folder> --attach=<port>`; the **editor is now the server** (move the listener from
  `SkinEditorLink` to the editor side; `SkinLive` connects the other way, or keep the wire format and just swap who
  listens — keep `SkinLinkWire` messages unchanged). Exposes `Start`, `Stop`, `Restart`, `Running`, `Exited(code)`,
  and the last ~50 lines of the child's stdout/stderr.
- Toolbar: **Play / Stop / Restart**, status ("Running", "Stopped", "Crashed (code n)" with the log tail in a panel).
  Auto-restart: on opening another skin, on New skin, on `scenes.json` saves that need a reload only if the existing
  live reload cannot handle it (it can today: keep using it), on a crash only when the user presses Restart.
- The child runs with plays voided as today (`GameShell.SkinEditing` must be true when `--attach` is given) and muted
  by default (pass a flag; a toolbar toggle unmutes).
- F7 in the game (`GameShell.openSkinEditor`): launch the editor with `--skin=<current skin folder> --data=<USRDIR>`
  (no `--attach`), then quit the game (`Application` close / the existing quit path). The editor, started without a
  game, starts its child at once. Bundled skin → the editor opens it read-only (phase 4).
- Remove what becomes dead: the game-side server in `SkinEditorLink` and the "closing the editor restarts the game"
  path, if nothing else uses them. Update `docs/development/movie-editor.md` ("Beside the game (F7)").
- Check: a test for the child's argument building; manual check script in the PR description (see Testing).

### Phase 6 — Author guide

- `skins/starter/README.md` (copied into every new skin): what a skin folder is, the editor workflow (New skin, Play,
  F7, Problems tab), where scripts live and how to edit them (VS Code + `tools/vscode-waddamburo`), the three
  data verbs (`Wd.get`, `Wd.on`, `Wd.request`) with one example each, the fallback rule (only changed packages needed),
  lint before sharing, how to share (zip the folder → others unzip into `waddamburo/skins/`), the contract number.
- Link it from `movies/README.md` and `docs/development/free-movies.md`.

## Testing rules (important)

- Never run headless `--press` navigation against the user's real install: it saves settings (Group/Sort, last
  song, recently played) into `USRDIR/waddamburo/`. Make a scratch install: a folder whose entries are symlinks to the
  real USRDIR's, except `waddamburo/`, which is a copy (without `logs`, `screenshots`, `backup-*`, `sync`), with
  `master_volume = 0` and `dev_no_focus_pause = true` in its `config.cfg`.
- Judge performance in Release builds only.
- Skin script globals share one namespace: a `function x` and a `var x` collide silently (the var overwrites it).
  Grep a new name before adding it.
- `pkill -f` patterns must not match the shell running them (use `'net10.0/Waddambur[o]'`).
- The user drives windowed checks; launch the window in the background and ask.

## Out of scope

Shared parts between movies, an LSP, a live skin swap without restart, downloading skins from the internet
(planned separately: skin releases fetched by contract version), the Green frontend.
