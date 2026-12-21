Shader "WolfPack/WolfFurShells"
{
    Properties
    {
        [Header(Base Coat)]
        _MainTex ("Albedo (Wolf_Alb)", 2D) = "white" {}
        _FurTint ("Coat Tint (Per-Instance)", Color) = (1, 1, 1, 1)
        _ShadowTint ("Winter Shadow Tint", Color) = (0.68, 0.76, 0.88, 1)

        [Header(Fur Shells Geometry)]
        _FurLength ("Fur Length (Meters)", Range(0.0, 0.085)) = 0.036
        _FurDensity ("Fur Strand Density", Range(100.0, 520.0)) = 290.0
        _FurClumpScale ("Tuft Clump Scale", Range(4.0, 36.0)) = 14.0
        _FurClumpStrength ("Tuft Clump Strength", Range(0.0, 1.0)) = 0.42
        _FurTaper ("Hair Tip Taper", Range(0.35, 2.2)) = 0.86
        _FurSoftness ("Tip Feather Softness", Range(0.05, 0.45)) = 0.22
        _FurAO ("Root Self-Shadow (AO)", Range(0.0, 0.85)) = 0.38
        _FurTipBrighten ("Tip Plush Brighten", Range(0.0, 0.45)) = 0.14
        _FurStrandContrast ("Hair Multi-Tone Contrast", Range(0.0, 1.0)) = 0.44
        _FurComb ("Backward Comb Flow", Range(0.0, 1.5)) = 0.90
        _FurGravity ("Gravity Droop", Range(0.0, 1.2)) = 0.34
        _FurWindStrength ("Wind Sway Strength", Range(0.0, 0.4)) = 0.05
        _FurWindSpeed ("Wind Sway Speed", Range(0.0, 8.0)) = 2.4

        [Header(Lighting and Rim)]
        _LightWrap ("Fur Light Wrap", Range(0.0, 1.0)) = 0.46
        _AnisoStrength ("Kajiya Kay Silky Sheen", Range(0.0, 1.2)) = 0.32
        _RimColor ("Rim Light Color", Color) = (0.84, 0.92, 1.0, 1)
        _RimPower ("Rim Power", Range(1.0, 6.0)) = 3.2
        _RimIntensity ("Rim Intensity", Range(0.0, 1.5)) = 0.40

        [Header(Winter Frost and Snow)]
        _FrostAmount ("Frost Amount (Per-Instance)", Range(0.0, 1.0)) = 0.26
        _FrostColor ("Frost Color", Color) = (0.91, 0.95, 1.0, 1)
        _FrostNormalMin ("Frost Up-Normal Min", Range(0.0, 0.85)) = 0.42
        _FrostScale ("Frost Noise Scale", Range(4.0, 36.0)) = 14.0
        _FrostSparkle ("Frost Sparkle", Range(0.0, 1.0)) = 0.22

        [Header(Dynamic Blood)]
        _BloodAmount ("Blood Amount (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _BloodColor ("Fresh Blood Color", Color) = (0.58, 0.04, 0.04, 1)
        _BloodDarkColor ("Coagulated Blood Color", Color) = (0.24, 0.015, 0.02, 1)
        _BloodScale ("Blood Splatter Scale", Range(3.0, 28.0)) = 9.5
        _BloodSmoothness ("Wet Blood Sheen", Range(0.0, 1.0)) = 0.72

        [HideInInspector] _WolfBackDir ("Wolf World Back Direction", Vector) = (0, 0, -1, 0)
        [HideInInspector] _FurDetailStrength ("Detail Strength", Range(0.0, 1.0)) = 0.65
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300

        // Pass 0: Solid opaque undercoat body (writes Z-buffer)
        Pass
        {
            Name "FurBaseSkin"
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

            #include "WolfFurCommon.cginc"

            struct appdata_base_fur
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 restPosWeight : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f_base_fur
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

            v2f_base_fur vert_base(appdata_base_fur v)
            {
                v2f_base_fur o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 wn = normalize(UnityObjectToWorldNormal(v.normal));
                o.worldNormal = wn;
                o.restPosWeight = v.restPosWeight;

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

            fixed4 frag_base(v2f_base_fur i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                fixed4 texCol = tex2D(_MainTex, i.uv);
                float furMask = ComputeFurMask(texCol.rgb, i.restPosWeight.w);
                float tuftShade = 0.5;
                float guardTone = 0.5;
                Sample3DFurStrands(i.restPosWeight.xyz, tuftShade, guardTone);

                // Smooth muzzle/eye-rim stays bright & clean; furred undercoat gets natural root depth
                float effectiveLayerH = lerp(0.95, 0.12, saturate(furMask));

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
                    effectiveLayerH,
                    tuftShade,
                    lerp(0.5, guardTone, saturate(furMask)),
                    shadowAtten,
                    0.0);

                fixed4 col = fixed4(rgb, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        // Passes 1..16: Soft Alpha-Feathered Combed 3D Fur Shells
        Pass { Name "FurShell01" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.0625
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell02" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.1250
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell03" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.1875
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell04" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.2500
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell05" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.3125
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell06" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.3750
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell07" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.4375
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell08" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.5000
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell09" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.5625
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell10" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.6250
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell11" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.6875
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell12" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.7500
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell13" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.8125
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell14" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.8750
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell15" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 0.9375
            #include "WolfFurShellPass.cginc"
            ENDCG }
        Pass { Name "FurShell16" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_fur_shell
            #pragma fragment frag_fur_shell
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_LAYER 1.0000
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
