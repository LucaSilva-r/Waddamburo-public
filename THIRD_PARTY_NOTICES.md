# Third-party notices

The SDL platform adapter and application now restore the SDL3-CS runtime package.
The gameplay clock/input repair also uses osu!lazer's `GameplayClockContainer.cs`
and Taiko `DrawableHit.cs` at commit `48c4800e3ae4ee752452cdff83bd3787ccf3105f`
as architectural references (MIT, copyright ppy Pty Ltd). No source was copied;
the independent implementation and source links are recorded in
`docs/development/gameplay-integration.md` and `docs/legal/provenance.md`.

The test project and the osu!lazer library provider also restore:

| Component | Version | License | Use |
| --- | --- | --- | --- |
| xUnit.net and Visual Studio runner | 2.9.3 / 3.1.4 | Apache-2.0 | Unit and architecture tests only |
| Microsoft.NET.Test.Sdk | 18.10.1 | MIT | Test discovery and execution only |
| coverlet.collector | 6.0.4 | MIT | Optional test coverage collection only |
| QRCoder | 1.6.0; <https://www.nuget.org/packages/QRCoder/1.6.0>; upstream commit `bd980577640c47f8bb881cf24c8443415a579d36`; copyright 2013-2018 Raffael Herrmann | MIT | Builds the QR codes the home player setup shows for signing in and joining with a code; no dependencies on .NET 6+. License text: `eng/packaging/licenses/QRCoder.txt` |
| SharpCompress | 0.50.4; <https://www.nuget.org/packages/SharpCompress/0.50.4>; upstream commit `c083c6efd843a844b0c8f7878787360e815be781`; copyright (c) 2014 Adam Hathcock | MIT | Reads the zip, 7z, rar and tar archives a player imports Green from on a phone. License text: `eng/packaging/licenses/SharpCompress.txt` |
| Tmds.DBus.Protocol | 0.21.3; <https://www.nuget.org/packages/Tmds.DBus.Protocol/0.21.3>; upstream commit `8cb04f66c330b64244e996ff68f685f27f7381a0`; copyright (c) 2017 Tom Deseyn | MIT | Shows the main menu's music player to the Linux desktop (MPRIS over D-Bus), so the media keys reach it. License text: `eng/packaging/licenses/Tmds.DBus.Protocol.txt` |
| Mochiy Pop P One | `MochiyPopPOne-Regular.ttf` from <https://github.com/google/fonts/tree/63082b6587710953689e74734d9af6ea1ca649b8/ofl/mochiypoppone> (SHA-256 `0031243aa1290c63c7551f8cdf06b1631a5c72033d12b2b7c595e60660007252`); copyright 2020 The Mochiypop Project Authors | SIL Open Font License 1.1 | Unmodified, gzipped and embedded in the executable (`src/Waddamburo.App/Resources/fonts/`); the title and UI font when the user supplies none. License text: `eng/packaging/licenses/MochiyPopPOne.txt` |
| Noto Sans CJK JP Black | `NotoSansCJKjp-Black.otf` from <https://github.com/notofonts/noto-cjk/tree/165c01b46ea533872e002e0785ff17e44f6d97d8/Sans/OTF/Japanese> (SHA-256 `cd66686594a861a42fe752990a406fcedafb51b3a91d6639f30f8948f7a10b4d`); copyright 2014-2021 Adobe, with Reserved Font Name 'Source' | SIL Open Font License 1.1 | Modified: subset with fontTools `pyftsubset` to the characters Mochiy Pop P One lacks (hinting removed), keeping its name (no Reserved Font Name), gzipped and embedded; the fallback that draws characters the title font lacks. License text: `eng/packaging/licenses/NotoSansCJK.txt` |
| Jua | `Jua-Regular.ttf` from <https://github.com/google/fonts/tree/cbe7e8d481ca94724c15fd4ed93694f2ccf500a7/ofl/jua> (SHA-256 `769677aef240bfc3b9965f2b50748075bff885e6c6992fc591a3fb268279f898`); copyright 2018 The Jua Project Authors | SIL Open Font License 1.1 | Modified: subset with fontTools `pyftsubset` 4.68.0 to Hangul (U+1100-11FF, U+3130-318F, U+A960-A97F, U+AC00-D7AF, U+D7B0-D7FF; hinting removed), unitsPerEm lowered from 1000 to 890 and outlines moved down 30 units (its Hangul drawn as tall as the title font's kanji, centred on the same line), keeping its name (no Reserved Font Name), gzipped and embedded; draws Korean behind the title font, before the Noto fallback. License text: `eng/packaging/licenses/Jua.txt` |
| Kosugi Maru | `KosugiMaru-Regular.ttf` from <https://github.com/google/fonts/tree/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/apache/kosugimaru> (SHA-256 `4b8d0022c8dadd090ef67cd1f71f130714767af7806cba2eb4ebe4b0271c1d68`); copyright 2010 The Kosugi Maru Project Authors | Apache License 2.0 | Unmodified, gzipped and embedded in the executable (`src/Waddamburo.App/Resources/fonts/`); the arcade service menu's font and the effects editor's antialiased UI font (the same resource is embedded by Platform.Sdl). License text: `eng/packaging/licenses/KosugiMaru.txt` |
| M PLUS Rounded 1c | `MPLUSRounded1c-Regular.ttf` from <https://github.com/google/fonts/tree/84efd8ad78c3710ad14bd909e3bc407151885628/ofl/mplusrounded1c> (SHA-256 `b75708b53e45b06d17d470aeeca5b766e3d1b3999f03f13ec4eb863ca846c14c`); copyright 2016 The Rounded M+ Project Authors | SIL Open Font License 1.1 | Modified: subset with fontTools `pyftsubset` to Latin-1 Supplement, Latin Extended-A/B, combining marks and Latin Extended Additional (hinting removed), keeping its name (no Reserved Font Name), gzipped and embedded; draws the accented Latin letters Kosugi Maru lacks in the menus. License text: `eng/packaging/licenses/MPLUSRounded1c.txt` |
| M PLUS Rounded 1c Black | `MPLUSRounded1c-Black.ttf` from <https://github.com/google/fonts/tree/main/ofl/mplusrounded1c> (SHA-256 `eedef669badebcf3b736253ea3d563e2a0ed97b82d39f0bded428d31f40dbf94`); copyright 2016 The Rounded M+ Project Authors | SIL Open Font License 1.1 | Unmodified, in `games/shared/skin/fonts/` beside its license (`OFL.txt`); the Green frontend's overlay menus and notices. |
| ppy.SDL3-CS | 2026.722.0; <https://www.nuget.org/packages/ppy.SDL3-CS/2026.722.0>; upstream commit `7f836c9f21dad8ee68e70432e5b7d38ceae47eaa`; copyright 2024 ppy Pty Ltd | MIT | Generated C# bindings loaded by the SDL platform adapter |
| SDL | bundled native revision `SDL-3.5.0-a8591d9`; <https://github.com/libsdl-org/SDL/tree/a8591d9>; copyright 1997-2026 Sam Lantinga | Zlib | Platform-native shared library bundled by SDL3-CS and loaded dynamically; distributions must retain SDL's copyright and Zlib license text |
| WebAssembly for .NET | 2.1.0; <https://www.nuget.org/packages/WebAssembly/2.1.0>; upstream commit `70c46c0ee78abbdca92490a1881fe509605c5c3d`; copyright Ryan Lamansky | Apache-2.0 | Compiles the user-supplied vgmstream WebAssembly release to .NET code at run time, referenced by `Waddamburo.Platform.Sdl`. License text: `eng/packaging/licenses/WebAssembly.txt`. |
| ImGui.NET | 1.91.6.1; <https://www.nuget.org/packages/ImGui.NET/1.91.6.1>; upstream commit `8e26803be78b344fd68834817905405b3cdffb94`; copyright 2017 Eric Mellino and ImGui.NET contributors | MIT | Managed bindings and bundled native cimgui runtime, referenced by `Waddamburo.Platform.Sdl`; Linux x64 and Windows x64 libraries ship through NuGet runtime assets. License in `eng/packaging/licenses/ImGui.NET.txt`. |
| Dear ImGui / cimgui | Dear ImGui 1.91.6 (via ImGui.NET 1.91.6.1); <https://github.com/ocornut/imgui/tree/v1.91.6>, <https://github.com/cimgui/cimgui/tree/1.91.6>; copyright 2014-2024 Omar Cornut, copyright 2015 Stephan Dilly | MIT | Native UI library and C bindings bundled by ImGui.NET, including Dear ImGui's default embedded ProggyClean font (MIT, copyright 2004-2005 Tristan Grimmer). Licenses in `eng/packaging/licenses/DearImGui.txt`, `cimgui.txt`, and `ProggyClean.txt`. No upstream backend code is copied. |
| bgfx C# bindings | `bgfx/bindings/cs/bgfx.cs` from the bgfx.cmake v1.161.9510-579 release archive (below); copyright 2011-2026 Branimir Karadzic | BSD-2-Clause | Generated P/Invoke bindings vendored unchanged as `src/Waddamburo.Platform.Sdl/Rendering/Bgfx/bgfx.generated.cs` except for a first line marking it generated and disabling compiler warnings |
| bgfx shaderc | built from the bgfx.cmake v1.161.9510-579 archive (below); bundles glslang, SPIRV-Cross, SPIRV-Tools, glsl-optimizer, fcpp and DirectXShaderCompiler under their own permissive licenses | BSD-2-Clause plus bundled tool licenses | Build tool only: `eng/build-shaders.*` runs it to compile the `.sc` shaders; D3D11 bytecode uses the Windows SDK's `d3dcompiler_47.dll` on Windows. Not packaged at runtime. |
| osu!lazer Taiko gameplay reference | upstream commit `48c4800e3ae4ee752452cdff83bd3787ccf3105f`; <https://github.com/ppy/osu/tree/48c4800e3ae4ee752452cdff83bd3787ccf3105f>; copyright 2025 ppy Pty Ltd | MIT | Architectural reference for Waddamburo's independently written timestamped hit-object and separate control-point model. Consulted files include `osu.Game/Beatmaps/ControlPoints/ControlPointInfo.cs`, `TimingControlPoint.cs`, `osu.Game/Rulesets/Scoring/HitWindows.cs`, and Taiko `DrawableHit.cs` / `TaikoHitWindows.cs`; no osu! source is packaged or copied verbatim. |
| osu!taiko difficulty and performance formulas | `osu.Game.Rulesets.Taiko/Difficulty` and `osu.Game/Rulesets/Difficulty` from <https://github.com/ppy/osu> at commit `6d791db`; copyright ppy Pty Ltd | MIT | Ported in condensed form to `src/Waddamburo.Game/Scores/TaikoPerformance.cs`: the pp the score server gives a play. License text: `eng/packaging/licenses/osu.txt` |
| Realm .NET | 20.1.0; <https://www.nuget.org/packages/Realm/20.1.0> | Apache-2.0; the bundled Realm Core 20.1.2 license and third-party notices are included | Read-only dynamic access to osu!lazer's `client.realm` (no osu! model assembly) and the dynamically loaded platform-native wrapper |
| MongoDB.Bson | 2.21.0; transitive from `Realm` | Apache-2.0 | Realm value support. The license is copied from the NuGet package. |
| Remotion.Linq | 2.2.0; <https://github.com/re-motion/Relinq/tree/v2.2.0>; copyright rubicon IT GmbH | Apache-2.0 | LINQ query parsing via Realm. The upstream license is included. |
| .NET for Android | Workload version selected by the .NET SDK at build time | MIT and bundled third-party terms | The APK contains the license and notice files from the installed Android workload. |
| tja2fumen soul-gauge table | `hp_values.csv` from <https://github.com/vivaria/tja2fumen> as vendored in TaikoRecomp `tools/vendor/tja2fumen` (2026-09-19); SHA-256 `990ccdcf0b6866c39eedd92e444bd16ea01f81129dbc4923badc16a33370557b`; copyright 2023 Vivaria | MIT | Data file embedded unchanged in `Waddamburo.Game` as `Gameplay/Data/soul-gauge-rates.csv` (per-note soul-gauge amounts by course, star band and note count); the MIT text sits beside it as `soul-gauge-rates.LICENSE.txt` and must accompany release notices. |
| tja2fumen note syllables | `fix_dk_note_types` / `replace_alternate_don_kas` in `tja2fumen/converters.py` from <https://github.com/vivaria/tja2fumen> as vendored in the Waddamburo lab `tools/tja2fumen` (2026-09-27); copyright 2023 Vivaria | MIT | Clustering rule reimplemented in `Waddamburo.Game/Gameplay/TaikoNoteText.cs` to give TJA notes their do/ko/ka text; no source copied. |
| tja2fumen branch conditions | `set_branch_info` and the branch-point header handling in `tja2fumen/classes.py` / `converters.py` from <https://github.com/vivaria/tja2fumen> as vendored in the Waddamburo lab `tools/tja2fumen` (2026-09-27); copyright 2023 Vivaria | MIT | 譜面分岐 rules reimplemented in `Waddamburo.Providers.Tja/TjaPlayableChartReader.cs` (TJA conditions as fumen thresholds) and `Waddamburo.Providers.Stock/FumenChartReader.cs` (header weights, per-measure thresholds); no source copied. |
| TaikoRecomp / TaikoZucchini title-layout profiles | TaikoRecomp `src/taiko_title_render.c` at `1dc686003e705194b0187c0cb19e84276504645d`; TaikoZucchini `core/title_render.c` at `f3273008d24682f42e089bcf407508390abbc7d7`; copyright 2026 Luca Silva | MIT | Typography constants and Unicode-layout sets adapted into the independently written optional FreeType title rasterizer; no upstream source file or font is packaged. The root `LICENSE` contains the applicable MIT notice. |
| Real-ESRGAN realesr-animevideov3 model | ncnn weights `realesr-animevideov3-x3.param` (SHA-256 `d1a5755008791d09b57e3425fc9dd0bd26b00fdf79c606210bc0e693f8230881`) and `.bin` (SHA-256 `548a36f9c3f4ab8da56cd3b13badf23968bee207b396dad14d04b830e5f2ab2d`) from `realesrgan-ncnn-vulkan-20220424-ubuntu.zip`, <https://github.com/xinntao/Real-ESRGAN/releases/tag/v0.2.5.0>; copyright 2021 Xintao Wang | BSD-3-Clause | Model weights vendored unchanged in `src/Waddamburo.App/Upscale/` and shipped in the `upscale` folder next to the executable; run by the independently written CPU inference `Presentation/CompactUpscaler.cs` to upscale the user's game textures locally. The BSD-3-Clause text sits beside them as `Real-ESRGAN.LICENSE.txt` and must accompany release notices. |
| bc7enc / bc7decomp | `bc7enc.cpp` (SHA-256 `b90444a091530a13c61fa6375583fcc9bc9ca47e474fd71f818876de68c1b581`), `bc7enc.h` (`f40f4a956ed6a8845b7909e83831de09512424408b32ca29551bf49aee2fecf6`), `bc7decomp.cpp` (`cfbe156926ebd96443b4407a9da1b5b7a424fdf989fedca3cf2fd0515e0c368a`), `bc7decomp.h` (`cbba8778640e0021f55ca686b6bc19e6960032539084c70af698922b05c5b242`) from <https://github.com/richgel999/bc7enc_rdo> at `b9438627eef73a1157e84201b6fa6eb2ffd6d9f0`; copyright 2020-2021 Richard Geldreich, Jr. | MIT (or public domain, at the user's choice) | Vendored unchanged in `native/texture/third_party/bc7enc/` with its `LICENSE`, compiled into `waddamburo_texture` to encode the upscaled-texture cache as BC7 and decode it for renderers without BC7. The license text must accompany release notices. |
| astcenc | 5.7.1 <https://github.com/ARM-software/astc-encoder> at `0affb51aaf0e0de3a8b038fa32487d59754a1eed`; copyright 2011-2026 Arm Limited | Apache-2.0 | The codec's sources vendored unchanged in `native/texture/third_party/astcenc/` with its `LICENSE.txt` (without the command line and the SVE and RISC-V parts), compiled into `waddamburo_texture`: turns BC7 pictures into ASTC for phones. The license text must accompany release notices. |
| lunasvg and plutovg | lunasvg 3.5.0 <https://github.com/sammycage/lunasvg> with the plutovg it bundles; copyright 2020-2025 Samuel Ugochukwu; plutovg's rasterizer and stroker derive from FreeType (FreeType License, `plutovg/source/FTL.TXT`) | MIT; FreeType License for the FreeType-derived files | Vendored unchanged in `native/texture/third_party/lunasvg/`, compiled into `waddamburo_texture` (static on the Switch): draws the SVG textures of skins on every platform. License texts: `eng/packaging/licenses/lunasvg.txt`, `plutovg.txt`, `plutovg-FTL.txt` |
| Microsoft.Data.Sqlite | 10.0.12; <https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.12>; copyright .NET Foundation | MIT | Local score database (`Waddamburo.Game/Scores`) and disposable song metadata cache (`Waddamburo.Catalog`) |
| System.IO.Ports | 10.0.0; <https://www.nuget.org/packages/System.IO.Ports/10.0.0>; copyright .NET Foundation | MIT | Serial port for the arcade BANAPASSPORT card reader (`Waddamburo.App/Online/BanapassReader.cs`) |
| libopus | 1.5.2; <https://downloads.xiph.org/releases/opus/opus-1.5.2.tar.gz>; SHA-256 `65c1d2f78b9f2fb20082c38cbe47c951ad5839345876e46941612ee87f9a7ce1`; copyright Xiph.Org Foundation, Skype Limited, Octasic, Jean-Marc Valin, Timothy B. Terriberry, CSIRO, Gregory Maxwell, Mark Borgerding, Erik de Castro Lopo, Mozilla, Amazon | BSD-3-Clause; license text installed as `opus/COPYING` | Statically linked into the bundled FFmpeg `avcodec`; encodes the decoded-audio cache (vgmstream-cli output) as Opus |
| SQLitePCLRaw (bundle_e_sqlite3, core, provider, lib) | 2.1.12; transitive from `Microsoft.Data.Sqlite`; <https://github.com/ericsink/SQLitePCL.raw>; copyright Zumero, LLC | Apache-2.0 | Managed SQLite bindings and the bundled native `e_sqlite3` library, loaded dynamically; retain the Apache-2.0 text |
| SQLite | bundled in `SQLitePCLRaw.lib.e_sqlite3` 2.1.12; <https://sqlite.org/copyright.html> | Public domain | Native database engine |
| SkiaSharp | 4.152.0 (`SkiaSharp`, `SkiaSharp.NativeAssets.Win32`, `SkiaSharp.NativeAssets.Linux.NoDependencies`, and `SkiaSharp.NativeAssets.macOS` restored but not shipped); <https://www.nuget.org/packages/SkiaSharp/4.152.0>; upstream commit `b40fe16da7ae`; copyright Microsoft Corporation | MIT | Managed bindings and the platform-native `libSkiaSharp` (Linux x64 without fontconfig, Windows x64), loaded dynamically; used for image work: blurred song backgrounds and texture scaling (`SongBackgroundService`, `TranslationPack`, `GreenOverrideRenderer`). License text: `eng/packaging/licenses/SkiaSharp.txt` |
| Skia and the libraries built into libSkiaSharp | bundled in SkiaSharp 4.152.0; <https://skia.org>; copyright Google LLC and the authors listed in the notices (among them FreeType, HarfBuzz, libjpeg-turbo, libpng, libwebp, zlib, expat, ANGLE) | BSD-3-Clause for Skia; each bundled library under its own permissive license | Native graphics library inside `libSkiaSharp`. The complete notices Microsoft ships with the packages must accompany releases: `eng/packaging/licenses/SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt` |
| osu!lazer score storage reference | upstream commit `48c4800e3ae4ee752452cdff83bd3787ccf3105f`; <https://github.com/ppy/osu>; copyright ppy Pty Ltd | MIT | Architectural reference for keeping every play with its replay and a scoring version for rescoring (`osu.Game/Scoring/ScoreInfo.cs`, `osu.Game/Database/RealmAccess.cs` schema versioning, `osu.Game/Screens/Play/SubmittingPlayer.cs`); no osu! source is packaged or copied. |

