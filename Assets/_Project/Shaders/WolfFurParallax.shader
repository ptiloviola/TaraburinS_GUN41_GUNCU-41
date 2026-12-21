Shader "WolfPack/WolfFurParallax"
{
    Properties
    {
        [Header(Base Coat)]
        _MainTex ("Albedo (Wolf_Alb)", 2D) = "white" {}
        _FurTint ("Coat Tint (Per-Instance)", Color) = (1, 1, 1, 1)
        _ShadowTint ("Winter Shadow Tint", Color) = (0.66, 0.75, 0.88, 1)

        [Header(Parallax Plush and Silhouette)]
        _FurLength ("Fur Depth (Meters)", Range(0.0, 0.085)) = 0.032
        _FurDensity ("Fur Strand Density", Range(100.0, 520.0)) = 290.0
        _FurClumpScale ("Tuft Clump Scale", Range(4.0, 36.0)) = 15.0
        _FurClumpStrength ("Tuft Clump Strength", Range(0.0, 1.0)) = 0.40
        _FurTaper ("Hair Tip Taper", Range(0.35, 2.2)) = 0.90
        _FurSoftness ("Tip Feather Softness", Range(0.05, 0.45)) = 0.20
        _FurAO ("Parallax Deep AO", Range(0.0, 0.85)) = 0.44
        _FurTipBrighten ("Tip Plush Brighten", Range(0.0, 0.45)) = 0.16
        _FurStrandContrast ("Hair Multi-Tone Contrast", Range(0.0, 1.0)) = 0.48
        _FurComb ("Backward Comb Flow", Range(0.0, 1.5)) = 0.85
        _FurGravity ("Gravity Droop", Range(0.0, 1.2)) = 0.30
        _FurWindStrength ("Wind Sway Strength", Range(0.0, 0.4)) = 0.04
        _FurWindSpeed ("Wind Sway Speed", Range(0.0, 8.0)) = 2.4

        [Header(Anisotropic Kajiya Kay Lighting)]
        _LightWrap ("Fur Light Wrap", Range(0.0, 1.0)) = 0.44
        _AnisoStrength ("Kajiya Kay Silky Sheen", Range(0.0, 1.2)) = 0.68
        _RimColor ("Rim Light Color", Color) = (0.85, 0.93, 1.0, 1)
        _RimPower ("Rim Power", Range(1.0, 6.0)) = 3.0
        _RimIntensity ("Rim Intensity", Range(0.0, 1.5)) = 0.46

        [Header(Winter Frost and Snow)]
        _FrostAmount ("Frost Amount (Per-Instance)", Range(0.0, 1.0)) = 0.28
        _FrostColor ("Frost Color", Color) = (0.91, 0.95, 1.0, 1)
        _FrostNormalMin ("Frost Up-Normal Min", Range(0.0, 0.85)) = 0.42
        _FrostScale ("Frost Noise Scale", Range(4.0, 36.0)) = 14.0
        _FrostSparkle ("Frost Sparkle", Range(0.0, 1.0)) = 0.24

        [Header(Dynamic Blood)]
        _BloodAmount ("Blood Amount (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _BloodColor ("Fresh Blood Color", Color) = (0.58, 0.04, 0.04, 1)
        _BloodDarkColor ("Coagulated Blood Color", Color) = (0.24, 0.015, 0.02, 1)
        _BloodScale ("Blood Splatter Scale", Range(3.0, 28.0)) = 9.5
        _BloodSmoothness ("Wet Blood Sheen", Range(0.0, 1.0)) = 0.72

        [HideInInspector] _WolfBackDir ("Wolf World Back Direction", Vector) = (0, 0, -1, 0)
        [HideInInspector] _FurDetailStrength ("Detail Strength", Range(0.0, 1.0)) = 0.70
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 280

        // Pass 0: 6-step Parallax Deep Fur Raymarching in Rest-Pose 3D + Kajiya-Kay Anisotropic Sheen (1 Draw Call!)
        Pass
        {
            Name "ParallaxDeepFur"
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

            #include "WolfFurCommon.cginc"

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

                float4 backDirProp = UNITY_ACCESS_INSTANCED_PROP(WolfFurProps, _WolfBackDir);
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
                fixed4 texCol = tex2D(_MainTex, i.uv);
                float furMask = ComputeFurMask(texCol.rgb, i.restPosWeight.w);

                float3 worldNormal = normalize(i.worldNormal);
                float3 flowTangent = normalize(i.flowTangent);
                float3 worldBitangent = normalize(cross(worldNormal, flowTangent));
                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));

                // Map inward view ray (-viewDir) from animated world tangent frame into rest-pose 3D frame
                // so parallax depth tracks animated skeleton bends with ZERO swimming!
                float3 restN = dot(i.restNormal, i.restNormal) > 0.01 ? normalize(i.restNormal) : float3(0.0, 1.0, 0.0);
                float3 restFlowRaw = float3(0.0, -0.35, -0.85);
                float3 restT = restFlowRaw - restN * dot(restFlowRaw, restN);
                float rLenSq = dot(restT, restT);
                restT = rLenSq > 1e-4 ? restT * rsqrt(rLenSq) : float3(0.0, 0.0, -1.0);
                float3 restB = normalize(cross(restN, restT));

                float3 inView = -viewDir;
                float vT = dot(inView, flowTangent);
                float vB = dot(inView, worldBitangent);
                float vN = min(-0.25, dot(inView, worldNormal));
                float3 rayRest = restT * vT + restB * vB + restN * vN;
                // Normalize ray step per unit depth along normal (clamped to prevent extreme grazing distortion)
                float3 parallaxStepVec = rayRest / max(0.45, -vN);

                float accumAlpha = 0.0;
                float accumHeight = 0.0;
                float accumTuft = 0.0;
                float accumGuard = 0.0;
                float depthMeters = _FurLength * 0.95 * saturate(furMask);

                // 6-layer volumetric parallax raymarch inside 1 fragment pass!
                const int STEPS = 6;
                for (int s = 0; s < STEPS; s++)
                {
                    float h = 1.0 - ((float)s / (float)STEPS);
                    float depthOffset = (1.0 - h) * depthMeters;
                    // Also add slight combed backward tilt along restT with height h
                    float3 sampleRestPos = i.restPosWeight.xyz + parallaxStepVec * depthOffset - restT * (depthOffset * _FurComb * 0.55);

                    float tuftShade = 0.5;
                    float guardTone = 0.5;
                    float strand = Sample3DFurStrands(sampleRestPos, tuftShade, guardTone);

                    float threshold = pow(h, _FurTaper) * 0.92;
                    float layerAlpha = smoothstep(threshold - 0.16, threshold + 0.16, strand) * lerp(0.55, 0.34, h);
                    float weight = (1.0 - accumAlpha) * layerAlpha;

                    accumHeight += weight * h;
                    accumTuft += weight * tuftShade;
                    accumGuard += weight * guardTone;
                    accumAlpha += weight;
                }

                // Remaining transmittance hits the solid undercoat skin at h = 0.15
                float rem = saturate(1.0 - accumAlpha);
                float finalH = lerp(0.90, accumHeight + rem * 0.18, saturate(furMask));
                float finalTuft = lerp(0.5, accumTuft + rem * 0.45, saturate(furMask));
                float finalGuard = lerp(0.5, accumGuard + rem * 0.42, saturate(furMask));

                // Smooth non-normalized subtle normal tilt along combed fur flow (ZERO 2x2 pixel ddx/ddy static!)
                worldNormal = normalize(worldNormal + flowTangent * ((finalGuard - 0.5) * 0.24 * saturate(furMask)));

                float shadowAtten = SHADOW_ATTENUATION(i);
                fixed3 rgb = ComputeWolfFurLighting3D(
                    texCol.rgb,
                    i.worldPos,
                    worldNormal,
                    flowTangent,
                    viewDir,
                    i.restPosWeight.xyz,
                    finalH,
                    finalTuft,
                    finalGuard,
                    shadowAtten,
                    0.0);

                fixed4 col = fixed4(rgb, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        // Passes 1..3: Just 3 light outer silhouette shells (4x cheaper than 16 shells!)
        Pass { Name "ParallaxShell1" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.34
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "ParallaxShell2" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.67
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "ParallaxShell3" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 1.00
            #include "WolfFurShellPass.cginc"
            ENDCG }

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

    FallBack "WolfPack/WolfFurStylized"
}
