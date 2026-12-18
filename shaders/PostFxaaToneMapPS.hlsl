cbuffer PostConstants : register(b0)
{
    float4 Params0;  // x = threshold, y = bloomIntensity, z = exposure, w = vignette
    float4 TexelDir; // xy = inverse viewport size (1/w, 1/h), z = FXAA strength (0..1)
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

float3 SampleToneMapped(float2 uv, float bloomIntensity, float exposure)
{
    float3 hdr = HdrSceneTex.SampleLevel(LinearClamp, uv, 0.0f).rgb;
    float3 bloom = BloomTex.SampleLevel(LinearClamp, uv, 0.0f).rgb;
    float3 mapped = AcesFilm((hdr + bloom * bloomIntensity) * exposure);
    return pow(max(mapped, 0.0001f), 1.0f / 2.2f);
}

float Luma(float3 rgb)
{
    return dot(rgb, float3(0.299f, 0.587f, 0.114f));
}

float4 main(PSInput input) : SV_TARGET
{
    float2 uv = float2(input.Ndc.x * 0.5f + 0.5f, -input.Ndc.y * 0.5f + 0.5f);
    float bloomIntensity = Params0.y;
    float exposure = Params0.z;
    float vignette = Params0.w;
    float2 invRes = TexelDir.xy;
    float fxaaStrength = TexelDir.z;

    float3 rgbM = SampleToneMapped(uv, bloomIntensity, exposure);

    // Lightweight high-quality FXAA edge smoothing on tone-mapped luminance
    if (fxaaStrength > 0.05f && invRes.x > 0.0f && invRes.y > 0.0f)
    {
        float3 rgbNW = SampleToneMapped(uv + float2(-invRes.x, -invRes.y), bloomIntensity, exposure);
        float3 rgbNE = SampleToneMapped(uv + float2(+invRes.x, -invRes.y), bloomIntensity, exposure);
        float3 rgbSW = SampleToneMapped(uv + float2(-invRes.x, +invRes.y), bloomIntensity, exposure);
        float3 rgbSE = SampleToneMapped(uv + float2(+invRes.x, +invRes.y), bloomIntensity, exposure);

        float lumaM  = Luma(rgbM);
        float lumaNW = Luma(rgbNW);
        float lumaNE = Luma(rgbNE);
        float lumaSW = Luma(rgbSW);
        float lumaSE = Luma(rgbSE);

        float lumaMin = min(lumaM, min(min(lumaNW, lumaNE), min(lumaSW, lumaSE)));
        float lumaMax = max(lumaM, max(max(lumaNW, lumaNE), max(lumaSW, lumaSE)));
        float lumaRange = lumaMax - lumaMin;

        if (lumaRange > max(0.0312f, lumaMax * 0.10f))
        {
            float2 dir;
            dir.x = -((lumaNW + lumaNE) - (lumaSW + lumaSE));
            dir.y =  ((lumaNW + lumaSW) - (lumaNE + lumaSE));

            float dirReduce = max((lumaNW + lumaNE + lumaSW + lumaSE) * 0.03125f, 0.0078125f);
            float rcpDirMin = 1.0f / (min(abs(dir.x), abs(dir.y)) + dirReduce);
            dir = clamp(dir * rcpDirMin, float2(-6.0f, -6.0f), float2(6.0f, 6.0f)) * invRes;

            float3 rgbA = 0.5f * (
                SampleToneMapped(uv + dir * (1.0f / 3.0f - 0.5f), bloomIntensity, exposure) +
                SampleToneMapped(uv + dir * (2.0f / 3.0f - 0.5f), bloomIntensity, exposure));

            float3 rgbB = rgbA * 0.5f + 0.25f * (
                SampleToneMapped(uv + dir * -0.5f, bloomIntensity, exposure) +
                SampleToneMapped(uv + dir * +0.5f, bloomIntensity, exposure));

            float lumaB = Luma(rgbB);
            float3 aaCol = (lumaB < lumaMin || lumaB > lumaMax) ? rgbA : rgbB;
            rgbM = lerp(rgbM, aaCol, saturate(fxaaStrength));
        }
    }

    // Apply subtle vignette with identical curve to linear vignette before gamma encode
    float vig = saturate(1.0f - dot(input.Ndc, input.Ndc) * vignette);
    rgbM *= pow(max(vig, 0.0001f), 1.0f / 2.2f);

    return float4(rgbM, 1.0f);
}
