cbuffer PbrFrameConstants : register(b0)
{
    row_major float4x4 ViewProj;
    row_major float4x4 World;
    row_major float4x4 LightViewProj;
    float4 CameraPosAndTime;
    float4 SunDirAndFogDensity;
    float4 SunColorAndSpec;      // xyz = cool moonlight key color (linear), w = metallic
    float4 FogColorAndAmbient;   // xyz = midnight horizon fog color (linear), w = ambient scale
    float4 SkyZenithAndCount;    // xyz = sky zenith color (linear), w = point light count
    // ClipPlaneAndFlags:
    //   x = bitmask flags:
    //       1  = roadPartialWet   (Standard: damp wet tarmac with controlled partial reflection)
    //       2  = roadPuddlesWet   (High: textured wet asphalt + distinct reflective rain puddles)
    //       4  = encodeDirectSrgb (Low direct pass -> identical ACES+gamma to HDR)
    //       8  = useShadowMap     (High: soft 3x3 PCF shadow map)
    //       16 = carHighClearcoat (High: dual-lobe metallic clearcoat + animated overhead sheen)
    //       32 = carMidGloss      (Standard & High: glossy sculpted car reflections & glass sheen)
    //   y = emissive HDR multiplier (linear)
    //   z = building window self-illumination gain (>0 for building facades)
    //   w = planar clip height (enabled when w > -900)
    float4 ClipPlaneAndFlags;
    float4 PointLightPos[8];     // PointLightPos[0].xz encodes (carX, carZ - 2.75) for soft road contact shadow!
    float4 PointLightColor[8];
};

Texture2D AlbedoTex     : register(t0);
Texture2D NormalTex     : register(t1);
Texture2D RoughnessTex  : register(t2);
Texture2D ShadowMapTex  : register(t3);
Texture2D ReflectionTex : register(t4);

SamplerState AnisoSampler            : register(s0);
SamplerComparisonState ShadowSampler : register(s1);
SamplerState ClampSampler            : register(s2);

struct PSInput
{
    float4 Position    : SV_POSITION;
    float3 WorldPos    : TEXCOORD0;
    float3 WorldNormal : TEXCOORD1;
    float4 Color       : COLOR0;
    float2 TexCoord    : TEXCOORD2;
    float4 ShadowPos   : TEXCOORD3;
    float4 ScreenPos   : TEXCOORD4;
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

float SamplePcfShadow(float4 shadowPos, float ndl)
{
    float3 projCoords = shadowPos.xyz / max(shadowPos.w, 0.0001f);
    float2 uv = float2(projCoords.x * 0.5f + 0.5f, -projCoords.y * 0.5f + 0.5f);
    float depth = projCoords.z;

    if (uv.x < 0.01f || uv.x > 0.99f || uv.y < 0.01f || uv.y > 0.99f || depth <= 0.0f || depth >= 1.0f)
    {
        return 1.0f;
    }

    float bias = max(0.0018f * (1.0f - ndl), 0.0005f);
    float texel = 1.0f / 1024.0f;
    float sum = 0.0f;

    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            sum += ShadowMapTex.SampleCmpLevelZero(
                ShadowSampler,
                uv + float2(x * texel, y * texel),
                depth - bias);
        }
    }

    return sum * (1.0f / 9.0f);
}

float3 PerturbNormal(float3 n, float3 worldPos, float2 uv, float strength)
{
    float3 mapN = NormalTex.Sample(AnisoSampler, uv).xyz * 2.0f - 1.0f;
    mapN.xy *= strength;
    float3 dp1 = ddx(worldPos);
    float3 dp2 = ddy(worldPos);
    float2 duv1 = ddx(uv);
    float2 duv2 = ddy(uv);

    float3 dp2perp = cross(dp2, n);
    float3 dp1perp = cross(n, dp1);
    float3 t = dp2perp * duv1.x + dp1perp * duv2.x;
    float3 b = dp2perp * duv1.y + dp1perp * duv2.y;
    float invMax = rsqrt(max(dot(t, t), dot(b, b)) + 1e-6f);
    return normalize(t * (mapN.x * invMax) + b * (mapN.y * invMax) + n * mapN.z);
}

