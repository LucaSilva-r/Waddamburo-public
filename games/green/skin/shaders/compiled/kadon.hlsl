#pragma pack_matrix(column_major)
#ifdef SLANG_HLSL_ENABLE_NVAPI
#include "nvHLSLExtns.h"
#endif

#ifndef __DXC_VERSION_MAJOR
// warning X3557: loop doesn't seem to do anything, forcing loop to unroll
#pragma warning(disable : 3557)
#endif

struct SLANG_ParameterGroup_SkinUniforms_0
{
    float4 u_skin_time_0;
    float4 u_skin_param0_0;
    float4 u_skin_param1_0;
    float4 u_skin_uv_rect_0;
    float4 u_skin_audio_0;
};

cbuffer SkinUniforms_0 : register(b0)
{
    SLANG_ParameterGroup_SkinUniforms_0 SkinUniforms_0;
}
Texture2D<float4 > s_textureTexture_0 : register(t0);

SamplerState s_textureSampler_0 : register(s0);

float4 sampleTex_0(float2 uv_0)
{
    return s_textureTexture_0.Sample(s_textureSampler_0, uv_0 * SkinUniforms_0.u_skin_uv_rect_0.zw + SkinUniforms_0.u_skin_uv_rect_0.xy);
}

float4 premultiply_0(float4 straightColor_0)
{
    float4 c_0 = clamp(straightColor_0, (float4)0.0f, (float4)1.0f);
    float _S1 = c_0.w;
    return float4(c_0.xyz * _S1, _S1);
}

float4 effect_0(float2 uv_1, float4 colorMul_0, float4 colorAdd_0)
{
    float4 tex_0 = sampleTex_0(uv_1);
    float _S2 = tex_0.x;
    float _S3 = tex_0.y;
    float _S4 = tex_0.z;
    float _S5 = max(_S2, max(_S3, _S4));
    float _S6 = min(_S2, min(_S3, _S4));
    float chroma_0 = _S5 - _S6;
    float hue_0;
    if(_S3 >= _S4)
    {
        hue_0 = 120.0f + 60.0f * (_S4 - _S2) / max(chroma_0, 0.0010000000474974513f);
    }
    else
    {
        hue_0 = 240.0f + 60.0f * (_S2 - _S3) / max(chroma_0, 0.0010000000474974513f);
    }
    bool _S7;
    if(_S2 >= _S5)
    {
        _S7 = true;
    }
    else
    {
        _S7 = chroma_0 < 0.0099999997764825821f;
    }
    float amount_0;
    if(_S7)
    {
        amount_0 = 0.0f;
    }
    else
    {
        amount_0 = saturate(min(hue_0 - 140.0f, 270.0f - hue_0) / 20.0f);
    }
    float turned_0 = (hue_0 + 85.0f) / 60.0f;
    return premultiply_0(float4(lerp(tex_0.xyz, _S6 + chroma_0 * saturate(float3(abs(turned_0 - 3.0f) - 1.0f, 2.0f - abs(turned_0 - 2.0f), 2.0f - abs(turned_0 - 4.0f))), (float3)amount_0), tex_0.w) * colorMul_0 + colorAdd_0);
}

struct VsOut_0
{
    float4 v_color0_0 : COLOR0;
    float4 v_color1_0 : COLOR1;
    float2 v_texcoord0_0 : TEXCOORD0;
};

float4 main(VsOut_0 input_0) : SV_TARGET
{
    if((SkinUniforms_0.u_skin_time_0.y) < -1.0f)
    {
        return SkinUniforms_0.u_skin_param0_0 + SkinUniforms_0.u_skin_param1_0 + SkinUniforms_0.u_skin_uv_rect_0 + SkinUniforms_0.u_skin_audio_0;
    }
    return effect_0(input_0.v_texcoord0_0, input_0.v_color0_0, input_0.v_color1_0);
}

