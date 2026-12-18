cbuffer SkyConstants : register(b0)
{
    float4 CameraForwardAndFov;
    float4 CameraRightAndAspect;
    float4 CameraUpAndTime;
    float4 SunDirAndShowSun;
    float4 ZenithColor;
    float4 HorizonColor;
    float4 GroundColor;
    float4 SunColor;
};

struct PSInput
{
    float4 Position : SV_POSITION;
    float2 Ndc      : TEXCOORD0;
};

float hash21(float2 p)
{
    p = frac(p * float2(123.34f, 456.21f));
    p += dot(p, p + 45.32f);
    return frac(p.x * p.y);
}

float4 main(PSInput input) : SV_TARGET
{
    float tanHalfFov = CameraForwardAndFov.w;
    float aspect = CameraRightAndAspect.w;
    float3 dir = normalize(
        CameraForwardAndFov.xyz +
        CameraRightAndAspect.xyz * (input.Ndc.x * tanHalfFov * aspect) +
        CameraUpAndTime.xyz * (input.Ndc.y * tanHalfFov));

    float up = dir.y;
    float3 col;
    if (up >= 0.0f)
    {
        float t = pow(saturate(up), 0.58f);
        col = lerp(HorizonColor.rgb, ZenithColor.rgb, t);
    }
    else
    {
        float t = pow(saturate(-up), 0.45f);
        col = lerp(HorizonColor.rgb, GroundColor.rgb, t);
    }

    // Subtle horizon glow band
    float horizonBand = exp(-abs(up) * 9.0f);
    col += HorizonColor.rgb * horizonBand * 0.18f;

    // Sun disc + Mie halo (Mode 2 open world) or retro synth starfield (Mode 1/3)
    if (SunDirAndShowSun.w > 0.5f)
    {
        float3 sunDir = normalize(SunDirAndShowSun.xyz);
        float s = saturate(dot(dir, sunDir));
        float halo = pow(s, 14.0f) * 0.55f + pow(s, 96.0f) * 0.85f;
        float disc = smoothstep(0.9982f, 0.9993f, s) * 1.4f;
        col += SunColor.rgb * (halo + disc);

        // Soft procedural cloud bands high in sky
        if (up > 0.06f)
        {
            float2 cloudUv = dir.xz / (up + 0.18f) * 0.55f + float2(CameraUpAndTime.w * 0.015f, 0.0f);
            float c1 = sin(cloudUv.x * 2.4f) * cos(cloudUv.y * 1.9f);
            float c2 = sin(cloudUv.x * 5.1f + 1.3f) * sin(cloudUv.y * 4.3f - 0.7f);
            float cloud = saturate((c1 * 0.5f + c2 * 0.35f) * 0.65f + 0.15f);
            float fade = smoothstep(0.06f, 0.25f, up) * (1.0f - smoothstep(0.75f, 1.0f, up));
            col = lerp(col, lerp(HorizonColor.rgb, float3(0.98f, 0.96f, 0.94f), 0.7f), cloud * fade * 0.35f);
        }
    }
    else if (up > 0.05f)
    {
        // Subtle procedural stars for dark modes
        float2 grid = floor(float2(atan2(dir.z, dir.x) * 32.0f, up * 48.0f));
        float h = hash21(grid);
        if (h > 0.986f)
        {
            float twinkle = 0.6f + 0.4f * sin(CameraUpAndTime.w * 2.5f + h * 100.0f);
            col += float3(0.65f, 0.82f, 1.0f) * twinkle * smoothstep(0.05f, 0.28f, up) * 0.7f;
        }
    }

    return float4(col, 1.0f);
}