// Stylized midnight neon & overhead streetlamp studio reflection (gives black paint crisp sculpted form!)
float3 EvalCarAndNightEnv(float3 r, float3 worldPos, float3 horizonCol, float3 zenithCol, float3 moonDir, float3 moonCol, bool highClearcoat)
{
    float up = saturate(r.y);
    float3 env = lerp(horizonCol * 1.6f, zenithCol, pow(up, 0.55f));

    // Sweeping overhead highway LED strip reflection gliding cleanly across curved roof/hatch/fenders
    float lampCycle = 0.5f + 0.5f * sin(worldPos.z * 0.314159f);
    float topBand = smoothstep(0.18f, 0.55f, r.y) * (1.0f - smoothstep(0.65f, 0.94f, r.y));
    float overheadSheen = topBand * exp(-abs(r.x) * 2.0f) * (highClearcoat ? (0.48f + 0.42f * lampCycle) : 0.42f);
    env += float3(0.32f, 0.48f, 0.72f) * overheadSheen;

    // Crisp side neon contour lines tracing the curved rear fenders & C-pillars
    float sideBand = exp(-abs(r.y - 0.08f) * 7.5f);
    env += float3(0.04f, 0.52f, 0.70f) * smoothstep(0.14f, 0.85f, r.x) * sideBand * 0.68f;
    env += float3(0.26f, 0.14f, 0.64f) * smoothstep(0.14f, 0.85f, -r.x) * sideBand * 0.56f;

    // Lunar horizon reflection tracing the rear tailgate curve (prevents flat black void!)
    float rearCurveSheen = exp(-abs(r.y + 0.04f) * 6.0f) * saturate(-r.z * 0.5f + 0.5f);
    env += float3(0.12f, 0.20f, 0.34f) * rearCurveSheen * (highClearcoat ? 0.52f : 0.36f);

    float moonGlint = pow(saturate(dot(r, moonDir)), highClearcoat ? 42.0f : 22.0f);
    env += moonCol * moonGlint * (highClearcoat ? 0.85f : 0.48f);

    return env;
}

float3 FinalizeColor(float3 linearCol, float4 screenPos, bool encodeDirectSrgb)
{
    if (!encodeDirectSrgb)
    {
        return linearCol;
    }

    float2 ndc = screenPos.xy / max(screenPos.w, 0.0001f);
    float3 col = AcesFilm(linearCol * 1.15f);
    float vig = 1.0f - dot(ndc, ndc) * 0.10f;
    col *= saturate(vig);
    return pow(max(col, 0.0001f), 1.0f / 2.2f);
}

