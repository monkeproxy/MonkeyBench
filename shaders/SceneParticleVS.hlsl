cbuffer ParticleConstants : register(b0)
{
    row_major float4x4 ViewProj;
};

struct VSInput
{
    float3 Position : POSITION;
    float2 Uv       : TEXCOORD0;
    float4 Color    : COLOR0;
};

struct PSInput
{
    float4 Position : SV_POSITION;
    float2 Uv       : TEXCOORD0;
    float4 Color    : COLOR0;
};

PSInput main(VSInput input)
{
    PSInput output;
    output.Position = mul(float4(input.Position, 1.0f), ViewProj);
    output.Uv = input.Uv;
    output.Color = input.Color;
    return output;
}
