Shader "Village/UI/PrologueSmokeBackdrop"
{
    Properties
    {
        [PerRendererData] _MainTex ("纹理", 2D) = "white" {}
        _SmokeTime ("烟雾时间", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            struct VertexData
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct Interpolator
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            float _SmokeTime;

            Interpolator Vert(VertexData input)
            {
                Interpolator output;
                output.position = UnityObjectToClipPos(input.position);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            float Hash(float2 cell)
            {
                float3 position = frac(float3(cell.xyx) * .1031);
                position += dot(position, position.yzx + 33.33);
                return frac((position.x + position.y) * position.z);
            }

            float Noise(float2 position)
            {
                float2 cell = floor(position);
                float2 local = frac(position);
                float2 blend = local * local * (3.0 - 2.0 * local);
                float bottom = lerp(Hash(cell), Hash(cell + float2(1, 0)), blend.x);
                float top = lerp(Hash(cell + float2(0, 1)), Hash(cell + float2(1, 1)), blend.x);
                return lerp(bottom, top, blend.y);
            }

            float Fractal(float2 position)
            {
                const float2x2 turn = float2x2(.82, -.57, .57, .82);
                float field = .52 * Noise(position);
                position = mul(turn, position) * 2.07 + float2(12.1, 2.7);
                field += .26 * Noise(position);
                position = mul(turn, position) * 2.11 + float2(3.6, 9.3);
                field += .13 * Noise(position);
                position = mul(turn, position) * 2.12 + float2(5.2, 7.1);
                field += .06 * Noise(position);
                field += .03 * Noise(position * 2.08 + float2(4.2, 7.8));
                return field;
            }

            fixed4 Frag(Interpolator input) : SV_Target
            {
                float2 uv = input.uv;
                float t = _SmokeTime;
                float2 drift = float2(.095, .043) * t;
                float2 coarse = uv * float2(5.0, 4.4) - drift;
                float2 warp = float2(Fractal(coarse + float2(2.4, 3.6)), Fractal(coarse + float2(7.8, 1.2)));
                float2 flow = coarse + (warp - .5) * 1.75;
                float depth = Fractal(flow);
                float filament = Fractal(flow * float2(1.75, 3.4) + float2(4.2, -.10 * t));

                float center = .34 + .17 * uv.x + .075 * sin(uv.x * 5.5 + t * .13);
                float bodyDistance = (uv.y - center - .15 * (warp.y - .5)) / .23;
                float curlDistance = (uv.y - center - .16 - .29 * (warp.x - .5)) / .13;
                float body = exp(-bodyDistance * bodyDistance);
                float curl = exp(-curlDistance * curlDistance);
                float outline = smoothstep(.00, .15, uv.x) * (1.0 - smoothstep(.66, .98, uv.x));
                outline *= smoothstep(.02, .12, uv.y) * (1.0 - smoothstep(.74, 1.0, uv.y));

                float mass = pow(smoothstep(.27, .78, depth), 1.35);
                float detail = pow(smoothstep(.25, .75, filament), 1.85);
                float opacity = outline * (body * mass * .33 + curl * detail * .14);
                fixed3 tint = lerp(float3(.24, .235, .22), float3(.40, .39, .36), depth);
                return fixed4(tint * input.color.rgb, opacity * input.color.a);
            }
            ENDCG
        }
    }
}
