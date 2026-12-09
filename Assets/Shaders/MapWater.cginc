#ifndef ANIMAL_GAME_MAP_WATER
#define ANIMAL_GAME_MAP_WATER
sampler2D _WaterMaskTex, _WaterUvTex, _WaterPatternTex;
float4 _WaterMaskTex_TexelSize, _WaterMaskBounds, _WaterOriginMeters;
float4 _WaterLayerOneSpeed, _WaterLayerTwoSpeed;
float _WaterEnabled, _WaterUvEnabled, _WaterTileSizeMeters, _WaterLayerTwoScale;
float _WaterWaveDistortion, _WaterWaveSpeed, _WaterWaveLengthMeters;
float _WaterFlowSpeed;

float2 RotateWaterUv(float2 value)
{
    // A fixed 23-degree turn prevents the second layer from repeatedly lining up with the first.
    return float2(
        value.x * 0.920505 - value.y * 0.390731,
        value.x * 0.390731 + value.y * 0.920505);
}

float2 DecodeWaterFlow(float4 data)
{
    // Mask packing: R = range, G = depth, B = angle, A = speed.
    // Authoring uses 256 distinct angles, with +X at byte zero.
    float angle = data.b * (255.0 / 256.0) * 6.283185307;
    return float2(cos(angle), sin(angle)) * data.a;
}

float2 WaterTexelOrigin(float2 uv, out float2 fraction)
{
    float2 pixel = uv * _WaterMaskTex_TexelSize.zw - 0.5;
    fraction = frac(pixel);
    return (floor(pixel) + 0.5) * _WaterMaskTex_TexelSize.xy;
}

float2 SampleWaterFlow(float2 origin, float2 fraction)
{
    // Decode the four angles before blending so 0/360 degrees does not introduce a reversal.
    float2 texel = _WaterMaskTex_TexelSize.xy;
    float2 a = DecodeWaterFlow(tex2Dlod(_WaterMaskTex, float4(origin, 0, 0)));
    float2 b = DecodeWaterFlow(tex2Dlod(_WaterMaskTex, float4(origin + float2(texel.x, 0), 0, 0)));
    float2 c = DecodeWaterFlow(tex2Dlod(_WaterMaskTex, float4(origin + float2(0, texel.y), 0, 0)));
    float2 d = DecodeWaterFlow(tex2Dlod(_WaterMaskTex, float4(origin + texel, 0, 0)));
    return lerp(lerp(a, b, fraction.x), lerp(c, d, fraction.x), fraction.y);
}

float2 SampleBakedWaterUv(float2 origin, float2 fraction, float2 texelMeters, out float influence)
{
    float2 texel = _WaterMaskTex_TexelSize.xy;
    float2 a = tex2Dlod(_WaterUvTex, float4(origin, 0, 0)).rg;
    float2 b = tex2Dlod(_WaterUvTex, float4(origin + float2(texel.x, 0), 0, 0)).rg;
    float2 c = tex2Dlod(_WaterUvTex, float4(origin + float2(0, texel.y), 0, 0)).rg;
    float2 d = tex2Dlod(_WaterUvTex, float4(origin + texel, 0, 0)).rg;
    influence = 0;
    if (all(a == 0) || all(b == 0) || all(c == 0) || all(d == 0)) return 0;

    // In a collapsed or folded UV quad the river stripes can expand across metres of water.
    // Measure stretch in physical units so the decision stays fixed at every zoom.
    float2 bottom = (b - a) / texelMeters.x;
    float2 top = (d - c) / texelMeters.x;
    float2 left = (c - a) / texelMeters.y;
    float2 right = (d - b) / texelMeters.y;
    float2 verticalU = float2(left.x, right.x);
    float2 verticalV = float2(left.y, right.y);
    float2 lowerArea = bottom.x * verticalV - bottom.y * verticalU;
    float2 upperArea = top.x * verticalV - top.y * verticalU;
    float orientation = sign(lowerArea.x);
    float2 area = min(lowerArea * orientation, upperArea * orientation);
    float stretch = sqrt(max(max(dot(bottom, bottom), dot(top, top)), max(dot(left, left), dot(right, right))));
    float thickness = min(area.x, area.y) / max(stretch, .001);
    influence = smoothstep(.18, .42, thickness) * (1 - smoothstep(1.7, 2.8, stretch));
    return lerp(lerp(a, b, fraction.x), lerp(c, d, fraction.x), fraction.y);
}

