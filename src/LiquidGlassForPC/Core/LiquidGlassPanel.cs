using System;
using System.Windows.Forms;

namespace LiquidGlassForPC;

// Public facade for the liquid glass library. Construct one, optionally
// attach overlays, then Show() on the host application's STA UI thread. All
// consumer-facing wiring routes through this class; the rest of the library is
// internal scaffolding consumers should not need to know about.
public sealed class LiquidGlassPanel : IDisposable
{
    private readonly PanelHostForm host;
    private readonly System.Collections.Generic.List<IGlassOverlay> overlays = new();
    private bool disposed;

    public LiquidGlassPanel() : this(LiquidGlassConfig.LoadOrDefault(), null)
    {
    }

    public LiquidGlassPanel(LiquidGlassConfig config) : this(config, null)
    {
    }

    public LiquidGlassPanel(LiquidGlassConfig config, IGlassOverlay? customDock)
    {
        host = new PanelHostForm(config ?? throw new ArgumentNullException(nameof(config)));
        host.OverlayProvider = () => overlays;
        host.FormClosed += (_, _) => Closed?.Invoke(this, EventArgs.Empty);
        host.SettingsRequested += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
        host.InputReceived += (_, e) => InputReceived?.Invoke(this, e);
        Handle = host;
        if (customDock != null)
        {
            overlays.Add(customDock);
        }
    }

    internal IGlassPanelHandle Handle { get; }

    public PanelGeometry Geometry => host.GetPanelGeometry();
    public GlassStage CurrentStage => host.CurrentGlassStage;
    public MaterialMode CurrentMaterialMode => host.CurrentMaterialMode;
    public BlurImplementation BlurBackend => host.GetBlurBackend();
    public IntPtr PanelHwnd => host.IsHandleCreated ? host.Handle : IntPtr.Zero;
    public System.Drawing.Point MonitorOrigin => ((IGlassPanelHandle)host).MonitorOrigin;
    public bool IsRecording => ((IGlassPanelHandle)host).IsRecording;
    public int PresentedMotionVersion => host.PresentedMotionVersion;

    public event EventHandler<GlassInputEventArgs>? InputReceived;
    public event EventHandler? SettingsRequested;

    public event EventHandler<PanelGeometry>? GeometryChanged
    {
        add => host.GeometryChanged += value;
        remove => host.GeometryChanged -= value;
    }

    public event EventHandler<GlassStage>? StageChanged
    {
        add => host.StageChanged += value;
        remove => host.StageChanged -= value;
    }

    public event EventHandler<CapturedFrame>? FrameCaptured
    {
        add => host.FrameCaptured += value;
        remove => host.FrameCaptured -= value;
    }

    public event EventHandler<int>? MaterialFramePresented
    {
        add => host.MaterialFramePresented += value;
        remove => host.MaterialFramePresented -= value;
    }

    public event EventHandler? Ready
    {
        add => host.HostReady += value;
        remove => host.HostReady -= value;
    }

    public event EventHandler? Closed;

    public MaterialSettings GetStageSettings(GlassStage stage) => host.GetStageSettings(stage);

    public (int StillIntervalMs, int CaptureMinUpdateMs) GetPerformanceSettings()
        => host.GetPerformanceSettings();

    public (bool Supported, int ReadbackMs) GetCaptureMinUpdateStatus()
        => host.GetCaptureMinUpdateStatus();

    public (BackgroundSource Source, BackgroundSource EffectiveSource) GetDisplayModeSettings()
        => host.GetDisplayModeSettings();

    public void SetStageSettings(GlassStage stage, MaterialSettings settings)
        => Post(() => host.SetStageSettings(stage, settings));

    public void SetDisplayMode(BackgroundSource source)
        => Post(() => _ = host.SetDisplayModeAsync(source));

    public void SetBlurBackend(BlurImplementation backend)
        => Post(() => host.SetBlurBackend(backend));

