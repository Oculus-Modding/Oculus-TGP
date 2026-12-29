Shader "MfdTgp/ThermalMaskBlur"
{
    Properties
    {
        _MainTex ("Mask", 2D) = "black" {}
        _Spread ("Spread", Float) = 2
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Spread;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f Vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 Frag(v2f i) : SV_Target
            {
                float2 stepUV = float2(_MainTex_TexelSize.x * _Spread, 0.0);
                float2 c = tex2D(_MainTex, i.uv).rg * 0.2270270270;
                c += tex2D(_MainTex, i.uv + stepUV * 1.0).rg * 0.1945945946;
                c += tex2D(_MainTex, i.uv - stepUV * 1.0).rg * 0.1945945946;
                c += tex2D(_MainTex, i.uv + stepUV * 2.0).rg * 0.1216216216;
                c += tex2D(_MainTex, i.uv - stepUV * 2.0).rg * 0.1216216216;
                c += tex2D(_MainTex, i.uv + stepUV * 3.0).rg * 0.0540540541;
                c += tex2D(_MainTex, i.uv - stepUV * 3.0).rg * 0.0540540541;
                c += tex2D(_MainTex, i.uv + stepUV * 4.0).rg * 0.0162162162;
                c += tex2D(_MainTex, i.uv - stepUV * 4.0).rg * 0.0162162162;
                return float4(c, 0.0, 1.0);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Spread;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f Vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 Frag(v2f i) : SV_Target
            {
                float2 stepUV = float2(0.0, _MainTex_TexelSize.y * _Spread);
                float2 c = tex2D(_MainTex, i.uv).rg * 0.2270270270;
                c += tex2D(_MainTex, i.uv + stepUV * 1.0).rg * 0.1945945946;
                c += tex2D(_MainTex, i.uv - stepUV * 1.0).rg * 0.1945945946;
                c += tex2D(_MainTex, i.uv + stepUV * 2.0).rg * 0.1216216216;
                c += tex2D(_MainTex, i.uv - stepUV * 2.0).rg * 0.1216216216;
                c += tex2D(_MainTex, i.uv + stepUV * 3.0).rg * 0.0540540541;
                c += tex2D(_MainTex, i.uv - stepUV * 3.0).rg * 0.0540540541;
                c += tex2D(_MainTex, i.uv + stepUV * 4.0).rg * 0.0162162162;
                c += tex2D(_MainTex, i.uv - stepUV * 4.0).rg * 0.0162162162;
                return float4(c, 0.0, 1.0);
            }
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f Vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 Frag(v2f i) : SV_Target
            {
                float2 o = _MainTex_TexelSize.xy;
                float2 c = tex2D(_MainTex, i.uv + float2(o.x, o.y)).rg;
                c += tex2D(_MainTex, i.uv + float2(-o.x, o.y)).rg;
                c += tex2D(_MainTex, i.uv + float2(o.x, -o.y)).rg;
                c += tex2D(_MainTex, i.uv + float2(-o.x, -o.y)).rg;
                return float4(c * 0.25, 0.0, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
