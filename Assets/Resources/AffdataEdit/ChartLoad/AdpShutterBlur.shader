Shader "Hidden/AffdataEdit/Chart Load Shutter Blur"
{
    Properties
    {
        _MainTex ("Screen Capture", 2D) = "black" {}
        _BlurStep ("Blur Step", Float) = 1.5
        _BlurAxis ("Blur Axis", Vector) = (1, 0, 0, 0)
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize, _BlurAxis;
            float _BlurStep;

            float4 Frag(v2f_img input) : SV_Target
            {
                float2 uv = input.uv;
                float2 delta = _MainTex_TexelSize.xy * _BlurAxis.xy * _BlurStep;
                float3 color = tex2D(_MainTex, uv).rgb * 0.227027;
                color += (tex2D(_MainTex, uv + delta).rgb + tex2D(_MainTex, uv - delta).rgb) * 0.194595;
                color += (tex2D(_MainTex, uv + 2 * delta).rgb + tex2D(_MainTex, uv - 2 * delta).rgb) * 0.121622;
                color += (tex2D(_MainTex, uv + 3 * delta).rgb + tex2D(_MainTex, uv - 3 * delta).rgb) * 0.054054;
                color += (tex2D(_MainTex, uv + 4 * delta).rgb + tex2D(_MainTex, uv - 4 * delta).rgb) * 0.016216;
                return float4(color, 1);
            }
            ENDHLSL
        }
    }
}
