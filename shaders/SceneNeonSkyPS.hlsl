cbuffer SkyConstants : register(b0)
{
    float4 CameraForwardAndFov;
    float4 CameraRightAndAspect;
    float4 CameraUpAndTime;
    // SunDirAndShowSun.xyz = full moon direction, .w = mode:
    //   0.0 = Direct LDR pass (inline ACES + sRGB gamma for 100% color consistency)
    //   1.0 = Linear HDR pass (tone-mapped later by PostFxaaToneMapPS)
    float4 SunDirAndShowSun;
    float4 ZenithColor;
    float4 HorizonColor;
    float4 GroundColor;
    float4 SunColor; // rgb = silver moon tint, a = exposure
};

struct PSInput
{
    float4 Position : SV_POSITION;
    float2 Ndc      : TEXCOORD0;
};

float2 hash22(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * float3(0.1031f, 0.1030f, 0.0973f));
    p3 += dot(p3, p3.yzx + 33.33f);
    return frac((p3.xx + p3.yz) * p3.zy);
}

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
    float tanHalfFov = CameraForwardAndFov.w;
    float aspect = CameraRightAndAspect.w;
    float3 dir = normalize(
        CameraForwardAndFov.xyz +
        CameraRightAndAspect.xyz * (input.Ndc.x * tanHalfFov * aspect) +
        CameraUpAndTime.xyz * (input.Ndc.y * tanHalfFov));

    float up = dir.y;
    float tTime = CameraUpAndTime.w;
    float3 col;
    if (up >= 0.0f)
    {
        float t = pow(saturate(up), 0.48f);
        col = lerp(HorizonColor.rgb, ZenithColor.rgb, t);
    }
    else
    {
        float t = pow(saturate(-up), 0.45f);
        col = lerp(HorizonColor.rgb, GroundColor.rgb, t);
    }

    // Subtle cool-indigo metropolitan night horizon glow
    float horizonBand = exp(-abs(up) * 11.5f);
    col += HorizonColor.rgb * horizonBand * 0.68f;

    // ===== MAJESTIC UNOBSTRUCTED FULL MOON ("LUA CHEIA") =====
    float3 moonDir = normalize(SunDirAndShowSun.xyz);
    float cosAng = saturate(dot(dir, moonDir));
    float ang = acos(clamp(cosAng, -1.0f, 1.0f));

    // Soft silver-indigo atmospheric lunar halo
    float haloWide = exp(-ang * 3.8f) * 0.075f;
    float haloTight = exp(-ang * 13.5f) * 0.16f;
    float3 moonHaloTint = float3(0.38f, 0.56f, 0.90f);
    col += moonHaloTint * haloWide + SunColor.rgb * haloTight;

    // Crisp stylized Full Moon disc with delicate lunar maria shading
    float moonRadius = 0.088f;
    float disc = 1.0f - smoothstep(moonRadius - 0.0026f, moonRadius + 0.0024f, ang);
    if (disc > 0.001f)
    {
        float3 mRight = normalize(cross(float3(0.0f, 1.0f, 0.0f), moonDir));
        float3 mUp = cross(moonDir, mRight);
        float2 mUv = float2(dot(dir - moonDir, mRight), dot(dir - moonDir, mUp)) / moonRadius;

        float r2 = saturate(dot(mUv, mUv));
        float limb = lerp(0.80f, 1.04f, sqrt(max(1.0f - r2, 0.0f)));

        float m1 = smoothstep(0.45f, 0.10f, length(mUv - float2(-0.28f, 0.20f)));
        float m2 = smoothstep(0.38f, 0.08f, length(mUv - float2(0.24f, 0.10f)));
        float m3 = smoothstep(0.30f, 0.08f, length(mUv - float2(-0.06f, -0.32f)));
        float m4 = smoothstep(0.24f, 0.06f, length(mUv - float2(0.36f, -0.24f)));
        float maria = saturate(m1 * 0.36f + m2 * 0.30f + m3 * 0.24f + m4 * 0.22f);

        float3 moonBright = SunColor.rgb * 1.12f;
        float3 moonSea = SunColor.rgb * float3(0.52f, 0.60f, 0.76f);
        float3 moonFace = lerp(moonBright, moonSea, maria) * limb;

        float horizonClip = smoothstep(-0.01f, 0.025f, up);
        col = lerp(col, moonFace, disc * horizonClip);
    }

    // Translucent midnight cloud wisps drifting gently across the sky and grazing the Moon's rim!
    if (up > 0.03f)
    {
        float2 cuv = dir.xz / (up + 0.26f) * 0.72f + float2(tTime * 0.010f, tTime * 0.003f);
        float w1 = sin(cuv.x * 2.2f + cuv.y * 0.7f) * cos(cuv.y * 1.6f - cuv.x * 0.5f);
        float w2 = sin(cuv.x * 4.8f - 1.1f + cuv.y * 2.1f) * cos(cuv.y * 3.7f + 0.8f);
        float w3 = sin(cuv.x * 8.5f + cuv.y * 5.2f) * 0.25f;
        float cloud = smoothstep(0.18f, 0.82f, w1 * 0.50f + w2 * 0.35f + w3 + 0.22f);
        float cMask = smoothstep(0.03f, 0.18f, up) * (1.0f - smoothstep(0.52f, 0.90f, up));

        // Clouds glow silver-blue near the Moon and stay dark indigo away from it (cinematic veil!)
        float nearMoon = exp(-ang * 4.5f);
        float3 cloudDark = float3(0.006f, 0.010f, 0.022f);
        float3 cloudLit = lerp(cloudDark, SunColor.rgb * 0.32f, nearMoon);
        col = lerp(col, cloudLit, cloud * cMask * (0.28f + 0.24f * disc));
    }

    // Crisp pinpoint stars scattered across the dark sky (outside the moon disc)
    if (up > 0.07f)
    {
        float2 skyUv = float2(atan2(dir.x, dir.z) * 34.0f, asin(clamp(up, 0.0f, 1.0f)) * 68.0f);
        float2 cell = floor(skyUv);
        float2 local = frac(skyUv);
        float2 rnd = hash22(cell);

        if (rnd.x > 0.87f)
        {
            float2 starCenter = float2(0.20f, 0.20f) + rnd * 0.60f;
            float d = length(local - starCenter);
            float star = smoothstep(0.072f, 0.012f, d);
            float twinkle = 0.72f + 0.28f * sin(tTime * 1.8f + rnd.y * 62.8f);
            float fadeUp = smoothstep(0.07f, 0.28f, up) * (1.0f - disc);
            float3 starCol = lerp(float3(0.68f, 0.82f, 1.0f), float3(1.0f, 0.96f, 0.90f), rnd.y);
            col += starCol * star * twinkle * fadeUp * 0.58f;
        }
    }

    if (SunDirAndShowSun.w < 0.5f)
    {
        float exposure = max(SunColor.a, 0.1f);
        col = AcesFilm(col * exposure);
        float vig = 1.0f - dot(input.Ndc, input.Ndc) * 0.10f;
        col *= saturate(vig);
        col = pow(max(col, 0.0001f), 1.0f / 2.2f);
    }

    return float4(col, 1.0f);
}