`src/Waddamburo.Providers.OsuLazer/packages.lock.json` records the exact full
transitive graph of the official game package. BLD-011 must collect and stage the
authoritative license text for every packaged transitive component before the
provider is linked into a release application.

The native dependency pipeline can download and build:

| Component | Version and source | License | Link/use mode and obligations |
| --- | --- | --- | --- |
| FFmpeg | 8.1.2; <https://ffmpeg.org/releases/ffmpeg-8.1.2.tar.xz>; SHA-256 `464beb5e7bf0c311e68b45ae2f04e9cc2af88851abb4082231742a74d97b524c` | LGPL-2.1-or-later for the reviewed configuration | Dynamically linked in developer presets; statically linked into `waddamburo_media` in release packages (`eng/package.sh`). GPL, nonfree, version-3-only, network, external libraries, programs, devices, and filters are disabled. Releases provide the exact FFmpeg and Opus sources in `ffmpeg-source.zip` and the platform configure records and vgmstream link inputs in `ffmpeg-relink-*.zip`. The matching Waddamburo source contains the [instructions for building and installing a modified media library](docs/development/ffmpeg.md#relinking-a-release). |
| vgmstream | Commit `09c9f40caae4747e44b6a993b3d5b654cef4d1f7`; <https://github.com/vgmstream/vgmstream/tree/09c9f40caae4747e44b6a993b3d5b654cef4d1f7>; source archive SHA-256 `7f012e143fe2945b2edae44bbfdfbad4671d5277c925d38d968a32659369383c` | ISC-style permissive license; copyright 2008-2025 Adam Gashlin, Fastelbja, Ronny Elfert, bnnm, Christopher Snowhill, NicknineTheEagle, bxaimc, Thealexbarney, CyberBotX, EdnessP, et al., with additional authors listed in upstream `COPYING` | Statically linked into `waddamburo_media` by the vgmstream backend and in release packages. The recipe disables G.719, G.722.1 Annex C (Siren 14), and its optional FFmpeg, MPEG, Vorbis, ATRAC9, CELT, Speex, CLI, and player components. The build excludes the Siren 14 helper sources that upstream otherwise compiles into the static archive. The exact upstream `COPYING` is staged beside the build. |
| vgmstream WebAssembly release (user-supplied) | Any official release's `vgmstream-wasm.zip`; <https://github.com/vgmstream/vgmstream/releases> | vgmstream's license plus that of its bundled codecs; releases before October 2026 include G.719 reference code with no identified redistribution grant | Not distributed, downloaded, or linked. When the user places it next to the executable or in the game folder, it is run in a sandbox to decode files the bundled decoder rejects (Nijiiro G.719 audio). |
| bgfx, bx, bimg | bgfx.cmake release v1.161.9510-579; <https://github.com/bkaradzic/bgfx.cmake/releases/tag/v1.161.9510-579>; source archive SHA-256 `2b489206be79d0841009c15853aa8717749373528a694933b926b797b4cfc992`; copyright 2010-2026 Branimir Karadzic | BSD-2-Clause | Built as the shared `bgfx` library (bx and bimg linked in) and loaded dynamically by the renderer; release packages ship it beside the executable. Linux builds enable the GLES 3.0 and Vulkan renderers only. The Windows x64 package patches bx to use its portable SIMD implementation and the baseline x86-64 compiler target. The BSD-2 notice must accompany binaries; `LICENSE` is staged beside the build. |
| Bungee (Basic edition) | Commit `61f52bf34be577d189d388772ddfa3696dee77d8`; <https://github.com/bungee-audio-stretch/bungee/tree/61f52bf34be577d189d388772ddfa3696dee77d8>; source archive SHA-256 `33a00cb1b8a47dd6bc012ee98c419205243e052d1880aca5ff08efea19064566`; copyright 2020-2026 Parabola Research Limited | MPL-2.0 | Unmodified sources compiled (`native/stretch`) and statically linked into `waddamburo_media` in release packages: the time-stretcher training mode plays slowed or sped-up songs through, keeping their pitch. MPL-2.0 covers those files only; their exact source is the pinned archive. `LICENSE` is staged beside the build. |
| Eigen | Commit `c29c800126982c561e8d0b9255dc65474cd98de3` (the one Bungee pins); <https://github.com/eigenteam/eigen-git-mirror/tree/c29c800126982c561e8d0b9255dc65474cd98de3>; source archive SHA-256 `57bad130ebe3ec0eda84e0cf998b9c5083473e520e96a97616bc69ca08c68514` | MPL-2.0 (with BSD, Apache-2.0 and MINPACK parts per its `COPYING.README`) | Header-only, compiled into Bungee. Its `COPYING.*` files are staged beside the build. |
| PFFFT | Commit `02fe7715a5bf8bfd914681c53429600f94e0f536` (the one Bungee pins); <https://bitbucket.org/jpommier/pffft/src/02fe7715a5bf8bfd914681c53429600f94e0f536/>; source archive SHA-256 `9adeb18ac7bb52e9fb921c31c0c6a4e9ae150cc6fcb20a899d4b3a2275176ded`; copyright 2013 Julien Pommier, 2004 the University Corporation for Atmospheric Research | FFTPACK license (BSD-style) | Compiled into Bungee (its FFT). The license, from `pffft.c`'s opening comment, is staged beside the build as `PFFFT/LICENSE.txt`. |
| FreeType | 2.14.2; <https://download.savannah.gnu.org/releases/freetype/freetype-2.14.2.tar.xz>; SHA-256 `4b62dcab4c920a1a860369933221814362e699e26f55792516d671e6ff55b5e1` (developer builds may use a system 2.13 or newer) | FreeType License (FTL) or GPL-2.0-or-later; used under the FTL | Statically linked into `waddamburo_text` in release packages, built without zlib, bzip2, PNG, Brotli, and HarfBuzz; dynamically linked to the system library in developer builds. The FTL requires crediting the FreeType Project in the documentation; `LICENSE.TXT` and `FTL.TXT` are staged beside the build. |

