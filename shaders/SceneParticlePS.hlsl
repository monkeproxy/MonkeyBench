struct PSInput
{
    float4 Position : SV_POSITION;
    float2 Uv       : TEXCOORD0;
    float4 Color    : COLOR0;
};

float4 main(PSInput input) : SV_TARGET
{
    float r2 = dot(input.Uv, input.Uv);
    if (r2 > 1.0f)
    {
        discard;
    }

    float glow = exp(-r2 * 4.2f);
    float core = exp(-r2 * 16.0f);
    float3 col = input.Color.rgb * glow + float3(1.0f, 0.98f, 0.95f) * core * 0.75f;
    float alpha = saturate(glow * input.Color.a);
    return float4(col * alpha, alpha);
}
