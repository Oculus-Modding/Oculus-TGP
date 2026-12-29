Shader "MfdTgp/Meter"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "UnityCG.cginc"
            #include "MfdTgpCloud.hlsl"

            sampler2D _MainTex;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = UnityObjectToClipPos(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float4 color = tex2D(_MainTex, input.uv);
                float cold = MfdTgpGroundColdWeight(input.uv);
                float coldKeep = 1.0 - cold;
                // Match the feed shader: cooling attenuates the linear scene
                // once before the auto-exposure solver applies exposure and
                // tone.
                return float4(max(color.rgb, 0.0) * coldKeep, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
