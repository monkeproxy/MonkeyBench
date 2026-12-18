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

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float4 Color    : COLOR0;
    float2 TexCoord : TEXCOORD0;
    // Per-instance attributes (slot 1)
    float4 InstRow0 : INSTANCE0;
    float4 InstRow1 : INSTANCE1;
    float4 InstRow2 : INSTANCE2;
    float4 InstRow3 : INSTANCE3;
    float4 InstTint : INSTANCE4; // rgb = tint multiplier, a = wind sway factor
};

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

PSInput main(VSInput input)
{
    float4x4 instWorld = float4x4(
        input.InstRow0,
        input.InstRow1,
        input.InstRow2,
        input.InstRow3);

    float3 localPos = input.Position;
    float wind = input.InstTint.a;
    if (wind > 0.001f && localPos.y > 0.05f)
    {
        float t = CameraPosAndTime.w;
        float phase = input.InstRow3.x * 0.25f + input.InstRow3.z * 0.25f;
        float sway = sin(t * 2.4f + phase) * 0.14f + cos(t * 4.1f + phase * 1.7f) * 0.05f;
        localPos.x += sway * wind * localPos.y;
        localPos.z += sway * 0.65f * wind * localPos.y;
    }

    PSInput output;
    float4 worldPos = mul(float4(localPos, 1.0f), instWorld);
    output.Position = mul(worldPos, ViewProj);
    output.WorldPos = worldPos.xyz;
    output.WorldNormal = normalize(mul(float4(input.Normal, 0.0f), instWorld).xyz);
    output.Color = float4(input.Color.rgb * input.InstTint.rgb, input.Color.a);
    output.TexCoord = input.TexCoord;
    output.ShadowPos = mul(worldPos, LightViewProj);
    output.ScreenPos = output.Position;
    return output;
}
