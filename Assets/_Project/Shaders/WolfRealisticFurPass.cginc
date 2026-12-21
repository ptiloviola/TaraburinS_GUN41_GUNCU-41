#ifndef WOLFPACK_REALISTIC_FUR_PASS_INCLUDED
#define WOLFPACK_REALISTIC_FUR_PASS_INCLUDED

#include "UnityCG.cginc"
#include "Lighting.cginc"
#include "AutoLight.cginc"

sampler2D _MainTex;
float4 _MainTex_ST;
sampler2D _FurPatternTex;

fixed4 _ShadowTint;
fixed4 _RimColor;
fixed4 _FrostColor;
fixed4 _BloodColor;
fixed4 _BloodDriedColor;
fixed4 _AlphaGlowColor;

float _FurLength;
float _FurTexScale;
float _FurThickness;
float _FurAttenuation;
float _FurOcclusionBias;
float _FurCurvature;
float _FurComb;
float _FurGravity;
float _FurWindStrength;
float _FurWindSpeed;
float _FurStrandContrast;
float _RimPower;
float _RimIntensity;
float _FrostNormalMin;
float _FinLength;
float _FinAlpha;

UNITY_INSTANCING_BUFFER_START(WolfRealFurProps)
    UNITY_DEFINE_INSTANCED_PROP(fixed4, _FurTint)
    UNITY_DEFINE_INSTANCED_PROP(float, _FrostAmount)
    UNITY_DEFINE_INSTANCED_PROP(float, _BloodAmount)
    UNITY_DEFINE_INSTANCED_PROP(float, _BloodFreshness)
    UNITY_DEFINE_INSTANCED_PROP(float4, _BloodSeed)
    UNITY_DEFINE_INSTANCED_PROP(float, _AlphaGlow)
    UNITY_DEFINE_INSTANCED_PROP(float, _HitFlash)
    UNITY_DEFINE_INSTANCED_PROP(float, _DarkStress)
    UNITY_DEFINE_INSTANCED_PROP(float4, _WolfBackDir)
UNITY_INSTANCING_BUFFER_END(WolfRealFurProps)

inline float RealFurHash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

inline float RealFurValueNoise2D(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);

    float a = RealFurHash21(i);
    float b = RealFurHash21(i + float2(1.0, 0.0));
    float c = RealFurHash21(i + float2(0.0, 1.0));
    float d = RealFurHash21(i + float2(1.0, 1.0));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

inline float RealFurFbm2D(float2 p)
{
    static const float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
    float sum = 0.55 * RealFurValueNoise2D(p);
    p = mul(rot, p) * 2.05 + float2(13.7, 29.1);
    sum += 0.28 * RealFurValueNoise2D(p);
    p = mul(rot, p) * 2.05 + float2(7.3, 19.4);
    sum += 0.17 * RealFurValueNoise2D(p);
    return sum;
}

inline float ComputeRealFurMask(fixed3 albedo, float anatomicalWeight)
{
    float linearLuma = dot(albedo, fixed3(0.299, 0.587, 0.114));
    float nonDark = smoothstep(0.042, 0.095, linearLuma);
    float pinkness = albedo.r - max(albedo.g, albedo.b);
    float nonMouth = 1.0 - smoothstep(0.10, 0.24, pinkness);
    return saturate(nonDark * nonMouth) * anatomicalWeight;
}

// Triplanar hardware-mipmapped sampling of 14k sharp conical hair strands in true 1-meter restPos
inline fixed4 SampleRealFurTriplanar(float3 restPos, float3 restNormal)
{
    float3 nAbs = abs(normalize(restNormal));
    float3 blend = pow(nAbs, 4.0);
    blend /= max(0.0001, blend.x + blend.y + blend.z);

    float s = _FurTexScale;
    float legBlend = 1.0 - smoothstep(0.26, 0.54, restPos.y);
    float2 uvX = float2(restPos.z * lerp(0.58, 1.0, legBlend), restPos.y * lerp(1.0, 0.58, legBlend)) * s;
    float2 uvY = float2(restPos.x, restPos.z * 0.58) * s;
    float2 uvZ = float2(restPos.x, restPos.y * lerp(1.0, 0.58, legBlend)) * s;

    return tex2D(_FurPatternTex, uvX) * blend.x
         + tex2D(_FurPatternTex, uvY) * blend.y
         + tex2D(_FurPatternTex, uvZ) * blend.z;
}

