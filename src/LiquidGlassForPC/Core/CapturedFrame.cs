namespace LiquidGlassForPC;

// Raw BGRA background bitmap the panel just captured from the desktop. The
// recorder subscribes to FrameCaptured to get this stream and bakes the
// glass + overlays into the recorded video. Pixels is a snapshot — receivers
// may keep the reference; the panel will not mutate it.
public readonly record struct CapturedFrame(
    byte[] Pixels,
    int Width,
    int Height,
    long TimestampTicks);
