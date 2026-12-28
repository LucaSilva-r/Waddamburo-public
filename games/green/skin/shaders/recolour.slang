// plain
// Green's flat J-POP folder in any colour: its art is one blue mixed with black and white, so how colourful a pixel is
// says how much of the blue it holds and the rest is white. The blue becomes u_skin_param0.rgb; outlines, edges and
// highlights stay as they were.
static const float3 Blue = float3(32.0, 160.0, 186.0) / 255.0;

float4 effect(float2 uv, float4 colorMul, float4 colorAdd) {
    float4 tex = sampleTex(uv);
    float low = min(tex.r, min(tex.g, tex.b));
    float body = (max(tex.r, max(tex.g, tex.b)) - low) / (Blue.b - Blue.r);
    float3 rgb = low - body * Blue.r + body * u_skin_param0.rgb;
    return premultiply(float4(rgb, tex.a) * colorMul + colorAdd);
}
