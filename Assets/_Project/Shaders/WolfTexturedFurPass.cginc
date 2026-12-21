#ifndef WOLFPACK_TEXTURED_FUR_PASS_INCLUDED
#define WOLFPACK_TEXTURED_FUR_PASS_INCLUDED

#include "UnityCG.cginc"
#include "Lighting.cginc"
#include "AutoLight.cginc"

sampler2D _MainTex;
float4 _MainTex_ST;
sampler2D _FurPatternTex;

fixed4 _LitTint;
fixed4 _ShadowTint;
fixed4 _RimColor;
fixed4 _FrostColor;
fixed4 _BloodColor;
fixed4 _BloodDarkColor;
fixed4 _AlphaGlowColor;

float _FurLength;
float _FurTexScale;
float _FurTaper;
float _FurSoftness;
float _FurAO;
float _FurComb;
float _FurGravity;
float _FurWindStrength;
float _FurWindSpeed;
float _FurTipBrighten;
float _FurStrandContrast;
float _LightWrap;
float _RimPower;
float _RimIntensity;
float _FrostNormalMin;
float _BloodSmoothness;

UNITY_INSTANCING_BUFFER_START(WolfTexFurProps)
    UNITY_DEFINE_INSTANCED_PROP(fixed4, _FurTint)
    UNITY_DEFINE_INSTANCED_PROP(float, _FrostAmount)
    UNITY_DEFINE_INSTANCED_PROP(float, _BloodAmount)
    UNITY_DEFINE_INSTANCED_PROP(float, _AlphaGlow)
    UNITY_DEFINE_INSTANCED_PROP(float, _HitFlash)
    UNITY_DEFINE_INSTANCED_PROP(float, _DarkStress)
    UNITY_DEFINE_INSTANCED_PROP(float4, _WolfBackDir)
UNITY_INSTANCING_BUFFER_END(WolfTexFurProps)

inline float TexFurHash31(float3 p3)
{
    p3 = frac(p3 * 0.1031);
    p3 += dot(p3, p3.zyx + 31.32);
    return frac((p3.x + p3.y) * p3.z);
}

inline float TexFurSmoothNoise3D(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    float3 u = f * f * (3.0 - 2.0 * f);

    float n000 = TexFurHash31(i + float3(0, 0, 0));
    float n100 = TexFurHash31(i + float3(1, 0, 0));
    float n010 = TexFurHash31(i + float3(0, 1, 0));
    float n110 = TexFurHash31(i + float3(1, 1, 0));
    float n001 = TexFurHash31(i + float3(0, 0, 1));
    float n101 = TexFurHash31(i + float3(1, 0, 1));
    float n011 = TexFurHash31(i + float3(0, 1, 1));
    float n111 = TexFurHash31(i + float3(1, 1, 1));

    return lerp(
        lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y),
        lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y),
        u.z);
}

inline float ComputeTexFurMask(fixed3 albedo, float anatomicalWeight)
{
    float linearLuma = dot(albedo, fixed3(0.299, 0.587, 0.114));
    float nonDark = smoothstep(0.042, 0.095, linearLuma);
    float pinkness = albedo.r - max(albedo.g, albedo.b);
    float nonMouth = 1.0 - smoothstep(0.10, 0.24, pinkness);
    return saturate(nonDark * nonMouth) * anatomicalWeight;
}

