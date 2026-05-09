using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LiquidGlassForPC;

// User-implementable contract for anything that wants to live on top of the
// liquid glass panel — dock, toolbar, custom WebView, anything. Implementors
// own their own Form and follow the panel as it moves/resizes.
public interface IGlassOverlay
{
    // The form (if any) that needs to be tracked for taskbar exclusion,
    // capture exclusion, Z-order, etc. Return null if the overlay is purely
    // logical and has no top-level window of its own.
    Form? OverlayForm { get; }

    void OnAttach(IGlassPanelHandle panel);

    // Awaited by the host BEFORE other input/Z-order siblings (input shim,
    // resize frame) are positioned, so the overlay can finish its async
    // bootstrap (for example, async UI initialization) and re-issue any
    // SetWindowPos with HWND_TOPMOST that may have been pre-empted.
    // Default: no-op.
    Task InitializeAsync() => Task.CompletedTask;

    void OnDetach();
    void OnPanelGeometryChanged(PanelGeometry geometry);
    void OnPanelStageChanged(GlassStage stage);

    // Optional. Default no-op. Called from the recording pipeline when the
    // overlay can provide bitmap layers for the current recorded frame. The
    // recorder owns and disposes the returned frame bitmaps.
    Task<IReadOnlyList<RecordingOverlayFrame>> CaptureRecordingFramesAsync(RecordingFrameContext context, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<RecordingOverlayFrame>>(Array.Empty<RecordingOverlayFrame>());

    // Optional. Default no-op. Called from the recording pipeline when the
    // overlay should paint itself into the recorded frame. Implementors that
    // don't want their UI in the video can simply not implement this.
    void DrawForRecording(Graphics graphics, RecordingFrameContext context)
    {
    }
}
