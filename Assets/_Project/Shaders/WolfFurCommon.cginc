#ifndef WOLFPACK_FUR_COMMON_INCLUDED
#define WOLFPACK_FUR_COMMON_INCLUDED

#include "UnityCG.cginc"
#include "Lighting.cginc"
#include "AutoLight.cginc"

sampler2D _MainTex;
float4 _MainTex_ST;

fixed4 _ShadowTint;
fixed4 _RimColor;
fixed4 _FrostColor;
fixed4 _BloodColor;
fixed4 _BloodDarkColor;

float _FurLength;
float _FurDensity;
float _FurClumpScale;
float _FurClumpStrength;
float _FurTaper;
float _FurSoftness;
float _FurAO;
float _FurComb;
float _FurGravity;
float _FurWindStrength;
float _FurWindSpeed;
float _FurTipBrighten;
float _FurStrandContrast;
float _FurDetailStrength;
float _AnisoStrength;

float _LightWrap;
float _RimPower;
float _RimIntensity;
float _FrostNormalMin;
float _FrostScale;
float _FrostSparkle;
float _BloodScale;
float _BloodSmoothness;

UNITY_INSTANCING_BUFFER_START(WolfFurProps)
    UNITY_DEFINE_INSTANCED_PROP(fixed4, _FurTint)
    UNITY_DEFINE_INSTANCED_PROP(float, _FrostAmount)
    UNITY_DEFINE_INSTANCED_PROP(float, _BloodAmount)
    UNITY_DEFINE_INSTANCED_PROP(float4, _WolfBackDir)
UNITY_INSTANCING_BUFFER_END(WolfFurProps)

// =========================================================================
// Fast non-periodic 3D hashes & procedural mip-filtered noises (ZERO static!)
// =========================================================================

inline float WolfHash31(float3 p3)
{
    p3 = frac(p3 * 0.1031);
    p3 += dot(p3, p3.zyx + 31.32);
    return frac((p3.x + p3.y) * p3.z);
}

inline float3 WolfHash33(float3 p3)
{
    p3 = frac(p3 * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yxz + 33.33);
    return frac((p3.xxy + p3.yxx) * p3.zyx);
}

inline float WolfValueNoise3D(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    float3 u = f * f * (3.0 - 2.0 * f);

    float n000 = WolfHash31(i + float3(0, 0, 0));
    float n100 = WolfHash31(i + float3(1, 0, 0));
    float n010 = WolfHash31(i + float3(0, 1, 0));
    float n110 = WolfHash31(i + float3(1, 1, 0));
    float n001 = WolfHash31(i + float3(0, 0, 1));
    float n101 = WolfHash31(i + float3(1, 0, 1));
    float n011 = WolfHash31(i + float3(0, 1, 1));
    float n111 = WolfHash31(i + float3(1, 1, 1));

    float nx00 = lerp(n000, n100, u.x);
    float nx10 = lerp(n010, n110, u.x);
    float nx01 = lerp(n001, n101, u.x);
    float nx11 = lerp(n011, n111, u.x);

    float nxy0 = lerp(nx00, nx10, u.y);
    float nxy1 = lerp(nx01, nx11, u.y);
    return lerp(nxy0, nxy1, u.z);
}

// Procedural mipmapping: fades out noise smoothly before it exceeds 1 cell/pixel (eliminates TV static at distance!)
inline float WolfFilteredNoise3D(float3 p)
{
    float footprint = length(fwidth(p));
    float aa = 1.0 - smoothstep(0.28, 0.92, footprint);
    return lerp(0.5, WolfValueNoise3D(p), aa);
}

inline float WolfFbm3D(float3 p)
{
    float sum = 0.0;
    sum += 0.56 * WolfFilteredNoise3D(p);
    sum += 0.29 * WolfFilteredNoise3D(p * 2.07 + float3(13.1, 7.4, 21.8));
    sum += 0.15 * WolfFilteredNoise3D(p * 4.19 + float3(5.7, 19.2, 11.3));
    return sum;
}

// =========================================================================
// Anatomical + Albedo fur mask (zero fur on eyes, dark nose, paw pads & mouth)
// =========================================================================

inline float ComputeFurMask(fixed3 albedo, float anatomicalWeight)
{
    float linearLuma = dot(albedo, fixed3(0.299, 0.587, 0.114));
    float nonDark = smoothstep(0.042, 0.095, linearLuma);
    float pinkness = albedo.r - max(albedo.g, albedo.b);
    float nonMouth = 1.0 - smoothstep(0.10, 0.24, pinkness);
    return saturate(nonDark * nonMouth) * anatomicalWeight;
}

