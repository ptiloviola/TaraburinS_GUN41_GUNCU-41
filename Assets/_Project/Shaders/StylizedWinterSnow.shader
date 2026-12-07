Shader "WolfPack/StylizedWinterSnow"
{
    Properties
    {
        _SnowColor ("Snow Base Color", Color) = (0.87, 0.91, 0.96, 1)
        _SnowDriftTint ("Snow Drift Highlight", Color) = (0.94, 0.97, 1.0, 1)
        _SnowShadowTint ("Snow Hollow Tint", Color) = (0.76, 0.83, 0.91, 1)
        _IceColor ("Ice Patch Color", Color) = (0.64, 0.80, 0.91, 1)
        _IceCrackColor ("Ice Facet Edge Color", Color) = (0.80, 0.91, 0.98, 1)
        _DriftScale ("Snow Drift Scale", Range(0.02, 0.25)) = 0.068
        _IceScale ("Ice Patch Scale", Range(0.02, 0.25)) = 0.085
        _IceCoverage ("Ice Coverage", Range(0.0, 0.6)) = 0.20
        _BumpStrength ("Snow Relief Strength", Range(0.0, 1.0)) = 0.28
        _SnowSmoothness ("Snow Smoothness", Range(0.0, 0.6)) = 0.16
        _IceSmoothness ("Ice Smoothness", Range(0.4, 0.98)) = 0.84
        _SparkleStrength ("Frost Sparkle Strength", Range(0.0, 0.6)) = 0.18
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0

        struct Input
        {
            float3 worldPos;
            float3 viewDir;
        };

        fixed4 _SnowColor;
        fixed4 _SnowDriftTint;
        fixed4 _SnowShadowTint;
        fixed4 _IceColor;
        fixed4 _IceCrackColor;
        float _DriftScale;
        float _IceScale;
        float _IceCoverage;
        float _BumpStrength;
        float _SnowSmoothness;
        float _IceSmoothness;
        float _SparkleStrength;

        // Hash helpers (non-periodic, grid-artifact-free)
        float hash21(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }

        float2 hash22(float2 p)
        {
            float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
            p3 += dot(p3, p3.yzx + 33.33);
            return frac((p3.xx + p3.yz) * p3.zy);
        }

        // Smooth value noise
        float valueNoise(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);

            float a = hash21(i);
            float b = hash21(i + float2(1.0, 0.0));
            float c = hash21(i + float2(0.0, 1.0));
            float d = hash21(i + float2(1.0, 1.0));

            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }

        // Rotated 3-octave fBM (eliminates axial repetition while keeping fragment cost low on large arenas)
        float fbmSnow(float2 p)
        {
            static const float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
            float sum = 0.0;
            float amp = 0.54;
            for (int i = 0; i < 3; i++)
            {
                sum += amp * valueNoise(p);
                p = mul(rot, p) * 2.03 + float2(17.1, 31.7);
                amp *= 0.48;
            }
            return sum;
        }

        // Voronoi returning (F1 distance, F2 - F1 cell border distance, cell random ID)
        float3 voronoiIce(float2 p)
        {
            float2 n = floor(p);
            float2 f = frac(p);

            float f1 = 8.0;
            float f2 = 8.0;
            float cellId = 0.0;

            for (int j = -1; j <= 1; j++)
            {
                for (int i = -1; i <= 1; i++)
                {
                    float2 g = float2((float)i, (float)j);
                    float2 o = hash22(n + g);
                    float2 r = g + o - f;
                    float d = dot(r, r);

                    if (d < f1)
                    {
                        f2 = f1;
                        f1 = d;
                        cellId = o.x;
                    }
                    else if (d < f2)
                    {
                        f2 = d;
                    }
                }
            }

            float d1 = sqrt(f1);
            float d2 = sqrt(f2);
            return float3(d1, d2 - d1, cellId);
        }

        // Smooth snow heightfield using a shared domain warp (avoids 3x redundant warp evaluation for finite-difference normals)
        float sampleSnowHeightWithWarp(float2 wp, float2 warp)
        {
            float2 p = wp * _DriftScale;
            float broadDrift = fbmSnow(p + warp * 1.15);
            float fineDetail = valueNoise(wp * (_DriftScale * 4.8) + warp * 1.8) * 0.14;
            return broadDrift * 0.86 + fineDetail;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 wp = IN.worldPos.xz;

            // 1. Continuous world-space snow heightfield (no tiling anywhere!)
            float2 pBase = wp * _DriftScale;
            float2 snowWarp = float2(
                fbmSnow(pBase * 0.65 + float2(4.2, 9.1)),
                fbmSnow(pBase * 0.65 + float2(13.7, 2.8))
            ) - 0.5;

            float h0 = sampleSnowHeightWithWarp(wp, snowWarp);
            const float eps = 0.28;
            float hx = sampleSnowHeightWithWarp(wp + float2(eps, 0.0), snowWarp);
            float hz = sampleSnowHeightWithWarp(wp + float2(0.0, eps), snowWarp);

            // 2. Domain-warped Voronoi + fBM mask for subtle, occasional glazed ice patches
            float2 iceWarp = float2(
                fbmSnow(wp * _IceScale * 0.75 + float2(21.4, 7.3)),
                fbmSnow(wp * _IceScale * 0.75 + float2(5.9, 18.2))
            ) - 0.5;

            float iceRegion = fbmSnow(wp * _IceScale * 0.55 + iceWarp * 1.35);
            float3 vor = voronoiIce(wp * _IceScale * 1.35 + iceWarp * 0.85);

            // Combine macro snow-hollow depression + Voronoi cells so ice sits naturally in wind-scoured patches
            float iceField = iceRegion * 0.72 + (1.0 - saturate(vor.x * 1.15)) * 0.28 - h0 * 0.22;
            float iceThreshold = 0.78 - _IceCoverage * 0.55;
            float iceMask = smoothstep(iceThreshold, iceThreshold + 0.095, iceField);

            // Subtle crystalline Voronoi vein highlight inside glazed ice patches only
            float crackLine = (1.0 - smoothstep(0.015, 0.065, vor.y)) * iceMask * 0.38;

            // 3. Almost solid clean snow albedo with very gentle drift shading
            float hollowBlend = smoothstep(0.54, 0.26, h0);
            float crestBlend = smoothstep(0.56, 0.82, h0);
            fixed3 snowAlbedo = lerp(_SnowColor.rgb, _SnowShadowTint.rgb, hollowBlend * 0.55);
            snowAlbedo = lerp(snowAlbedo, _SnowDriftTint.rgb, crestBlend * 0.45);

            // Blend subtle glazed ice patches into snow
            fixed3 iceAlbedo = lerp(_IceColor.rgb, _IceCrackColor.rgb, crackLine + vor.z * 0.12);
            fixed3 finalAlbedo = lerp(snowAlbedo, iceAlbedo, iceMask * 0.82);

            // 4. Delicate frost micro-sparkle on snowy areas (tangent-space viewDir -> Z is surface up)
            float2 sparkleCell = floor(wp * 4.2);
            float2 sparkleRand = hash22(sparkleCell);
            float sparkleGate = step(0.92, sparkleRand.x);
            float3 glintDir = normalize(float3(sparkleRand.x - 0.5, sparkleRand.y - 0.5, 1.35));
            float sparkle = pow(saturate(dot(normalize(IN.viewDir), glintDir)), 14.0) * sparkleGate;
            finalAlbedo += sparkle * _SparkleStrength * (1.0 - iceMask);

            // 5. Soft wind-drift normal on snow, flattened glass-smooth normal on ice patches
            float relief = _BumpStrength * 2.6 * (1.0 - iceMask * 0.90);
            float dhdx = (hx - h0) / eps;
            float dhdz = (hz - h0) / eps;
            float3 snowNormal = normalize(float3(-dhdx * relief, -dhdz * relief, 1.0));

            o.Albedo = finalAlbedo;
            o.Normal = snowNormal;
            o.Metallic = iceMask * 0.06;
            o.Smoothness = lerp(_SnowSmoothness, _IceSmoothness, iceMask);
            o.Alpha = 1.0;
        }
        ENDCG
    }

    FallBack "Diffuse"
}
