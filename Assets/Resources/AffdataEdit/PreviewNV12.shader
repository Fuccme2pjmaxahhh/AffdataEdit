Shader "Hidden/AffdataEdit/PreviewNV12"
{
    Properties { _MainTex ("Source", 2D) = "black" {} }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            Texture2D<float4> _MainTex;
            int _SourceHeight;

            // One RGBA8 texel stores four consecutive bytes of limited-range BT.709 NV12.
            float3 rgb(int x, int y)
            {
                return _MainTex.Load(int3(x, _SourceHeight - 1 - y, 0)).rgb;
            }

            float luma(float3 c)
            {
                return (16.0 + 219.0 * dot(c, float3(0.2126, 0.7152, 0.0722))) / 255.0;
            }

            float2 chroma(int x, int y)
            {
                float3 c = 0.25 * (rgb(x,y) + rgb(x+1,y) + rgb(x,y+1) + rgb(x+1,y+1));
                return (128.0 + 224.0 * float2(dot(c,float3(-0.114572,-0.385428,0.5)),
                    dot(c,float3(0.5,-0.454153,-0.045847)))) / 255.0;
            }

            float4 frag(v2f_img input) : SV_Target
            {
                int x = 4 * (int)input.pos.x;
                int row = (int)input.pos.y;
                int height = _SourceHeight;
                if (row < height)
                    return float4(luma(rgb(x,row)), luma(rgb(x+1,row)), luma(rgb(x+2,row)), luma(rgb(x+3,row)));
                int y = (row - height) * 2;
                return float4(chroma(x,y), chroma(x+2,y));
            }
            ENDCG
        }
    }
    Fallback Off
}