// Per-wolf randomized (via _BloodSeed) gradual blood splatters filling smoothly from 0% all the way to 100%!
inline float ComputeRandomizedBloodMask(float2 uv, float3 restPos, float bloodAmount, float4 bloodSeed, out float bloodCore)
{
    bloodCore = 0.0;
    if (bloodAmount <= 0.001)
    {
        return 0.0;
    }

    // Rotate & offset UV splatter space by per-instance _BloodSeed (xy=offset, z=cos, w=sin) -> 100% unique per wolf!
    float c = abs(bloodSeed.z) + abs(bloodSeed.w) > 0.01 ? bloodSeed.z : 1.0;
    float s = abs(bloodSeed.z) + abs(bloodSeed.w) > 0.01 ? bloodSeed.w : 0.0;
    float2 centered = uv - 0.5;
    float2 rotUv = float2(centered.x * c - centered.y * s, centered.x * s + centered.y * c) + 0.5 + bloodSeed.xy;

    float macroPatch = RealFurFbm2D(rotUv * 5.6 + float2(11.4, 4.2));
    float midSplatter = RealFurValueNoise2D(rotUv * 15.0 + float2(3.7, 19.1));
    float pattern = macroPatch * 0.68 + midSplatter * 0.32;

    // Gentle anatomical priority (snout & paws get stained slightly earlier, never creates a hard split)
    float snoutBias = smoothstep(0.05, 0.95, restPos.z) * 0.08;
    float pawBias = (1.0 - smoothstep(0.04, 0.50, restPos.y)) * 0.07;

    // Smoothly fills from localized spots (0.20) -> battle patches (0.50) -> 100% drenched (1.00)!
    float threshold = lerp(0.86, 0.02, pow(saturate(bloodAmount), 0.90)) - (snoutBias + pawBias) * (1.0 - bloodAmount * 0.65);
    float mask = smoothstep(threshold, threshold + 0.08, pattern);
    bloodCore = smoothstep(threshold + 0.07, threshold + 0.24, pattern) * mask;
    return mask;
}

