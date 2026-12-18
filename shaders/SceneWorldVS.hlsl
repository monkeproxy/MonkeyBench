cbuffer WorldConstants : register(b0)
{
    row_major float4x4 WorldViewProj;
    row_major float4x4 World;
    float4 CameraPosAndTime;
    float4 SunDirAndFogDensity;
    float4 SunColorAndSpec;
    float4 FogColorAndAmbient;
    float4 SkyZenithAndCount;
    float4 PointLightPos[8];
    float4 PointLightColor[8];
};

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float4 Color    : COLOR0;
};

struct PSInput
{
    float4 Position    : SV_POSITION;
    float3 WorldPos    : TEXCOORD0;
    float3 WorldNormal : TEXCOORD1;
    float4 Color       : COLOR0;
};

PSInput main(VSInput input)
{
    PSInput output;
    float4 worldPos = mul(float4(input.Position, 1.0f), World);
    output.Position = mul(float4(input.Position, 1.0f), WorldViewProj);
    output.WorldPos = worldPos.xyz;
    output.WorldNormal = normalize(mul(float4(input.Normal, 0.0f), World).xyz);
    output.Color = input.Color;
    return output;
}