// Flow-aligned 3D metric coordinates: nose->tail on body/neck/tail, downward on lower legs
inline float3 ComputeFlowCoords3D(float3 restPos, float scaleMetersInv)
{
    float legBlend = 1.0 - smoothstep(0.32, 0.62, restPos.y);
    float3 stretch = lerp(float3(1.0, 0.92, 0.24), float3(1.0, 0.30, 0.92), legBlend);
    return restPos * (scaleMetersInv * stretch);
}

// =========================================================================
// 1. Anti-aliased 3D volumetric hair strands (for Shells & Parallax)
// =========================================================================

inline float Sample3DFurStrands(float3 restPos, out float tuftShade, out float guardTone)
{
    // Calibrated in physical meters: ~20..90 sleek hair fibers per meter
    float freq = _FurDensity * 0.17;

    // Macro organic tuft flow warp (always stays smooth even at RTS distances!)
    float3 clumpCoord = ComputeFlowCoords3D(restPos, _FurClumpScale * 0.42);
    float clumpNoise = WolfFbm3D(clumpCoord);
    float3 warp = (float3(
        WolfFilteredNoise3D(clumpCoord + float3(4.1, 1.7, 9.2)),
        WolfFilteredNoise3D(clumpCoord + float3(8.3, 6.4, 2.5)),
        WolfFilteredNoise3D(clumpCoord + float3(2.9, 11.1, 5.8))
    ) - 0.5) * (0.040 * _FurClumpStrength);

    float3 warpedPos = restPos + warp;

    // Primary sleek combed fibers (anti-aliased via fwidth -> crisp up close, silky at 6-20m!)
    float3 fineCoord = ComputeFlowCoords3D(warpedPos, freq);
    float fineHair = WolfFilteredNoise3D(fineCoord);

    // Secondary finer undercoat fibers (only visible up close, cleanly filtered out at distance!)
    float3 microCoord = ComputeFlowCoords3D(warpedPos + float3(0.17, 0.09, 0.23), freq * 1.85);
    float microHair = WolfFilteredNoise3D(microCoord);

    // Broader guard-hair locks (always crisp at medium distances 3-12m!)
    float3 guardCoord = ComputeFlowCoords3D(warpedPos + float3(0.31, 0.14, 0.07), freq * 0.52);
    float guardHair = WolfFilteredNoise3D(guardCoord);

    float combined = fineHair * 0.46 + microHair * 0.24 + guardHair * 0.30;
    combined *= lerp(1.0, 0.72 + 0.52 * clumpNoise, _FurClumpStrength);

    tuftShade = clumpNoise;
    guardTone = saturate(guardHair * 0.62 + fineHair * 0.38);
    return saturate(combined * 1.16);
}

// =========================================================================
// 2. Stylized 3D Painterly Fur Locks with ANALYTIC Smooth Normal (ZERO ddx/ddy static!)
// =========================================================================

inline float2 Sample3DPainterlyTufts(
    float3 restPos,
    out float cellTone,
    out float fineLines,
    out float3 analyticTiltRest)
{
    // Bold, readable hand-painted fur brush locks (~4..14 locks per meter across body)
    float lockScale = max(3.5, _FurClumpScale * 0.46);
    float3 p = ComputeFlowCoords3D(restPos, lockScale);

    // Gentle organic S-curve flow along the wolf's body
    p.x += (WolfFilteredNoise3D(p * 0.45 + float3(3.1, 7.2, 1.4)) - 0.5) * 0.55;
    p.y += (WolfFilteredNoise3D(p * 0.45 + float3(9.4, 2.8, 5.1)) - 0.5) * 0.55;

    float3 n = floor(p);
    float3 f = frac(p);

    float f1 = 8.0;
    float f2 = 8.0;
    float3 bestVec = float3(0, 0, 0);
    float bestId = 0.5;

    for (int z = -1; z <= 1; z++)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                float3 g = float3((float)x, (float)y, (float)z);
                float3 rnd = WolfHash33(n + g);
                // Vector from cell center to sample point
                float3 toPoint = f - (g + rnd * 0.72);
                float d = dot(toPoint, toPoint);
                if (d < f1)
                {
                    f2 = f1;
                    f1 = d;
                    bestVec = toPoint;
                    bestId = rnd.x;
                }
                else if (d < f2)
                {
                    f2 = d;
                }
            }
        }
    }

    float d1 = sqrt(f1);
    float d2 = sqrt(f2);
    // Smooth rounded lock profile (ridge along center of each tuft, soft painted crease between locks)
    float border = smoothstep(0.0, 0.42, d2 - d1);
    float tipRamp = saturate(0.55 + bestVec.z * 0.55);
    float tuftHeight = saturate(border * (0.68 + 0.32 * tipRamp));

    // Analytic smooth dome tilt pointing outward from each lock's center (ZERO 2x2 pixel noise!)
    float tiltAtten = smoothstep(0.85, 0.15, d1);
    analyticTiltRest = bestVec * tiltAtten;

    // Soft filtered inner brush strokes inside each lock
    float3 strokeCoord = ComputeFlowCoords3D(restPos, _FurDensity * 0.095);
    fineLines = WolfFilteredNoise3D(strokeCoord);
    cellTone = bestId;

    return float2(tuftHeight, border);
}

