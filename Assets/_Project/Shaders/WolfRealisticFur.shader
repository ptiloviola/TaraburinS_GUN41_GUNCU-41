Shader "WolfPack/WolfRealisticFur"
{
    Properties
    {
        [Header(Base Coat and Fur Strand Texture)]
        _MainTex ("Albedo (Wolf_Alb)", 2D) = "white" {}
        _FurPatternTex ("Fur Strand Pattern (RGBA Mipmapped)", 2D) = "white" {}
        _FurTint ("Coat Tint (Per-Instance)", Color) = (1, 1, 1, 1)
        _ShadowTint ("Winter Shadow Tint", Color) = (0.44, 0.54, 0.70, 1)

        [Header(Acerola 32 Shell Volumetric Fur)]
        _FurLength ("Fur Length (Meters)", Range(0.0, 0.085)) = 0.042
        _FurTexScale ("Hair Density (Tiles per Meter)", Range(1.5, 14.0)) = 5.0
        _FurThickness ("Strand Thickness", Range(0.45, 1.65)) = 1.08
        _FurAttenuation ("Root Depth AO Curve", Range(0.4, 3.0)) = 1.45
        _FurOcclusionBias ("Root Brightness Floor", Range(0.10, 0.65)) = 0.28
        _FurCurvature ("Gravity Bend Exponent", Range(1.0, 4.0)) = 2.6
        _FurComb ("Backward Comb Flow", Range(0.0, 1.5)) = 0.88
        _FurGravity ("Gravity Droop", Range(0.0, 1.2)) = 0.36
        _FurWindStrength ("Wind Sway Strength", Range(0.0, 0.35)) = 0.04
        _FurWindSpeed ("Wind Sway Speed", Range(0.0, 8.0)) = 2.4
        _FurStrandContrast ("Hair Multi-Tone Contrast", Range(0.0, 1.0)) = 0.46

        [Header(Silhouette Fins and Matte Rim)]
        _FinLength ("Silhouette Fin Length", Range(0.0, 0.09)) = 0.046
        _FinAlpha ("Silhouette Fin Opacity", Range(0.0, 1.0)) = 0.72
        _RimColor ("Matte Backlit Rim Color", Color) = (0.84, 0.92, 1.0, 1)
        _RimPower ("Rim Power", Range(1.5, 6.0)) = 3.6
        _RimIntensity ("Matte Rim Intensity", Range(0.0, 1.0)) = 0.24

        [Header(Winter Frost and Gradual Blood)]
        _FrostAmount ("Frost Amount (Per-Instance)", Range(0.0, 1.0)) = 0.22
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
        LOD 350

        // Pass 0: Deep dark matte undercoat skin (writes Z-buffer!)
        Pass
        {
            Name "RealFurBaseSkin"
            Tags { "LightMode"="ForwardBase" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert_base
            #pragma fragment frag_base
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "WolfRealisticFurPass.cginc"

            struct appdata_base_rfur
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 restPosWeight : TEXCOORD1;
                float3 restNormal : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f_base_rfur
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

            v2f_base_rfur vert_base(appdata_base_rfur v)
            {
                v2f_base_rfur o;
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

            fixed4 frag_base(v2f_base_rfur i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                fixed4 texCol = tex2D(_MainTex, i.uv);
                float furMask = ComputeRealFurMask(texCol.rgb, i.restPosWeight.w);
                fixed4 furPat = SampleRealFurTriplanar(i.restPosWeight.xyz, i.restNormal);

                // Clean paws/muzzle (rawMask < 0.35) stay bright velvety 1.0, while thick coat skin sits in rich Multiple-Scattering roots
                float shellArea = smoothstep(0.32, 0.62, furMask);
                float effectiveH = lerp(1.0, 0.08, shellArea);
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
                    effectiveH,
                    lerp(0.5, furPat.g, saturate(furMask)),
                    lerp(0.5, furPat.b, saturate(furMask)),
                    shadowAtten);

                fixed4 col = fixed4(rgb, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        // Passes 1..32: 32 Acerola Matte Volumetric Shells with ZWrite On + AlphaToMask On (ZERO glossy haze, REAL fur depth!)
        Pass { Name "Shell01" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.03125
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell02" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.06250
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell03" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.09375
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell04" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.12500
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell05" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.15625
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell06" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.18750
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell07" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.21875
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell08" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.25000
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell09" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.28125
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell10" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.31250
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell11" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.34375
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell12" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.37500
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell13" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.40625
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell14" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.43750
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell15" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.46875
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell16" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.50000
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell17" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.53125
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell18" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.56250
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell19" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.59375
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell20" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.62500
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell21" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.65625
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell22" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.68750
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell23" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.71875
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell24" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.75000
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell25" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.78125
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell26" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.81250
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell27" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.84375
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell28" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.87500
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell29" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.90625
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell30" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.93750
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell31" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 0.96875
            #include "WolfRealisticFurPass.cginc"
            ENDCG }
        Pass { Name "Shell32" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite On AlphaToMask On CGPROGRAM
            #pragma vertex vert_real_fur
            #pragma fragment frag_real_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define REAL_FUR_LAYER 1.00000
            #include "WolfRealisticFurPass.cginc"
            ENDCG }

        // Pass 33: hecomi-inspired Geometry Shader Silhouette Fins (breaks flat grazing edges with real tufted hair strips!)
        Pass
        {
            Name "SilhouetteFins"
            Tags { "LightMode"="ForwardBase" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert_fin
            #pragma geometry geom_fin
            #pragma fragment frag_fin
            #pragma target 4.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog

            #include "WolfRealisticFurPass.cginc"

            struct appdata_fin
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 restPosWeight : TEXCOORD1;
            };

            struct v2g_fin
            {
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float4 restPosWeight : TEXCOORD3;
                float furMask : TEXCOORD4;
            };

            struct g2f_fin
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 finUv : TEXCOORD1;
                float3 worldPos : TEXCOORD2;
                float3 worldNormal : TEXCOORD3;
                float4 restPosWeight : TEXCOORD4;
                UNITY_FOG_COORDS(5)
            };

            v2g_fin vert_fin(appdata_fin v)
            {
                v2g_fin o;
                float2 uv = TRANSFORM_TEX(v.uv, _MainTex);
                fixed3 baseTex = tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)).rgb;
                o.furMask = ComputeRealFurMask(baseTex, v.restPosWeight.w);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = normalize(UnityObjectToWorldNormal(v.normal));
                o.uv = uv;
                o.restPosWeight = v.restPosWeight;
                return o;
            }

            [maxvertexcount(4)]
            void geom_fin(triangle v2g_fin input[3], inout TriangleStream<g2f_fin> stream)
            {
                if (_FinLength <= 0.001 || _FinAlpha <= 0.01)
                {
                    return;
                }

                // Only spawn fins on grazing/silhouette triangles where shells show side gaps!
                float3 avgPos = (input[0].worldPos + input[1].worldPos + input[2].worldPos) * 0.33333;
                float3 avgNormal = normalize(input[0].worldNormal + input[1].worldNormal + input[2].worldNormal);
                float3 viewDir = normalize(_WorldSpaceCameraPos - avgPos);
                float ndotv = abs(dot(avgNormal, viewDir));
                if (ndotv > 0.58)
                {
                    return;
                }

                float avgMask = (input[0].furMask + input[1].furMask + input[2].furMask) * 0.33333;
                if (avgMask < 0.25)
                {
                    return;
                }

                // Pick the longest triangle edge to anchor a clean hair fin strip
                float3 p0 = input[0].worldPos;
                float3 p1 = input[1].worldPos;
                float3 p2 = input[2].worldPos;
                float d01 = dot(p1 - p0, p1 - p0);
                float d12 = dot(p2 - p1, p2 - p1);
                float d20 = dot(p0 - p2, p0 - p2);

                int ia = 0, ib = 1;
                if (d12 > d01 && d12 >= d20) { ia = 1; ib = 2; }
                else if (d20 > d01 && d20 > d12) { ia = 2; ib = 0; }

                v2g_fin a = input[ia];
                v2g_fin b = input[ib];

                float4 backDirProp = UNITY_ACCESS_INSTANCED_PROP(WolfRealFurProps, _WolfBackDir);
                float3 backDir = dot(backDirProp.xyz, backDirProp.xyz) > 0.01 ? normalize(backDirProp.xyz) : float3(0.0, 0.0, -1.0);
                float3 combVec = backDir * _FurComb + float3(0.0, -_FurGravity, 0.0);

                float3 dirA = normalize(a.worldNormal + (combVec - a.worldNormal * dot(combVec, a.worldNormal)) * 0.55);
                float3 dirB = normalize(b.worldNormal + (combVec - b.worldNormal * dot(combVec, b.worldNormal)) * 0.55);

                float lenA = _FinLength * a.furMask;
                float lenB = _FinLength * b.furMask;
                float edgeLen = length(b.worldPos - a.worldPos);
                float uSpan = max(0.35, edgeLen * _FurTexScale * 2.2);

                g2f_fin v0, v1, v2, v3;

                // Root A
                v0.worldPos = a.worldPos;
                v0.worldNormal = a.worldNormal;
                v0.uv = a.uv;
                v0.finUv = float2(0.0, 0.0);
                v0.restPosWeight = a.restPosWeight;
                v0.pos = UnityWorldToClipPos(float4(v0.worldPos, 1.0));
                UNITY_TRANSFER_FOG(v0, v0.pos);

                // Root B
                v1.worldPos = b.worldPos;
                v1.worldNormal = b.worldNormal;
                v1.uv = b.uv;
                v1.finUv = float2(uSpan, 0.0);
                v1.restPosWeight = b.restPosWeight;
                v1.pos = UnityWorldToClipPos(float4(v1.worldPos, 1.0));
                UNITY_TRANSFER_FOG(v1, v1.pos);

                // Tip A
                v2.worldPos = a.worldPos + dirA * lenA;
                v2.worldNormal = dirA;
                v2.uv = a.uv;
                v2.finUv = float2(0.0, 1.0);
                v2.restPosWeight = a.restPosWeight;
                v2.pos = UnityWorldToClipPos(float4(v2.worldPos, 1.0));
                UNITY_TRANSFER_FOG(v2, v2.pos);

                // Tip B
                v3.worldPos = b.worldPos + dirB * lenB;
                v3.worldNormal = dirB;
                v3.uv = b.uv;
                v3.finUv = float2(uSpan, 1.0);
                v3.restPosWeight = b.restPosWeight;
                v3.pos = UnityWorldToClipPos(float4(v3.worldPos, 1.0));
                UNITY_TRANSFER_FOG(v3, v3.pos);

                stream.Append(v0);
                stream.Append(v1);
                stream.Append(v2);
                stream.Append(v3);
                stream.RestartStrip();
            }

            fixed4 frag_fin(g2f_fin i) : SV_Target
            {
                fixed4 texCol = tex2D(_MainTex, i.uv);
                float h = i.finUv.y;

                // Crisp hair tufts along fin strip (uses mipmapped fur texture X strip!)
                float strandProfile = tex2D(_FurPatternTex, float2(i.finUv.x, 0.25 + h * 0.25)).r;
                float tuftEdge = smoothstep(h - 0.14, h + 0.12, strandProfile * 1.15);
                float fadeOut = (1.0 - h * h) * smoothstep(0.0, 0.12, h);
                float alpha = saturate(tuftEdge * fadeOut * _FinAlpha);
                clip(alpha - 0.03);

                float3 worldNormal = normalize(i.worldNormal);
                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));

                fixed3 rgb = ComputeMatteRealisticFurLighting(
                    texCol.rgb,
                    i.worldPos,
                    worldNormal,
                    viewDir,
                    i.uv,
                    i.restPosWeight.xyz,
                    h,
                    0.55,
                    strandProfile,
                    1.0);

                fixed4 col = fixed4(rgb, alpha);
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

    FallBack "WolfPack/WolfStylizedArt"
}
