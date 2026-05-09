using System;
using System.Drawing;

namespace LiquidGlassForPC;

// What an overlay is allowed to call back into the panel for. The panel
// implements this interface; overlays receive it via OnAttach and never
// take a direct dependency on the host class.
public interface IGlassPanelHandle
{
    PanelGeometry Geometry { get; }
    GlassStage CurrentStage { get; }
    MaterialMode CurrentMaterialMode { get; }
    IntPtr PanelHandle { get; }
    Point MonitorOrigin { get; }
    bool IsRecording { get; }

    void BeginDrag(int screenX, int screenY);
    void MoveDrag(int screenX, int screenY);
    void EndDrag();
    void Select();
    void Deselect();
    void RequestClose();
    void AdvanceStage();
    void ToggleSettings();
    void ToggleRecording();
    void ToggleGlassOnlyRecording();
    void RaiseTopMost();

    event EventHandler<PanelGeometry>? GeometryChanged;
    event EventHandler<GlassStage>? StageChanged;
    event EventHandler<bool>? RecordingChanged;
    event EventHandler<int>? DockHoverChanged;
    event EventHandler<CapturedFrame>? FrameCaptured;
}
