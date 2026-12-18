cbuffer ShadowConstants : register(b0)
{
    row_major float4x4 LightViewProj;
    row_major float4x4 World;
    float4 TimeParam;
};

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float4 Color    : COLOR0;
    float2 TexCoord : TEXCOORD0;
};

float4 main(VSInput input) : SV_POSITION
{
    float4 worldPos = mul(float4(input.Position, 1.0f), World);
    return mul(worldPos, LightViewProj);
}
