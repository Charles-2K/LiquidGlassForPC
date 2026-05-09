#pragma once

namespace {

constexpr const char* kCopyShader = R"(
Texture2D sourceTexture : register(t0);
SamplerState sourceSampler : register(s0);

cbuffer MaterialConstants : register(b0) {
  float4 materialSize_panelOrigin;
  float4 panelSize_radius_mode;
  float4 blur_sat_exp_tint;
  float4 liquidParams;
  float4 sourceSize_targetSize;
  float4 sourceOrigin_sourceSize;
};

struct VsOut {
  float4 position : SV_Position;
  float2 uv : TEXCOORD0;
};

VsOut VSMain(uint vertexId : SV_VertexID) {
  float2 positions[3] = {
    float2(-1.0, -1.0),
    float2(-1.0,  3.0),
    float2( 3.0, -1.0)
  };
  float2 uvs[3] = {
    float2(0.0, 1.0),
    float2(0.0, -1.0),
    float2(2.0, 1.0)
  };

  VsOut output;
  output.position = float4(positions[vertexId], 0.0, 1.0);
  output.uv = uvs[vertexId];
  return output;
}

float roundedRectDistance(float2 p, float2 halfSize, float radius) {
  float2 q = abs(p) - halfSize + radius;
  return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

float2 roundedRectDistanceGradient(float2 p, float2 halfSize, float radius) {
  float2 corner = abs(p) - (halfSize - float2(radius, radius));
  if (corner.x >= 0.0 || corner.y >= 0.0) {
    float2 outside = max(corner, 0.0);
    float lenSq = max(dot(outside, outside), 0.000001);
    return sign(p) * (outside * rsqrt(lenSq));
  }

  float gradX = step(corner.y, corner.x);
  return sign(p) * float2(gradX, 1.0 - gradX);
}

float roundedRectCoverage(float2 p, float2 halfSize, float radius) {
  float2 sampleOffsets[4] = {
    float2(-0.25, -0.25),
    float2( 0.25, -0.25),
    float2(-0.25,  0.25),
    float2( 0.25,  0.25)
  };
  float coverage = 0.0;

  [unroll]
  for (int i = 0; i < 4; ++i) {
    float sampleSd = roundedRectDistance(p + sampleOffsets[i], halfSize, radius);
    coverage += smoothstep(0.5, -0.5, sampleSd);
  }

  return coverage * 0.25;
}

float circleMap(float value) {
  value = saturate(value);
  return 1.0 - sqrt(saturate(1.0 - value * value));
}

float3 adjustMaterialColor(float3 color, float saturation, float exposure, float tintAlpha, float contrast) {
  float luma = dot(color, float3(0.2126, 0.7152, 0.0722));
  color = lerp(float3(luma, luma, luma), color, saturation);
  color *= (1.0 + exposure);
  color = (color - 0.5) * max(contrast, 0.0) + 0.5;
  color = lerp(color, float3(1.0, 1.0, 1.0), saturate(tintAlpha));
  return saturate(color);
}

float dualFilterOffset() {
  return clamp(blur_sat_exp_tint.x / 16.0, 0.75, 2.5);
}

float3 sampleDualDownsample(float2 uv) {
  float2 texel = 1.0 / sourceSize_targetSize.xy;
  float2 halfpixel = texel * (0.5 * dualFilterOffset());
  float3 sum = sourceTexture.Sample(sourceSampler, uv).rgb * 4.0;

  sum += sourceTexture.Sample(sourceSampler, uv - halfpixel).rgb;
  sum += sourceTexture.Sample(sourceSampler, uv + halfpixel).rgb;
  sum += sourceTexture.Sample(sourceSampler, uv + float2( halfpixel.x, -halfpixel.y)).rgb;
  sum += sourceTexture.Sample(sourceSampler, uv + float2(-halfpixel.x,  halfpixel.y)).rgb;

  return sum / 8.0;
}

float3 sampleDualUpsample(float2 uv) {
  float2 texel = 1.0 / sourceSize_targetSize.xy;
  float2 halfpixel = texel * (0.5 * dualFilterOffset());
  float3 sum = float3(0.0, 0.0, 0.0);

  sum += sourceTexture.Sample(sourceSampler, uv + float2(-halfpixel.x * 2.0, 0.0)).rgb;
  sum += sourceTexture.Sample(sourceSampler, uv + float2(-halfpixel.x, halfpixel.y)).rgb * 2.0;
  sum += sourceTexture.Sample(sourceSampler, uv + float2(0.0, halfpixel.y * 2.0)).rgb;
  sum += sourceTexture.Sample(sourceSampler, uv + float2(halfpixel.x, halfpixel.y)).rgb * 2.0;
  sum += sourceTexture.Sample(sourceSampler, uv + float2(halfpixel.x * 2.0, 0.0)).rgb;
  sum += sourceTexture.Sample(sourceSampler, uv + float2(halfpixel.x, -halfpixel.y)).rgb * 2.0;
  sum += sourceTexture.Sample(sourceSampler, uv + float2(0.0, -halfpixel.y * 2.0)).rgb;
  sum += sourceTexture.Sample(sourceSampler, uv + float2(-halfpixel.x, -halfpixel.y)).rgb * 2.0;

  return sum / 12.0;
}

float cssBoxRadius() {
  return clamp(floor(blur_sat_exp_tint.x * 0.94 + 0.5), 1.0, 64.0);
}

float3 sampleCssBoxBlur(float2 uv, float2 axis) {
  float2 texel = axis / sourceSize_targetSize.xy;
  float radius = cssBoxRadius();
  float count = 0.0;
  float3 sum = float3(0.0, 0.0, 0.0);

  [loop]
  for (int i = -64; i <= 64; ++i) {
    float fi = (float)i;
    if (abs(fi) <= radius) {
      sum += sourceTexture.SampleLevel(sourceSampler, uv + texel * fi, 0.0).rgb;
      count += 1.0;
    }
  }

  return sum / max(count, 1.0);
}

float3 sampleGaussianBlur(float2 uv, float2 axis) {
  float sigma = max(blur_sat_exp_tint.x, 0.5);
  float radius = clamp(ceil(sigma * 3.0), 1.0, 64.0);
  float2 texel = axis / sourceSize_targetSize.xy;
  float weightSum = 0.0;
  float3 sum = float3(0.0, 0.0, 0.0);

  [loop]
  for (int i = -64; i <= 64; ++i) {
    float fi = (float)i;
    if (abs(fi) <= radius) {
      float weight = exp(-0.5 * fi * fi / (sigma * sigma));
      sum += sourceTexture.SampleLevel(sourceSampler, uv + texel * fi, 0.0).rgb * weight;
      weightSum += weight;
    }
  }

  return sum / max(weightSum, 0.000001);
}

float4 PSDownsample(VsOut input) : SV_Target {
  return float4(sampleDualDownsample(input.uv), 1.0);
}

float4 PSUpsample(VsOut input) : SV_Target {
  return float4(sampleDualUpsample(input.uv), 1.0);
}

float4 PSBoxBlurHorizontal(VsOut input) : SV_Target {
  return float4(sampleCssBoxBlur(input.uv, float2(1.0, 0.0)), 1.0);
}

float4 PSBoxBlurVertical(VsOut input) : SV_Target {
  return float4(sampleCssBoxBlur(input.uv, float2(0.0, 1.0)), 1.0);
}

float4 PSGaussianHorizontal(VsOut input) : SV_Target {
  return float4(sampleGaussianBlur(input.uv, float2(1.0, 0.0)), 1.0);
}

float4 PSGaussianVertical(VsOut input) : SV_Target {
  return float4(sampleGaussianBlur(input.uv, float2(0.0, 1.0)), 1.0);
}

float4 PSCopy(VsOut input) : SV_Target {
  return sourceTexture.Sample(sourceSampler, input.uv);
}

float4 PSMain(VsOut input) : SV_Target {
  float2 materialSize = materialSize_panelOrigin.xy;
  float2 panelOrigin = materialSize_panelOrigin.zw;
  float2 panelSize = panelSize_radius_mode.xy;
  float radius = panelSize_radius_mode.z;
  float mode = panelSize_radius_mode.w;
  float saturation = blur_sat_exp_tint.y;
  float exposure = blur_sat_exp_tint.z;
  float tintAlpha = blur_sat_exp_tint.w;
  float contrast = liquidParams.w;
  float2 sourceOrigin = sourceOrigin_sourceSize.xy;
  float2 localSourceSize = max(sourceOrigin_sourceSize.zw, float2(1.0, 1.0));

  float2 pixel = input.uv * materialSize;
  float2 center = panelOrigin + panelSize * 0.5;
  float2 p = pixel - center;
  float2 halfSize = panelSize * 0.5;
  float sd = roundedRectDistance(p, halfSize, radius);
  float alpha = roundedRectCoverage(p, halfSize, radius);
  if (alpha <= 0.001) {
    return float4(0.0, 0.0, 0.0, 0.0);
  }

  float2 samplePixel = pixel - sourceOrigin;
  float edge = 0.0;
  if (mode < 0.5) {
    float refHeight = liquidParams.x;
    float refAmount = liquidParams.y;
    edge = (sd <= 0.0 && -sd < refHeight) ? (1.0 + sd / refHeight) : 0.0;
    float depth = liquidParams.z;
    float gradRadius = min(radius * 1.5, min(halfSize.x, halfSize.y));
    float2 normal = roundedRectDistanceGradient(p, halfSize, gradRadius);
    if (depth > 0.0) {
      normal = normalize(normal + depth * normalize(p + float2(0.0001, 0.0001)));
    }
    float displacement = -circleMap(edge) * refAmount;
    samplePixel += normal * displacement;
  }

  float2 uv = samplePixel / localSourceSize;
  float3 color =
    blur_sat_exp_tint.x <= 0.001
      ? sourceTexture.Sample(sourceSampler, uv).rgb
      : sampleDualUpsample(uv);
  color = adjustMaterialColor(color, saturation, exposure, tintAlpha, contrast);

  color = saturate(color);
  return float4(color * alpha, alpha);
}
)";

}
