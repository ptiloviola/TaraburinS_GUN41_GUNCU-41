Shader "WolfPack/WolfStylizedArt"
{
    Properties
    {
        [Header(Base Coat and Fur Depth Texture)]
        _MainTex ("Albedo (Wolf_Alb)", 2D) = "white" {}
        _FurPatternTex ("Fur Strand Pattern (RGBA Mipmapped)", 2D) = "white" {}
        _FurTint ("Coat Tint (Per-Instance)", Color) = (1, 1, 1, 1)
        _LitTint ("Warm Sunlit Tint", Color) = (1.04, 1.01, 0.96, 1)
        _ShadowTint ("Deep Winter Shadow Color", Color) = (0.38, 0.50, 0.70, 1)
        _TerminatorTint ("Soft SSS Terminator Tint", Color) = (0.58, 0.72, 0.90, 1)

        [Header(Stylized Shading and Fur Depth)]
        _FurDepthStrength ("Stylized Fur Depth Strength", Range(0.0, 1.0)) = 0.52
        _FurTexScale ("Fur Pattern Scale (Tiles per Meter)", Range(1.5, 10.0)) = 4.2
        _RampThreshold ("Light Shadow Threshold", Range(-0.4, 0.6)) = 0.08
        _RampSoftness ("Light Shadow Softness", Range(0.02, 0.55)) = 0.24
        _TerminatorStrength ("SSS Band Strength", Range(0.0, 0.8)) = 0.26
        _BodyGradientStrength ("Anatomical Ground Gradient", Range(0.0, 0.5)) = 0.18
        _VelvetSheen ("Soft Matte Sheen", Range(0.0, 0.4)) = 0.06

        [Header(Crisp Rim and Silhouette Outline)]
        _RimColor ("Rim Light Color", Color) = (0.86, 0.95, 1.0, 1)
        _RimPower ("Rim Power", Range(1.2, 6.0)) = 3.2
        _RimThreshold ("Rim Crispness", Range(0.0, 0.8)) = 0.42
        _RimIntensity ("Rim Intensity", Range(0.0, 1.5)) = 0.34
        _OutlineWidth ("Stylized Outline Width", Range(0.0, 0.014)) = 0.0035
        _OutlineColor ("Stylized Outline Color", Color) = (0.14, 0.19, 0.28, 1)

        [Header(Clean Winter Snow Cap)]
        _FrostAmount ("Frost Amount (Per-Instance)", Range(0.0, 1.0)) = 0.24
        _FrostColor ("Snow Cap Color", Color) = (0.94, 0.97, 1.0, 1)
        _FrostNormalMin ("Snow Up-Normal Min", Range(0.15, 0.88)) = 0.54
        _FrostSoftness ("Snow Edge Softness", Range(0.02, 0.35)) = 0.14

        [Header(Gradual Blood Splatters and States)]
        _BloodAmount ("Blood Amount (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _BloodFreshness ("Blood Freshness (Per-Instance)", Range(0.0, 1.0)) = 1.0
        _BloodColor ("Fresh Blood Color", Color) = (0.50, 0.022, 0.028, 1)
        _BloodDriedColor ("Dried Blood Color", Color) = (0.20, 0.030, 0.028, 1)
        _AlphaGlow ("Alpha Aura Glow (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _AlphaGlowColor ("Alpha Aura Color", Color) = (1.0, 0.82, 0.32, 1)
        _HitFlash ("Hit Flash (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _DarkStress ("Dark Stress (Per-Instance)", Range(0.0, 1.0)) = 0.0

        [HideInInspector] _BloodSeed ("Per-Wolf Blood Seed", Vector) = (0, 0, 1, 0)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 220

        // Pass 0: Clean Art-Directed Stylized Wolf with Mipmapped Fur Depth (ZERO glitter/static, 1 Draw Call!)
        Pass
        {
            Name "StylizedArtBody"
            Tags { "LightMode"="ForwardBase" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _FurPatternTex;

            fixed4 _LitTint;
            fixed4 _ShadowTint;
            fixed4 _TerminatorTint;
            fixed4 _RimColor;
            fixed4 _FrostColor;
            fixed4 _BloodColor;
            fixed4 _BloodDriedColor;
            fixed4 _AlphaGlowColor;

            float _FurDepthStrength;
            float _FurTexScale;
            float _RampThreshold;
            float _RampSoftness;
            float _TerminatorStrength;
            float _BodyGradientStrength;
            float _VelvetSheen;
            float _RimPower;
            float _RimThreshold;
            float _RimIntensity;
            float _FrostNormalMin;
            float _FrostSoftness;

            UNITY_INSTANCING_BUFFER_START(WolfArtProps)
                UNITY_DEFINE_INSTANCED_PROP(fixed4, _FurTint)
                UNITY_DEFINE_INSTANCED_PROP(float, _FrostAmount)
                UNITY_DEFINE_INSTANCED_PROP(float, _BloodAmount)
                UNITY_DEFINE_INSTANCED_PROP(float, _BloodFreshness)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BloodSeed)
                UNITY_DEFINE_INSTANCED_PROP(float, _AlphaGlow)
                UNITY_DEFINE_INSTANCED_PROP(float, _HitFlash)
                UNITY_DEFINE_INSTANCED_PROP(float, _DarkStress)
            UNITY_INSTANCING_BUFFER_END(WolfArtProps)

            inline float ArtHash31(float3 p3)
            {
                p3 = frac(p3 * 0.1031);
                p3 += dot(p3, p3.zyx + 31.32);
                return frac((p3.x + p3.y) * p3.z);
            }

            inline float ArtSmoothNoise3D(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                float3 u = f * f * (3.0 - 2.0 * f);

                float n000 = ArtHash31(i + float3(0, 0, 0));
                float n100 = ArtHash31(i + float3(1, 0, 0));
                float n010 = ArtHash31(i + float3(0, 1, 0));
                float n110 = ArtHash31(i + float3(1, 1, 0));
                float n001 = ArtHash31(i + float3(0, 0, 1));
                float n101 = ArtHash31(i + float3(1, 0, 1));
                float n011 = ArtHash31(i + float3(0, 1, 1));
                float n111 = ArtHash31(i + float3(1, 1, 1));

                return lerp(
                    lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y),
                    lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y),
                    u.z);
            }

            // Hardware-mipmapped triplanar fur pattern sampling in true metric restPos (meters)
            inline fixed4 SampleArtTriplanarFur(float3 restPos, float3 restNormal)
            {
                float3 nAbs = abs(normalize(restNormal));
                float3 blend = pow(nAbs, 4.0);
                blend /= max(0.0001, blend.x + blend.y + blend.z);

                float s = _FurTexScale;
                float legBlend = 1.0 - smoothstep(0.30, 0.58, restPos.y);
                float2 uvX = float2(restPos.z * lerp(0.55, 1.0, legBlend), restPos.y * lerp(1.0, 0.58, legBlend)) * s;
                float2 uvY = float2(restPos.x, restPos.z * 0.58) * s;
                float2 uvZ = float2(restPos.x, restPos.y * lerp(1.0, 0.58, legBlend)) * s;

                return tex2D(_FurPatternTex, uvX) * blend.x
                     + tex2D(_FurPatternTex, uvY) * blend.y
                     + tex2D(_FurPatternTex, uvZ) * blend.z;
            }

            inline float ArtHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            inline float ArtNoise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(ArtHash21(i), ArtHash21(i + float2(1, 0)), u.x),
                    lerp(ArtHash21(i + float2(0, 1)), ArtHash21(i + float2(1, 1)), u.x),
                    u.y);
            }

            inline float ArtFbm2D(float2 p)
            {
                static const float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                float s = 0.55 * ArtNoise2D(p);
                p = mul(rot, p) * 2.05 + float2(13.7, 29.1);
                s += 0.28 * ArtNoise2D(p);
                p = mul(rot, p) * 2.05 + float2(7.3, 19.4);
                s += 0.17 * ArtNoise2D(p);
                return s;
            }

            // Per-wolf randomized gradual blood splatters (0% -> 100% full coverage!)
            inline float ComputePartialBloodMask(float2 uv, float3 restPos, float bloodAmount, float4 bloodSeed, out float bloodCore)
            {
                bloodCore = 0.0;
                if (bloodAmount <= 0.001)
                {
                    return 0.0;
                }

                float c = abs(bloodSeed.z) + abs(bloodSeed.w) > 0.01 ? bloodSeed.z : 1.0;
                float s = abs(bloodSeed.z) + abs(bloodSeed.w) > 0.01 ? bloodSeed.w : 0.0;
                float2 centered = uv - 0.5;
                float2 rotUv = float2(centered.x * c - centered.y * s, centered.x * s + centered.y * c) + 0.5 + bloodSeed.xy;

                float macroPatch = ArtFbm2D(rotUv * 5.6 + float2(11.4, 4.2));
                float midSplatter = ArtNoise2D(rotUv * 15.0 + float2(3.7, 19.1));
                float pattern = macroPatch * 0.68 + midSplatter * 0.32;

                float snoutBias = smoothstep(0.05, 0.95, restPos.z) * 0.08;
                float pawBias = (1.0 - smoothstep(0.04, 0.50, restPos.y)) * 0.07;

                float threshold = lerp(0.86, 0.02, pow(saturate(bloodAmount), 0.90)) - (snoutBias + pawBias) * (1.0 - bloodAmount * 0.65);
                float mask = smoothstep(threshold, threshold + 0.08, pattern);
                bloodCore = smoothstep(threshold + 0.07, threshold + 0.24, pattern) * mask;
                return mask;
            }

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 restPosWeight : TEXCOORD1;
                float3 restNormal : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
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

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = normalize(UnityObjectToWorldNormal(v.normal));
                o.restPosWeight = v.restPosWeight;
                o.restNormal = v.restNormal;
                TRANSFER_SHADOW(o);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);

                fixed4 furTint = UNITY_ACCESS_INSTANCED_PROP(WolfArtProps, _FurTint);
                float frostAmount = UNITY_ACCESS_INSTANCED_PROP(WolfArtProps, _FrostAmount);
                float bloodAmount = UNITY_ACCESS_INSTANCED_PROP(WolfArtProps, _BloodAmount);
                float bloodFreshness = UNITY_ACCESS_INSTANCED_PROP(WolfArtProps, _BloodFreshness);
                float4 bloodSeed = UNITY_ACCESS_INSTANCED_PROP(WolfArtProps, _BloodSeed);
                float alphaGlow = UNITY_ACCESS_INSTANCED_PROP(WolfArtProps, _AlphaGlow);
                float hitFlash = UNITY_ACCESS_INSTANCED_PROP(WolfArtProps, _HitFlash);
                float darkStress = UNITY_ACCESS_INSTANCED_PROP(WolfArtProps, _DarkStress);

                fixed3 baseTex = tex2D(_MainTex, i.uv).rgb;
                float3 restPos = i.restPosWeight.xyz;
                float anatWeight = saturate(i.restPosWeight.w);
                float3 worldNormal = normalize(i.worldNormal);
                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                float shadowAtten = SHADOW_ATTENUATION(i);

                // Mask out dark nose/paw pads & pink tongue from fur depth shading
                float linearLuma = dot(baseTex, fixed3(0.299, 0.587, 0.114));
                float coatMask = smoothstep(0.042, 0.095, linearLuma) * (1.0 - smoothstep(0.10, 0.24, baseTex.r - max(baseTex.g, baseTex.b)));
                float furArea = saturate(coatMask * lerp(0.35, 1.0, anatWeight));

                // 1. Clean coat albedo + subtle grounded anatomical vertical gradient
                fixed3 albedo = baseTex * furTint.rgb;
                float heightGrad = smoothstep(0.04, 0.92, restPos.y);
                albedo *= lerp(1.0 - _BodyGradientStrength, 1.0 + _BodyGradientStrength * 0.25, heightGrad);

                // 2. Stylized Fur Depth (mipmapped triplanar hair locks & layered root AO -> tactile coat WITHOUT noise!)
                float furRootAo = 1.0;
                float furCrest = 0.5;
                if (_FurDepthStrength > 0.005 && furArea > 0.02)
                {
                    fixed4 furPat = SampleArtTriplanarFur(restPos, i.restNormal);
                    // R = hair shaft depth, G = soft macro clump flow, B = per-strand rich tone
                    float lockDepth = saturate(furPat.r * 0.62 + furPat.g * 0.38);
                    float depthMix = _FurDepthStrength * furArea;

                    // Subtle layered shadow in the fur troughs + soft highlighted guard hairs on crests
                    furRootAo = lerp(1.0, lerp(0.76, 1.08, lockDepth), depthMix);
                    float toneShift = lerp(1.0, lerp(0.90, 1.09, furPat.b), depthMix * 0.85);
                    albedo *= toneShift;
                    furCrest = lockDepth;
                }

                // Subtle DarkStress mood shift
                if (darkStress > 0.001)
                {
                    float luma = dot(albedo, fixed3(0.299, 0.587, 0.114));
                    fixed3 stressed = lerp(albedo, fixed3(luma * 0.62, luma * 0.50, luma * 0.56), 0.72);
                    albedo = lerp(albedo, stressed, darkStress);
                }

                // 3. Randomized gradual organic blood splatters with Fresh -> Dried aging (0..100%)
                float bloodCore = 0.0;
                float bloodMask = ComputePartialBloodMask(i.uv, restPos, bloodAmount, bloodSeed, bloodCore);
                if (bloodMask > 0.001)
                {
                    fixed3 freshCol = lerp(_BloodColor.rgb, _BloodDriedColor.rgb * 0.85, bloodCore);
                    fixed3 driedCol = lerp(_BloodDriedColor.rgb * 1.15, _BloodDriedColor.rgb * 0.62, bloodCore);
                    fixed3 bloodCol = lerp(driedCol, freshCol, saturate(bloodFreshness));
                    float strandCling = lerp(0.84, 1.0, furCrest);
                    albedo = lerp(albedo, bloodCol * strandCling, bloodMask * 0.90 * saturate(bloodAmount * 3.5));
                }

                // 4. Clean winter snow caps on upward-facing back, shoulders & tail
                if (frostAmount > 0.001)
                {
                    float snowWave = ArtFbm2D(i.uv * 6.5 + float2(2.3, 8.1));
                    float furTipBonus = (furCrest - 0.5) * 0.10 * _FurDepthStrength;
                    float upVal = worldNormal.y + (snowWave - 0.5) * 0.22 + furTipBonus + (frostAmount - 0.5) * 0.38;
                    float frostMask = smoothstep(_FrostNormalMin, _FrostNormalMin + _FrostSoftness, upVal) * saturate(frostAmount * 1.55);
                    frostMask *= (1.0 - bloodMask * 0.82);
                    albedo = lerp(albedo, _FrostColor.rgb, frostMask * 0.80);
                }

                // 5. Warm-Cool Stylized Ramp Lighting (clean, deep, zero plastic/glitter!)
                float ndotL = dot(worldNormal, lightDir);
                // Slightly soften lighting terminator with fur lock depth so shadow border feels feathery, not geometric!
                float featheredNdotL = ndotL + (furCrest - 0.5) * 0.14 * _FurDepthStrength * furArea;
                float litRamp = smoothstep(_RampThreshold - _RampSoftness, _RampThreshold + _RampSoftness, featheredNdotL);
                float directFactor = litRamp * lerp(0.28, 1.0, shadowAtten);

                float terminatorBand = saturate(1.0 - abs(featheredNdotL - _RampThreshold) / max(0.08, _RampSoftness * 1.5)) * shadowAtten;

                fixed3 ambient = ShadeSH9(half4(worldNormal, 1.0));
                fixed3 coolShadowCol = lerp(_ShadowTint.rgb, ambient * 1.15, 0.45);
                fixed3 warmLitCol = _LightColor0.rgb * _LitTint.rgb + ambient * 0.36;
                fixed3 lightCol = lerp(coolShadowCol, warmLitCol, directFactor);
                lightCol += _TerminatorTint.rgb * _LightColor0.rgb * terminatorBand * _TerminatorStrength;

                fixed3 finalRgb = albedo * lightCol * furRootAo;

                // 6. Subtle matte velvet sheen ONLY (ZERO glossy plastic or blood specular!)
                float ndotV = saturate(dot(worldNormal, viewDir));
                float velvet = pow(1.0 - ndotV, 3.0) * (0.25 + 0.75 * directFactor) * _VelvetSheen * (1.0 - bloodMask * 0.85);
                finalRgb += _LightColor0.rgb * albedo * velvet;

                // 7. Crisp graphic Rim-Light + Alpha Aura
                float rawRim = pow(1.0 - ndotV, _RimPower);
                float crispRim = smoothstep(_RimThreshold, _RimThreshold + 0.34, rawRim);
                float sunRimGate = lerp(0.32, 1.0, saturate(ndotL * 0.5 + 0.5)) * lerp(0.45, 1.0, shadowAtten);
                fixed3 rimTint = lerp(_RimColor.rgb, _AlphaGlowColor.rgb, alphaGlow * 0.85);
                float rimBoost = _RimIntensity * (1.0 + alphaGlow * 0.95);
                finalRgb += rimTint * crispRim * sunRimGate * rimBoost * (1.0 - bloodMask * 0.45);

                if (darkStress > 0.001)
                {
                    finalRgb += fixed3(0.55, 0.05, 0.08) * rawRim * darkStress * 0.65;
                }

                // 8. Gameplay Hit Flash
                finalRgb = lerp(finalRgb, fixed3(1.0, 0.92, 0.88) * 1.25, saturate(hitFlash));

                fixed4 col = fixed4(finalRgb, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        // Pass 1: Optional subtle stylized inverted-hull silhouette outline (skipped when _OutlineWidth <= 0)
        Pass
        {
            Name "StylizedOutline"
            Tags { "LightMode"="ForwardBase" }
            Cull Front
            ZWrite On

            CGPROGRAM
            #pragma vertex vert_out
            #pragma fragment frag_out
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float _OutlineWidth;
            fixed4 _OutlineColor;

            struct appdata_out
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f_out
            {
                float4 pos : SV_POSITION;
                UNITY_FOG_COORDS(0)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            v2f_out vert_out(appdata_out v)
            {
                v2f_out o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                if (_OutlineWidth <= 0.0001)
                {
                    o.pos = float4(0, 0, 0, 0);
                    UNITY_TRANSFER_FOG(o, o.pos);
                    return o;
                }

                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 worldNormal = normalize(UnityObjectToWorldNormal(v.normal));
                float camDist = length(_WorldSpaceCameraPos - worldPos);
                float distScale = clamp(camDist * 0.22, 0.55, 2.2);
                worldPos += worldNormal * (_OutlineWidth * distScale);
                o.pos = UnityWorldToClipPos(float4(worldPos, 1.0));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag_out(v2f_out i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                if (_OutlineWidth <= 0.0001)
                {
                    discard;
                }
                fixed4 col = _OutlineColor;
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma vertex vert_shadow
            #pragma fragment frag_shadow
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct v2f_shadow
            {
                V2F_SHADOW_CASTER;
            };

            v2f_shadow vert_shadow(appdata_base v)
            {
                v2f_shadow o;
                UNITY_SETUP_INSTANCE_ID(v);
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o);
                return o;
            }

            float4 frag_shadow(v2f_shadow i) : SV_Target
            {
                SHADOW_CASTER_FRAGMENT(i);
            }
            ENDCG
        }
    }

    FallBack "Diffuse"
}