FFmpeg's combined license includes compatible separately licensed files. The built
`avcodec` library contains DCT objects derived from Independent JPEG Group software;
binary documentation must credit the Independent JPEG Group. Waddamburo applies no
changes to those files. The installed upstream `LICENSE.md` records their exact
terms and must accompany release notices.


Candidate runtime dependencies include SkiaSharp, SQLite, the tja2fumen converter, and offline
shader tools. A component must not be
linked or packaged until this file records:

- its exact version and source URL;
- its license and copyright notice;
- whether it is vendored, statically linked, dynamically linked, or run as a tool;
- all required license, notice, source-offer, and relinking material; and
- any build options that change its licensing, particularly FFmpeg codecs and GPL
  features.

License summaries are not substitutes for the license texts distributed with the
exact dependency versions. Release packages must include those authoritative texts.
Waddamburo never builds or ships G.719 code. Running a user-supplied
vgmstream is the user's own use of that program, not a representation that it
grants any particular patent, copyright, or redistribution rights.

Inter Regular 4.0, copyright The Inter Project Authors, SIL Open Font License 1.1. Source: https://github.com/rsms/inter/releases/download/v4.0/Inter-4.0.zip (`extras/ttf/Inter-Regular.ttf`), gzip-compressed without font modifications into `src/Waddamburo.App/Resources/fonts/Inter-Regular.ttf.gz` for the editor UI. License: `eng/packaging/licenses/Inter.txt`.

