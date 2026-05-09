namespace LiquidGlassForPC;

public readonly record struct MaterialSettings(
    MaterialMode Mode,
    float BlurAmount,
    float Saturation,
    float Exposure,
    byte TintAlpha,
    float Contrast,
    float RefractionHeight,
    float RefractionAmount,
    float DepthEffect);