float4 main(PSInput input) : SV_TARGET
{
    if (ClipPlaneAndFlags.w > -900.0f)
    {
        if (input.WorldPos.y < ClipPlaneAndFlags.w)
        {
            discard;
        }
    }

    int flags = (int)(ClipPlaneAndFlags.x + 0.5f);
    bool roadPartialWet   = (flags & 1)  != 0;
    bool roadPuddlesWet   = (flags & 2)  != 0;
    bool encodeDirectSrgb = (flags & 4)  != 0;
    bool useShadows       = (flags & 8)  != 0;
    bool carHighClearcoat = (flags & 16) != 0;
    bool carMidGloss      = (flags & 32) != 0;

    float3 geomN = normalize(input.WorldNormal);
    float3 viewVec = CameraPosAndTime.xyz - input.WorldPos;
    float dist = length(viewVec);
    float3 v = viewVec / max(dist, 0.0001f);

    float3 moonDir = normalize(SunDirAndFogDensity.xyz);
    float fogDensity = SunDirAndFogDensity.w;
    float3 keyColor = SunColorAndSpec.xyz;
    float metallicBias = SunColorAndSpec.w;
    float3 fogColor = FogColorAndAmbient.xyz;
    float ambientScale = FogColorAndAmbient.w;
    float3 skyZenith = SkyZenithAndCount.xyz;
    int lightCount = (int)SkyZenithAndCount.w;

    float emissiveGain = max(ClipPlaneAndFlags.y, 1.0f);
    float windowGlowStrength = ClipPlaneAndFlags.z;

    float materialTag = input.Color.a;
    bool isRoad = materialTag < -0.5f;
    bool isEmissive = materialTag > 0.5f;

    if (isEmissive)
    {
        float3 emCol = input.Color.rgb * emissiveGain;
        float emFog = 1.0f - exp(-dist * fogDensity * 0.62f);
        float3 outEm = lerp(emCol, fogColor, saturate(emFog));
        return float4(FinalizeColor(outEm, input.ScreenPos, encodeDirectSrgb), 1.0f);
    }

    float3 texAlbedoSrgb = AlbedoTex.Sample(AnisoSampler, input.TexCoord).rgb;
    float3 texAlbedo = pow(max(texAlbedoSrgb, 0.0001f), 2.2f);
    float3 roughSample = RoughnessTex.Sample(AnisoSampler, input.TexCoord).rgb;
    float texRough = roughSample.r;
    float puddleMask = roughSample.g;
    float asphaltGrain = roughSample.b;

    float3 baseColor = isRoad ? texAlbedo : (input.Color.rgb * texAlbedo);
    float roughness = isRoad ? clamp(texRough, 0.05f, 0.68f) : clamp(texRough, 0.08f, 0.90f);
    float metallic = isRoad ? 0.05f : clamp(metallicBias, 0.0f, 0.94f);

    float normalStrength = isRoad
        ? (roadPuddlesWet ? lerp(0.88f, 0.04f, puddleMask) : (roadPartialWet ? 0.60f : 0.25f))
        : (carHighClearcoat ? 0.45f : 0.35f);
    float3 n = PerturbNormal(geomN, input.WorldPos, input.TexCoord, normalStrength);

    float ndl = saturate(dot(n, moonDir));
    float ndv = max(dot(n, v), 0.001f);
    float shadow = (useShadows && ClipPlaneAndFlags.w < -900.0f)
        ? SamplePcfShadow(input.ShadowPos, saturate(dot(geomN, moonDir)))
        : 1.0f;

    float3 hVec = normalize(moonDir + v);
    float ndh = saturate(dot(n, hVec));
    float hdv = saturate(dot(hVec, v));

    float a = roughness * roughness;
    float a2 = max(a * a, 0.0015f);
    float denom = (ndh * ndh * (a2 - 1.0f) + 1.0f);
    float D = a2 / (3.14159f * denom * denom + 1e-5f);
    float3 F0 = lerp(float3(0.04f, 0.04f, 0.04f), baseColor, metallic);
    float3 F = F0 + (1.0f - F0) * pow(1.0f - hdv, 5.0f);
    float k = (roughness + 1.0f);
    k = (k * k) * 0.125f;
    float G = (ndv / (ndv * (1.0f - k) + k)) * (ndl / (ndl * (1.0f - k) + k + 1e-4f));
    float3 spec = (D * G * F) / max(4.0f * ndv * ndl, 0.001f);
    float3 kD = (1.0f - F) * (1.0f - metallic);

    float3 directKey = (kD * baseColor / 3.14159f + spec) * keyColor * ndl * (0.30f + 0.70f * shadow) * 1.95f;

    float hemi = n.y * 0.5f + 0.5f;
    float3 groundAmb = float3(0.003f, 0.005f, 0.010f);
    float3 skyAmb = lerp(fogColor * 1.35f, skyZenith * 2.4f, 0.45f);
    float3 ambient = baseColor * lerp(groundAmb, skyAmb, hemi) * ambientScale * (0.65f + 0.35f * shadow);

    // ===== SCULPTED BLACK CAR VOLUME & QUALITY-SCALED CLEARCOAT =====
    float3 reflDir = reflect(-v, n);
    float3 envRefl = EvalCarAndNightEnv(reflDir, input.WorldPos, fogColor, skyZenith, moonDir, keyColor, carHighClearcoat);
    float gloss = 1.0f - roughness;
    float fresnelRim = smoothstep(0.32f, 0.86f, 1.0f - ndv);

    float3 envLayer = float3(0.0f, 0.0f, 0.0f);
    if (!isRoad && windowGlowStrength < 0.01f)
    {
        if (carHighClearcoat)
        {
            // HIGH QUALITY: Dual-lobe automotive clearcoat + crisp moonlight shoulder contour + subtle diagonal glass reflection
            float clearcoatFresnel = 0.06f + 0.94f * pow(saturate(1.0f - ndv), 4.0f);
            float3 baseMetallicSheen = envRefl * (0.24f + 0.76f * fresnelRim) * gloss * 1.25f;
            float3 clearcoatTop = envRefl * clearcoatFresnel * gloss * gloss * 1.55f;
            float shoulderHighlight = pow(saturate(dot(n, normalize(float3(0.0f, 0.75f, -0.65f)))), 6.0f) * gloss * 0.14f;
            envLayer = baseMetallicSheen + clearcoatTop + float3(0.30f, 0.45f, 0.68f) * shoulderHighlight;
        }
        else if (carMidGloss)
        {
            // STANDARD QUALITY: Clean glossy clearcoat reflections tracing curved panels
            envLayer = envRefl * (0.18f + 0.82f * fresnelRim) * gloss * 0.95f;
            float shoulderHighlight = pow(saturate(dot(n, normalize(float3(0.0f, 0.75f, -0.65f)))), 5.0f) * gloss * 0.09f;
            envLayer += float3(0.24f, 0.36f, 0.56f) * shoulderHighlight;
        }
        else
        {
            // LOW QUALITY: Concise stylized rim contour (keeps black car readable without heavy clearcoat)
            envLayer = float3(0.10f, 0.18f, 0.30f) * fresnelRim * gloss * 0.62f;
        }
    }
    else if (!isRoad)
    {
        envLayer = envRefl * F0 * gloss * 0.25f;
    }

    float3 lit = ambient + directKey + envLayer;

    // ===== 3-TIER ROAD TREATMENT + GROUNDED CAR CONTACT SHADOW + CONTROLLED MOON SHIMMER =====
    if (isRoad)
    {
        float paintMask = smoothstep(0.28f, 0.62f, max(texAlbedoSrgb.r, max(texAlbedoSrgb.g, texAlbedoSrgb.b)));
        float roadFresnel = pow(saturate(1.0f - ndv), 2.5f);

        // Soft analytical Contact Shadow / AO directly under the black hatchback & its 4 wheels!
        float2 carCenter = float2(PointLightPos[0].x, PointLightPos[0].z + 2.75f);
        float2 relCar = abs(input.WorldPos.xz - carCenter);
        float2 boxD = max(relCar - float2(0.84f, 1.84f), float2(0.0f, 0.0f));
        float carBoxDist = length(boxD);
        float contactShadow = lerp(0.12f, 1.0f, smoothstep(0.0f, 0.82f, carBoxDist));

        // Controlled lunar shimmer: concentrated down the road toward the horizon (NEVER blowing out white around the car!)
        float farShimmerMask = smoothstep(16.0f, 58.0f, dist);
        float moonCol = pow(saturate(dot(reflDir, moonDir)), 44.0f) * (1.0f - paintMask * 0.75f) * farShimmerMask;

        if (roadPuddlesWet)
        {
            // HIGH QUALITY: Textured wet dark asphalt + distinct mirror rain puddles
            float2 baseReflUv = (input.ScreenPos.xy / max(input.ScreenPos.w, 0.0001f)) * float2(0.5f, -0.5f) + 0.5f;
            baseReflUv.y = 1.0f - baseReflUv.y;

            float distort = lerp(0.058f, 0.005f, puddleMask);
            float2 reflUv = clamp(baseReflUv + n.xz * distort, 0.003f, 0.997f);
            float3 planarCol = ReflectionTex.SampleLevel(ClampSampler, reflUv, 0.0f).rgb;

            // Gently attenuate bright sky reflection near foreground so dark wet asphalt frames the black car crisply
            float nearCalm = lerp(0.62f, 0.90f, smoothstep(6.0f, 42.0f, dist));
            float dampRefl = (0.10f + roadFresnel * 0.09f) * (1.0f - paintMask * 0.85f);
            float puddleRefl = (0.44f + roadFresnel * 0.22f) * (1.0f - paintMask * 0.80f);
            float finalReflW = lerp(dampRefl, puddleRefl, puddleMask);

            float tarmacTexture = 0.80f + 0.40f * asphaltGrain;
            float3 wetAsphaltBase = lit * lerp(tarmacTexture, 0.52f, puddleMask);
            lit = lerp(wetAsphaltBase, planarCol * nearCalm, finalReflW);
            lit += keyColor * moonCol * lerp(0.18f, 0.58f, puddleMask);
        }
        else if (roadPartialWet)
        {
            // STANDARD QUALITY: Partially reflective damp wet tarmac
            float2 reflUv = (input.ScreenPos.xy / max(input.ScreenPos.w, 0.0001f)) * float2(0.5f, -0.5f) + 0.5f;
            reflUv.y = 1.0f - reflUv.y;
            reflUv = clamp(reflUv + n.xz * 0.044f, 0.003f, 0.997f);
            float3 planarCol = ReflectionTex.SampleLevel(ClampSampler, reflUv, 0.0f).rgb;

            float nearCalm = lerp(0.56f, 0.80f, smoothstep(6.0f, 42.0f, dist));
            float dampWeight = saturate((0.14f + roadFresnel * 0.13f) * (1.0f - paintMask * 0.85f));
            float tarmacTexture = 0.86f + 0.28f * asphaltGrain;
            lit = lerp(lit * tarmacTexture, planarCol * nearCalm, dampWeight);
            lit += keyColor * moonCol * 0.24f;
        }
        else
        {
            // LOW QUALITY: Clean concise stylized asphalt
            float railGlowL = exp(-abs(input.WorldPos.x - 1.46f) * 0.72f);
            float railGlowR = exp(-abs(input.WorldPos.x + 8.40f) * 0.62f);
            float3 edgeBounce =
                float3(0.01f, 0.12f, 0.18f) * railGlowL +
                float3(0.03f, 0.07f, 0.22f) * railGlowR;
            lit += edgeBounce * (0.26f + roadFresnel * 0.22f) * (1.0f - paintMask * 0.8f);
            lit += keyColor * moonCol * 0.20f;
        }

        // Apply grounded contact shadow right beneath the car + crisp dashed lane paint
        lit = lit * contactShadow + texAlbedo * paintMask * 0.34f * lerp(0.35f, 1.0f, contactShadow);
    }

    // Dynamic point lights (soft crimson taillight road pool, xenon headlights ahead, oncoming traffic headlights, streetlamps)
    [loop]
    for (int i = 0; i < lightCount && i < 8; i++)
    {
        if (i == 0 && !isRoad) continue;

        float3 lVec = PointLightPos[i].xyz - input.WorldPos;
        float lDist = length(lVec);
        float range = max(PointLightPos[i].w, 0.1f);
        if (lDist < range)
        {
            float att = 1.0f - saturate(lDist / range);
            att = att * att * PointLightColor[i].w;
            float3 lDir = lVec / max(lDist, 0.0001f);
            float pNdl = saturate(dot(n, lDir));
            float3 pH = normalize(lDir + v);
            float specPow = lerp(96.0f, 14.0f, roughness);
            float pSpec = pow(saturate(dot(n, pH)), specPow) * (0.35f + 0.75f * gloss * gloss);
            float lightShadow = (i >= 2) ? (0.40f + 0.60f * shadow) : 1.0f;
            lit += (baseColor * (pNdl * 0.75f + 0.15f) + pSpec * lerp(float3(0.22f, 0.22f, 0.22f), float3(0.85f, 0.85f, 0.85f), gloss))
                   * PointLightColor[i].rgb * att * lightShadow;
        }
    }

    // Cohesive cinema-grade illuminated skyscraper office suites
    if (windowGlowStrength > 0.01f)
    {
        float lum = max(texAlbedoSrgb.r, max(texAlbedoSrgb.g, texAlbedoSrgb.b));
        float winMask = smoothstep(0.38f, 0.74f, lum);
        lit += texAlbedo * winMask * windowGlowStrength;
    }

    // Multi-layer aerial depth fog (separates foreground crisp towers from misty distant background skyline!)
    float fogFactor = 1.0f - exp(-dist * fogDensity);
    float3 finalLinear = lerp(lit, fogColor, saturate(fogFactor));

    return float4(FinalizeColor(finalLinear, input.ScreenPos, encodeDirectSrgb), 1.0f);
}
