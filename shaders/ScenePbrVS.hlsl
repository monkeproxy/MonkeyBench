cbuffer PbrFrameConstants : register(b0)
{
    row_major float4x4 ViewProj;
    row_major float4x4 World;
    row_major float4x4 LightViewProj;
    float4 CameraPosAndTime;
    float4 SunDirAndFogDensity;
    float4 SunColorAndSpec;
    float4 FogColorAndAmbient;
    float4 SkyZenithAndCount;
    float4 ClipPlaneAndFlags; // xyz = clip plane normal, w = clip height (enabled when w > -900)
    float4 PointLightPos[8];
    float4 PointLightColor[8];
};

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float4 Color    : COLOR0;
    float2 TexCoord : TEXCOORD0;
};

struct PSInput
{
    float4 Position    : SV_POSITION;
    float3 WorldPos    : TEXCOORD0;
    float3 WorldNormal : TEXCOORD1;
    float4 Color       : COLOR0;
    float2 TexCoord    : TEXCOORD2;
    float4 ShadowPos   : TEXCOORD3;
    float4 ScreenPos   : TEXCOORD4;
};

PSInput main(VSInput input)
{
    PSInput output;
    float4 worldPos = mul(float4(input.Position, 1.0f), World);
    output.Position = mul(worldPos, ViewProj);
    output.WorldPos = worldPos.xyz;
    output.WorldNormal = normalize(mul(float4(input.Normal, 0.0f), World).xyz);
    output.Color = input.Color;
    output.TexCoord = input.TexCoord;
    output.ShadowPos = mul(worldPos, LightViewProj);
    output.ScreenPos = output.Position;
    return output;
}