// Physically inspired MATTE fur lighting with Multiple-Scattering Colored AO (keeps white fur bright snow-white!)
inline fixed3 ComputeMatteRealisticFurLighting(
    fixed3 baseAlbedo,
    float3 worldPos,
    float3 worldNormal,
    float3 viewDir,
    float2 uv,
    float3 restPos,
    float shellH,
    float clumpShade,
    float strandTone,
    float shadowAtten)
{
    fixed4 furTint = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _FurTint);
    float frostAmount = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _FrostAmount);
    float bloodAmount = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _BloodAmount);
    float bloodFreshness = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _BloodFreshness);
    float4 bloodSeed = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _BloodSeed);
    float alphaGlow = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _AlphaGlow);
    float hitFlash = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _HitFlash);
    float darkStress = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _DarkStress);

    fixed3 albedo = baseAlbedo * furTint.rgb;

    // Natural per-strand tonal richness (subtle silver tips + rich slate strands)
    float strandVar = lerp(1.0 - _FurStrandContrast * 0.24, 1.0 + _FurStrandContrast * 0.18, strandTone);
    float clumpVar = lerp(0.92, 1.08, clumpShade);
    albedo *= strandVar * clumpVar;

    if (darkStress > 0.001)
    {
        float lumaStress = dot(albedo, fixed3(0.299, 0.587, 0.114));
        fixed3 stressed = lerp(albedo, fixed3(lumaStress * 0.62, lumaStress * 0.50, lumaStress * 0.56), 0.72);
        albedo = lerp(albedo, stressed, darkStress);
    }

    // Randomized gradual blood splatters with Fresh Crimson -> Dried Maroon aging!
    float bloodCore = 0.0;
    float bloodMask = ComputeRandomizedBloodMask(uv, restPos, bloodAmount, bloodSeed, bloodCore);
    if (bloodMask > 0.001)
    {
        fixed3 freshCol = lerp(_BloodColor.rgb, _BloodDriedColor.rgb * 0.85, bloodCore);
        fixed3 driedCol = lerp(_BloodDriedColor.rgb * 1.15, _BloodDriedColor.rgb * 0.62, bloodCore);
        fixed3 bloodCol = lerp(driedCol, freshCol, saturate(bloodFreshness));
        // Fade stain opacity softly as blood washes out toward 0
        float washFade = saturate(bloodAmount * 3.5);
        albedo = lerp(albedo, bloodCol, bloodMask * 0.90 * washFade);
    }

    // Subtle winter frost settling mainly on upper back & outer fur tips
    if (frostAmount > 0.001)
    {
        float snowNoise = RealFurFbm2D(uv * 6.5 + float2(2.3, 8.1));
        float tipBoost = lerp(0.45, 1.25, shellH);
        float upVal = worldNormal.y * tipBoost + (snowNoise - 0.5) * 0.24 + (frostAmount - 0.5) * 0.36;
        float frostMask = smoothstep(_FrostNormalMin, _FrostNormalMin + 0.22, upVal) * saturate(frostAmount * 1.5);
        frostMask *= (1.0 - bloodMask * 0.80);
        albedo = lerp(albedo, _FrostColor.rgb, frostMask * 0.78);
    }

    // 1. Bright, clean MATTE Valve Half-Lambert (matches Original brightness without plastic gloss!)
    float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
    float ndotl = saturate(dot(worldNormal, lightDir));
    float halfLambert = ndotl * 0.5 + 0.5;
    float softDiffuse = lerp(halfLambert * halfLambert, halfLambert, 0.45);
    float directTerm = softDiffuse * lerp(0.42, 1.0, shadowAtten);

    fixed3 ambient = ShadeSH9(half4(worldNormal, 1.0));
    fixed3 shadowCol = lerp(_ShadowTint.rgb, ambient * 1.15, 0.58);
    fixed3 litRgb = albedo * (_LightColor0.rgb * (directTerm * 1.12) + shadowCol * 0.55);

    // 2. MULTIPLE-SCATTERING COLORED ROOT AO:
    // Bright white fur scatters light deep into the coat (soft icy-blue roots, NEVER dirty charcoal!),
    // while darker blue-grey back fur keeps richer shadow depth in the roots!
    float coatLuma = dot(albedo, fixed3(0.299, 0.587, 0.114));
    float adaptiveFloor = lerp(_FurOcclusionBias, max(_FurOcclusionBias, 0.58), smoothstep(0.22, 0.75, coatLuma));
    float aoScalar = saturate(lerp(adaptiveFloor, 1.06, pow(saturate(shellH), _FurAttenuation)));
    // Subtle cool arctic bounce tint in deep fur roots (Marschner multiple-scattering approximation)
    fixed3 rootColorTint = lerp(fixed3(0.76, 0.86, 0.98), fixed3(1.0, 1.0, 1.0), pow(saturate(shellH), 0.75));
    litRgb *= aoScalar * rootColorTint;

    // Slightly mat blood-soaked fur roots deeper
    litRgb *= lerp(1.0, 0.86, bloodMask * (1.0 - shellH));

    // 3. Delicate matte backlit rim ONLY on outer tips
    float ndotV = saturate(dot(worldNormal, viewDir));
    float rimFresnel = pow(1.0 - ndotV, _RimPower) * smoothstep(0.25, 0.95, shellH);
    float sunGate = lerp(0.25, 1.0, saturate(dot(worldNormal, lightDir) * 0.5 + 0.5)) * lerp(0.40, 1.0, shadowAtten);
    fixed3 rimTint = lerp(_RimColor.rgb, _AlphaGlowColor.rgb, alphaGlow * 0.85);
    float rimStrength = _RimIntensity * (1.0 + alphaGlow * 1.1) * (1.0 - bloodMask * 0.65);
    litRgb += rimTint * rimFresnel * sunGate * rimStrength;

    if (darkStress > 0.001)
    {
        litRgb += fixed3(0.50, 0.04, 0.07) * pow(1.0 - ndotV, 2.5) * darkStress * 0.55;
    }

    litRgb = lerp(litRgb, fixed3(1.0, 0.92, 0.88) * 1.25, saturate(hitFlash));
    return litRgb;
}