// Hardware-mipmapped triplanar sampling of Tex_WolfFurStrands.png in rest-pose meters:
// ZERO UV stretch, ZERO bald hind thighs, ZERO procedural TV static!
inline fixed4 SampleTriplanarFurPattern(float3 restPos, float3 restNormal)
{
    float3 nAbs = abs(normalize(restNormal));
    float3 blend = pow(nAbs, 4.0);
    blend /= max(0.0001, blend.x + blend.y + blend.z);

    float s = _FurTexScale;
    // Slightly elongate along flow axis (Z on body, Y on legs) for sleek directional hair strands
    float legBlend = 1.0 - smoothstep(0.32, 0.62, restPos.y);
    float2 uvX = float2(restPos.z * lerp(0.55, 1.0, legBlend), restPos.y * lerp(1.0, 0.60, legBlend)) * s;
    float2 uvY = float2(restPos.x, restPos.z * 0.58) * s;
    float2 uvZ = float2(restPos.x, restPos.y * lerp(1.0, 0.60, legBlend)) * s;

    fixed4 sampleX = tex2D(_FurPatternTex, uvX);
    fixed4 sampleY = tex2D(_FurPatternTex, uvY);
    fixed4 sampleZ = tex2D(_FurPatternTex, uvZ);

    return sampleX * blend.x + sampleY * blend.y + sampleZ * blend.z;
}

