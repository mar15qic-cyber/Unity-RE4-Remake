Shader "UI/ScopeGlass"
{
    Properties
    {
        [PerRendererData] _MainTex ("镜片", 2D) = "white" {}
        _Housing ("实体镜筒", Float) = 0
        _Aspect ("画幅", Float) = 1.77778
        _Blur ("变焦模糊", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        GrabPass { "_ScopeGlassCapture" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex, _ScopeGlassCapture;
            #pragma target 3.0
            float _Blur, _Aspect, _Housing;

            // 圆盘采样时为高亮像素保留更多权重，让小光源在镜外形成散焦光斑。
            half3 Defocus(float2 uv, float radius)
            {
                float2 offset = float2(0.0, 1.0);
                float2 scale = radius * float2(rcp(_Aspect), 1);
                half3 sum = 0;
                half total = 0;
                [unroll]
                for (int j = 0; j < 24; ++j)
                {
                    float2 tap = uv + scale * offset * sqrt((j + 0.5) / 24.0);
                    half3 sampleColor = tex2D(_ScopeGlassCapture, saturate(tap)).rgb;
                    half light = saturate(dot(sampleColor, half3(0.213, 0.715, 0.072)));
                    half weight = 1 + 5 * light * light * light * light;
                    sum += sampleColor * weight;
                    total += weight;
                    offset = mul(float2x2(-0.73737, -0.67549, 0.67549, -0.73737), offset);
                }
                return sum / total;
            }
            struct Output
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 grab : TEXCOORD1;
            };
            Output vert(appdata_base v)
            {
                Output o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.grab = ComputeGrabScreenPos(o.pos);
                o.uv = v.texcoord.xy;
                return o;
            }
            fixed4 frag(Output i) : SV_Target
            {
                float2 uv = i.grab.xy / i.grab.w;
                float2 axis = (uv - 0.5) * float2(_Aspect, 1);
                float dist = length(axis);
                half4 glass = tex2D(_MainTex, i.uv);
                // 保留图集中的镜筒边缘，镜筒以外直接取实时画面。
                UNITY_BRANCH
                if (_Housing > 0.5 && dist > 0.449)
                {
                    // 镜筒真实内缘保留材质明暗。镜片之外封住近裁面切开的筒壁和调节座。
                    half3 scene = tex2D(_ScopeGlassCapture, uv).rgb;
                    float2 side = abs(axis);
                    float2 edge = side - float2(0.838, 0.094);
                    float knob = 1 - smoothstep(0.0, 0.009, length(max(edge, 0)) - 0.012);
                    float ring = 1 - smoothstep(0.752, 0.764, dist);
                    float cover = max(ring, knob);
                    half3 exterior = 0;
                    if (cover < 1)
                    {
                        float radius = 0.012 + 0.0015 * sin(_Time.y * 1.8 + axis.y * 5) + 0.008 * _Blur;
                        exterior = Defocus(uv, radius);
                    }
                    float topLight = saturate(0.45 + axis.y * 0.72 - axis.x * 0.32);
                    float bevel = smoothstep(0.61, 0.67, dist) * (1 - smoothstep(0.735, 0.764, dist));
                    float glint = 1 - smoothstep(0.0, 0.008, abs(dist - 0.526));
                    float rim = 1 - smoothstep(0.0, 0.009, abs(dist - 0.742));
                    float detail = dot(scene, half3(0.21,0.72,0.07));
                    float metal = 0.028 + 0.024 * topLight + 0.045 * bevel + 0.021 * detail;
                    metal += (glint * 0.34 + rim * 0.085) * topLight;
                    float rib = frac(side.x * 132);
                    float dial = 0.042 + 0.028 * (1 - smoothstep(0.03, 0.108, side.y)) + 0.018 * rib;
                    metal = lerp(dial, metal, ring);
                    half3 body = metal * half3(0.83, 0.91, 1.08);
                    float inner = smoothstep(0.45, 0.487, dist);
                    half3 lens = scene * (1 - 0.36 * inner);
                    return half4(lerp(lens, lerp(exterior, body, cover), inner), 1);
                }
                if (dist > 0.505)
                {
                    float outside = smoothstep(0.505, 0.551, dist);
                    float drift = sin(_Time.y * 1.8 + axis.y * 5.0);
                    float radius = 0.011 + 0.002 * drift + 0.008 * _Blur;
                    half3 soft = Defocus(uv, radius);
                    return half4(lerp(glass.rgb, soft, outside), 1);
                }
                UNITY_BRANCH
                if (_Blur <= 0)
                {
                    return half4(lerp(tex2D(_ScopeGlassCapture, uv).rgb, glass.rgb, glass.a), 1);
                }
                float2 d = (uv - 0.5) * 0.023 * _Blur;
                float2 r = _Blur * 0.003 * float2(_ScreenParams.y / _ScreenParams.x, 1);
                half3 c = tex2D(_ScopeGlassCapture, uv).rgb * 2;
                c += tex2D(_ScopeGlassCapture, uv + d).rgb;
                c += tex2D(_ScopeGlassCapture, uv - d).rgb;
                c += tex2D(_ScopeGlassCapture, uv + r).rgb;
                c += tex2D(_ScopeGlassCapture, uv - r).rgb;
                r.x = -r.x;
                c += tex2D(_ScopeGlassCapture, uv + r).rgb;
                c += tex2D(_ScopeGlassCapture, uv - r).rgb;
                return half4(lerp(c * 0.125, glass.rgb, glass.a), 1);
            }
            ENDCG
        }
    }
}
