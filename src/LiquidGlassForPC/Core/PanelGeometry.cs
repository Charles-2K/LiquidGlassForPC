namespace LiquidGlassForPC;

public readonly record struct PanelGeometry(
    int X,
    int Y,
    int Width,
    int Height,
    int Radius,
    int OverscanX,
    int OverscanY,
    int BottomMargin);