#ifdef REAL_FUR_LAYER

struct appdata_rfur
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    float4 restPosWeight : TEXCOORD1;
    float3 restNormal : TEXCOORD2;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct v2f_rfur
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

v2f_rfur vert_real_fur(appdata_rfur v)
{
    v2f_rfur o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_TRANSFER_INSTANCE_ID(v, o);

    float2 uv = TRANSFORM_TEX(v.uv, _MainTex);
    o.uv = uv;
    o.restPosWeight = v.restPosWeight;
    o.restNormal = v.restNormal;

    fixed3 baseTex = tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)).rgb;
    // Clean paw/chin transition: suppress shell extrusion cleanly on short-haired paws & muzzle (ZERO speckled stubble!)
    float rawMask = ComputeRealFurMask(baseTex, v.restPosWeight.w);
    float shellMask = smoothstep(0.30, 0.62, rawMask) * max(0.0, rawMask);

    float h = REAL_FUR_LAYER;
    float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
    float3 wn = normalize(UnityObjectToWorldNormal(v.normal));

    worldPos += wn * (_FurLength * h * shellMask);

    float4 backDirProp = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _WolfBackDir);
    float3 backDir = dot(backDirProp.xyz, backDirProp.xyz) > 0.01 ? normalize(backDirProp.xyz) : float3(0.0, 0.0, -1.0);
    float windPhase = _Time.y * _FurWindSpeed + worldPos.x * 2.2 + worldPos.z * 1.7;
    float3 windVec = float3(sin(windPhase), 0.0, cos(windPhase * 0.83)) * _FurWindStrength;

    float3 rawFlow = backDir * _FurComb + float3(0.0, -_FurGravity, 0.0) + windVec;
    float3 tangentFlow = rawFlow - wn * dot(rawFlow, wn);
    float curve = pow(h, _FurCurvature);
    worldPos += tangentFlow * (_FurLength * 1.55) * curve * shellMask;

    o.worldPos = worldPos;
    o.worldNormal = normalize(wn + tangentFlow * (0.24 * curve));
    o.pos = UnityWorldToClipPos(float4(worldPos, 1.0));

    v.vertex = mul(unity_WorldToObject, float4(worldPos, 1.0));
    TRANSFER_SHADOW(o);
    UNITY_TRANSFER_FOG(o, o.pos);
    return o;
}

fixed4 frag_real_fur(v2f_rfur i) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);

    fixed4 texCol = tex2D(_MainTex, i.uv);
    float rawMask = ComputeRealFurMask(texCol.rgb, i.restPosWeight.w);
    float shellMask = smoothstep(0.32, 0.62, rawMask);
    if (shellMask <= 0.04)
    {
        discard;
    }

    float h = REAL_FUR_LAYER;
    fixed4 furPat = SampleRealFurTriplanar(i.restPosWeight.xyz, i.restNormal);

    // Stronger wild clump length variation (breaks up uniform "trimmed carpet" look into shaggy wolf locks!)
    float clumpLenBoost = lerp(0.56, 1.32, furPat.g);
    float hairHeight = saturate(furPat.r * _FurThickness * clumpLenBoost);
    float effectiveH = h / max(0.38, shellMask);
    float coverage = saturate((hairHeight - effectiveH) * 6.0 + 0.5);
    clip(coverage - 0.18);

    float3 worldNormal = normalize(i.worldNormal);
    float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
    float shadowAtten = SHADOW_ATTENUATION(i);

    fixed3 rgb = ComputeMatteRealisticFurLighting(
        texCol.rgb,
        i.worldPos,
        worldNormal,
        viewDir,
        i.uv,
        i.restPosWeight.xyz,
        h,
        furPat.g,
        furPat.b,
        shadowAtten);

    fixed4 col = fixed4(rgb, coverage);
    UNITY_APPLY_FOG(i.fogCoord, col);
    return col;
}

#endif

#endif
