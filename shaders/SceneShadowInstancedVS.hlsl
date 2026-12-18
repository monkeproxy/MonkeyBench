cbuffer ShadowConstants : register(b0)
{
    row_major float4x4 LightViewProj;
    row_major float4x4 World;
    float4 TimeParam;
};

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float4 Color    : COLOR0;
    float2 TexCoord : TEXCOORD0;
    float4 InstRow0 : INSTANCE0;
    float4 InstRow1 : INSTANCE1;
    float4 InstRow2 : INSTANCE2;
    float4 InstRow3 : INSTANCE3;
    float4 InstTint : INSTANCE4;
};

float4 main(VSInput input) : SV_POSITION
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
        float t = TimeParam.x;
        float phase = input.InstRow3.x * 0.25f + input.InstRow3.z * 0.25f;
        float sway = sin(t * 2.4f + phase) * 0.14f + cos(t * 4.1f + phase * 1.7f) * 0.05f;
        localPos.x += sway * wind * localPos.y;
        localPos.z += sway * 0.65f * wind * localPos.y;
    }

    float4 worldPos = mul(float4(localPos, 1.0f), instWorld);
    return mul(worldPos, LightViewProj);
}
