Shader "AnimalGame/Wolf Stroke Animation"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        [MaterialToggle] PixelSnap ("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor ("Renderer Color", Color) = (1, 1, 1, 1)
        [HideInInspector] _Flip ("Flip", Vector) = (1, 1, 1, 1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
        [PerRendererData] [HideInInspector] _StrokeEnabled ("Stroke Animation", Float) = 0
        [PerRendererData] [HideInInspector] _StrokeFlip ("Stroke Sprite Flip", Vector) = (1, 1, 0, 0)
        [PerRendererData] [HideInInspector] _StrokeWeights0 ("Weights 0–3", 2D) = "black" {}
        [PerRendererData] [HideInInspector] _StrokeWeights1 ("Weights 4–7", 2D) = "black" {}
        [PerRendererData] [HideInInspector] _StrokeRect ("Local to normalized sprite", Vector) = (1, 1, 0.5, 0.5)
        [PerRendererData] [HideInInspector] _StrokeInkRect ("Ink growth UV bounds", Vector) = (0, 0, 0, 0)
        [PerRendererData] [HideInInspector] _StrokeInkSpread ("Ink spread multiplier", Float) = 1
        [PerRendererData] [HideInInspector] _StrokeGrid ("Grid cells and inverse texture size", Vector) = (24, 64, 0.04, 0.015384615)
        [PerRendererData] [HideInInspector] _StrokeTurnCurve ("Weighted stroke turn curve", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
            // The weight grid is addressed in unflipped SpriteRenderer-local coordinates.
            "DisableBatching" = "True"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #pragma multi_compile _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA

            #include "UnitySprites.cginc"

            struct Varyings
            {
                float4 vertex : SV_POSITION;
                float2 texcoord : TEXCOORD0;
                fixed4 color : COLOR;
                float4 screenPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _StrokeWeights0;
            sampler2D _StrokeWeights1;
            float4 _StrokeRect;
            float4 _StrokeInkRect;
            float _StrokeInkSpread;
            float4 _StrokeGrid;
            float4 _StrokeTurnCurve;
            float4 _StrokeFlip;
            float4 _StrokeRowsX[8];
            float4 _StrokeRowsY[8];
            // Ten independent strips, each with seventeen pairs of endpoints.
            float4 _PounceRows[170];
            float4 _PounceUv[10];
            float _StrokeEnabled;

            #include "ViewAperture.cginc"
            float _PlayerUiClipEnabled;
            float4 _PlayerUiClipCenterPixels;
            float4 _PlayerUiClipHalfExtentsPixels;
            float _PlayerUiClipRadiusPixels;
            float _PlayerUiClipSoftnessPixels;

            float2 DeformStrokeVertex(float2 localPosition)
            {
                if (_StrokeEnabled < 0.5)
                    return localPosition;

                float2 spriteUv = saturate(localPosition * _StrokeRect.xy + _StrokeRect.zw);
                float2 gridPoint = floor(spriteUv * _StrokeGrid.xy + 0.5);
                float2 weightUv = (gridPoint + 0.5) * _StrokeGrid.zw;
                float4 lowerWeights = tex2Dlod(_StrokeWeights0, float4(weightUv, 0.0, 0.0));
                float4 upperWeights = tex2Dlod(_StrokeWeights1, float4(weightUv, 0.0, 0.0));
                float totalWeight = dot(lowerWeights + upperWeights, float4(1.0, 1.0, 1.0, 1.0));
                float3 homogeneousPoint = float3(localPosition, 1.0);
                float3 rowX = 0.0;
                float3 rowY = 0.0;
                [unroll]
                for (int i = 0; i < 4; i++)
                {
                    rowX += lowerWeights[i] * _StrokeRowsX[i].xyz + upperWeights[i] * _StrokeRowsX[i + 4].xyz;
                    rowY += lowerWeights[i] * _StrokeRowsY[i].xyz + upperWeights[i] * _StrokeRowsY[i + 4].xyz;
                }
                float2 posedVertex = totalWeight > 0.0
                    ? float2(dot(rowX, homogeneousPoint), dot(rowY, homogeneousPoint)) / totalWeight
                    : float2(dot(_StrokeRowsX[0].xyz, homogeneousPoint), dot(_StrokeRowsY[0].xyz, homogeneousPoint));
                float depth = saturate((_StrokeTurnCurve.x - posedVertex.y) * _StrokeTurnCurve.y);
                posedVertex.x += depth * depth * lerp(_StrokeTurnCurve.z, _StrokeTurnCurve.w, depth);
                return posedVertex;
            }

            Varyings Vert(appdata_t input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float4 rendererPoint = input.vertex;
                float2 flip = _StrokeEnabled >= 0.5 ? _StrokeFlip.xy : _Flip.xy;
                if (_StrokeEnabled > 1.5)
                {
                    float column = input.texcoord.x * 10.0;
                    int part = (int)floor(column);
                    float side = step(0.5, frac(column));
                    float along = 1.0 - input.texcoord.y;
                    int row = (int)floor(saturate(along) * 16.0 + 0.5);
                    float4 ends = _PounceRows[part * 17 + row];
                    rendererPoint.xy = lerp(ends.xy, ends.zw, side) * flip;
                    float4 uv = _PounceUv[part];
                    output.texcoord = lerp(uv.xy, uv.zw, float2(side, along));
                }
                else
                {
                    rendererPoint.xy = DeformStrokeVertex(rendererPoint.xy) * flip;
                    output.texcoord = input.texcoord;
                }
                output.vertex = UnityObjectToClipPos(rendererPoint);
                #ifdef PIXELSNAP_ON
                output.vertex = UnityPixelSnap(output.vertex);
                #endif
                output.color = input.color * _Color * _RendererColor;
                output.screenPosition = ComputeScreenPos(output.vertex);
                return output;
            }

            float SampleInk(float2 uv)
            {
                fixed4 sampleColor = SampleSpriteTexture(clamp(uv, _StrokeInkRect.xy, _StrokeInkRect.zw));
                return min(min(sampleColor.r, sampleColor.g), sampleColor.b) * sampleColor.a;
            }

            float SampleInkPair(float2 uv, float2 offset)
            {
                return max(SampleInk(uv - offset), SampleInk(uv + offset));
            }

            float SpreadInk(float2 uv, float2 uvDx, float2 uvDy)
            {
                float2 span = _StrokeInkRect.zw - _StrokeInkRect.xy;
                float2 uvPerPixel = sqrt(uvDx * uvDx + uvDy * uvDy);
                float inverseShortSide = max(uvPerPixel.x / span.x, uvPerPixel.y / span.y);
                float smallSprite = smoothstep(1.0 / 42.0, 1.0 / 12.0, inverseShortSide);
                // Work in screen pixels so pulled-back views keep readable ink.
                float reach = lerp(0.20, 0.74, smallSprite) * _StrokeInkSpread;
                float2 x = uvDx * reach;
                float2 y = uvDy * reach;
                float2 diagonalA = (x + y) * 0.70710678;
                float2 diagonalB = (x - y) * 0.70710678;
                float outerInk = max(max(SampleInkPair(uv, x), SampleInkPair(uv, y)),
                    max(SampleInkPair(uv, diagonalA), SampleInkPair(uv, diagonalB)));
                float innerStrength = smoothstep(0.35, 0.75, smallSprite);
                if (innerStrength > 0.0)
                {
                    // Fill the gaps between outer taps where the ink is subpixel.
                    float2 innerX = x * 0.49;
                    float2 innerY = y * 0.20;
                    float innerA = max(SampleInkPair(uv, innerX + innerY), SampleInkPair(uv, innerX - innerY));
                    innerX = x * 0.20;
                    innerY = y * 0.49;
                    float innerB = max(SampleInkPair(uv, innerX + innerY), SampleInkPair(uv, innerX - innerY));
                    outerInk = max(outerInk, max(innerA, innerB) * innerStrength);
                }
                return outerInk * 0.86;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                float2 uvDx = ddx(input.texcoord);
                float2 uvDy = ddy(input.texcoord);
                fixed4 sampleColor = SampleSpriteTexture(input.texcoord);
                if (_StrokeEnabled > 0.5 && _StrokeEnabled < 1.5
                    && _StrokeInkRect.z > _StrokeInkRect.x && _StrokeInkSpread > 0.0)
                {
                    // Brighten the ink within the existing silhouette; retain the source alpha.
                    float spread = SpreadInk(input.texcoord, uvDx, uvDy);
                    sampleColor.rgb = max(sampleColor.rgb, spread.xxx);
                }
                fixed4 color = sampleColor * input.color;
                float2 screenUv = input.screenPosition.xy / max(0.0001, input.screenPosition.w);
                float2 screenPixels = screenUv * _ScreenParams.xy;
                float radius = max(0.0, _PlayerUiClipRadiusPixels);
                float distanceFromCenter = ViewApertureDistance(screenPixels - _PlayerUiClipCenterPixels.xy,
                    radius, _PlayerUiClipHalfExtentsPixels.xy);
                float softness = max(0.001, _PlayerUiClipSoftnessPixels);
                float insideVisibility = 1.0 - smoothstep(
                    max(0.0, radius - softness), radius + softness, distanceFromCenter);
                color.a *= lerp(1.0, insideVisibility, saturate(_PlayerUiClipEnabled));
                clip(color.a - 0.001);
                return color;
            }
            ENDCG
        }
    }

    Fallback "Sprites/Default"
}
