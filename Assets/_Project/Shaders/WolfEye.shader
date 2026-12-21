Shader "WolfPack/WolfEye"
{
    Properties
    {
        _MainTex ("Eye Albedo", 2D) = "white" {}
        _Tint ("Eye Tint", Color) = (1, 1, 1, 1)
        _GlossPower ("Cornea Gloss Power", Range(8.0, 128.0)) = 56.0
        _GlossIntensity ("Cornea Gloss Intensity", Range(0.0, 2.0)) = 0.95
        _IrisGlow ("Subtle Iris Glow", Range(0.0, 1.2)) = 0.22
    }

    SubShader
    {
        // Render right after Geometry+0 so ZWrite-Off fur shells never obscure eyes,
        // while solid ZWrite-On skull Pass 0 still cleanly occludes the far-side eye!
        Tags { "RenderType"="Opaque" "Queue"="Geometry+1" }
        LOD 150

        Pass
        {
            Name "WolfEyeForward"
            Tags { "LightMode"="ForwardBase" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"
            #include "Lighting.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Tint;
            float _GlossPower;
            float _GlossIntensity;
            float _IrisGlow;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float3 worldNormal : TEXCOORD2;
                UNITY_FOG_COORDS(3)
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
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                fixed3 albedo = tex2D(_MainTex, i.uv).rgb * _Tint.rgb;
                float3 worldNormal = normalize(i.worldNormal);
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                float3 viewDir = normalize(UnityWorldSpaceViewDir(i.worldPos));
                float3 halfVec = normalize(lightDir + viewDir);

                float ndotL = saturate(dot(worldNormal, lightDir) * 0.6 + 0.4);
                fixed3 ambient = ShadeSH9(half4(worldNormal, 1.0));
                fixed3 lit = albedo * (_LightColor0.rgb * ndotL + ambient);

                // Crisp dual-like cornea catchlight
                float spec = pow(saturate(dot(worldNormal, halfVec)), _GlossPower) * _GlossIntensity;
                // Subtle golden iris glow (masks dark pupil by luminance)
                float irisMask = smoothstep(0.18, 0.45, dot(albedo, fixed3(0.299, 0.587, 0.114)));
                fixed3 glow = albedo * irisMask * _IrisGlow;

                fixed4 col = fixed4(lit + _LightColor0.rgb * spec + glow, 1.0);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }
    }

    FallBack "Diffuse"
}