inline fixed3 ComputeTexturedFurLighting(
    fixed3 baseAlbedo,
    float3 worldPos,
    float3 worldNormal,
    float3 viewDir,
    float3 restPos,
    float layerH,
    float clumpShade,
    float hairTone,
    float shadowAtten)
{
    fixed4 furTint = UNITY_ACCESS_INSTANCED_PROP(WolfTexFurProps, _FurTint);
    float frostAmount = UNITY_ACCESS_INSTANCED_PROP(WolfTexFurProps, _FrostAmount);
    float bloodAmount = UNITY_ACCESS_INSTANCED_PROP(WolfTexFurProps, _BloodAmount);
    float alphaGlow = UNITY_ACCESS_INSTANCED_PROP(WolfTexFurProps, _AlphaGlow);
    float hitFlash = UNITY_ACCESS_INSTANCED_PROP(WolfTexFurProps, _HitFlash);
    float darkStress = UNITY_ACCESS_INSTANCED_PROP(WolfTexFurProps, _DarkStress);

    fixed3 albedo = baseAlbedo * furTint.rgb;
    float heightGrad = smoothstep(0.05, 0.95, restPos.y);
    albedo *= lerp(0.84, 1.04, heightGrad);

    // Rich individual strand tone & soft plush tip brightening
    float strandVar = lerp(1.0 - _FurStrandContrast * 0.28, 1.0 + _FurStrandContrast * 0.22, hairTone);
    albedo *= strandVar * lerp(0.92, 1.06, clumpShade);
    albedo = lerp(albedo, albedo * (1.0 + _FurTipBrighten) + fixed3(0.025, 0.03, 0.04) * _FurTipBrighten, layerH * layerH);

    if (darkStress > 0.001)
    {
        float luma = dot(albedo, fixed3(0.299, 0.587, 0.114));
        fixed3 stressed = lerp(albedo, fixed3(luma * 0.62, luma * 0.50, luma * 0.56), 0.72);
        albedo = lerp(albedo, stressed, darkStress);
    }

    // Gradual partial organic blood splatters (matches WolfStylizedArt, zero white glitter, zero flat flooding!)
    float bloodMask = 0.0;
    if (bloodAmount > 0.001)
    {
        float macroBlotch = TexFurSmoothNoise3D(restPos * 4.2 + float3(3.1, 1.7, 6.8));
        float midDrops = TexFurSmoothNoise3D(restPos * 10.5 + float3(8.4, 4.9, 2.3));
        float fineSpecs = TexFurSmoothNoise3D(restPos * 22.0 + float3(1.5, 9.2, 5.1));
        float splashField = macroBlotch * 0.56 + midDrops * 0.30 + fineSpecs * 0.14;

        float snoutPriority = smoothstep(0.15, 0.85, restPos.z) * 0.16;
        float pawPriority = (1.0 - smoothstep(0.08, 0.45, restPos.y)) * 0.14;
        float threshold = lerp(0.90, 0.36, bloodAmount) - (snoutPriority + pawPriority);

        bloodMask = smoothstep(threshold, threshold + 0.075, splashField);
        float bloodCore = smoothstep(threshold + 0.06, threshold + 0.22, splashField) * bloodMask;
        albedo = lerp(albedo, lerp(_BloodColor.rgb, _BloodDarkColor.rgb, bloodCore), bloodMask * 0.88);
    }

    // Winter snow/frost on upward-facing back & outer fur tips
    if (frostAmount > 0.001)
    {
        float snowWave = TexFurSmoothNoise3D(restPos * 3.4 + float3(2.3, 6.1, 4.7));
        float tipBias = lerp(0.75, 1.18, layerH);
        float upVal = worldNormal.y * tipBias + (snowWave - 0.5) * 0.24 + (frostAmount - 0.5) * 0.40;
        float frostMask = smoothstep(_FrostNormalMin, _FrostNormalMin + 0.18, upVal) * saturate(frostAmount * 1.6);
        frostMask *= (1.0 - bloodMask * 0.75);
        albedo = lerp(albedo, _FrostColor.rgb, frostMask * 0.85);
    }

    // Root-to-tip self-shadowing (creates true 3D depth between hairs)
    float furAo = lerp(1.0 - _FurAO, 1.0, pow(saturate(layerH), 0.70));

    // Warm-Cool stylized winter lighting matching WolfStylizedArt seamlessly!
    float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
    float ndotL = dot(worldNormal, lightDir);
    float wrapped = saturate((ndotL + _LightWrap) / (1.0 + _LightWrap));
    float directFactor = wrapped * lerp(0.30, 1.0, shadowAtten);

    fixed3 ambient = ShadeSH9(half4(worldNormal, 1.0));
    fixed3 coolShadow = lerp(_ShadowTint.rgb, ambient * 1.15, 0.48);
    fixed3 warmLit = _LightColor0.rgb * _LitTint.rgb + ambient * 0.36;
    fixed3 finalRgb = albedo * lerp(coolShadow, warmLit, directFactor);

    // Subtle deep-crimson wet blood sheen (tinted red, NO white glitter speckles!)
    if (bloodMask > 0.01)
    {
        float3 halfVec = normalize(lightDir + viewDir);
        float ndotH = saturate(dot(worldNormal, halfVec));
        float bloodSheen = pow(ndotH, 14.0) * bloodMask * shadowAtten * 0.26;
        finalRgb += fixed3(0.55, 0.08, 0.08) * _LightColor0.rgb * bloodSheen;
    }

    // Backlit Fresnel Rim + Alpha Glow
    float ndotV = saturate(dot(worldNormal, viewDir));
    float rimFresnel = pow(1.0 - ndotV, _RimPower);
    float sunRimGate = lerp(0.32, 1.0, saturate(ndotL * 0.5 + 0.5)) * lerp(0.45, 1.0, shadowAtten);
    fixed3 rimTint = lerp(_RimColor.rgb, _AlphaGlowColor.rgb, alphaGlow * 0.85);
    float rimBoost = _RimIntensity * (1.0 + alphaGlow * 0.95);
    finalRgb += rimTint * rimFresnel * sunRimGate * rimBoost * lerp(0.65, 1.20, layerH);

    if (darkStress > 0.001)
    {
        finalRgb += fixed3(0.55, 0.05, 0.08) * rimFresnel * darkStress * 0.65;
    }

    finalRgb *= furAo;
    finalRgb = lerp(finalRgb, fixed3(1.0, 0.92, 0.88) * 1.25, saturate(hitFlash));
    return finalRgb;
}

#ifdef FUR_TEX_LAYER

