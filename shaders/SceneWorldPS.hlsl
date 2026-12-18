cbuffer WorldConstants : register(b0)
{
    row_major float4x4 WorldViewProj;
    row_major float4x4 World;
    float4 CameraPosAndTime;
    float4 SunDirAndFogDensity;
    float4 SunColorAndSpec;
    float4 FogColorAndAmbient;
    float4 SkyZenithAndCount;
    float4 PointLightPos[8];
    float4 PointLightColor[8];
};

struct PSInput
{
    float4 Position    : SV_POSITION;
    float3 WorldPos    : TEXCOORD0;
    float3 WorldNormal : TEXCOORD1;
    float4 Color       : COLOR0;
};

float4 main(PSInput input) : SV_TARGET
{
    float3 n = normalize(input.WorldNormal);
    float3 viewVec = CameraPosAndTime.xyz - input.WorldPos;
    float dist = length(viewVec);
    float3 v = viewVec / max(dist, 0.0001f);

    float3 sunDir = normalize(SunDirAndFogDensity.xyz);
    float fogDensity = SunDirAndFogDensity.w;
    float3 sunColor = SunColorAndSpec.xyz;
    float specPower = SunColorAndSpec.w;
    float3 fogColor = FogColorAndAmbient.xyz;
    float ambientScale = FogColorAndAmbient.w;
    float3 skyZenith = SkyZenithAndCount.xyz;
    int lightCount = (int)SkyZenithAndCount.w;

    float materialTag = input.Color.a;
    bool isWater = materialTag < -0.25f;
    float emissive = saturate(materialTag);

    // Subtle procedural normal perturbation for reflective lake water
    if (isWater)
    {
        float t = CameraPosAndTime.w;
        float w1 = sin(input.WorldPos.x * 0.55f + t * 2.1f) * cos(input.WorldPos.z * 0.45f - t * 1.6f);
        float w2 = sin(input.WorldPos.x * 1.15f - t * 2.8f + input.WorldPos.z * 0.9f);
        n = normalize(float3(w1 * 0.09f + w2 * 0.05f, 1.0f, w2 * 0.08f - w1 * 0.04f));
    }

    // Directional sun + hemisphere ambient
    float ndl = saturate(dot(n, sunDir));
    float hemi = n.y * 0.5f + 0.5f;
    float3 groundCol = fogColor * 0.42f;
    float3 ambient = lerp(groundCol, lerp(fogColor, skyZenith, 0.55f), hemi) * ambientScale;

    float3 hVec = normalize(sunDir + v);
    float ndh = saturate(dot(n, hVec));
    float shininess = isWater ? 72.0f : 24.0f;
    float specAmt = pow(ndh, shininess) * (isWater ? 1.35f : specPower);

    float3 lit = input.Color.rgb * (ambient + sunColor * ndl * 0.92f) + sunColor * specAmt;

    // Fresnel sky reflection on lake water
    if (isWater)
    {
        float fresnel = pow(1.0f - saturate(dot(n, v)), 3.2f);
        float3 reflSky = lerp(fogColor, skyZenith, 0.35f);
        lit = lerp(lit, reflSky, saturate(fresnel * 0.72f + 0.12f));
    }

    // Dynamic point lights (used heavily in Mode 3 Gaming combat/FPS)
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
            float pNdl = saturate(dot(n, lDir)) * 0.85f + 0.15f;
            float3 pH = normalize(lDir + v);
            float pSpec = pow(saturate(dot(n, pH)), 20.0f) * 0.35f;
            lit += (input.Color.rgb * pNdl + pSpec) * PointLightColor[i].rgb * att;
        }
    }

    // Emissive contribution (unlit neon / magic / beacon surfaces)
    lit = lerp(lit, input.Color.rgb * 1.45f, emissive);

    // Exponential atmospheric distance fog
    float fogFactor = 1.0f - exp(-dist * fogDensity);
    float3 finalCol = lerp(lit, fogColor, saturate(fogFactor));

    return float4(finalCol, 1.0f);
}
