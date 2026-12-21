Shader "WolfPack/WolfTexturedFur"
{
    Properties
    {
        [Header(Base Coat and Fur Pattern Texture)]
        _MainTex ("Albedo (Wolf_Alb)", 2D) = "white" {}
        _FurPatternTex ("Fur Strand Pattern (RGBA Mipmapped)", 2D) = "white" {}
        _FurTint ("Coat Tint (Per-Instance)", Color) = (1, 1, 1, 1)
        _LitTint ("Warm Sunlit Tint", Color) = (1.04, 1.01, 0.96, 1)
        _ShadowTint ("Deep Winter Shadow Color", Color) = (0.38, 0.50, 0.70, 1)

        [Header(Triplanar Textured Shell Fur)]
        _FurLength ("Fur Length (Meters)", Range(0.0, 0.085)) = 0.036
        _FurTexScale ("Fur Texture Scale (Tiles per Meter)", Range(1.5, 14.0)) = 5.2
        _FurTaper ("Hair Tip Taper", Range(0.35, 2.2)) = 0.84
        _FurSoftness ("Tip Feather Softness", Range(0.04, 0.35)) = 0.12
        _FurAO ("Root Self-Shadow (AO)", Range(0.0, 0.85)) = 0.42
        _FurTipBrighten ("Tip Plush Brighten", Range(0.0, 0.45)) = 0.16
        _FurStrandContrast ("Hair Multi-Tone Contrast", Range(0.0, 1.0)) = 0.45
        _FurComb ("Backward Comb Flow", Range(0.0, 1.5)) = 0.92
        _FurGravity ("Gravity Droop", Range(0.0, 1.2)) = 0.34
        _FurWindStrength ("Wind Sway Strength", Range(0.0, 0.35)) = 0.05
        _FurWindSpeed ("Wind Sway Speed", Range(0.0, 8.0)) = 2.4

        [Header(Lighting and Rim)]
        _LightWrap ("Fur Light Wrap", Range(0.0, 1.0)) = 0.46
        _RimColor ("Rim Light Color", Color) = (0.86, 0.95, 1.0, 1)
        _RimPower ("Rim Power", Range(1.2, 6.0)) = 3.0
        _RimIntensity ("Rim Intensity", Range(0.0, 1.5)) = 0.52

        [Header(Winter Frost and Gameplay States)]
        _FrostAmount ("Frost Amount (Per-Instance)", Range(0.0, 1.0)) = 0.30
        _FrostColor ("Snow Cap Color", Color) = (0.94, 0.97, 1.0, 1)
        _FrostNormalMin ("Snow Up-Normal Min", Range(0.15, 0.88)) = 0.48
        _BloodAmount ("Blood Amount (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _BloodColor ("Fresh Blood Color", Color) = (0.62, 0.035, 0.04, 1)
        _BloodDarkColor ("Deep Blood Color", Color) = (0.26, 0.012, 0.02, 1)
        _BloodSmoothness ("Wet Blood Sheen", Range(0.0, 1.0)) = 0.78
        _AlphaGlow ("Alpha Aura Glow (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _AlphaGlowColor ("Alpha Aura Color", Color) = (1.0, 0.82, 0.32, 1)
        _HitFlash ("Hit Flash (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _DarkStress ("Dark Stress (Per-Instance)", Range(0.0, 1.0)) = 0.0

        [HideInInspector] _WolfBackDir ("Wolf World Back Direction", Vector) = (0, 0, -1, 0)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300

        // Pass 0: Solid opaque undercoat skin (writes Z-buffer)
        Pass
        {
            Name "TexturedFurBase"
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

            #include "WolfTexturedFurPass.cginc"

            struct appdata_base_tfur
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 restPosWeight : TEXCOORD1;
                float3 restNormal : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f_base_tfur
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

            v2f_base_tfur vert_base(appdata_base_tfur v)
            {
                v2f_base_tfur o;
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

            fixed4 frag_base(v2f_base_tfur i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                fixed4 texCol = tex2D(_MainTex, i.uv);
                float furMask = ComputeTexFurMask(texCol.rgb, i.restPosWeight.w);
                fixed4 furPat = SampleTriplanarFurPattern(i.restPosWeight.xyz, i.restNormal);

                float effectiveLayerH = lerp(0.96, 0.14, saturate(furMask));
                float3 worldNormal = normalize(i.worldNormal);
                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
                float shadowAtten = SHADOW_ATTENUATION(i);

                fixed3 rgb = ComputeTexturedFurLighting(
                    texCol.rgb,
                    i.worldPos,
                    worldNormal,
                    viewDir,
                    i.restPosWeight.xyz,
                    effectiveLayerH,
                    lerp(0.5, furPat.g, saturate(furMask)),
                    lerp(0.5, furPat.b, saturate(furMask)),
                    shadowAtten);

                fixed4 col = fixed4(rgb, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        // Passes 1..16: Mipmapped Triplanar Textured Fur Shells
        Pass { Name "TexShell01" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.0625
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell02" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.1250
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell03" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.1875
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell04" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.2500
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell05" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.3125
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell06" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.3750
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell07" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.4375
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell08" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.5000
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell09" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.5625
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell10" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.6250
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell11" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.6875
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell12" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.7500
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell13" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.8125
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell14" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.8750
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell15" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 0.9375
            #include "WolfTexturedFurPass.cginc"
            ENDCG }
        Pass { Name "TexShell16" Tags { "LightMode"="ForwardBase" } Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_tex_fur
            #pragma fragment frag_tex_fur
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define FUR_TEX_LAYER 1.0000
            #include "WolfTexturedFurPass.cginc"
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

    FallBack "WolfPack/WolfStylizedArt"
}
