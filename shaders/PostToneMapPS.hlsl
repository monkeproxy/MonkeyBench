cbuffer PostConstants : register(b0)
{
    float4 Params0; // x = threshold, y = bloomIntensity, z = exposure, w = vignette
    float4 TexelDir;
};

Texture2D HdrSceneTex : register(t0);
Texture2D BloomTex    : register(t1);
SamplerState LinearClamp : register(s0);

struct PSInput
{
    float4 Position : SV_POSITION;
    float2 Ndc      : TEXCOORD0;
};

float3 AcesFilm(float3 x)
{
    float a = 2.51f;
    float b = 0.03f;
    float c = 2.43f;
    float d = 0.59f;
    float e = 0.14f;
    return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
}

float4 main(PSInput input) : SV_TARGET
{
    float2 uv = float2(input.Ndc.x * 0.5f + 0.5f, -input.Ndc.y * 0.5f + 0.5f);
    float3 hdr = HdrSceneTex.Sample(LinearClamp, uv).rgb;
    float3 bloom = BloomTex.Sample(LinearClamp, uv).rgb;

    float3 col = (hdr + bloom * Params0.y) * Params0.z;
    col = AcesFilm(col);

    // Subtle cinematic vignette
    float2 centered = input.Ndc;
    float vig = 1.0f - dot(centered, centered) * Params0.w;
    col *= saturate(vig);

    // Gamma encode to sRGB-like display space
    col = pow(max(col, 0.0001f), 1.0f / 2.2f);
    return float4(col, 1.0f);
}
