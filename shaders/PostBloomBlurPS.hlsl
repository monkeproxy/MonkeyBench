cbuffer PostConstants : register(b0)
{
    float4 Params0;
    float4 TexelDir; // xy = blur direction * texel size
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
    float2 stepUv = TexelDir.xy;

    // 9-tap separable Gaussian blur kernel
    float3 sum = SourceTex.Sample(LinearClamp, uv).rgb * 0.227027f;
    sum += SourceTex.Sample(LinearClamp, uv + stepUv * 1.384615f).rgb * 0.316216f;
    sum += SourceTex.Sample(LinearClamp, uv - stepUv * 1.384615f).rgb * 0.316216f;
    sum += SourceTex.Sample(LinearClamp, uv + stepUv * 3.230769f).rgb * 0.070270f;
    sum += SourceTex.Sample(LinearClamp, uv - stepUv * 3.230769f).rgb * 0.070270f;

    return float4(sum, 1.0f);
}
