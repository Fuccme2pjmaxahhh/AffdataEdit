Shader "Hidden/AffdataEdit/Chart Load Shutter"
{
    Properties
    {
        _MainTex ("Transition Background", 2D) = "black" {}
        _Progress ("Progress", Float) = 0
        _OutTransition ("Out Transition", Float) = 0
        _SelectionRandomness ("Selection Randomness", Float) = 1
        _Aspect ("Target Aspect", Float) = 1.7777778
        _Brightness ("Background Brightness", Float) = 0.6
        _Vignette ("Vignette", Float) = 0.35
        _GridColor ("Grid Line Color", Color) = (0.55, 0.85, 0.9, 0.22)
        _GridPixels ("Grid Line Half Width (px)", Float) = 0.5
        _CellShade ("Cell Shade Variation", Float) = 0.18
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Progress, _OutTransition, _SelectionRandomness, _Aspect;
            float _Brightness, _Vignette, _GridPixels, _CellShade;
            float4 _GridColor;

            float3 TriangleCell(float2 uv, float2 scale, out float3 edges)
            {
                float2 p = (uv - 0.5) * scale + float2(0.5, 0.288733006);
                float3 lattice = float3(p.x - p.y * 0.57735002, p.y * 1.15470099, -p.x - p.y * 0.57735002);
                edges = frac(lattice);
                float3 cell = floor(lattice + float3(0, 0, 1));
                if (dot(edges, edges) > 1)
                {
                    edges = 1 - edges;
                    cell += 1;
                }
                return cell;
            }

            float CellRandom(float3 cell)
            {
                float2 wave = float2(dot(cell.xy, float2(12.9898005, 78.2330017)),
                    dot(cell.yz, float2(12.9898005, 78.2330017)));
                float2 parts = frac(sin(wave) * 43758.5469);
                return parts.x + parts.y;
            }

            float Minimum(float3 value) { return min(value.x, min(value.y, value.z)); }
            float Maximum(float3 value) { return max(value.x, max(value.y, value.z)); }

            float Coverage(float size, float3 edges, float3 edgeWidth)
            {
                if (size <= 0) return 0;
                if (size >= 1) return 1;
                float3 inner = edges - (1 - size) * 0.333332986;
                float3 outer = (0.333332986 + size * 0.665666997) - edges;
                return saturate(Minimum(min(inner, outer) / edgeWidth) + 0.5);
            }

            float4 Frag(v2f_img input) : SV_Target
            {
                float2 uv = input.uv;
                float2 scale = float2(max(_Aspect, 0.01) * 7, 7);
                float3 edges;
                float3 cell = TriangleCell(uv, scale, edges);
                float noise = CellRandom(cell) * _SelectionRandomness;
                float2 dx = ddx(uv);
                float2 dy = ddy(uv);
                float2 pixel = abs(dx) + abs(dy);
                float sideWidth = pixel.x * scale.x + pixel.y * 4.04145;
                float3 edgeWidth = max(float3(sideWidth, pixel.y * 8.08290672, sideWidth), 0.000001);
                float distance = length(cell) - (_Progress * 1.95 - 0.25) * 15;
                float timing = distance - (distance - noise * 0.5) * 0.72 + 1.25;
                float shape = timing <= 0 ? 0 : exp2((timing * 0.444444001 - 1) * 10);
                float opacity = Coverage(1.01 - shape, edges, edgeWidth);
                float fringe = Coverage(1.05 - shape, edges, edgeWidth) - opacity;
                float3 edgeDistance = edges / edgeWidth;
                if (Minimum(edgeDistance) < 0.5)
                {
                    float neighborhood = 0;
                    [unroll] for (int y = 0; y < 4; y++)
                    {
                        [unroll] for (int x = 0; x < 4; x++)
                        {
                            float3 sampleEdges;
                            float2 offset = ((float)x * 0.25 - 0.375) * dx + ((float)y * 0.25 - 0.375) * dy;
                            neighborhood += CellRandom(TriangleCell(uv + offset, scale, sampleEdges));
                        }
                    }
                    noise = neighborhood * (_SelectionRandomness / 16);
                }

                float2 center = (uv - 0.5) * float2(_Aspect * 0.5625, 1);
                float3 color = tex2D(_MainTex, uv).rgb * _Brightness * saturate(1 - 2 * _Vignette * dot(center, center));
                color *= 1 + (noise - 1) * _CellShade;
                float pixels = max(_GridPixels, 0.0001);
                float3 low = clamp((edgeDistance - 0.5) / pixels, -1, 1);
                float3 high = min((edgeDistance + 0.5) / pixels, 1);
                float grid = saturate(Maximum((high - 0.5 * high * high - low + 0.5 * low * abs(low)) * pixels));
                color = lerp(color, _GridColor.rgb, grid * _GridColor.a);
                float4 result = lerp(float4(color, 1), float4(0.260591, 0.301887006, 0.301887006, 0.709803998), abs(fringe));
                result.a *= _OutTransition == 0 ? opacity : 1 - opacity;
                if (_Progress >= 1)
                    result.a = 1 - _OutTransition;
                return result;
            }
            ENDHLSL
        }
    }
}
