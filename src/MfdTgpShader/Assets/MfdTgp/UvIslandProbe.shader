Shader "MfdTgp/UvIslandProbe"
{
    SubShader
    {
        Tags
        {
            "Queue" = "Overlay"
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
            "DisableBatching" = "True"
        }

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
                // Rasterise directly in UV space. This works for meshes whose
                // vertex data is not readable from C#.
                output.positionCS = float4(
                    input.uv.x * 2.0 - 1.0,
                    input.uv.y * 2.0 - 1.0,
                    0.0,
                    1.0);
                output.uv = input.uv;
                return output;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                // R/G carry the exact UV; B marks covered pixels and A lets
                // the CPU reject the cleared background.
                return fixed4(input.uv.x, input.uv.y, 0.5, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
