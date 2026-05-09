using System;
using System.Drawing;

namespace LiquidGlassForPC;

// IGlassPanelHandle bridge. Events declared here are raised from the capture /
// geometry / material / input / recording partials whenever state changes.
internal sealed partial class PanelHostForm : IGlassPanelHandle
{
    public event EventHandler<PanelGeometry>? GeometryChanged;
    public event EventHandler<GlassStage>? StageChanged;
    public event EventHandler<bool>? RecordingChanged;
    public event EventHandler<int>? DockHoverChanged;
    public event EventHandler<CapturedFrame>? FrameCaptured;
    public event EventHandler<int>? MaterialFramePresented;

    PanelGeometry IGlassPanelHandle.Geometry => GetPanelGeometry();

    GlassStage IGlassPanelHandle.CurrentStage => CurrentGlassStage;

    MaterialMode IGlassPanelHandle.CurrentMaterialMode => CurrentMaterialMode;

    IntPtr IGlassPanelHandle.PanelHandle => Handle;

    Point IGlassPanelHandle.MonitorOrigin => new(monitorRect.Left, monitorRect.Top);

    bool IGlassPanelHandle.IsRecording => recordingRequested;

    void IGlassPanelHandle.BeginDrag(int screenX, int screenY) => BeginDragFromScreen(screenX, screenY);

    void IGlassPanelHandle.MoveDrag(int screenX, int screenY) => MoveDragFromScreen(screenX, screenY);

    void IGlassPanelHandle.EndDrag() => EndDragFromScreen();

    void IGlassPanelHandle.Select() => SelectPanel();

    void IGlassPanelHandle.Deselect() => DeselectPanel();

    void IGlassPanelHandle.RequestClose() => RequestClose();

    void IGlassPanelHandle.AdvanceStage() => AdvanceGlassStage();

    void IGlassPanelHandle.ToggleSettings() => RequestSettings();

    void IGlassPanelHandle.ToggleRecording() => ToggleRecording();

    void IGlassPanelHandle.ToggleGlassOnlyRecording() => ToggleGlassOnlyRecording();

    void IGlassPanelHandle.RaiseTopMost() => RaiseTopMostSurfaces();

    internal void RaiseGeometryChanged() => GeometryChanged?.Invoke(this, GetPanelGeometry());

    internal void RaiseStageChanged(GlassStage stage) => StageChanged?.Invoke(this, stage);

    internal void RaiseRecordingChanged(bool active) => RecordingChanged?.Invoke(this, active);

    internal void RaiseDockHoverChanged(int index) => DockHoverChanged?.Invoke(this, index);

    internal void RaiseFrameCaptured(CapturedFrame frame) => FrameCaptured?.Invoke(this, frame);

    internal void RaiseMaterialFramePresented(int motionVersion) => MaterialFramePresented?.Invoke(this, motionVersion);
}
