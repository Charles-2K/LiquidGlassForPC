using System;

namespace LiquidGlassForPC;

// Pure CPU-side liquid glass material helpers. Mirrors what the GPU presenter
// does, useful for offline/recording compositing or for consumers that need
// to reproduce the look outside DirectComposition.
internal static class LiquidGlassShader
{
    public static byte[] ApplyLiquidGlassPanelPass(
        byte[] source,
        int width,
        int height,
        int rectX,
        int rectY,
        int rectWidth,
        int rectHeight,
        float radius,
        float refractionHeight,
        float refractionAmount,
        float depthEffect,
        float chromaticAberration,
        byte noiseStrength)
    {
        byte[] output = (byte[])source.Clone();
        int left = Math.Max(0, rectX);
        int top = Math.Max(0, rectY);
        int right = Math.Min(width, rectX + rectWidth);
        int bottom = Math.Min(height, rectY + rectHeight);
        if (left >= right || top >= bottom)
        {
            return output;
        }

        float halfW = rectWidth * 0.5f;
        float halfH = rectHeight * 0.5f;
        float centerX = rectX + halfW;
        float centerY = rectY + halfH;
        float maxRadius = MathF.Min(radius, MathF.Min(halfW, halfH));
        float gradRadius = MathF.Min(maxRadius * 1.5f, MathF.Min(halfW, halfH));

        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                float px = x + 0.5f;
                float py = y + 0.5f;
                float cx = px - centerX;
                float cy = py - centerY;
                float sd = SdRoundedRect(cx, cy, halfW, halfH, maxRadius);
                float coverage = RoundedRectCoverage(cx, cy, halfW, halfH, maxRadius);
                int i = (y * width + x) * 4;

                if (coverage <= 0.0f)
                {
                    output[i + 0] = 0;
                    output[i + 1] = 0;
                    output[i + 2] = 0;
                    output[i + 3] = 0;
                    continue;
                }

                float sampleX = px;
                float sampleY = py;
                float edgeIntensity = 0.0f;
                if (sd <= 0.0f && -sd < refractionHeight)
                {
                    edgeIntensity = 1.0f - (-sd / refractionHeight);
                    float displacement = -CircleMap(edgeIntensity) * refractionAmount;
                    (float gx, float gy) = GradSdRoundedRect(cx, cy, halfW, halfH, gradRadius);
                    (float dx, float dy) = Normalize(cx, cy);
                    (gx, gy) = Normalize(gx + depthEffect * dx, gy + depthEffect * dy);
                    sampleX = px + displacement * gx;
                    sampleY = py + displacement * gy;
                }

                SampleBgra(source, width, height, sampleX, sampleY, out float b, out float g, out float r, out float a);

                if (edgeIntensity > 0.0f && chromaticAberration > 0.0f)
                {
                    (float gx, float gy) = GradSdRoundedRect(cx, cy, halfW, halfH, gradRadius);
                    float dispersion = CircleMap(edgeIntensity) * refractionAmount * chromaticAberration;
                    SampleBgra(source, width, height, sampleX + dispersion * gx, sampleY + dispersion * gy, out _, out _, out float splitR, out _);
                    SampleBgra(source, width, height, sampleX - dispersion * gx, sampleY - dispersion * gy, out float splitB, out _, out _, out _);
                    r = splitR;
                    b = splitB;
                }

                int noise = (((x * 73856093) ^ (y * 19349663)) & 255) - 128;
                float noiseDelta = noise * noiseStrength / 128.0f;
                float highlight = edgeIntensity * Math.Clamp((-cy / Math.Max(1.0f, halfH) + -cx / Math.Max(1.0f, halfW)) * 0.20f + 0.08f, 0.0f, 0.18f) * 255.0f;

                output[i + 0] = ToPremulByte(b + noiseDelta + highlight, coverage);
                output[i + 1] = ToPremulByte(g + noiseDelta + highlight, coverage);
                output[i + 2] = ToPremulByte(r + noiseDelta + highlight, coverage);
                output[i + 3] = (byte)Math.Clamp((int)Math.Round(a * coverage), 0, 255);
            }
        }

        return output;
    }

    public static void ApplyRoundedPanelAlphaMask(byte[] pixels, int width, int height, int rectX, int rectY, int rectWidth, int rectHeight, float radius)
    {
        int left = Math.Max(0, rectX);
        int top = Math.Max(0, rectY);
        int right = Math.Min(width, rectX + rectWidth);
        int bottom = Math.Min(height, rectY + rectHeight);
        if (left >= right || top >= bottom)
        {
            return;
        }

        float halfW = rectWidth * 0.5f;
        float halfH = rectHeight * 0.5f;
        float centerX = rectX + halfW;
        float centerY = rectY + halfH;
        float maxRadius = MathF.Min(radius, MathF.Min(halfW, halfH));

        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                float px = x + 0.5f;
                float py = y + 0.5f;
                float coverage = RoundedRectCoverage(px - centerX, py - centerY, halfW, halfH, maxRadius);
                int i = (y * width + x) * 4;
                pixels[i + 0] = ToPremulByte(pixels[i + 0], coverage);
                pixels[i + 1] = ToPremulByte(pixels[i + 1], coverage);
                pixels[i + 2] = ToPremulByte(pixels[i + 2], coverage);
                pixels[i + 3] = (byte)Math.Clamp((int)Math.Round(pixels[i + 3] * coverage), 0, 255);
            }
        }
    }

    public static void ApplyNoise(byte[] pixels, int width, byte noiseStrength)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int pixel = i / 4;
            int x = pixel % width;
            int y = pixel / width;
            int noise = (((x * 73856093) ^ (y * 19349663)) & 255) - 128;
            int delta = noise * noiseStrength / 128;
            pixels[i + 0] = ApplyDelta(pixels[i + 0], delta);
            pixels[i + 1] = ApplyDelta(pixels[i + 1], delta);
            pixels[i + 2] = ApplyDelta(pixels[i + 2], delta);
        }
    }

    public static float SdRoundedRect(float cx, float cy, float halfW, float halfH, float radius)
    {
        float qx = MathF.Abs(cx) - (halfW - radius);
        float qy = MathF.Abs(cy) - (halfH - radius);
        float outsideX = MathF.Max(qx, 0.0f);
        float outsideY = MathF.Max(qy, 0.0f);
        float outside = MathF.Sqrt(outsideX * outsideX + outsideY * outsideY) - radius;
        float inside = MathF.Min(MathF.Max(qx, qy), 0.0f);
        return outside + inside;
    }

    public static (float X, float Y) GradSdRoundedRect(float cx, float cy, float halfW, float halfH, float radius)
    {
        float qx = MathF.Abs(cx) - (halfW - radius);
        float qy = MathF.Abs(cy) - (halfH - radius);
        if (qx >= 0.0f || qy >= 0.0f)
        {
            return Normalize(MathF.Sign(cx) * MathF.Max(qx, 0.0f), MathF.Sign(cy) * MathF.Max(qy, 0.0f));
        }

        float gradX = qy <= qx ? 1.0f : 0.0f;
        return (MathF.Sign(cx) * gradX, MathF.Sign(cy) * (1.0f - gradX));
    }

    public static float RoundedRectCoverage(float cx, float cy, float halfW, float halfH, float radius)
    {
        float coverage = 0.0f;
        coverage += 1.0f - SmoothStep(-0.5f, 0.5f, SdRoundedRect(cx - 0.25f, cy - 0.25f, halfW, halfH, radius));
        coverage += 1.0f - SmoothStep(-0.5f, 0.5f, SdRoundedRect(cx + 0.25f, cy - 0.25f, halfW, halfH, radius));
        coverage += 1.0f - SmoothStep(-0.5f, 0.5f, SdRoundedRect(cx - 0.25f, cy + 0.25f, halfW, halfH, radius));
        coverage += 1.0f - SmoothStep(-0.5f, 0.5f, SdRoundedRect(cx + 0.25f, cy + 0.25f, halfW, halfH, radius));
        return coverage * 0.25f;
    }

    public static (float X, float Y) Normalize(float x, float y)
    {
        float length = MathF.Sqrt(x * x + y * y);
        if (length <= 0.0001f)
        {
            return (0.0f, 0.0f);
        }

        return (x / length, y / length);
    }

    public static float CircleMap(float x)
    {
        x = Math.Clamp(x, 0.0f, 1.0f);
        return 1.0f - MathF.Sqrt(MathF.Max(0.0f, 1.0f - x * x));
    }

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0f, 1.0f);
        return t * t * (3.0f - 2.0f * t);
    }

    public static void SampleBgra(byte[] pixels, int width, int height, float x, float y, out float b, out float g, out float r, out float a)
    {
        x = Math.Clamp(x - 0.5f, 0.0f, width - 1.0f);
        y = Math.Clamp(y - 0.5f, 0.0f, height - 1.0f);
        int x0 = (int)MathF.Floor(x);
        int y0 = (int)MathF.Floor(y);
        int x1 = Math.Min(x0 + 1, width - 1);
        int y1 = Math.Min(y0 + 1, height - 1);
        float tx = x - x0;
        float ty = y - y0;

        int i00 = (y0 * width + x0) * 4;
        int i10 = (y0 * width + x1) * 4;
        int i01 = (y1 * width + x0) * 4;
        int i11 = (y1 * width + x1) * 4;

        b = Bilerp(pixels[i00 + 0], pixels[i10 + 0], pixels[i01 + 0], pixels[i11 + 0], tx, ty);
        g = Bilerp(pixels[i00 + 1], pixels[i10 + 1], pixels[i01 + 1], pixels[i11 + 1], tx, ty);
        r = Bilerp(pixels[i00 + 2], pixels[i10 + 2], pixels[i01 + 2], pixels[i11 + 2], tx, ty);
        a = Bilerp(pixels[i00 + 3], pixels[i10 + 3], pixels[i01 + 3], pixels[i11 + 3], tx, ty);
    }

    public static float Bilerp(float c00, float c10, float c01, float c11, float tx, float ty)
    {
        float top = c00 + (c10 - c00) * tx;
        float bottom = c01 + (c11 - c01) * tx;
        return top + (bottom - top) * ty;
    }

    public static byte ToPremulByte(float value, float coverage)
    {
        return (byte)Math.Clamp((int)Math.Round(Math.Clamp(value, 0.0f, 255.0f) * coverage), 0, 255);
    }

    public static byte ApplyDelta(byte value, int delta)
    {
        return (byte)Math.Clamp(value + delta, 0, 255);
    }
}
