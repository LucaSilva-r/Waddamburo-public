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
    float _S5 = min(_S2, min(_S3, _S4));
    float _S6 = (float3(32.0f, 160.0f, 186.0f) / 255.0f).x;
    float body_0 = (max(_S2, max(_S3, _S4)) - _S5) / ((float3(32.0f, 160.0f, 186.0f) / 255.0f).z - _S6);
    return premultiply_0(float4(_S5 - body_0 * _S6 + body_0 * SkinUniforms_0.u_skin_param0_0.xyz, tex_0.w) * colorMul_0 + colorAdd_0);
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

