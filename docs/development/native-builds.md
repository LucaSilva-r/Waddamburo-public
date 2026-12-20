# Native build configurations

Native dependencies and Waddamburo's native wrappers use checked-in CMake presets.
The build configuration is always an explicit preset; environment variables must
not alter compiled product behavior.

## Developer bootstrap

To build and run the game, see [BUILDING.md](../../BUILDING.md): it needs the
`linux-package` / `windows-package` preset (or its libraries from a release, via
`eng/fetch-native`), not the debug presets below.

The supported bootstrap commands validate the host architecture and required
tools, restore locked managed dependencies, build with CI warning policy, run the
managed and native tests, and use the same `bin/`, `obj/`, and `out/build/` layout
as CI:

```sh
# Linux x64
./eng/bootstrap.sh --configuration Debug
```

```powershell
# Windows x64, from a Visual Studio x64 developer PowerShell
./eng/bootstrap.ps1 -Configuration Debug
```

Use `Release` for release-policy validation or `Sanitize` for the native sanitizer
configuration (the managed build remains `Debug`). Pass `--with-ffmpeg` on Linux
or `-WithFFmpeg` on Windows to also build and audit the checksum-pinned minimal
FFmpeg libraries. That opt-in build downloads source into `out/downloads/` and can
take substantially longer than the default bootstrap.

The required tools are:

| Host | Required tools |
| --- | --- |
| Linux x64 | .NET 10 SDK, CMake 3.25 or newer, Ninja, and a C17/C++20 GCC or Clang toolchain |
| Windows x64 | .NET 10 SDK, CMake 3.25 or newer, Ninja, and Visual Studio 2022 C/C++ build tools in an x64 developer shell |
| FFmpeg opt-in | `make`; Windows additionally requires MSYS2 `bash` and `cmp` (from `diffutils`) |
| Text rasterizer opt-in | FreeType 2.13 or newer development package discoverable by CMake |

The scripts fail immediately for unsupported hosts or missing tools. They do not
install SDKs, mutate user-level configuration, or consult product behavior flags
from the environment.

Run presets from the `native` directory:

```sh
cd native
cmake --preset linux-debug
cmake --build --preset linux-debug
ctest --preset linux-debug
```

Linux developers and CI may replace `linux-debug` with `linux-release` or
`linux-sanitize`. Windows developers use the corresponding `windows-debug`,
`windows-release`, or `windows-sanitize` preset from a Visual Studio developer
shell with Ninja available.

The configurations have these purposes:

| Configuration | Optimization and diagnostics | Intended use |
| --- | --- | --- |
| `Debug` | Toolchain debug defaults, symbols, strict warnings | Local development and native ABI tests |
| `Release` | Toolchain release optimization, strict warnings | Packaging and artifact smoke tests |
| `Sanitize` | Debug information, low optimization, strict warnings, AddressSanitizer; UndefinedBehaviorSanitizer on Clang/GCC | Linux CI and focused native diagnostics |

Every project-authored native target must call
`waddamburo_configure_native_target(<target>)`. This applies the shared language,
warning, sanitizer, runtime-library, and staging policy. Dependency projects built
through `ExternalProject` or their own build systems must receive an equivalent
explicit configuration rather than inheriting untracked flags from the shell.

Generated files are written below `out/build/native/<rid>/<preset>/`; no native
build output belongs in source control.

The first project-authored native target is the versioned
[media C ABI](../../native/media/README.md). Its decoder entry points deliberately
report that the backend is unavailable until the pinned FFmpeg build is connected.
The separate [FFmpeg dependency procedure](ffmpeg.md) downloads and builds only
the reviewed codec/demuxer allowlist.

The optional title rasterizer is enabled with
`-DWADDAMBURO_BUILD_TEXT=ON`. It exposes only a small project-owned C ABI and
links dynamically to a system FreeType 2.13-or-newer development installation.
It accepts an explicit font path, optionally followed by fallback font paths
(newline-separated, ABI 1.7: each character is drawn by the first font that has it),
and returns premultiplied RGBA8; it does not discover, embed, or cache fonts (the app
extracts its bundled fonts, `src/Waddamburo.App/Cli/BundledFonts.cs`). Release packages link the
pinned FreeType below statically instead.

