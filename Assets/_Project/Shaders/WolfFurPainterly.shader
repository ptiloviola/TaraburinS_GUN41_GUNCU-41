Shader "WolfPack/WolfFurPainterly"
{
    Properties
    {
        [Header(Base Coat)]
        _MainTex ("Albedo (Wolf_Alb)", 2D) = "white" {}
        _FurTint ("Coat Tint (Per-Instance)", Color) = (1, 1, 1, 1)
        _ShadowTint ("Winter Shadow Tint", Color) = (0.60, 0.72, 0.88, 1)

        [Header(Painterly 3D Brush Tufts)]
        _FurLength ("Silhouette Fluff Length", Range(0.0, 0.085)) = 0.028
        _FurDensity ("Painted Stroke Density", Range(100.0, 520.0)) = 240.0
        _FurClumpScale ("Brush Lock Scale", Range(4.0, 36.0)) = 13.0
        _FurClumpStrength ("Brush Lock Strength", Range(0.0, 1.0)) = 0.65
        _FurDetailStrength ("Tuft Relief Normal", Range(0.0, 1.0)) = 0.78
        _FurAO ("Groove AO Depth", Range(0.0, 0.85)) = 0.34
        _FurTipBrighten ("Crest Highlight", Range(0.0, 0.45)) = 0.16
        _FurStrandContrast ("Lock Tone Variation", Range(0.0, 1.0)) = 0.48
        _FurComb ("Silhouette Comb", Range(0.0, 1.5)) = 0.85
        _FurGravity ("Silhouette Droop", Range(0.0, 1.2)) = 0.28

        [Header(Stylized Lighting and Rim)]
        _LightWrap ("Soft Toon Wrap", Range(0.0, 1.0)) = 0.48
        _AnisoStrength ("Painted Hair Sheen", Range(0.0, 1.2)) = 0.45
        _RimColor ("Rim Light Color", Color) = (0.86, 0.94, 1.0, 1)
        _RimPower ("Rim Power", Range(1.0, 6.0)) = 2.8
        _RimIntensity ("Rim Intensity", Range(0.0, 1.5)) = 0.55

        [Header(Winter Frost and Snow)]
        _FrostAmount ("Frost Amount (Per-Instance)", Range(0.0, 1.0)) = 0.28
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
        [HideInInspector] _FurTaper ("Hair Tip Taper", Range(0.35, 2.2)) = 0.86
        [HideInInspector] _FurSoftness ("Tip Feather Softness", Range(0.05, 0.45)) = 0.14
        [HideInInspector] _FurWindStrength ("Wind Sway Strength", Range(0.0, 0.4)) = 0.05
        [HideInInspector] _FurWindSpeed ("Wind Sway Speed", Range(0.0, 8.0)) = 2.4
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 250

        // Pass 0: Smooth Sculpted 3D Voronoi Painterly Locks with ANALYTIC normals (ZERO ddx/ddy static!)
        Pass
        {
            Name "PainterlyBody"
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

                float cellTone = 0.5;
                float fineLines = 0.5;
                float3 analyticTiltRest = float3(0, 0, 0);
                float2 tuft = Sample3DPainterlyTufts(i.restPosWeight.xyz, cellTone, fineLines, analyticTiltRest);
                float tuftHeight = lerp(0.84, tuft.x * 0.82 + fineLines * 0.18, saturate(furMask));

                // Map smooth analytic Voronoi dome tilt from rest tangent frame into world tangent frame (ZERO 2x2 pixel artifacts!)
                if (furMask > 0.04 && _FurDetailStrength > 0.01)
                {
                    float3 restN = dot(i.restNormal, i.restNormal) > 0.01 ? normalize(i.restNormal) : float3(0.0, 1.0, 0.0);
                    float3 restFlowRaw = float3(0.0, -0.35, -0.85);
                    float3 restT = restFlowRaw - restN * dot(restFlowRaw, restN);
                    float rLenSq = dot(restT, restT);
                    restT = rLenSq > 1e-4 ? restT * rsqrt(rLenSq) : float3(0.0, 0.0, -1.0);
                    float3 restB = normalize(cross(restN, restT));

                    float tComp = dot(analyticTiltRest, restT);
                    float bComp = dot(analyticTiltRest, restB);
                    float3 worldTilt = (flowTangent * tComp + worldBitangent * bComp) * (0.58 * _FurDetailStrength * saturate(furMask));
                    worldNormal = normalize(worldNormal + worldTilt);
                }

                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
                float shadowAtten = SHADOW_ATTENUATION(i);

                fixed3 rgb = ComputeWolfFurLighting3D(
                    texCol.rgb,
                    i.worldPos,
                    worldNormal,
                    flowTangent,
                    viewDir,
                    i.restPosWeight.xyz,
                    tuftHeight,
                    lerp(0.5, cellTone, saturate(furMask) * _FurClumpStrength),
                    lerp(0.5, fineLines, saturate(furMask)),
                    shadowAtten,
                    0.50);

                fixed4 col = fixed4(rgb, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        // Pass 1: Soft Painterly Silhouette Fluff Rim (1 extra Draw Call)
        Pass
        {
            Name "PainterlySilhouetteFluff"
            Tags { "LightMode"="ForwardBase" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert_sil
            #pragma fragment frag_sil
            #pragma target 3.0
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "WolfFurCommon.cginc"

            struct appdata_sil
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 restPosWeight : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f_sil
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

            v2f_sil vert_sil(appdata_sil v)
            {
                v2f_sil o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                float2 uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.uv = uv;
                o.restPosWeight = v.restPosWeight;

                fixed3 baseTex = tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)).rgb;
                float furMask = ComputeFurMask(baseTex, v.restPosWeight.w);

                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 wn = normalize(UnityObjectToWorldNormal(v.normal));

                float4 backDirProp = UNITY_ACCESS_INSTANCED_PROP(WolfFurProps, _WolfBackDir);
                float3 backDir = dot(backDirProp.xyz, backDirProp.xyz) > 0.01 ? normalize(backDirProp.xyz) : float3(0.0, 0.0, -1.0);
                float3 rawFlow = backDir * _FurComb + float3(0.0, -_FurGravity, 0.0);
                float3 tf = rawFlow - wn * dot(rawFlow, wn);

                worldPos += (wn * 0.65 + tf * 0.85) * (_FurLength * furMask);

                float lenSq = dot(tf, tf);
                o.flowTangent = lenSq > 1e-4 ? tf * rsqrt(lenSq) : float3(0.0, -1.0, 0.0);
                o.worldPos = worldPos;
                o.worldNormal = normalize(wn + tf * 0.25);
                o.pos = UnityWorldToClipPos(float4(worldPos, 1.0));

                v.vertex = mul(unity_WorldToObject, float4(worldPos, 1.0));
                TRANSFER_SHADOW(o);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag_sil(v2f_sil i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                fixed4 texCol = tex2D(_MainTex, i.uv);
                float furMask = ComputeFurMask(texCol.rgb, i.restPosWeight.w);
                if (furMask <= 0.05)
                {
                    discard;
                }

                float3 worldNormal = normalize(i.worldNormal);
                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
                float fresnelEdge = pow(1.0 - saturate(dot(worldNormal, viewDir)), 1.25);

                float cellTone = 0.5;
                float fineLines = 0.5;
                float3 unusedTilt = float3(0, 0, 0);
                float2 tuft = Sample3DPainterlyTufts(i.restPosWeight.xyz, cellTone, fineLines, unusedTilt);

                float tuftAlpha = smoothstep(0.28, 0.72, tuft.x * 0.72 + fineLines * 0.28);
                float alpha = saturate(tuftAlpha * fresnelEdge * 1.35 * saturate(furMask));
                clip(alpha - 0.03);

                float shadowAtten = SHADOW_ATTENUATION(i);
                fixed3 rgb = ComputeWolfFurLighting3D(
                    texCol.rgb,
                    i.worldPos,
                    worldNormal,
                    normalize(i.flowTangent),
                    viewDir,
                    i.restPosWeight.xyz,
                    0.92,
                    cellTone,
                    fineLines,
                    shadowAtten,
                    0.45);

                fixed4 col = fixed4(rgb, alpha * 0.80);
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
