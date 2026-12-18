Shader "RE4/Village Native Costume"
{
    Properties
    {
        _Color ("原版材质颜色", Color) = (1, 1, 1, 1)
        _MainTex ("底色", 2D) = "white" {}
        [NoScaleOffset] _NativeNormal ("原版法线与粗糙度", 2D) = "gray" {}
        [NoScaleOffset] _PackedMap ("原版透明度与遮蔽", 2D) = "white" {}
        [NoScaleOffset] _PatternMap ("服饰花纹", 2D) = "gray" {}
        _PatternColor ("花纹颜色", Color) = (0.5, 0.5, 0.5, 1)
        _PatternWeight ("花纹强度", Range(0, 1)) = 0
        _NormalWeight ("法线强度", Range(0, 1)) = 0
        _Glossiness ("光滑度", Range(0, 1)) = 0.25
        _SmoothnessMax ("最大光滑度", Range(0, 1)) = 1
        _ReflectionScale ("环境反射强度", Range(0, 1)) = 1
        [Toggle(_VILLAGE_COSTUME_MATTE)] _Matte ("启用哑光表面", Float) = 0
        _HighlightWeight ("保留高光比例", Range(0, 1)) = 1
        _WeaveStrength ("粗布纤维强度", Range(0, 1)) = 0
        _WeaveDensity ("每单位纹理坐标纱线数", Range(64, 1024)) = 512
        _Cutoff ("裁切阈值", Range(0, 1)) = 0.28
        [HideInInspector] _Cull ("剔除模式", Float) = 2
        [Toggle(_VILLAGE_COSTUME_CUTOUT)] _AlphaClip ("毛发透明度裁切", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 250
        Cull [_Cull]

        CGPROGRAM
        #pragma surface Surface Costume fullforwardshadows addshadow
        #pragma target 3.0
        #pragma shader_feature_local _VILLAGE_COSTUME_CUTOUT
        #pragma shader_feature_local _VILLAGE_COSTUME_MATTE
        #include "UnityPBSLighting.cginc"

        sampler2D _MainTex;
        sampler2D _NativeNormal;
        sampler2D _PackedMap;
        sampler2D _PatternMap;
        fixed4 _Color;
        fixed4 _PatternColor;
        half _PatternWeight;
        half _NormalWeight;
        half _Glossiness;
        half _SmoothnessMax;
        half _ReflectionScale;
        half _HighlightWeight;
        half _WeaveStrength;
        float _WeaveDensity;
        half _Cutoff;

        inline half4 LightingCostume(SurfaceOutputStandard surface, half3 viewDir, UnityGI gi)
        {
            half4 lit = LightingStandard(surface, viewDir, gi);
#ifdef _VILLAGE_COSTUME_MATTE
            // 粗布压低掠射角的白色亮带，保留阴影、间接漫反射与褶皱明暗。
            half nl = saturate(dot(normalize(surface.Normal), gi.light.dir));
            half3 diffuse = surface.Albedo * (gi.indirect.diffuse + gi.light.color * nl);
            lit.rgb = lerp(diffuse, lit.rgb, _HighlightWeight);
#endif
            return lit;
        }

        inline void LightingCostume_GI(SurfaceOutputStandard surface, UnityGIInput data, inout UnityGI gi)
        {
            LightingStandard_GI(surface, data, gi);
            // 单独衰减环境镜面反射，保留直射高光与间接漫反射。
            gi.indirect.specular *= _ReflectionScale;
        }

        struct Input { float2 uv_MainTex; };

        void Surface(Input input, inout SurfaceOutputStandard output)
        {
            float2 uv = input.uv_MainTex;
            half4 packed = tex2D(_PackedMap, uv);
#ifdef _VILLAGE_COSTUME_CUTOUT
            clip(packed.r - _Cutoff);
#endif
            half3 baseColor = tex2D(_MainTex, uv).rgb * _Color.rgb;
            half3 pattern = tex2D(_PatternMap, uv).rgb * _PatternColor.rgb;
            output.Albedo = baseColor * lerp(1.0, saturate(pattern * 3.0 + 0.25), _PatternWeight);

            half4 nativeNormal = tex2D(_NativeNormal, uv);
            half2 tangent = (nativeNormal.rg * 2.0 - 1.0) * _NormalWeight;
#ifdef _VILLAGE_COSTUME_MATTE
            // 经纬线沿衣物 UV 随蒙皮变形。接近像素分辨率极限时逐轴滤掉纹理。
            if (_WeaveStrength > 0.0)
            {
                float2 thread = uv * _WeaveDensity;
                float2 visibility = 1.0 - smoothstep(0.12, 0.45, fwidth(thread));
                // 用原有染色和缓慢变化的偏移打破等距条纹，不随屏幕位置游动。
                float2 warp = sin(thread.yx * float2(0.71, 0.53) + thread * 0.19);
                float2 phase = thread * 6.2831853 + warp * 0.95 + baseColor.rg * 5.0;
                half2 ridge = cos(phase) * visibility;
                half2 slope = sin(phase) * visibility;
                tangent += slope * (0.12 + 0.06 * ridge.yx) * _WeaveStrength;
                output.Albedo *= 1.0 + (ridge.x + ridge.y) * 0.055 * _WeaveStrength;
            }
#endif
            output.Normal = half3(tangent, sqrt(saturate(1.0 - dot(tangent, tangent))));
            half mappedSmoothness = min(saturate(1.0 - nativeNormal.a) * 0.52, _SmoothnessMax);
            output.Smoothness = lerp(_Glossiness, mappedSmoothness, _NormalWeight);
            output.Occlusion = lerp(0.64, 1.0, packed.b);
            output.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
