# Skin fragment shaders

Skins can attach custom GPU fragment shaders (written in [Shader Slang](https://shader-slang.org/)) to any Lumen movie clip.

## Layout

Place shader source files in `<skin>/shaders/<name>.slang`. Compiled bgfx binaries live in `<skin>/shaders/compiled/`:

- `<name>.spirv.bin` (Vulkan — Linux, Windows, Android)
- `<name>.glsl.bin` (Desktop OpenGL)
- `<name>.essl.bin` (OpenGL ES 3.0 — Linux fallback, Android, Switch)
- `<name>.metal.bin` (Metal — macOS, iOS)
- `<name>.dx11.bin` + `<name>.hlsl` (Windows D3D11; if a skin is published from Linux/macOS without `.dx11.bin`, Windows compiles `.hlsl` via the OS `d3dcompiler_47.dll` on first load and caches it)

## Writing a shader

The compiler injects a built-in preamble with the quad inputs, sampler, and uniforms. You only write `effect(...)` (plus any helper functions or structs you want):

```slang
// shaders/pulse.slang
float4 effect(float2 uv, float4 colorMul, float4 colorAdd) {
    float4 tex = sampleTex(uv);
    float pulse = 0.5 + 0.5 * sin(u_skin_time.x * 4.0 + uv.x * 6.28318);
    float3 rgb = tex.rgb * colorMul.rgb + colorAdd.rgb + float3(pulse * u_skin_param0.x, 0.0, 0.0);
    return premultiply(float4(rgb, tex.a * colorMul.a + colorAdd.a));
}
```

### Built-in helpers and uniforms
- `sampleTex(float2 uv)` — samples the clip's texture (`s_texture`, slot 0). `uv` is always 0..1 over the clip's own texture, even when the engine packs it into a shared atlas page (`u_skin_uv_rect` does the mapping; sample through `sampleTex`, not `s_textureTexture` directly).
- `sampleAudioSpectrum(float freq)` — samples the live 256-bin smoothed log-frequency FFT spectrum (`0..1`, 40 Hz to 14 kHz) from `s_audio` row 0 (slot 1).
- `sampleAudioWave(float t)` — samples the live 256-sample mono PCM waveform (`-1..1`) from `s_audio` row 1 (slot 1).
- `u_skin_audio` (`float4`) — `(bass, mid, high, energy)`, smoothed `0..1`. Prefer it to sampling `s_audio` per pixel for whole-screen levels.
- `premultiply(float4 straightColor)` — clamps to `0..1` and outputs premultiplied alpha as bgfx expects.
- `u_skin_time` (`float4`) — `(elapsedSeconds, deltaSeconds, windowWidth, windowHeight)` in pixels. Elapsed time wraps every hour.
- `u_skin_param0`, `u_skin_param1` (`float4` × 2) — per-clip parameters driven from ActionScript.

## Using from ActionScript

```actionscript
myClip._shader = "pulse";
myClip.setShaderParam(0, 0.25, 0, 0, 0); // u_skin_param0
myClip.setShaderParam(1, 1.0, 0, 0, 0);  // u_skin_param1

// Clear back to the default quad shader:
myClip._shader = "";
```

A shader set on a parent clip applies to its child quads unless a child sets its own `_shader`.

## Performance

A shader runs for every pixel its clip covers. For a full-screen effect, put it on one overlay clip (for light, a clip with `"blend": "add"` that returns colour only) instead of on each background layer, so crossfading backgrounds still costs one pass. The audio texture and levels are only computed while some skin shader is on screen.

A shader that only turns the texture's colours into others can say so with a line `// plain`: it samples through `sampleTex(uv)` and uses no other `uv` maths, time, or audio. Clips with the same plain shader and parameters then share draws over an atlas page like ordinary art, and the audio analysis stays off. Use it for anything many small clips wear. `games/green/skin/shaders/recolour.slang` is one.

## Compiling and hot-reloading

- **CLI:** `Waddamburo.App --compile-shaders=<skin-folder>`
- **Live dev (`--skin-dev=<skin-folder>`):** Saving a `.slang` file automatically recompiles it and reloads the GPU shader live without restarting the scene.
- **Export / Lint:** `--lint-skin` warns when a `.slang` file has missing or stale compiled `.bin` files; exporting a skin zip compiles shaders automatically when `slangc` is present.
