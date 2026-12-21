Shader "WolfPack/WolfAnisoCoat"
{
    Properties
    {
        [Header(Base Coat and Directional Fur Normal Map)]
        _MainTex ("Albedo (Wolf_Alb)", 2D) = "white" {}
        _FurNormalTex ("Directional Fur Normal + AO (RGBA Mipmapped)", 2D) = "bump" {}
        _FurTint ("Coat Tint (Per-Instance)", Color) = (1, 1, 1, 1)
        _ShadowTint ("Winter Shadow Tint", Color) = (0.42, 0.54, 0.72, 1)

        [Header(Anisotropic Coat Relief and Kajiya Kay Sheen)]
        _CoatTexScale ("Coat Lock Scale (Tiles per Meter)", Range(1.5, 10.0)) = 3.4
        _CoatNormalStrength ("Fur Normal Relief Strength", Range(0.0, 2.0)) = 1.15
        _CoatAoStrength ("Fur Lock Micro AO", Range(0.0, 0.8)) = 0.36
        _AnisoShift ("Kajiya Kay Tangent Shift", Range(-0.5, 0.5)) = 0.14
        _AnisoPower ("Silky Sheen Tightness", Range(6.0, 48.0)) = 18.0
        _AnisoStrength ("Silky Anisotropic Sheen", Range(0.0, 0.8)) = 0.24
        _RimColor ("Matte Rim Color", Color) = (0.84, 0.92, 1.0, 1)
        _RimPower ("Rim Power", Range(1.5, 6.0)) = 3.4
        _RimIntensity ("Matte Rim Intensity", Range(0.0, 1.0)) = 0.28

        [Header(Winter Frost and Randomized Aging Blood)]
        _FrostAmount ("Frost Amount (Per-Instance)", Range(0.0, 1.0)) = 0.24
        _FrostColor ("Snow Frost Color", Color) = (0.93, 0.96, 1.0, 1)
        _FrostNormalMin ("Frost Up-Normal Min", Range(0.15, 0.88)) = 0.54
        _BloodAmount ("Blood Amount (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _BloodFreshness ("Blood Freshness (Per-Instance)", Range(0.0, 1.0)) = 1.0
        _BloodColor ("Fresh Blood Color", Color) = (0.50, 0.022, 0.028, 1)
        _BloodDriedColor ("Dried Blood Color", Color) = (0.20, 0.030, 0.028, 1)
        _AlphaGlow ("Alpha Aura Glow (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _AlphaGlowColor ("Alpha Aura Color", Color) = (1.0, 0.82, 0.32, 1)
        _HitFlash ("Hit Flash (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _DarkStress ("Dark Stress (Per-Instance)", Range(0.0, 1.0)) = 0.0

        [HideInInspector] _BloodSeed ("Per-Wolf Blood Seed", Vector) = (0, 0, 1, 0)
        [HideInInspector] _WolfBackDir ("Wolf World Back Direction", Vector) = (0, 0, -1, 0)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 240

        // Single ForwardBase pass (1 Draw Call!) — Total War / modern RTS directional normal-mapped wolf coat
        Pass
        {
            Name "AnisoCoatForward"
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
            sampler2D _FurNormalTex;

            fixed4 _ShadowTint;
            fixed4 _RimColor;
            fixed4 _FrostColor;
            fixed4 _BloodColor;
            fixed4 _BloodDriedColor;
            fixed4 _AlphaGlowColor;

            float _CoatTexScale;
            float _CoatNormalStrength;
            float _CoatAoStrength;
            float _AnisoShift;
            float _AnisoPower;
            float _AnisoStrength;
            float _RimPower;
            float _RimIntensity;
            float _FrostNormalMin;

            UNITY_INSTANCING_BUFFER_START(WolfAnisoProps)
                UNITY_DEFINE_INSTANCED_PROP(fixed4, _FurTint)
                UNITY_DEFINE_INSTANCED_PROP(float, _FrostAmount)
                UNITY_DEFINE_INSTANCED_PROP(float, _BloodAmount)
                UNITY_DEFINE_INSTANCED_PROP(float, _BloodFreshness)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BloodSeed)
                UNITY_DEFINE_INSTANCED_PROP(float, _AlphaGlow)
                UNITY_DEFINE_INSTANCED_PROP(float, _HitFlash)
                UNITY_DEFINE_INSTANCED_PROP(float, _DarkStress)
                UNITY_DEFINE_INSTANCED_PROP(float4, _WolfBackDir)
            UNITY_INSTANCING_BUFFER_END(WolfAnisoProps)

            inline float AnisoHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            inline float AnisoNoise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(AnisoHash21(i), AnisoHash21(i + float2(1, 0)), u.x),
                    lerp(AnisoHash21(i + float2(0, 1)), AnisoHash21(i + float2(1, 1)), u.x),
                    u.y);
            }

            inline float AnisoFbm2D(float2 p)
            {
                static const float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                float s = 0.55 * AnisoNoise2D(p);
                p = mul(rot, p) * 2.05 + float2(13.7, 29.1);
                s += 0.28 * AnisoNoise2D(p);
                p = mul(rot, p) * 2.05 + float2(7.3, 19.4);
                s += 0.17 * AnisoNoise2D(p);
                return s;
            }

            // Hardware-mipmapped triplanar sampling of directional fur normal map (RGB=packed normal, A=lock height/AO)
            inline float4 SampleTriplanarFurNormal(float3 restPos, float3 restNormal)
            {
                float3 nAbs = abs(normalize(restNormal));
                float3 blend = pow(nAbs, 4.0);
                blend /= max(0.0001, blend.x + blend.y + blend.z);

                float s = _CoatTexScale;
                float legBlend = 1.0 - smoothstep(0.26, 0.54, restPos.y);
                // Align texture V axis with combed coat flow (along Z on body/tail, along Y on legs!)
                float2 uvX = float2(restPos.y, restPos.z) * s;
                float2 uvXLeg = float2(restPos.z, restPos.y) * s;
                float2 uvY = float2(restPos.x, restPos.z) * s;
                float2 uvZ = float2(restPos.x, restPos.y) * s;

                float4 sx = lerp(tex2D(_FurNormalTex, uvX), tex2D(_FurNormalTex, uvXLeg), legBlend);
                float4 sy = tex2D(_FurNormalTex, uvY);
                float4 sz = tex2D(_FurNormalTex, uvZ);
                return sx * blend.x + sy * blend.y + sz * blend.z;
            }

            inline float ComputeKajiyaKay(float3 T, float3 H, float power)
            {
                float dotTH = dot(T, H);
                float sinTH = sqrt(max(0.0, 1.0 - dotTH * dotTH));
                float dirAtten = smoothstep(-1.0, 0.0, dotTH);
                return dirAtten * pow(sinTH, power);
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
                float3 flowTangent : TEXCOORD5;
                SHADOW_COORDS(6)
                UNITY_FOG_COORDS(7)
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
                float3 wn = normalize(UnityObjectToWorldNormal(v.normal));
                o.worldNormal = wn;
                o.restPosWeight = v.restPosWeight;
                o.restNormal = v.restNormal;

                float4 backDirProp = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _WolfBackDir);
                float3 backDir = dot(backDirProp.xyz, backDirProp.xyz) > 0.01 ? normalize(backDirProp.xyz) : float3(0.0, 0.0, -1.0);
                float3 rawFlow = backDir * 0.85 + float3(0.0, -0.35, 0.0);
                float3 tf = rawFlow - wn * dot(rawFlow, wn);
                float lenSq = dot(tf, tf);
                o.flowTangent = lenSq > 1e-4 ? tf * rsqrt(lenSq) : float3(0.0, -1.0, 0.0);

                TRANSFER_SHADOW(o);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);

                fixed4 furTint = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _FurTint);
                float frostAmount = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _FrostAmount);
                float bloodAmount = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _BloodAmount);
                float bloodFreshness = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _BloodFreshness);
                float4 bloodSeed = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _BloodSeed);
                float alphaGlow = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _AlphaGlow);
                float hitFlash = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _HitFlash);
                float darkStress = UNITY_ACCESS_INSTANCED_PROP(WolfAnisoProps, _DarkStress);

                fixed3 baseTex = tex2D(_MainTex, i.uv).rgb;
                float3 restPos = i.restPosWeight.xyz;
                float linearLuma = dot(baseTex, fixed3(0.299, 0.587, 0.114));
                float coatMask = smoothstep(0.042, 0.095, linearLuma) * (1.0 - smoothstep(0.10, 0.24, baseTex.r - max(baseTex.g, baseTex.b)));
                float furArea = saturate(coatMask * lerp(0.35, 1.0, saturate(i.restPosWeight.w)));

                float3 worldNormal = normalize(i.worldNormal);
                float3 flowTangent = normalize(i.flowTangent);
                float3 worldBitangent = normalize(cross(worldNormal, flowTangent));
                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                float shadowAtten = SHADOW_ATTENUATION(i);

                // 1. Sample directional fur Normal Map + Lock AO in 1-meter restPos
                float4 furMap = SampleTriplanarFurNormal(restPos, i.restNormal);
                float2 packedSlope = (furMap.rg * 2.0 - 1.0) * (_CoatNormalStrength * furArea);
                float lockHeight = lerp(0.75, furMap.a, furArea);

                // Perturb world normal cleanly along coat tangent frame (zero 2x2 quad artifacts!)
                float3 coatNormal = normalize(worldNormal + worldBitangent * packedSlope.x + flowTangent * packedSlope.y);

                fixed3 albedo = baseTex * furTint.rgb;
                // Subtle grounded anatomical vertical gradient + lock tonal contrast
                albedo *= lerp(0.88, 1.04, smoothstep(0.04, 0.85, restPos.y));
                albedo *= lerp(1.0 - _CoatAoStrength * 0.45, 1.0 + _CoatAoStrength * 0.20, lockHeight);

                if (darkStress > 0.001)
                {
                    float lumaS = dot(albedo, fixed3(0.299, 0.587, 0.114));
                    albedo = lerp(albedo, lerp(albedo, fixed3(lumaS * 0.62, lumaS * 0.50, lumaS * 0.56), 0.72), darkStress);
                }

                // 2. Randomized gradual blood splatters (0..100% + fresh -> dried aging!)
                float bloodMask = 0.0;
                if (bloodAmount > 0.001)
                {
                    float c = abs(bloodSeed.z) + abs(bloodSeed.w) > 0.01 ? bloodSeed.z : 1.0;
                    float s = abs(bloodSeed.z) + abs(bloodSeed.w) > 0.01 ? bloodSeed.w : 0.0;
                    float2 centered = i.uv - 0.5;
                    float2 rotUv = float2(centered.x * c - centered.y * s, centered.x * s + centered.y * c) + 0.5 + bloodSeed.xy;

                    float pattern = AnisoFbm2D(rotUv * 5.6 + float2(11.4, 4.2)) * 0.68 + AnisoNoise2D(rotUv * 15.0 + float2(3.7, 19.1)) * 0.32;
                    float snoutBias = smoothstep(0.05, 0.95, restPos.z) * 0.08;
                    float pawBias = (1.0 - smoothstep(0.04, 0.50, restPos.y)) * 0.07;

                    float threshold = lerp(0.86, 0.02, pow(saturate(bloodAmount), 0.90)) - (snoutBias + pawBias) * (1.0 - bloodAmount * 0.65);
                    bloodMask = smoothstep(threshold, threshold + 0.08, pattern);
                    float bloodCore = smoothstep(threshold + 0.07, threshold + 0.24, pattern) * bloodMask;

                    fixed3 freshCol = lerp(_BloodColor.rgb, _BloodDriedColor.rgb * 0.85, bloodCore);
                    fixed3 driedCol = lerp(_BloodDriedColor.rgb * 1.15, _BloodDriedColor.rgb * 0.62, bloodCore);
                    fixed3 bloodCol = lerp(driedCol, freshCol, saturate(bloodFreshness));
                    albedo = lerp(albedo, bloodCol, bloodMask * 0.90 * saturate(bloodAmount * 3.5));
                }

                // 3. Winter frost clinging to upward-facing hair lock ridges
                if (frostAmount > 0.001)
                {
                    float snowNoise = AnisoFbm2D(i.uv * 6.5 + float2(2.3, 8.1));
                    float upVal = coatNormal.y + (lockHeight - 0.5) * 0.16 + (snowNoise - 0.5) * 0.22 + (frostAmount - 0.5) * 0.36;
                    float frostMask = smoothstep(_FrostNormalMin, _FrostNormalMin + 0.20, upVal) * saturate(frostAmount * 1.5);
                    frostMask *= (1.0 - bloodMask * 0.80);
                    albedo = lerp(albedo, _FrostColor.rgb, frostMask * 0.80);
                }

                // 4. Matte Half-Lambert directional lighting + cool winter ambient
                float ndotl = saturate(dot(coatNormal, lightDir));
                float halfLambert = ndotl * 0.5 + 0.5;
                float softDiffuse = lerp(halfLambert * halfLambert, halfLambert, 0.42);
                float directTerm = softDiffuse * lerp(0.40, 1.0, shadowAtten);

                fixed3 ambient = ShadeSH9(half4(coatNormal, 1.0));
                fixed3 shadowCol = lerp(_ShadowTint.rgb, ambient * 1.15, 0.55);
                fixed3 litRgb = albedo * (_LightColor0.rgb * (directTerm * 1.08) + shadowCol * 0.52);

                // 5. Subtle Marschner / Kajiya-Kay silky anisotropic coat sheen (shifted by strand height -> non-plastic!)
                float3 halfVec = normalize(lightDir + viewDir);
                float shift = _AnisoShift + (lockHeight - 0.5) * 0.28;
                float3 shiftedT = normalize(flowTangent + coatNormal * shift);
                float anisoLobe = ComputeKajiyaKay(shiftedT, halfVec, _AnisoPower) * saturate(ndotl * 0.75 + 0.25) * shadowAtten;
                float coatAniso = anisoLobe * _AnisoStrength * furArea * (1.0 - bloodMask * 0.80);
                litRgb += _LightColor0.rgb * lerp(albedo, fixed3(0.95, 0.98, 1.0), 0.38) * coatAniso;

                // 6. Delicate matte rim + Alpha Glow
                float ndotV = saturate(dot(coatNormal, viewDir));
                float rimFresnel = pow(1.0 - ndotV, _RimPower);
                float sunGate = lerp(0.28, 1.0, saturate(dot(worldNormal, lightDir) * 0.5 + 0.5)) * lerp(0.42, 1.0, shadowAtten);
                fixed3 rimTint = lerp(_RimColor.rgb, _AlphaGlowColor.rgb, alphaGlow * 0.85);
                litRgb += rimTint * rimFresnel * sunGate * _RimIntensity * (1.0 + alphaGlow * 1.0) * (1.0 - bloodMask * 0.65);

                if (darkStress > 0.001)
                {
                    litRgb += fixed3(0.50, 0.04, 0.07) * pow(1.0 - ndotV, 2.5) * darkStress * 0.55;
                }

                litRgb = lerp(litRgb, fixed3(1.0, 0.92, 0.88) * 1.25, saturate(hitFlash));

                fixed4 col = fixed4(litRgb, 1.0);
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