// =========================================================================
// 3. Winter Frost & Anatomical Blood (3D Rest-Pose, anti-aliased)
// =========================================================================

inline float ComputeFrostMask3D(float3 worldNormal, float3 restPos, float layerH, float frostAmount)
{
    if (frostAmount <= 0.001)
    {
        return 0.0;
    }

    float upFactor = smoothstep(_FrostNormalMin, _FrostNormalMin + 0.34, worldNormal.y);
    float frostNoise = WolfFbm3D(restPos * (_FrostScale * 0.38) + float3(3.1, 7.4, 2.2));
    float tipBias = lerp(0.58, 1.24, layerH);
    float mask = smoothstep(0.34, 0.78, upFactor * (0.48 + 0.72 * frostNoise) * tipBias * frostAmount * 1.42);
    return saturate(mask);
}

inline float ComputeBloodMask3D(float3 restPos, float bloodAmount, out float bloodThickness)
{
    bloodThickness = 0.0;
    if (bloodAmount <= 0.001)
    {
        return 0.0;
    }

    float macroSplatter = WolfFbm3D(restPos * (_BloodScale * 0.45) + float3(11.4, 3.2, 7.8));
    float fineDroplets = WolfFilteredNoise3D(restPos * (_BloodScale * 1.45) + float3(4.7, 17.1, 2.3));
    float pattern = macroSplatter * 0.74 + fineDroplets * 0.26;

    float snoutChestBias = smoothstep(0.10, 0.72, restPos.z) * 0.42;
    float lowerPawBias = (1.0 - smoothstep(0.12, 0.55, restPos.y)) * 0.36;
    float regionBias = saturate(0.24 + snoutChestBias + lowerPawBias);

    float coverage = bloodAmount * 1.28 + regionBias * 0.42 - 0.58;
    float raw = pattern + coverage;
    float mask = smoothstep(0.46, 0.62, raw);
    bloodThickness = smoothstep(0.56, 0.84, raw) * mask;
    return mask;
}

// =========================================================================
// 4. Shared Winter Fur Lighting + Kajiya-Kay Anisotropic Hair Sheen
// =========================================================================

inline float ComputeKajiyaKaySpec(float3 tangent, float3 halfVec, float exponent)
{
    float dotTH = dot(tangent, halfVec);
    float sinTH = sqrt(max(0.0, 1.0 - dotTH * dotTH));
    float dirAtten = smoothstep(-1.0, 0.0, dotTH);
    return dirAtten * pow(sinTH, exponent);
}

