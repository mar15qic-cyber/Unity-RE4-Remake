Shader "Particles/MercenaryMayhemFlow"
{
    Properties
    {
        _MainTex ("主烟雾/粒子贴图", 2D) = "white" {}
        _FlowTex ("焦散流场扰动图(Alpha)", 2D) = "white" {}
        _CoreColor ("内芯电紫色", Color) = (0.56, 0.36, 1.0, 1.0)
        _EdgeColor ("外缘深靛蓝紫", Color) = (0.14, 0.10, 0.42, 1.0)
        _Intensity ("亮度强度", Range(0.1, 4.0)) = 1.25
        _ScrollSpeed ("流动速度 (XY主, ZW扰动)", Vector) = (0.18, 0.45, -0.26, 0.34)
        _DistortStrength ("扰动幅度", Range(0.0, 0.4)) = 0.08
        _Tiles ("序列帧行列 (X主,Y主,Z焦散,W焦散)", Vector) = (8, 8, 1, 1)
        _VisibilityScale ("瞄准可见度缩放", Range(0.0, 1.0)) = 1.0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 10
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
        }

        Blend [_SrcBlend] [_DstBlend]
        Cull Off
        Lighting Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_particles
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _FlowTex;
            float4 _FlowTex_ST;
            fixed4 _CoreColor;
            fixed4 _EdgeColor;
            float _Intensity;
            float4 _ScrollSpeed;
            float _DistortStrength;
            float4 _Tiles;
            float _VisibilityScale;

            v2f vert(appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 tilesMain = max(_Tiles.xy, float2(1.0, 1.0));
                float2 tileIndex = floor(i.texcoord * tilesMain);
                float2 cellLocal = frac(i.texcoord * tilesMain);

                float2 flowUvA = cellLocal * _FlowTex_ST.xy + _Time.y * _ScrollSpeed.zw;
                float2 flowUvB = cellLocal * (_FlowTex_ST.xy * 1.45) + float2(-_Time.y * _ScrollSpeed.z * 0.65, _Time.y * _ScrollSpeed.w * 0.85);
                float causticA = tex2D(_FlowTex, flowUvA).a;
                float causticB = tex2D(_FlowTex, flowUvB).a;
                float causticMask = saturate(causticA * 0.62 + causticB * 0.52);

                float2 flowOffset = (float2(causticA, causticB) - 0.5) * (_DistortStrength * 2.0);
                flowOffset += float2(_ScrollSpeed.x * 0.06 * sin(_Time.y * 2.2 + cellLocal.y * 4.0), _ScrollSpeed.y * 0.06 * cos(_Time.y * 1.8 + cellLocal.x * 4.0));
                float2 distortedLocal = clamp(cellLocal + flowOffset, float2(0.015, 0.015), float2(0.985, 0.985));
                float2 sampleUv = (tileIndex + distortedLocal) / tilesMain;

                fixed4 mainCol = tex2D(_MainTex, sampleUv);
                float smokeShape = mainCol.a;
                float smokeBody = saturate((mainCol.r - 0.30) * 2.4);

                float2 softBox = smoothstep(0.0, 0.14, cellLocal) * smoothstep(1.0, 0.86, cellLocal);
                float edgeSoftness = softBox.x * softBox.y;

                float coreFactor = saturate(smokeBody * 0.58 + causticMask * 0.62);
                fixed3 tintRgb = lerp(_EdgeColor.rgb, _CoreColor.rgb, coreFactor);

                fixed4 col;
                col.rgb = tintRgb * i.color.rgb * _Intensity * (0.72 + 0.52 * causticMask);
                col.a = saturate(smokeShape * i.color.a * edgeSoftness * (0.58 + 0.56 * causticMask) * _VisibilityScale);
                return col;
            }
            ENDCG
        }
    }
}
