Shader "UI/MercenaryFrostedArc"
{
    Properties
    {
        [PerRendererData] _MainTex ("Arc Mask Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (0.07, 0.075, 0.085, 0.72)
        _RimColor ("Bottom Rim Color", Color) = (0.90, 0.90, 0.88, 0.56)
        _BlurSize ("Blur Size", Range(0, 6)) = 2.6
        _RimWidth ("Bottom Rim Width", Range(0, 0.06)) = 0.022
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        GrabPass
        {
            "_MercenaryHudBlurTex"
        }

        Pass
        {
            Name "MercenaryFrostedArcPass"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float4 grabPos : TEXCOORD1;
                float4 worldPosition : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D _MercenaryHudBlurTex;
            float4 _MercenaryHudBlurTex_TexelSize;
            fixed4 _Color;
            fixed4 _RimColor;
            float _BlurSize;
            float _RimWidth;
            float4 _ClipRect;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.grabPos = ComputeGrabScreenPos(OUT.vertex);
                OUT.texcoord = v.texcoord;
                OUT.color = v.color * _Color;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                half maskSample = tex2D(_MainTex, IN.texcoord).a;
                if (maskSample <= 0.004)
                {
                    discard;
                }

                float2 grabUv = IN.grabPos.xy / max(0.0001, IN.grabPos.w);
                float2 stepUv = _MercenaryHudBlurTex_TexelSize.xy * _BlurSize;

                half3 blurCol = tex2D(_MercenaryHudBlurTex, grabUv).rgb * 0.22;
                blurCol += tex2D(_MercenaryHudBlurTex, grabUv + float2( stepUv.x, 0)).rgb * 0.12;
                blurCol += tex2D(_MercenaryHudBlurTex, grabUv + float2(-stepUv.x, 0)).rgb * 0.12;
                blurCol += tex2D(_MercenaryHudBlurTex, grabUv + float2(0,  stepUv.y)).rgb * 0.12;
                blurCol += tex2D(_MercenaryHudBlurTex, grabUv + float2(0, -stepUv.y)).rgb * 0.12;
                blurCol += tex2D(_MercenaryHudBlurTex, grabUv + float2( stepUv.x,  stepUv.y) * 1.4).rgb * 0.075;
                blurCol += tex2D(_MercenaryHudBlurTex, grabUv + float2(-stepUv.x,  stepUv.y) * 1.4).rgb * 0.075;
                blurCol += tex2D(_MercenaryHudBlurTex, grabUv + float2( stepUv.x, -stepUv.y) * 1.4).rgb * 0.075;
                blurCol += tex2D(_MercenaryHudBlurTex, grabUv + float2(-stepUv.x, -stepUv.y) * 1.4).rgb * 0.075;

                // 顶部向下轻微暗灰渐晕，同时保留磨砂玻璃透出感
                float topShade = lerp(0.86, 1.0, IN.texcoord.y);
                half3 frosted = lerp(blurCol, IN.color.rgb * topShade, IN.color.a);

                // 贴合圆弧下沿检测：向下偏移采样 Alpha，差值区域作为精细底部亮弧线
                float sampleBelow = tex2D(_MainTex, IN.texcoord - float2(0, _RimWidth)).a;
                float edgeMask = saturate((maskSample - sampleBelow) * 2.2) * smoothstep(0.0, 0.35, maskSample);
                float horzFade = smoothstep(0.02, 0.16, IN.texcoord.x) * smoothstep(0.98, 0.84, IN.texcoord.x);
                frosted = lerp(frosted, _RimColor.rgb, edgeMask * _RimColor.a * horzFade);

                half outAlpha = saturate(maskSample * 1.25);
                outAlpha *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                return fixed4(frosted, outAlpha);
            }
            ENDCG
        }
    }
}
