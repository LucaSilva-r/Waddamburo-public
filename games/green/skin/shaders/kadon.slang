// plain
// OpenTaiko's Kadon (TJA G) has no art in Green's files: the big ka with its blue turned purple. Hues from 160 to 250
// degrees turn by 85 at their own saturation and value, fading out to 140 and 270; white, black, red and the faces stay.
float4 effect(float2 uv, float4 colorMul, float4 colorAdd) {
    float4 tex = sampleTex(uv);
    float high = max(tex.r, max(tex.g, tex.b));
    float low = min(tex.r, min(tex.g, tex.b));
    float chroma = high - low;
    // Only hues between green and magenta matter, where red is never the largest.
    float hue = (tex.g >= tex.b ? 120.0 + 60.0 * (tex.b - tex.r) / max(chroma, 0.001) : 240.0 + 60.0 * (tex.r - tex.g) / max(chroma, 0.001));
    float amount = tex.r >= high || chroma < 0.01 ? 0.0 : saturate(min(hue - 140.0, 270.0 - hue) / 20.0);
    float turned = (hue + 85.0) / 60.0;
    float3 pure = saturate(float3(abs(turned - 3.0) - 1.0, 2.0 - abs(turned - 2.0), 2.0 - abs(turned - 4.0)));
    float3 rgb = lerp(tex.rgb, low + chroma * pure, amount);
    return premultiply(float4(rgb, tex.a) * colorMul + colorAdd);
}
