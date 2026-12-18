cbuffer PostConstants : register(b0)
{
    float4 Params0; // x = threshold, y = bloomIntensity, z = exposure, w = vignette
    float4 TexelDir; // xy = texel size * blur direction
};

Texture2D SourceTex : register(t0);
SamplerState LinearClamp : register(s0);

struct PSInput
{
    float4 Position : SV_POSITION;
    float2 Ndc      : TEXCOORD0;
};

float4 main(PSInput input) : SV_TARGET
{
    float2 uv = float2(input.Ndc.x * 0.5f + 0.5f, -input.Ndc.y * 0.5f + 0.5f);
    float3 col = SourceTex.Sample(LinearClamp, uv).rgb;
    float lum = dot(col, float3(0.2126f, 0.7152f, 0.0722f));
    float threshold = Params0.x;
    float contrib = max(0.0f, lum - threshold) / max(lum, 0.0001f);
    return float4(col * contrib, 1.0f);
}
