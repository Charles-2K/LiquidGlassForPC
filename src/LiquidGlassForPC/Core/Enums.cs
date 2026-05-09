using System;

namespace LiquidGlassForPC;

public enum MaterialMode
{
    Liquid = 0,
    Acrylic = 1
}

public enum BlurImplementation
{
    Dual = 0,
    Box = 1,
    Gaussian = 2,
    ThreeBox = 3
}

public enum GlassStage
{
    Lens = 0,
    Blur = 1,
    Surface = 2,
    Acrylic = 3
}

internal enum MaterialScope
{
    LocalOverscan = 0,
    FullMonitor = 1
}

public enum BackgroundSource
{
    LiveDesktop = 0,
    DesktopWallpaper = 1
}

[Flags]
internal enum ResizeEdges
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8
}
