# Make your first Waddamburo skin

Press **F7** in the Waddamburo frontend. The editor opens the skin you were playing and starts a muted game beside it. On the editor’s home page, choose **New skin…**, enter a name and author, then choose **Starter** for three small examples or **Drumhead** for the full set of screens. **Duplicate** makes an editable copy of a read-only template. **Open skin…** returns to an installed project.

Open **Components** and choose `song_select/song_select`. Its `movie.json` places the text fields. Its `scripts/main.as` fills them and handles drum hits. Change a field or script and save. The running preview reloads saved packages. Use **Play**, **Stop**, **Restart** and **Muted** on the home page to control it. Scores from preview games are void.

Each folder with a `movie.json` is a package. Starter supplies Entry, Song Select, Results, two basic gameplay layers and the intermissions.
The Song Select script moves cards past a fixed center and Entry scales a badge on drum hits. The intermission timelines use keyframes, `ease`, and cover/reveal labels. Open `enso_system/common/lane_obi` to see a score binding and a progress bar controlled by script. The game loads missing packages from Drumhead. The starter includes the complete `scenes.json` because the game picks a single scene file. You can reuse its roles when changing the layout.

Open the skin folder in VS Code to edit ActionScript. The engine repository’s `tools/vscode-waddamburo` extension provides names and completions. A movie reads state, subscribes to events and requests game actions. For example, a Results screen can use:

```actionscript
this.heading.text = Wd.get("song.title");
Wd.on("drum.hit", function(side, part) {
    if (part == "don") Wd.request("result.continue");
}, 1);
```

Before sharing, open the **Problems** tab and fix errors. The **contract** in `skin.json` identifies the names and behavior your scripts expect. These examples use contract 2. Check your scripts before updating it for another engine version.

Choose **File → Export skin (zip)** or zip the skin folder yourself. The recipient should extract it so that `USRDIR/waddamburo/skins/<folder>/skin.json` exists, then choose **Skin** in the game’s Settings. The new skin takes effect when the game restarts.
