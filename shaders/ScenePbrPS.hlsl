cbuffer PbrFrameConstants : register(b0)
{
    row_major float4x4 ViewProj;
    row_major float4x4 World;
    row_major float4x4 LightViewProj;
    float4 CameraPosAndTime;
    float4 SunDirAndFogDensity;
    float4 SunColorAndSpec;
    float4 FogColorAndAmbient;
    float4 SkyZenithAndCount;
    float4 ClipPlaneAndFlags;
    float4 PointLightPos[8];
    float4 PointLightColor[8];
};

Texture2D AlbedoTex     : register(t0);
Texture2D NormalTex     : register(t1);
Texture2D RoughnessTex  : register(t2);
Texture2D ShadowMapTex  : register(t3);
Texture2D ReflectionTex : register(t4);

SamplerState AnisoSampler    : register(s0);
SamplerComparisonState ShadowSampler : register(s1);
SamplerState ClampSampler    : register(s2);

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

float SamplePcfShadow(float4 shadowPos, float ndl)
{
    float3 projCoords = shadowPos.xyz / max(shadowPos.w, 0.0001f);
    float2 uv = float2(projCoords.x * 0.5f + 0.5f, -projCoords.y * 0.5f + 0.5f);
    float depth = projCoords.z;

    if (uv.x < 0.01f || uv.x > 0.99f || uv.y < 0.01f || uv.y > 0.99f || depth <= 0.0f || depth >= 1.0f)
    {
        return 1.0f;
    }

    float bias = max(0.0018f * (1.0f - ndl), 0.00055f);
    float texel = 1.0f / 2048.0f;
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

float4 main(PSInput input) : SV_TARGET
{
    // Planar reflection clip plane (discards geometry below water during reflection pass)
    if (ClipPlaneAndFlags.w > -900.0f)
    {
        if (input.WorldPos.y < ClipPlaneAndFlags.w)
        {
            discard;
        }
    }

    float3 geomN = normalize(input.WorldNormal);
    float3 viewVec = CameraPosAndTime.xyz - input.WorldPos;
    float dist = length(viewVec);
    float3 v = viewVec / max(dist, 0.0001f);

    float3 sunDir = normalize(SunDirAndFogDensity.xyz);
    float fogDensity = SunDirAndFogDensity.w;
    float3 sunColor = SunColorAndSpec.xyz;
    float metallicBias = SunColorAndSpec.w;
    float3 fogColor = FogColorAndAmbient.xyz;
    float ambientScale = FogColorAndAmbient.w;
    float3 skyZenith = SkyZenithAndCount.xyz;
    int lightCount = (int)SkyZenithAndCount.w;

    float materialTag = input.Color.a;
    bool isWater = materialTag < -0.25f;
    float emissive = saturate(materialTag);
    float t = CameraPosAndTime.w;

    // Sample mipmapped PBR procedural textures with 16x anisotropic filtering
    float3 texAlbedo = AlbedoTex.Sample(AnisoSampler, input.TexCoord).rgb;
    float texRough = RoughnessTex.Sample(AnisoSampler, input.TexCoord).r;

    float3 baseColor = input.Color.rgb * lerp(float3(1.0f, 1.0f, 1.0f), texAlbedo * 1.45f, isWater ? 0.15f : 0.72f);
    float roughness = isWater ? 0.08f : clamp(texRough, 0.18f, 0.92f);
    float metallic = isWater ? 0.05f : clamp(metallicBias * (1.0f - texRough), 0.0f, 0.85f);

    float3 perturbedN = PerturbNormal(geomN, input.WorldPos, input.TexCoord, 0.75f);
    float2 uv1 = input.WorldPos.xz * 0.065f + float2(t * 0.032f, t * 0.021f);
    float2 uv2 = input.WorldPos.xz * 0.115f + float2(-t * 0.024f, t * 0.038f);
    float3 wn1 = NormalTex.Sample(AnisoSampler, uv1).xyz * 2.0f - 1.0f;
    float3 wn2 = NormalTex.Sample(AnisoSampler, uv2).xyz * 2.0f - 1.0f;
    float2 ripple = (wn1.xy + wn2.xy) * 0.24f;
    float3 waterN = normalize(float3(ripple.x, 1.0f, ripple.y));

    float3 n = isWater ? waterN : (emissive < 0.5f ? perturbedN : geomN);

    // Cook-Torrance GGX simplified PBR lighting for sunlight + PCF 3x3 soft shadow map
    float ndl = saturate(dot(n, sunDir));
    float ndv = max(dot(n, v), 0.001f);
    float shadow = (ClipPlaneAndFlags.w > -900.0f) ? 1.0f : SamplePcfShadow(input.ShadowPos, saturate(dot(geomN, sunDir)));

    float3 hVec = normalize(sunDir + v);
    float ndh = saturate(dot(n, hVec));
    float hdv = saturate(dot(hVec, v));

    float a2 = roughness * roughness;
    a2 = max(a2 * a2, 0.0015f);
    float denom = (ndh * ndh * (a2 - 1.0f) + 1.0f);
    float D = a2 / (3.14159f * denom * denom + 1e-5f);
    float3 F0 = lerp(float3(0.04f, 0.04f, 0.04f), baseColor, metallic);
    float3 F = F0 + (1.0f - F0) * pow(1.0f - hdv, 5.0f);
    float k = (roughness + 1.0f);
    k = (k * k) * 0.125f;
    float G = (ndv / (ndv * (1.0f - k) + k)) * (ndl / (ndl * (1.0f - k) + k + 1e-4f));
    float3 spec = (D * G * F) / max(4.0f * ndv * ndl, 0.001f);
    float3 kD = (1.0f - F) * (1.0f - metallic);

    float3 directSun = (kD * baseColor / 3.14159f + spec) * sunColor * ndl * (0.20f + 0.80f * shadow) * 2.5f;

    // Hemisphere sky/ground ambient + subtle shadow AO
    float hemi = n.y * 0.5f + 0.5f;
    float3 groundAmb = fogColor * 0.28f;
    float3 skyAmb = lerp(fogColor, skyZenith, 0.50f);
    float3 ambient = baseColor * lerp(groundAmb, skyAmb, hemi) * ambientScale * (0.62f + 0.38f * shadow);

    float3 lit = ambient + directSun;

    // Real Planar Water Reflection sampling distorted by animated water normal map
    if (isWater)
    {
        float2 reflUv = (input.ScreenPos.xy / max(input.ScreenPos.w, 0.0001f)) * float2(0.5f, -0.5f) + 0.5f;
        reflUv.y = 1.0f - reflUv.y;
        reflUv += n.xz * 0.045f;
        reflUv = clamp(reflUv, 0.004f, 0.996f);
        float3 reflCol = ReflectionTex.SampleLevel(ClampSampler, reflUv, 0.0f).rgb;
        float fresnel = pow(1.0f - ndv, 3.2f);
        lit = lerp(lit, reflCol, saturate(0.28f + fresnel * 0.68f)) + spec * sunColor * 1.4f;
    }

    // Dynamic point lights (up to 8 real-time combat / arena lights)
    [loop]
    for (int i = 0; i < lightCount && i < 8; i++)
    {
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
            float pSpec = pow(saturate(dot(n, pH)), lerp(64.0f, 8.0f, roughness)) * (0.45f + 0.55f * (1.0f - roughness));
            lit += (baseColor * (pNdl * 0.85f + 0.15f) + pSpec * F0 * 3.0f) * PointLightColor[i].rgb * att;
        }
    }

    // Emissive HDR glow (values > 1.0 feed directly into multi-pass HDR Bloom!)
    lit += input.Color.rgb * emissive * 2.6f;

    // Exponential atmospheric distance fog
    float fogFactor = 1.0f - exp(-dist * fogDensity);
    float3 finalCol = lerp(lit, fogColor, saturate(fogFactor));

    return float4(finalCol, 1.0f);
}
