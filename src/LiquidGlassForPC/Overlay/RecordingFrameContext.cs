using System.Drawing;

namespace LiquidGlassForPC;

// Snapshot of where the panel is on the recording canvas, plus a few extras
// the recorder pre-computes so each overlay's DrawForRecording call doesn't
// need to repeat the math.
public readonly record struct RecordingFrameContext(
    int FrameWidth,
    int FrameHeight,
    PanelGeometry PanelGeometry,
    GlassStage CurrentStage,
    bool RecordingActive,
    Point CursorOnFrame,
    Point MonitorOrigin);