inline fixed3 ComputeWolfFurLighting3D(
    fixed3 baseAlbedo,
    float3 worldPos,
    float3 worldNormal,
    float3 flowTangentWorld,
    float3 viewDir,
    float3 restPos,
    float layerH,
    float tuftShade,
    float guardTone,
    float shadowAtten,
    float toonStepBlend)
{
    fixed4 furTint = UNITY_ACCESS_INSTANCED_PROP(WolfFurProps, _FurTint);
    float frostAmount = UNITY_ACCESS_INSTANCED_PROP(WolfFurProps, _FrostAmount);
    float bloodAmount = UNITY_ACCESS_INSTANCED_PROP(WolfFurProps, _BloodAmount);

    fixed3 albedo = baseAlbedo * furTint.rgb;

    // 1. Rich multi-tonal natural hair variation
    float strandVar = lerp(1.0 - _FurStrandContrast * 0.30, 1.0 + _FurStrandContrast * 0.22, guardTone);
    float tuftVar = lerp(0.91, 1.07, tuftShade);
    albedo *= strandVar * tuftVar;

    // Soft silver-plush brightening toward outer tips
    albedo = lerp(albedo, albedo * (1.0 + _FurTipBrighten) + fixed3(0.025, 0.03, 0.04) * _FurTipBrighten, layerH * layerH);

    // 2. Dynamic blood splatters
    float bloodThickness = 0.0;
    float bloodMask = ComputeBloodMask3D(restPos, bloodAmount, bloodThickness);
    fixed3 bloodAlbedo = lerp(_BloodColor.rgb, _BloodDarkColor.rgb, bloodThickness);
    albedo = lerp(albedo, bloodAlbedo, bloodMask * 0.90);

    // 3. Winter frost / snow on upward-facing back & head fur
    float frostMask = ComputeFrostMask3D(worldNormal, restPos, layerH, frostAmount) * (1.0 - bloodMask * 0.65);
    albedo = lerp(albedo, _FrostColor.rgb, frostMask * 0.82);

    // 4. Root-to-tip ambient occlusion
    float furAo = lerp(1.0 - _FurAO, 1.0, pow(saturate(layerH), 0.70));

    // 5. Wrapped diffuse lighting (with optional soft painterly ramp)
    float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
    float rawNdotL = dot(worldNormal, lightDir);
    float wrappedDiffuse = saturate((rawNdotL + _LightWrap) / (1.0 + _LightWrap));

    if (toonStepBlend > 0.01)
    {
        float ramp = smoothstep(0.16, 0.38, wrappedDiffuse) * 0.52 + smoothstep(0.54, 0.80, wrappedDiffuse) * 0.48;
        wrappedDiffuse = lerp(wrappedDiffuse, ramp, toonStepBlend);
    }

    float directTerm = wrappedDiffuse * shadowAtten;

    fixed3 ambient = ShadeSH9(half4(worldNormal, 1.0));
    fixed3 litDiffuse = albedo * (_LightColor0.rgb * directTerm + ambient * lerp(_ShadowTint.rgb, fixed3(1.0, 1.0, 1.0), directTerm * 0.72));

    // 6. Kajiya-Kay Anisotropic Silky Hair Highlight + Velvet Sheen + Wet Blood Specular
    float3 halfVec = normalize(lightDir + viewDir);
    float ndotH = saturate(dot(worldNormal, halfVec));
    float ndotV = saturate(dot(worldNormal, viewDir));

    float3 shiftedT = normalize(flowTangentWorld + worldNormal * ((guardTone - 0.5) * 0.32 + 0.12));
    float kajiyaPrimary = ComputeKajiyaKaySpec(shiftedT, halfVec, 24.0) * 0.55;
    float kajiyaSecondary = ComputeKajiyaKaySpec(normalize(flowTangentWorld - worldNormal * 0.18), halfVec, 10.0) * 0.25;
    float aniso = (kajiyaPrimary + kajiyaSecondary) * saturate(rawNdotL * 0.7 + 0.3) * shadowAtten * _AnisoStrength * (1.0 - bloodMask * 0.75);
    fixed3 anisoColor = _LightColor0.rgb * lerp(albedo, fixed3(0.96, 0.98, 1.0), 0.55) * aniso;

    float velvetSheen = pow(1.0 - ndotV, 2.4) * (0.28 + 0.72 * wrappedDiffuse) * shadowAtten * (1.0 - bloodMask * 0.65);
    fixed3 sheenColor = _LightColor0.rgb * lerp(albedo, fixed3(0.95, 0.97, 1.0), 0.35) * velvetSheen * (0.12 + 0.14 * layerH);

    float bloodSpec = pow(ndotH, lerp(16.0, 64.0, _BloodSmoothness)) * bloodMask * shadowAtten * _BloodSmoothness;
    fixed3 bloodSpecColor = _LightColor0.rgb * fixed3(1.0, 0.85, 0.85) * bloodSpec * 0.65;

    float rimFresnel = pow(1.0 - ndotV, _RimPower);
    float rimLightGate = lerp(0.30, 1.0, saturate(rawNdotL * 0.5 + 0.5)) * lerp(0.45, 1.0, shadowAtten);
    fixed3 rim = _RimColor.rgb * rimFresnel * rimLightGate * _RimIntensity * lerp(0.65, 1.15, layerH);

    // Distance-filtered frost sparkle (only glints subtly up close, zero distant pixel static!)
    float sparkleFootprint = length(fwidth(restPos * 55.0));
    float sparkleAa = 1.0 - smoothstep(0.25, 0.75, sparkleFootprint);
    float sparkleGate = step(0.92, WolfHash31(floor(restPos * 55.0))) * frostMask * sparkleAa;
    float sparkle = pow(ndotH, 18.0) * sparkleGate * _FrostSparkle * shadowAtten;

    fixed3 finalRgb = (litDiffuse + anisoColor + sheenColor + rim + bloodSpecColor + sparkle) * furAo;
    return finalRgb;
}

#endif
