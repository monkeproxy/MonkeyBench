cbuffer VertexConstantBuffer : register(b0)
{
    row_major float4x4 ProjectionMatrix;
};

struct VSInput
{
    float2 Position : POSITION;
    float2 TexCoord : TEXCOORD0;
    float4 Color    : COLOR0;
};

struct PSInput
{
    float4 Position : SV_POSITION;
    float4 Color    : COLOR0;
    float2 TexCoord : TEXCOORD0;
};

PSInput main(VSInput input)
{
    PSInput output;
    output.Position = mul(ProjectionMatrix, float4(input.Position.xy, 0.0f, 1.0f));
    output.Color = input.Color;
    output.TexCoord = input.TexCoord;
    return output;
}
