Shader "WolfPack/WolfFurStylized"
{
    Properties
    {
        [Header(Base Coat)]
        _MainTex ("Albedo (Wolf_Alb)", 2D) = "white" {}
        _FurTint ("Coat Tint (Per-Instance)", Color) = (1, 1, 1, 1)
        _ShadowTint ("Winter Shadow Tint", Color) = (0.68, 0.76, 0.88, 1)

        [Header(Fast Single Pass Pack LOD)]
        _FurLength ("Silhouette Inflate (Meters)", Range(0.0, 0.04)) = 0.012
        _FurDensity ("Fur Strand Density", Range(100.0, 520.0)) = 260.0
        _FurClumpScale ("Tuft Clump Scale", Range(4.0, 36.0)) = 14.0
        _FurClumpStrength ("Tuft Clump Strength", Range(0.0, 1.0)) = 0.40
        _FurDetailStrength ("Procedural Fur Relief", Range(0.0, 1.0)) = 0.65
        _FurAO ("Root Contrast (AO)", Range(0.0, 0.85)) = 0.28
        _FurTipBrighten ("Tip Plush Brighten", Range(0.0, 0.45)) = 0.14
        _FurStrandContrast ("Hair Multi-Tone Contrast", Range(0.0, 1.0)) = 0.44

        [Header(Lighting and Rim)]
        _LightWrap ("Fur Light Wrap", Range(0.0, 1.0)) = 0.46
        _AnisoStrength ("Kajiya Kay Silky Sheen", Range(0.0, 1.2)) = 0.35
        _RimColor ("Rim Light Color", Color) = (0.84, 0.92, 1.0, 1)
        _RimPower ("Rim Power", Range(1.0, 6.0)) = 3.0
        _RimIntensity ("Rim Intensity", Range(0.0, 1.5)) = 0.45

        [Header(Winter Frost and Snow)]
        _FrostAmount ("Frost Amount (Per-Instance)", Range(0.0, 1.0)) = 0.26
        _FrostColor ("Frost Color", Color) = (0.91, 0.95, 1.0, 1)
        _FrostNormalMin ("Frost Up-Normal Min", Range(0.0, 0.85)) = 0.42
        _FrostScale ("Frost Noise Scale", Range(4.0, 36.0)) = 14.0
        _FrostSparkle ("Frost Sparkle", Range(0.0, 1.0)) = 0.18

        [Header(Dynamic Blood)]
        _BloodAmount ("Blood Amount (Per-Instance)", Range(0.0, 1.0)) = 0.0
        _BloodColor ("Fresh Blood Color", Color) = (0.58, 0.04, 0.04, 1)
        _BloodDarkColor ("Coagulated Blood Color", Color) = (0.24, 0.015, 0.02, 1)
        _BloodScale ("Blood Splatter Scale", Range(3.0, 28.0)) = 9.5
        _BloodSmoothness ("Wet Blood Sheen", Range(0.0, 1.0)) = 0.72

        [HideInInspector] _WolfBackDir ("Wolf World Back Direction", Vector) = (0, 0, -1, 0)
        [HideInInspector] _FurTaper ("Hair Tip Taper", Range(0.35, 2.2)) = 0.86
        [HideInInspector] _FurSoftness ("Tip Feather Softness", Range(0.05, 0.45)) = 0.22
        [HideInInspector] _FurComb ("Backward Comb Flow", Range(0.0, 1.5)) = 0.90
        [HideInInspector] _FurGravity ("Gravity Droop", Range(0.0, 1.2)) = 0.34
        [HideInInspector] _FurWindStrength ("Wind Sway Strength", Range(0.0, 0.4)) = 0.05
        [HideInInspector] _FurWindSpeed ("Wind Sway Speed", Range(0.0, 8.0)) = 2.4
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200

        Pass
        {
            Name "FurStylizedSinglePass"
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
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

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                float2 uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.uv = uv;
                o.restPosWeight = v.restPosWeight;

                fixed3 baseTex = tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)).rgb;
                float furMask = ComputeFurMask(baseTex, v.restPosWeight.w);
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 wn = normalize(UnityObjectToWorldNormal(v.normal));
                worldPos += wn * (_FurLength * 0.42 * furMask);

                float4 backDirProp = UNITY_ACCESS_INSTANCED_PROP(WolfFurProps, _WolfBackDir);
                float3 backDir = dot(backDirProp.xyz, backDirProp.xyz) > 0.01 ? normalize(backDirProp.xyz) : float3(0.0, 0.0, -1.0);
                float3 rawFlow = backDir * 0.85 + float3(0.0, -0.35, 0.0);
                float3 tf = rawFlow - wn * dot(rawFlow, wn);
                float lenSq = dot(tf, tf);
                o.flowTangent = lenSq > 1e-4 ? tf * rsqrt(lenSq) : float3(0.0, -1.0, 0.0);

                o.worldPos = worldPos;
                o.worldNormal = wn;
                o.pos = UnityWorldToClipPos(float4(worldPos, 1.0));

                v.vertex = mul(unity_WorldToObject, float4(worldPos, 1.0));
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

                float tuftShade = 0.5;
                float guardTone = 0.5;
                float fakeLayerH = 0.65;
                if (_FurDetailStrength > 0.01 && furMask > 0.04)
                {
                    float strand = Sample3DFurStrands(i.restPosWeight.xyz, tuftShade, guardTone);
                    fakeLayerH = lerp(0.68, lerp(0.28, 0.96, strand), _FurDetailStrength * saturate(furMask));
                    worldNormal = normalize(worldNormal + normalize(i.flowTangent) * ((guardTone - 0.5) * 0.22 * _FurDetailStrength * saturate(furMask)));
                }

                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
                float shadowAtten = SHADOW_ATTENUATION(i);

                fixed3 rgb = ComputeWolfFurLighting3D(
                    texCol.rgb,
                    i.worldPos,
                    worldNormal,
                    normalize(i.flowTangent),
                    viewDir,
                    i.restPosWeight.xyz,
                    fakeLayerH,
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
