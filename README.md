<p align="center"><img src="docs/assets/waddamburo-logo.png" alt="Waddamburo logo" width="800"></p>
<p align="center"><i>A free, open-source drum rhythm game with its own engine and its own look.<br>独自のエンジンと独自の画面を持つ、無料・オープンソースの太鼓リズムゲーム。</i></p>
<h2 align="center"><a href="#japanese-guide">日本語ガイド</a></h2>
<p align="center"><a href="https://github.com/LucaSilva-r/Waddamburo-public/releases">Download</a> · <a href="#getting-started">Setup</a> · <a href="#basic-controls">Controls</a> · <a href="#play-online-with-taikonline">Online</a> · <a href="BUILDING.md">Build from source</a></p>

<h3 align="center">Waddamburo is an independent, open-source drum rhythm game. No other game is needed to play it.</h3>

<p align="center"><strong>THIS IS NOT A RECOMPILATION OR A MOD!!</strong></p>
<p align="center"><strong>THIS PROJECT WAS DEVELOPED WITH THE HEAVY USE OF AI</strong></p>

- **Its own engine**, written for this project.
- **Its own skin**, built in: every screen, sound and picture it needs to start and play.
- **Your own songs**: Waddamburo ships with none. Add TJA charts or your osu! library.
- **Your own skins**: a skin editor is included (**F7**).
- Uncapped FPS, one- and two-player support, and custom drum bindings.
- **Online scores and rankings** through [TaikOnline](https://taikonline.com), optional.

**Optional:** if you have your own copy of Taiko no Tatsujin Green Ver. (2019) or Nijiiro Ver., Waddamburo can also
use its screens and songs ([Green](#optional-use-your-own-copy-of-green),
[Nijiiro](#optional-use-your-own-copy-of-nijiiro)). **No Bandai Namco game code, artwork, music or
charts are included**, and Waddamburo does not help you get them.

## Getting started

1. Download `Waddamburo.exe` for Windows x64 or `Waddamburo-x86_64.AppImage` for
   Linux x64 from [Releases](https://github.com/LucaSilva-r/Waddamburo-public/releases).
2. Put it in an empty folder and launch it.
3. Choose your songs in **Settings → Games & Songs** (TJA or osu!).
4. Choose your player account or **Guest**, and play!

<details>
<summary>First launch on Linux</summary>

Make the AppImage executable through your file manager's permissions, or run these
commands in its folder:

```sh
chmod +x Waddamburo-x86_64.AppImage
./Waddamburo-x86_64.AppImage
```

</details>

<a name="optional-use-your-own-copy-of-green"></a>

## Optional: use your own copy of Green

Waddamburo can show the screens and play the songs of **Taiko no Tatsujin Green Ver. (2019)** from your own,
legitimately obtained copy. Other versions are unverified.

1. Put Waddamburo in your copy's **`USRDIR` folder**, next to the `data` folder, and launch it. Or choose
   **Settings → Games & Songs → Taiko Green** and pick the dump of your own copy.
2. Optional: Waddamburo ships its own title font (Mochiy Pop P One). To use the original one instead, place your
   legitimately obtained **DFPKanTeiRyu-XB** at `USRDIR/data/font/font.ttf` (create the `font` folder if needed) and
   restart.

On these screens, **"Waddamburo"** and its version always show in a corner: this is not the original game.

<a name="optional-use-your-own-copy-of-nijiiro"></a>

## Optional: use your own copy of Nijiiro

Waddamburo can also show the screens and play the songs of **Taiko no Tatsujin Nijiiro Ver.** from your own,
legitimately obtained copy. It is tested with version 39; other versions may miss songs or screens. Green is not needed.

1. Open **Settings → Games & Songs → Taiko Nijiiro** and choose your own dump. On a PC it is the unpacked folder, used where
   it is; on Android it is one zip, 7z or rar file, which the game copies for itself (about 2 GB, 6 GB with the songs). If its
   files are encrypted, enter their key; Waddamburo does not include it.
2. The import checks that everything is there and starts Nijiiro's screens, or says what is missing. The game's own songs are
   left out unless you ask for them (**Add the game's songs**).

Is it on your PC already? On your phone, Switch or another PC, set **Take it from** to **From a PC**: a paired PC with Waddamburo
open sends its Nijiiro, with the songs if you want them, and there is no key to type.

To play only its songs, with another frontend's screens, turn **Use its screens** off there, or on a PC choose the copy in
**Settings → Games & Songs → Add Songs → Another Taiko Release**: the same page opens if a key is still missing. Older
versions (such as 0.4 and 0.8) have no screens Waddamburo can use, but their songs can be added this way, without keys.

The **"Waddamburo"** mark shows on these screens as well.

## Play online with TaikOnline

**Sign in to save scores to your account and see online rankings in Song Select.**

In Song Select, highlight a song and press **L** to open its rankings (single-player).

1. On the player-select screen, choose **Sign in**.
2. Scan the QR code, or enter the code shown by the game on [TaikOnline](https://taikonline.com).
3. Return to the game, select your account, and start playing. It will be remembered
   on this PC for your next session.

Each player can choose their own account in two-player mode. On a friend's PC,
choose **Join with code** to use your account without saving the login there.

Online is optional: choose **Guest** to play without signing in. You can also play offline.

## Basic controls

| Drum hit | Player 1 | Player 2 |
| --- | --- | --- |
| Left rim — Ka | **D** | **Z** |
| Left centre — Don | **F** | **X** |
| Right centre — Don | **J** | **C** |
| Right rim — Ka | **K** | **V** |

**In menus, hit a rim to move and the centre to confirm.** Arrow keys and Enter also work.
The missing player can join from Song Select by hitting their drum.

| Shortcut | Action |
| --- | --- |
| **Escape** | Open the pause menu and Settings |
| **F11** | Toggle fullscreen |
| **Space** | Skip startup screens |
| **L** | Open or close the selected song's rankings in Song Select (single-player) |
| **P** | Add or remove the selected song as a favourite in Song Select |
| **Hold Q** | Restart during a song or its results |

To change keys or set up a controller or MIDI drum, open **Escape → Settings → Controls**.

**Arcade mode** (`mode = arcade` in `waddamburo/config.cfg`) plays like a cabinet: **F2** inserts a coin,
**F3** gives a service credit, and **Escape** is the test switch. It opens the service menu from anywhere
(the game stops and the credits are dropped); all the settings are there, and EXIT goes back to the attract.

## Make it your own

Open **Escape → Settings** to change language, volume, graphics, controls, and timing.
See the [settings map](docs/settings-map.md) for all sections and submenus.

- **Songs:** choose your TJA folders or osu! library in **Settings → Games & Songs**, or put TJA charts in a
  `custom_songs` folder next to Waddamburo. **Add Songs** there also takes them from a zip, 7z or rar, phones included.
- **Your files:** settings, scores and skins are in the `waddamburo` folder next to Waddamburo (on a Mac, in
  `~/Library/Application Support/Waddamburo`). Keep it when you move or update the game.
- **Slow PC?** Lower **Settings → Display → Render Resolution**.

Press **F8 during a local single-player song** to open the effects editor. The current run becomes
unranked. **File → Open TJA** opens an external chart and watches it for saves; effects save beside it as
`Song.wddmod`, with a section per course. For a stock chart, use **File → Export effects** to share a `.wddmod`;
the recipient selects the same song and course, presses F8, then uses **Import effects → Save**.

For build instructions on Windows and Linux, tests, release packaging, and
contributions, see the [Build and development guide](BUILDING.md).

<a name="japanese-guide"></a>

## 日本語ガイド

<h3 align="center">Waddamburoは、独立して開発されたオープンソースの太鼓リズムゲームです。ほかのゲームがなくても遊べます。</h3>

<p align="center"><strong>再コンパイル版・改造版（MOD）ではありません!!</strong></p>

- **独自のエンジン**：このプロジェクトのために新しく開発しました。
- **独自のスキン**：起動とプレイに必要な画面・音・画像をすべて内蔵しています。
- **曲は自分で追加**：曲は同梱していません。TJA譜面やosu!のライブラリを追加してください。
- **スキンの自作**：スキンエディターを内蔵しています（**F7**）。
- FPS制限なし、1人・2人プレイ、カスタム操作設定に対応しています。
- [TaikOnline](https://taikonline.com)での**スコア保存とランキング**（任意）。

**任意：** 太鼓の達人 [グリーンVer.（2019年）](#green-ja)または[ニジイロVer.](#nijiiro-ja)をお持ちの場合は、その画面と曲を使うこともできます。
**バンダイナムコのゲームコード、画像、音楽、譜面は一切含まれておらず**、入手方法の案内も行っていません。

### インストールと起動

1. [Releases](https://github.com/LucaSilva-r/Waddamburo-public/releases)から、
   Windows x64用の`Waddamburo.exe`、またはLinux x64用の
   `Waddamburo-x86_64.AppImage`をダウンロードします。
2. 空のフォルダーに置いて起動します。
3. **Settings → Games & Songs**で曲のライブラリ（TJAまたはosu!）を選びます。
4. 自分のアカウントまたは**Guest**を選んでプレイします。

Linuxではファイルの権限設定でAppImageの実行を許可するか、置いたフォルダーで次を実行します。

```sh
chmod +x Waddamburo-x86_64.AppImage
./Waddamburo-x86_64.AppImage
```

<a name="green-ja"></a>

### 任意：お持ちのグリーンVer.を使う

正規に入手した**太鼓の達人 グリーンVer.（2019年）**をお持ちの場合、その画面と曲をWaddamburoで使えます。
他のバージョンでの動作は未確認です。

1. ゲームデータの**`USRDIR`フォルダー**内（`data`フォルダーと同じ階層）にWaddamburoを置いて起動します。
   または、**Settings → Games & Songs → Taiko Green**から、お持ちのゲームのダンプを選びます。
2. 任意：Waddamburoは独自の書体（Mochiy Pop P One）を同梱しています。オリジナルの書体を使う場合は、正規に入手した
   **DFPKanTeiRyu-XB**を`USRDIR/data/font/font.ttf`に置き（`font`フォルダーがなければ作成）、再起動してください。

これらの画面では、隅に**「Waddamburo」**とバージョンが常に表示されます。オリジナルのゲームではありません。

<a name="nijiiro-ja"></a>

### 任意：お持ちのニジイロVer.を使う

正規に入手した**太鼓の達人 ニジイロVer.**をお持ちの場合も、その画面と曲をWaddamburoで使えます。バージョン39で動作を
確認しています。他のバージョンでは、一部の曲や画面が使えないことがあります。グリーンVer.は必要ありません。

1. **Settings → Games & Songs → Taiko Nijiiro**を開き、ご自身のダンプを選びます。PCでは展開済みのフォルダーをその場所の
   まま使います。Androidでは1つのzip、7z、rarファイルを選ぶと、ゲームがコピーします（約2 GB、曲も入れると約6 GB）。データが
   暗号化されている場合はキーを入力してください。キーは同梱していません。
2. 必要なものがそろっていればニジイロの画面が始まり、足りなければ何が足りないかを表示します。ゲームの曲は、選んだとき
   （**Add the game's songs**）だけ取り込みます。

すでにPCで使っている場合は、スマートフォン、Switch、別のPCで**Take it from**を**From a PC**にします。Waddamburoを開いている
ペアリング済みPCからニジイロを（希望すれば曲も）受け取れます。キーの入力は不要です。

ほかの画面で曲だけを使う場合は、同じページで**Use its screens**をオフにするか、PCでは**Settings → Games & Songs → Add Songs →
Another Taiko Release**でデータを選びます。キーが足りなければ、同じページが開きます。古いバージョン（0.4や0.8など）の画面は
使えませんが、曲はこの方法でキーなしで追加できます。

これらの画面にも**「Waddamburo」**の表示が出ます。

### TaikOnlineでオンラインプレイ

**アカウントにログインすると、オンラインでスコアを保存し、曲選択でランキングを確認できます。**

1人プレイの曲選択で、曲を選んで**L**を押すと、その曲のランキングを表示できます。

1. プレイヤー選択画面で**Sign in**を選びます。
2. QRコードを読み取るか、ゲームに表示されたコードを[TaikOnline](https://taikonline.com)で入力します。
3. ゲームに戻り、自分のアカウントを選んでプレイしてください。
   次回からも、このPCでアカウントを選べます。

2人プレイでは、それぞれ自分のアカウントを選べます。
友達のPCでは**Join with code**を選ぶと、ログイン情報をそのPCに保存せずに遊べます。
オンライン機能は任意です。ログインせずに遊ぶ場合は**Guest**を選んでください。
オフラインでもプレイできます。

### 基本操作

| 操作 | 1P | 2P |
| --- | --- | --- |
| 左ふち（カッ） | **D** | **Z** |
| 左面（ドン） | **F** | **X** |
| 右面（ドン） | **J** | **C** |
| 右ふち（カッ） | **K** | **V** |

**メニューでは、ふちで移動し、面をたたくと決定します。** 矢印キーとEnterも使えます。
曲選択中に、参加していない側の太鼓をたたくと、もう1人が参加できます。

| キー | 操作 |
| --- | --- |
| **Escape** | ポーズメニューや設定を開く |
| **F11** | フルスクリーンの切り替え |
| **Space** | 起動時の画面をスキップ |
| **L** | 曲選択で選んだ曲のランキングを開く・閉じる（1人プレイ） |
| **Qを長押し** | 演奏中または結果画面から曲をやり直す |

キーの変更やコントローラー・MIDI太鼓の設定は、**Escape → Settings → Controls**から行えます。

**アーケードモード**（`waddamburo/config.cfg`の`mode = arcade`）は筐体と同じ遊び方です。**F2**でコイン投入、
**F3**でサービスクレジット、**Escape**はテストスイッチで、どこからでもサービスメニューを開きます（ゲームは止まり、
クレジットは消えます）。すべての設定はそこにあり、EXITでアトラクトに戻ります。
メニュー項目名は、画面で見つけやすいよう英語表記で記載しています。

### 設定と追加楽曲

**Escape → Settings**から言語、音量、画質、操作、タイミングを変更できます。

- **曲：** **Settings → Games & Songs**でTJAまたはosu!のライブラリを指定するか、Waddamburoと同じ場所の`custom_songs`フォルダーに
  TJA譜面を入れてください。
- **データの場所：** 設定、スコア、スキンはWaddamburoと同じ場所の`waddamburo`フォルダーにあります（Macでは
  `~/Library/Application Support/Waddamburo`）。移動や更新のときも残しておいてください。
- **動作が重い場合：** **Settings → Display → Render Resolution**を下げてください。

Windows・Linuxでのビルド、テスト、リリース用ファイルの作成、開発・翻訳への参加については、
[ビルド・開発ガイド（英語）](BUILDING.md)を参照してください。

## Legal

Waddamburo is an independent project. It is not affiliated with, authorized by,
sponsored by, or endorsed by Bandai Namco Entertainment Inc. or its affiliates.
"Taiko no Tatsujin" and other referenced names and trademarks belong to their
respective owners and are used only to describe compatibility.

Waddamburo's source code is licensed under the [MIT License](LICENSE).
Third-party components retain their own copyrights and licenses, listed in
[Third-party notices](THIRD_PARTY_NOTICES.md). The MIT license does not replace
those licenses or apply to original game data or commercial fonts.

Original game data and commercial fonts are not distributed with Waddamburo.
They are not needed to play. If you use them, they must be your own legitimately
obtained files; their rights remain with their respective owners.

### 法的情報

Waddamburoは独立したプロジェクトであり、株式会社バンダイナムコエンターテインメントや
その関連会社とは関係がなく、各社の公認・許諾・後援を受けた製品ではありません。
「太鼓の達人」および記載されているその他の名称・商標は、それぞれの権利者に帰属し、
互換性を説明する目的でのみ使用しています。

Waddamburoのソースコードには[MITライセンス](LICENSE)が適用されます。
サードパーティ製コンポーネントの著作権とライセンスはそれぞれ維持され、
[サードパーティの権利表記](THIRD_PARTY_NOTICES.md)に記載されています。
MITライセンスは、これらのライセンスを置き換えるものではなく、
オリジナルのゲームデータや商用フォントにも適用されません。

オリジナルのゲームデータや商用フォントはWaddamburoに同梱・配布されていません。
プレイに必須ではありません。使用する場合は、正規に入手したご自身のファイルを用意してください。それらの権利は、それぞれの権利者に帰属します。