fixed4 SampleFlowingWaterLayer(float2 uv, float2 dx, float2 dy, float2 travel, float phase)
{
    fixed4 pattern = tex2Dgrad(_WaterPatternTex, uv - travel * phase, dx, dy);
    [branch] if (any(travel != 0))
    {
        // The sample that resets has zero weight at the wrap.
        float secondPhase = frac(phase + 0.5);
        fixed4 second = tex2Dgrad(_WaterPatternTex, uv - travel * secondPhase, dx, dy);
        pattern = lerp(pattern, second, abs(1 - 2 * phase));
    }
    return pattern;
}

fixed4 SampleWaterPattern(float2 mapMeters, float depth, float2 localFlow,
    float2 mapDx, float2 mapDy, float animationTime)
{
    float tileSize = max(0.01, _WaterTileSizeMeters);
    float2 patternDx = mapDx / tileSize;
    float2 patternDy = mapDy / tileSize;
    float secondaryScale = max(0.1, _WaterLayerTwoScale);
    float2 waveCoordinate = mapMeters / max(0.1, _WaterWaveLengthMeters);
    float2 distortion = float2(
        sin(waveCoordinate.y * 6.283185 + animationTime * _WaterWaveSpeed),
        cos(waveCoordinate.x * 6.283185 - animationTime * _WaterWaveSpeed * 0.83))
        * _WaterWaveDistortion;

    float2 primaryUv = (mapMeters + _WaterLayerOneSpeed.xy * animationTime) / tileSize + distortion;
    float2 secondaryUv = RotateWaterUv(mapMeters / tileSize * secondaryScale)
        + _WaterLayerTwoSpeed.xy * animationTime / tileSize - distortion * 0.73;

    // Bounded local advection keeps small authored speed differences from shearing indefinitely.
    // Use the continuous world-space footprint for mip selection even when the flow phase wraps.
    const float flowPeriod = 1.2;
    float phase = frac(animationTime / flowPeriod);
    float2 travel = localFlow * (max(0.0, _WaterFlowSpeed) * flowPeriod / tileSize);
    fixed4 primary = SampleFlowingWaterLayer(primaryUv, patternDx, patternDy, travel, phase);
    fixed4 secondary = SampleFlowingWaterLayer(secondaryUv,
        RotateWaterUv(patternDx * secondaryScale), RotateWaterUv(patternDy * secondaryScale),
        RotateWaterUv(travel * secondaryScale), phase);
    float secondaryStrength = 0.65;
    float combinedAlpha = 1 - (1 - primary.a) * (1 - secondary.a * secondaryStrength);
    float3 combinedRgb = max(primary.rgb, secondary.rgb * secondaryStrength);
    return fixed4(combinedRgb, combinedAlpha * lerp(0.06, 0.3, saturate(depth)));
}

fixed4 SampleWaterSurface(float2 mapMeters, float2 bakedUv, float influence, float depth,
    float2 localFlow, float2 mapDx, float2 mapDy, float animationTime)
{
    fixed4 water = 0;
    [branch] if (influence < 1)
        water = SampleWaterPattern(mapMeters, depth, localFlow, mapDx, mapDy, animationTime);
    [branch] if (influence > 0)
    {
        // In the baked chart +U follows the river, so the displacement uses speed along that axis.
        float2 downstream = float2(length(localFlow), 0);
        fixed4 chartWater = SampleWaterPattern(bakedUv, depth, downstream, mapDx, mapDy, animationTime);
        water = lerp(water, chartWater, influence);
    }
    return water;
}