    public void SetPerformanceSettings(int stillIntervalMs, int captureMinUpdateMs)
        => Post(() => host.SetPerformanceSettings(stillIntervalMs, captureMinUpdateMs));

    public void SetTuningGeometry(int width, int height, int radius, int overscanX, int overscanY)
        => Post(() => host.SetPanelGeometryFromHost(width, height, radius, overscanX, overscanY));

    public void SetGeometry(int x, int y, int width, int height, int radius)
        => Post(() => host.SetPanelGeometryFromPanelCoordinates(x, y, width, height, radius));

    public void SetBounds(int screenX, int screenY, int width, int height, int radius)
        => Post(() => host.SetPanelBoundsFromScreen(screenX, screenY, width, height, radius));

    public void Select()
        => Post(host.SelectPanel);

    public void Deselect()
        => Post(host.DeselectPanel);

    public void AdvanceStage()
        => Post(host.AdvanceGlassStage);

    public void SetStage(GlassStage stage)
        => Post(() => host.SetGlassStage(stage));

    public void ToggleRecording()
        => Post(host.ToggleRecording);

    public void ToggleGlassOnlyRecording()
        => Post(host.ToggleGlassOnlyRecording);

    public void ToggleSettings()
        => Post(host.RequestSettings);

    public void BeginDrag(int screenX, int screenY)
        => Post(() => host.BeginDragFromScreen(screenX, screenY));

    public void MoveDrag(int screenX, int screenY)
        => Post(() => host.MoveDragFromScreen(screenX, screenY));

    public void EndDrag()
        => Post(host.EndDragFromScreen);

    public int PrepareMotion()
    {
        if (disposed || host.IsDisposed)
        {
            return 0;
        }

        if (!host.IsHandleCreated || !host.InvokeRequired)
        {
            return host.BeginPanelDrag();
        }

        int motionVersion = 0;
        try
        {
            host.Invoke((MethodInvoker)(() => motionVersion = host.BeginPanelDrag()));
        }
        catch
        {
        }

        return motionVersion;
    }

    public void Show()
    {
        Application.Run(host);
    }

    public void SetVisible(bool visible)
    {
        Post(() =>
        {
            if (visible)
            {
                host.Show();
            }
            else
            {
                host.Hide();
            }
        });
    }

    public void Close()
    {
        if (!host.IsHandleCreated || host.IsDisposed)
        {
            host.Close();
            return;
        }

        Post(host.Close);
    }

    internal void Post(Action action)
    {
        if (disposed || host.IsDisposed)
        {
            return;
        }

        if (!host.IsHandleCreated || !host.InvokeRequired)
        {
            action();
            return;
        }

        try
        {
            host.BeginInvoke((MethodInvoker)(() =>
            {
                if (!disposed && !host.IsDisposed)
                {
                    action();
                }
            }));
        }
        catch
        {
        }
    }

    public void AttachOverlay(IGlassOverlay overlay)
    {
        if (overlay is null) throw new ArgumentNullException(nameof(overlay));
        if (overlays.Contains(overlay)) return;
        overlays.Add(overlay);
        if (host.OverlaysInitialized)
        {
            Post(() => _ = host.AttachOverlayAsync(overlay));
        }
    }

    public void DetachOverlay(IGlassOverlay overlay)
    {
        if (overlay is null) return;
        if (!overlays.Remove(overlay)) return;
        Post(() => host.DetachOverlay(overlay));
    }

    internal System.Collections.Generic.IReadOnlyList<IGlassOverlay> Overlays => overlays;

    public void Dispose()
    {
        if (disposed) return;
        foreach (IGlassOverlay overlay in overlays)
        {
            try { overlay.OnDetach(); } catch { }
        }
        overlays.Clear();
        if (!host.IsDisposed)
        {
            if (host.IsHandleCreated && host.InvokeRequired)
            {
                try { host.BeginInvoke((MethodInvoker)host.Close); } catch { }
            }
            else
            {
                host.Close();
            }
        }
        disposed = true;
    }
}