## Lucide editor icons

The movie editor embeds these SVGs (`circle`, `clapperboard`, `eye-off`, `eye`, `file-code`, `folder`, `image`, `maximize`, `move`, `pause`, `play`, `plus`, `rotate-cw`, `scaling`, `search`, `shapes`, `skip-back`, `skip-forward`, `square-dashed-mouse-pointer`, `step-back`, `step-forward`, `type`) from [Lucide](https://github.com/lucide-icons/lucide/tree/03eae6069edfc373673bd05d723491f05ba936e3/icons), revision `03eae6069edfc373673bd05d723491f05ba936e3`. Copyright (c) 2026 Lucide Icons and Contributors, ISC License; inherited Feather icons also carry the MIT notice, copyright (c) 2013-present Cole Bemis. The complete upstream license is shipped as `eng/packaging/licenses/Lucide.txt`.

Original SVGs are stored unchanged in `src/Waddamburo.Editor/Resources/Lucide/`. SHA-256:

| File | SHA-256 |
| --- | --- |
| `circle.svg` | `3a991bd47beaf9874fba6fdf87bbba442970a89b5e6aa391558bc8b0a00a0513` |
| `clapperboard.svg` | `e4d78946cda7812f13c431c68b6d4d0077a92217c7f468667a203f237e247d7e` |
| `eye-off.svg` | `774bcd975c5de781a4ee778c76e5591bcdeb409955f7054847e7e6003da0a520` |
| `eye.svg` | `5bf90197dd7629cad64a2e48d1186a71559deb6121207d10e3dc5b19ebaffdcf` |
| `file-code.svg` | `8ac619671f53653a483c2d5e2e6afe6d009c3198918cf76632e2cb4abf0d6721` |
| `folder.svg` | `f0d92b94b797a8ab7d4c4ae33c3236c47f64068351b4e14bdb5014ee42898a39` |
| `image.svg` | `619c9db58c879dce6250376ba67d9c9102ca6dbb3b1efb9294c9f180e22273a5` |
| `maximize.svg` | `1f790856b0de805ab62e871609f1990b89d227d472022e57a11fde015aad4826` |
| `move.svg` | `915074a1292f72d59165339b8b93f8d440c8d55b7116b52fca240b9ded5af74d` |
| `pause.svg` | `f122ec4ea7f5693a0b1baafa9c708b53980dc87b4aacb297c6e6f71c1a4c115c` |
| `play.svg` | `d7c34786135922a92b6896f6c2384ceeb0346afbf6041dc79982011411409833` |
| `plus.svg` | `7f6af73bf1ff6c4bca3f18351c8d1bdec6749c0c2530c4de5da85d520c21df17` |
| `rotate-cw.svg` | `ddcfe6d87240475946935e77411cd4d15a06f3d28a9b921bafed224ebe953668` |
| `scaling.svg` | `587b5758bfbf2df54bc4701819a58fc63278682760bfb05213f093840ff1cfd5` |
| `search.svg` | `283d371c2e433817bb9c0c8310caa6c77fa4177c0f4f1168d9c83b97af7389dc` |
| `shapes.svg` | `480e2301a977f7f2fc7133c330f48d8318b5fd3761b27a9c582997eb5aa47f1f` |
| `skip-back.svg` | `901579624a7d28036a39b3b8bd9e6da0e8cf771a79c67836d8a52b3e2287c031` |
| `skip-forward.svg` | `f6bdc4b8d453332bafcf1366a48d5ece4bd4f15eced97c85c3676bd22c5cadf9` |
| `square-dashed-mouse-pointer.svg` | `d8d8e5f243104d42d3a4b8e8928255a6da24c53cf2370d36676cd97cd6997ef9` |
| `step-back.svg` | `aaeb883bd737e64a3c46651d2a9610bfe78d658415fa56bdfcc6f026303aaaf7` |
| `step-forward.svg` | `9253ad46e005b2b4a011e9bbeb66aadab56306e4b3674e7da3008af2274a0bb7` |
| `type.svg` | `82c514732330f9c36c0f1f7fd1034634fa6ad21ba2016ffa76cf5d9608c3d6b1` |

The ribbon also embeds the following unmodified icons from [Lucide 0.468.0](https://github.com/lucide-icons/lucide/tree/0.468.0/icons) under the same license.

| File | SHA-256 |
| --- | --- |
| `bold.svg` | `79217276da6c19176d70060a93c792b2b30aae18a95fb0690c263a71851aed96` |
| `italic.svg` | `dcce4f9719febb8b04b030133c1d4ad82f68d13932ac806fbee620422000ac83` |
| `baseline.svg` | `9c440837ca30e011f684665ff3d0154b1d71fe401b9ff5bbc9d4d88f224f835a` |
| `remove-formatting.svg` | `aa3e6103e5ed9b6a8323867c600b4af8c415680feb73cddf578337d3e756fe91` |
| `align-left.svg` | `0023fac7527cb21f84b2e25737a5839507430099d74af054eb198f5d836a860e` |
| `align-center.svg` | `8f0c548d9e7a2dd20bdc826101d3a45366f8b3d26ddd08561a3d87d718a7857c` |
| `align-right.svg` | `fd9e93099fb853767b97c41c8ff54615fb02068320245f65aa36b19468506f74` |
| `palette.svg` | `fbe81d6b4e00ee35dfc9100ddeaaee72e2e1aeb4acb16568b768c316588d104d` |

## Starter skin

Starter adapts movie timelines and ActionScript callbacks from the MIT-licensed Waddamburo Drumhead skin, copyright 2026 Luca Silva. The source revision is [a9b3c34](https://github.com/LucaSilva-r/waddamburo-skin/tree/a9b3c342867e73c868e02623d49d8069063dcd60). The adapted packages cover attract, tutorial, Dan, gameplay effects, retry, shop and indicators. Starter supplies their SVG artwork and synthesised PCM cues.

Kosugi Maru Regular is distributed unmodified under Apache License 2.0, copyright 2010 The Kosugi Maru Project Authors. [Font source](https://github.com/google/fonts/tree/2fe1e8c6b137fb13041a7cfca6fdcd8a910ea4dc/apache/kosugimaru). The font and license ship in `skins/starter/fonts/`.

## Shader Slang

Desktop builds optionally stage the prebuilt [Shader Slang](https://github.com/shader-slang/slang) compiler (`slangc` and `libslang-compiler`, release `v2026.23`) for compiling skin fragment shaders to bgfx shader binaries. Licensed under the Apache License 2.0 with LLVM Exception (`Apache-2.0 WITH LLVM-exception`).

## osu! library marks

The [osu!lazer](https://github.com/ppy/osu-web/blob/master/public/images/layout/osu-lazer-logo-triangles.svg) and [osu!stable](https://github.com/ppy/osu-web/blob/master/public/images/layout/osu-logo-triangles.svg) logos combine ppy's triangle backgrounds with the matching [lazer wordmark and rim](https://github.com/ppy/osu-web/blob/master/public/images/layout/osu-lazer-logo-white.svg) and [stable wordmark and rim](https://github.com/ppy/osu-web/blob/master/public/images/layout/osu-logo-white.svg). These marks belong to ppy Pty Ltd. Green uses them to identify local libraries under the [osu! brand identity guidelines](https://osu.ppy.sh/wiki/en/Brand_identity_guidelines). No endorsement is implied. These marks are excluded from the project's license.
