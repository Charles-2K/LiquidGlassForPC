using System;
using System.Drawing;

namespace LiquidGlassForPC;

public sealed class RecordingOverlayFrame : IDisposable
{
    public RecordingOverlayFrame(Bitmap bitmap, Rectangle destination, int zIndex = 0)
    {
        Bitmap = bitmap ?? throw new ArgumentNullException(nameof(bitmap));
        Destination = destination;
        ZIndex = zIndex;
    }

    public Bitmap Bitmap { get; }
    public Rectangle Destination { get; }
    public int ZIndex { get; }

    public void Dispose() => Bitmap.Dispose();
}