## Release packages

`eng/package.sh` builds both releases on a Linux x64 host (it additionally needs
`make` and the mingw-w64 GCC cross compiler, `x86_64-w64-mingw32-gcc`), or the Windows
release in an MSYS2 MINGW64 shell on Windows ([BUILDING.md](../../BUILDING.md)):

```sh
./eng/package.sh            # both; or: ./eng/package.sh linux|windows
```

The `linux-package` and `windows-package` presets (`WADDAMBURO_PACKAGE=ON`; the
Windows one uses mingw-w64 through `native/cmake/mingw-w64.cmake`, cross from Linux or
natively in an MSYS2 MINGW64 shell) build the pinned FFmpeg,
vgmstream (G.719 and G.722.1 disabled) and FreeType 2.14.2 as static libraries and fold them into
`waddamburo_media` and `waddamburo_text`. The result depends only on the C runtime and
system libraries (`libc`/`libm`; `kernel32`/`msvcrt`/`bcrypt`), and exports only the
project C ABI. The script then publishes the app self-contained with those two
libraries:

- `out/package/Waddamburo.exe`: a single-file publish; .NET extracts the native
  libraries (SDL3, SQLite and ours) on first run.
- `out/package/native-{win,linux}-x64.zip`: those libraries alone, which
  `eng/fetch-native.{ps1,sh}` unpacks into the package preset's stage folder so source
  builds work without a C toolchain.
- `out/package/Waddamburo-x86_64.AppImage`: a plain self-contained publish in an
  AppDir, packed with a pinned appimagetool and the static type-2 runtime (no FUSE 2
  needed on the target). It needs the glibc it was built with or newer, hence the
  release workflow's old runner.

The version comes from a `vX.Y.Z` tag on HEAD (or `WADDAMBURO_VERSION`); anything else
builds `0.0.0-dev`. Releases self-update (`src/Waddamburo.App/Hosting/SelfUpdate.cs`)
from the latest GitHub release of this repository. To release, push a `vX.Y.Z` tag:
`.github/workflows/release.yml` runs this script on GitHub's Ubuntu 22.04 runner (so the
AppImage needs only glibc 2.35) and drafts a release with the four binaries and one `Waddamburo.sources-and-licenses.zip` (GitHub lists assets by name: it
sorts last) holding the native libraries, `licenses.zip`, `licenses-win-x64.zip`,
`ffmpeg-source.zip`, and the platform-specific `ffmpeg-relink-*.zip` archives; for the Switch (GPL as a whole: its
FFmpeg has nvtegra hardware decoding), `licenses-switch.zip` and `ffmpeg-source-switch.zip` instead. The
AppImage carries the notices in `usr/share/licenses`. The APK carries its notices
in `assets/licenses`. See [Relinking a release](ffmpeg.md#relinking-a-release).
Publishing the draft is what installed copies pick up.
GitHub's asset SHA-256 digest is verified before an update is installed. Development
builds never update.

Direct3D 11 shaders cannot be compiled on Linux, so the compiled shaders are
committed; rerun `eng/build-shaders.ps1` on Windows (and `.sh` on Linux) after
changing a shader source. Both need the bgfx native build
(`-DWADDAMBURO_BUILD_BGFX=ON`) for `shaderc`.

## Mobile lock files and the workload pin

CI restores in locked mode. `src/Waddamburo.iOS/packages.lock.json` and `src/Waddamburo.Android/packages.lock.json`
are keyed by the platform version the .NET workloads bring (`net10.0-ios27.3`, `net10.0-android36.0`), so the
workloads are pinned in `.github/workflows/release.yml` (`WORKLOAD_VERSION`, a workload set), as the SDK is in
`global.json`. Both lock files also go stale when `Waddamburo.App` gains a project or package reference.

To move the pin or refresh a lock file, regenerate it on the runner (Linux has no iOS workload; never hand-copy
entries from the other platform's file): a throwaway branch with a one-job workflow on `xcode-27` that selects the
newest Xcode, runs `dotnet workload install ios --version <set>` and
`dotnet restore src/Waddamburo.iOS --force-evaluate -p:RestoreLockedMode=false`, and uploads the lock file as an
artifact. Commit it, then delete the branch. The Android file restores the same way on Linux.