struct appdata_tfur
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    float4 restPosWeight : TEXCOORD1;
    float3 restNormal : TEXCOORD2;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct v2f_tfur
{
    float4 pos : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 worldPos : TEXCOORD1;
    float3 worldNormal : TEXCOORD2;
    float4 restPosWeight : TEXCOORD3;
    float3 restNormal : TEXCOORD4;
    SHADOW_COORDS(5)
    UNITY_FOG_COORDS(6)
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

v2f_tfur vert_tex_fur(appdata_tfur v)
{
    v2f_tfur o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_TRANSFER_INSTANCE_ID(v, o);

    float2 uv = TRANSFORM_TEX(v.uv, _MainTex);
    o.uv = uv;
    o.restPosWeight = v.restPosWeight;
    o.restNormal = v.restNormal;

    fixed3 baseTex = tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)).rgb;
    float furMask = ComputeTexFurMask(baseTex, v.restPosWeight.w);

    float h = FUR_TEX_LAYER;
    float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
    float3 wn = normalize(UnityObjectToWorldNormal(v.normal));

    worldPos += wn * (_FurLength * h * furMask);

    // Combed backward flow along tangent plane (sleek natural fur sweep, never pokes inside mesh!)
    float4 backDirProp = UNITY_ACCESS_INSTANCED_PROP(WolfTexFurProps, _WolfBackDir);
    float3 backDir = dot(backDirProp.xyz, backDirProp.xyz) > 0.01 ? normalize(backDirProp.xyz) : float3(0.0, 0.0, -1.0);
    float windPhase = _Time.y * _FurWindSpeed + worldPos.x * 2.1 + worldPos.z * 1.6;
    float3 windVec = float3(sin(windPhase), 0.0, cos(windPhase * 0.83)) * _FurWindStrength;

    float3 rawFlow = backDir * _FurComb + float3(0.0, -_FurGravity, 0.0) + windVec;
    float3 tangentFlow = rawFlow - wn * dot(rawFlow, wn);
    float hCurve = h * (0.40 + 0.60 * h);
    worldPos += tangentFlow * (_FurLength * 1.50) * hCurve * furMask;

    o.worldPos = worldPos;
    o.worldNormal = normalize(wn + tangentFlow * (0.24 * h));
    o.pos = UnityWorldToClipPos(float4(worldPos, 1.0));

    v.vertex = mul(unity_WorldToObject, float4(worldPos, 1.0));
    TRANSFER_SHADOW(o);
    UNITY_TRANSFER_FOG(o, o.pos);
    return o;
}

fixed4 frag_tex_fur(v2f_tfur i) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);

    fixed4 texCol = tex2D(_MainTex, i.uv);
    float furMask = ComputeTexFurMask(texCol.rgb, i.restPosWeight.w);
    if (furMask <= 0.03)
    {
        discard;
    }

    float h = FUR_TEX_LAYER;
    fixed4 furPat = SampleTriplanarFurPattern(i.restPosWeight.xyz, i.restNormal);

    // R = sharp individual hair shaft height, G = macro clump grouping, B = hair tone, A = undercoat
    float hairHeight = saturate(furPat.r * lerp(0.75, 1.18, furPat.g));
    float effectiveH = h / max(0.30, min(1.0, furMask));
    float threshold = pow(saturate(effectiveH), _FurTaper);
    float softness = max(0.04, _FurSoftness * lerp(0.55, 1.25, h));

    float strandAlpha = smoothstep(threshold - softness, threshold + softness, hairHeight);
    float tipFade = 1.0 - pow(h, 1.35) * 0.72;
    float alpha = saturate(strandAlpha * tipFade * saturate(furMask * 1.35));
    clip(alpha - 0.02);

    float3 worldNormal = normalize(i.worldNormal);
    float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
    float shadowAtten = SHADOW_ATTENUATION(i);

    fixed3 rgb = ComputeTexturedFurLighting(
        texCol.rgb,
        i.worldPos,
        worldNormal,
        viewDir,
        i.restPosWeight.xyz,
        h,
        furPat.g,
        furPat.b,
        shadowAtten);

    fixed4 col = fixed4(rgb, alpha);
    UNITY_APPLY_FOG(i.fogCoord, col);
    return col;
}

#endif

#endif
