cbuffer SceneConstants : register(b0)
{
    row_major float4x4 WorldViewProj;
    row_major float4x4 World;
    float4 LightDirAndTime;
};

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float4 Color    : COLOR0;
};

struct PSInput
{
    float4 Position : SV_POSITION;
    float3 WorldNormal : TEXCOORD0;
    float4 Color    : COLOR0;
};

PSInput main(VSInput input)
{
    PSInput output;
    output.Position = mul(float4(input.Position, 1.0f), WorldViewProj);
    output.WorldNormal = normalize(mul(float4(input.Normal, 0.0f), World).xyz);
    output.Color = input.Color;
    return output;
}