fixed4 ReadMapWater(float2 tileUv, out float2 waterUv)
{
    waterUv = (tileUv - _WaterMaskBounds.xy) / _WaterMaskBounds.zw;
    float insideBounds = step(0, waterUv.x) * step(0, waterUv.y)
        * step(waterUv.x, 1) * step(waterUv.y, 1);
    return _WaterEnabled > .5 ? tex2D(_WaterMaskTex, waterUv) * insideBounds : 0;
}
// Blur only the authored water range, in physical metres, to soften land patterns
// outside the shoreline. Bounds checks prevent clamped mask edges from bleeding.
float MapShoreTerrainOpacity(float2 tileUv, float2 mapSizeMeters)
{
    if (_WaterEnabled < .5) return 1;
    float width = 1.5;
    float2 uv = (tileUv - _WaterMaskBounds.xy) / _WaterMaskBounds.zw;
    float2 radius = width / max(float2(.001, .001), mapSizeMeters * _WaterMaskBounds.zw);
    if (any(uv < -radius) || any(uv > 1 + radius)) return 1;
    float coverage = 0;
    [unroll] for (int ring = 1; ring <= 3; ring++)
    {
        float weight = ring == 1 ? .5 : (ring == 2 ? .3 : .2);
        [unroll] for (int direction = 0; direction < 8; direction++)
        {
            float angle = direction * .785398163;
            float2 sampleUv = uv + float2(cos(angle), sin(angle)) * radius * (ring / 3.0);
            float inside = step(0, sampleUv.x) * step(0, sampleUv.y)
                * step(sampleUv.x, 1) * step(sampleUv.y, 1);
            coverage += tex2Dlod(_WaterMaskTex, float4(sampleUv, 0, 0)).r * inside * weight / 8;
        }
    }
    // Reach full transparency before the actual water edge, including narrow shores.
    float landOpacity = 1 - smoothstep(0, .25, coverage);
    return landOpacity * landOpacity;
}

float3 ApplyMapWater(float3 background, float2 tileUv, float2 tileSize, float revealMask,
    float2 waterUv, fixed4 waterData, float2 mapDx, float2 mapDy, out float waterBlend)
{
    float range = smoothstep(.02, .98, waterData.r);
    waterBlend = 0;
    [branch] if (range > 0)
    {
        float2 mapMeters = tileUv * tileSize + _WaterOriginMeters.xy;
        float2 fraction;
        float2 origin = WaterTexelOrigin(waterUv, fraction);
        float2 edgeMeters = min(tileUv, 1 - tileUv) * tileSize;
        // Each baked strip has its own coordinate origin. Both sides use the same world coordinates
        // and the same base drift on the shared tile edge.
        float borderBlend = smoothstep(0, _WaterTileSizeMeters * .5, min(edgeMeters.x, edgeMeters.y));
        float influence = 0;
        float2 bakedUv = 0;
        [branch] if (_WaterUvEnabled > .5 && borderBlend > 0)
        {
            float2 texelMeters = _WaterMaskBounds.zw * _WaterMaskTex_TexelSize.xy * tileSize;
            bakedUv = SampleBakedWaterUv(origin, fraction, texelMeters, influence);
            influence *= borderBlend;
        }

        fixed4 water = 0;
        [branch] if (revealMask < 1)
            water = SampleWaterSurface(mapMeters, bakedUv, influence, waterData.g, 0, mapDx, mapDy, 0);
        [branch] if (revealMask > 0)
        {
            float2 flow = SampleWaterFlow(origin, fraction) * borderBlend;
            fixed4 moving = SampleWaterSurface(mapMeters, bakedUv, influence, waterData.g, flow, mapDx, mapDy, _Time.y);
            water = lerp(water, moving, revealMask);
        }
        waterBlend = saturate(water.a * range);
        background = lerp(background, water.rgb, waterBlend);
    }
    return background;
}

#endif
