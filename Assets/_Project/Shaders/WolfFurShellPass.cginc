#ifndef WOLFPACK_FUR_SHELL_PASS_INCLUDED
#define WOLFPACK_FUR_SHELL_PASS_INCLUDED

#include "WolfFurCommon.cginc"

struct appdata_fur
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    float4 restPosWeight : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct v2f_fur
{
    float4 pos : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 worldPos : TEXCOORD1;
    float3 worldNormal : TEXCOORD2;
    float4 restPosWeight : TEXCOORD3;
    float3 flowTangent : TEXCOORD4;
    SHADOW_COORDS(5)
    UNITY_FOG_COORDS(6)
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

v2f_fur vert_fur_shell(appdata_fur v)
{
    v2f_fur o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_TRANSFER_INSTANCE_ID(v, o);

    float2 uv = TRANSFORM_TEX(v.uv, _MainTex);
    o.uv = uv;
    o.restPosWeight = v.restPosWeight;

    fixed3 baseTex = tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)).rgb;
    float anatWeight = v.restPosWeight.w;
    float furMask = ComputeFurMask(baseTex, anatWeight);

    float h = FUR_LAYER;
    float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
    float3 worldNormal = normalize(UnityObjectToWorldNormal(v.normal));

    // Extrude shell outward along surface normal scaled by anatomical coat thickness (0 around eyes!)
    float extrusion = _FurLength * h * furMask;
    worldPos += worldNormal * extrusion;

    // Natural combed coat flow: sweep hairs backward toward tail & downward with gravity along tangent plane
    float4 backDirProp = UNITY_ACCESS_INSTANCED_PROP(WolfFurProps, _WolfBackDir);
    float3 backDir = dot(backDirProp.xyz, backDirProp.xyz) > 0.01 ? normalize(backDirProp.xyz) : float3(0.0, 0.0, -1.0);
    float windPhase = _Time.y * _FurWindSpeed + worldPos.x * 2.1 + worldPos.z * 1.6;
    float3 windVec = float3(sin(windPhase), 0.0, cos(windPhase * 0.83)) * _FurWindStrength;

    float3 rawFlow = backDir * _FurComb + float3(0.0, -_FurGravity, 0.0) + windVec;
    float3 tangentFlow = rawFlow - worldNormal * dot(rawFlow, worldNormal);
    float hCurve = h * (0.42 + 0.58 * h);
    float3 combOffset = tangentFlow * (_FurLength * 1.55) * hCurve * furMask;
    worldPos += combOffset;

    float3 bentNormal = normalize(worldNormal + tangentFlow * (0.26 * h));
    float flowLenSq = dot(tangentFlow, tangentFlow);
    o.flowTangent = flowLenSq > 1e-4 ? tangentFlow * rsqrt(flowLenSq) : float3(0.0, -1.0, 0.0);

    o.worldPos = worldPos;
    o.worldNormal = bentNormal;
    o.pos = UnityWorldToClipPos(float4(worldPos, 1.0));

    v.vertex = mul(unity_WorldToObject, float4(worldPos, 1.0));
    TRANSFER_SHADOW(o);
    UNITY_TRANSFER_FOG(o, o.pos);
    return o;
}

fixed4 frag_fur_shell(v2f_fur i) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);

    fixed4 texCol = tex2D(_MainTex, i.uv);
    float furMask = ComputeFurMask(texCol.rgb, i.restPosWeight.w);
    if (furMask <= 0.03)
    {
        discard;
    }

    float h = FUR_LAYER;
    float tuftShade = 0.5;
    float guardTone = 0.5;
    float strandDensity = Sample3DFurStrands(i.restPosWeight.xyz, tuftShade, guardTone);

    // Taper & softly feather tips (zero fish-scale terracing!)
    float effectiveHeight = h / max(0.32, min(1.0, furMask));
    float threshold = pow(saturate(effectiveHeight), _FurTaper);
    float softness = max(0.05, _FurSoftness * lerp(0.55, 1.35, h));
    float strandAlpha = smoothstep(threshold - softness, threshold + softness, strandDensity);

    float tipFade = 1.0 - pow(h, 1.35) * 0.78;
    float alpha = saturate(strandAlpha * tipFade * saturate(furMask * 1.3));
    clip(alpha - 0.018);

    float3 worldNormal = normalize(i.worldNormal);
    float3 flowTangent = normalize(i.flowTangent);
    float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
    float shadowAtten = SHADOW_ATTENUATION(i);

    fixed3 rgb = ComputeWolfFurLighting3D(
        texCol.rgb,
        i.worldPos,
        worldNormal,
        flowTangent,
        viewDir,
        i.restPosWeight.xyz,
        h,
        tuftShade,
        guardTone,
        shadowAtten,
        0.0);

    fixed4 col = fixed4(rgb, alpha);
    UNITY_APPLY_FOG(i.fogCoord, col);
    return col;
}

#endif
