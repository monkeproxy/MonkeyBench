cbuffer SceneConstants : register(b0)
{
    row_major float4x4 WorldViewProj;
    row_major float4x4 World;
    float4 LightDirAndTime;
};

struct PSInput
{
    float4 Position    : SV_POSITION;
    float3 WorldNormal : TEXCOORD0;
    float4 Color       : COLOR0;
};

float4 main(PSInput input) : SV_TARGET
{
    float3 n = normalize(input.WorldNormal);
    float3 lightDir = normalize(LightDirAndTime.xyz);

    float ndl = saturate(dot(n, lightDir));
    float hemi = n.y * 0.5f + 0.5f;
    float3 ambient = lerp(float3(0.14f, 0.17f, 0.24f), float3(0.32f, 0.38f, 0.48f), hemi);
    float3 lit = input.Color.rgb * (ambient + ndl * 0.78f);

    return float4(lit, input.Color.a);
}
