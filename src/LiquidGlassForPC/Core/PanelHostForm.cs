using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Windows.ApplicationModel;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Foundation.Metadata;
using Windows.Security.Authorization.AppCapabilityAccess;
using Windows.Storage;

namespace LiquidGlassForPC;

internal static class AppPaths
{
    public static string ResolveOutputDirectory()
    {
        try
        {
            return Path.Combine(ApplicationData.Current.LocalFolder.Path, "LiquidGlassForPC");
        }
        catch
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = AppContext.BaseDirectory;
            }

            return Path.Combine(localAppData, "LiquidGlassForPC");
        }
    }

    public static string ResolveRecordingDirectory()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            documents = string.IsNullOrWhiteSpace(userProfile)
                ? AppContext.BaseDirectory
                : Path.Combine(userProfile, "Documents");
        }

        return Path.Combine(documents, "Videos");
    }
}

internal sealed partial class PanelHostForm : Form
{
    private const int MinPanelWidth = 120;
    private const int MinPanelHeight = 32;
    private const string BuildLabel = "LiquidGlassForPC internal recorder 1.0.0";
    private const float LiquidChromaticAberration = 0.0f;
    private const int MaterialEdgeSafetyMargin = 4;
    private const int SaveEveryNRenderedFrames = 30;
    internal event EventHandler? HostReady;
    internal event EventHandler? SettingsRequested;
    internal event EventHandler<GlassInputEventArgs>? InputReceived;
    internal Func<IReadOnlyList<IGlassOverlay>>? OverlayProvider;
    internal bool OverlaysInitialized { get; private set; }
    internal int PresentedMotionVersion => Volatile.Read(ref materialPresentedMotionVersion);

    private readonly LiquidGlassConfig config;
    private BackgroundSource backgroundSource;

    private readonly int ConfiguredPanelWidth;
    private readonly int ConfiguredPanelWidthDivisor;
    private readonly int ConfiguredPanelHeight;
    private readonly int ConfiguredCornerRadius;
    private readonly int ConfiguredBottomMargin;

    private readonly float LensBlurAmount;
    private readonly float LensSaturation;
    private readonly float LensExposure;
    private readonly byte LensTintAlpha;
    private readonly float LensContrast;
    private readonly float LensRefractionHeight;
    private readonly float LensRefractionAmount;
    private readonly float LensDepthEffect;
    private readonly float BlurContrast;
    private readonly byte BlurTintAlpha;
    private readonly float BlurRefractionHeight;
    private readonly float BlurRefractionAmount;
    private readonly float BlurDepthEffect;
    private readonly float SurfaceBlurAmount;
    private readonly float SurfaceSaturation;
    private readonly float SurfaceExposure;
    private readonly float SurfaceContrast;
    private readonly float SurfaceRefractionHeight;
    private readonly float SurfaceRefractionAmount;
    private readonly float SurfaceDepthEffect;
    private readonly float AcrylicBlurAmount;
    private readonly float AcrylicSaturation;
    private readonly float AcrylicExposure;
    private readonly byte AcrylicTintAlpha;
    private readonly float AcrylicContrast;
    private readonly float AcrylicRefractionHeight;
    private readonly float AcrylicRefractionAmount;
    private readonly float AcrylicDepthEffect;

    private readonly int InitialStillOverscanX;
    private readonly int InitialStillOverscanY;
    private readonly int OverscanAdjustStep;
    private readonly byte NoiseStrength;
    private readonly TimeSpan MovingQualityWindow;
    private readonly TimeSpan MovingMaterialInterval;
    private readonly int InitialStillIntervalMs;
    private readonly int InitialCaptureMinUpdateMs;
    private readonly TimeSpan CachedPresentInterval;
    private readonly TimeSpan HighQualitySettleDelay;
    private readonly int RecordingFps;
    private readonly int RecordingQueueCapacity;
    private readonly bool RecordingDrawCursor;
    private readonly string FfmpegPath;
    private readonly string RecordingEncoder;

    private readonly string outputDir;
    private readonly string recordingOutputDir;
    private readonly Stopwatch stopwatch = new();
    private readonly object metricsLock = new();
    private readonly object dirtyProbeLock = new();
    private readonly object presenterLock = new();
    private readonly object recordingBackgroundLock = new();
    private readonly List<double> renderIntervalsMs = new();
    private string lastNativeTimingSummary = "Native timing: unavailable (no profiled present yet)";
    private System.Windows.Forms.Timer? keyPollTimer;
    private System.Windows.Forms.Timer? summaryTimer;
    private System.Windows.Forms.Timer? recordingTimer;
    private PanelInputForm? inputPanel;
    private readonly List<IGlassOverlay> attachedOverlays = new();
    private ResizeFrameForm? resizeFrameOverlay;
    private CanvasDevice? canvasDevice;
    private Direct3D11CaptureFramePool? framePool;
    private GraphicsCaptureSession? captureSession;
    private IntPtr presenter;
    private bool pendingMaterialVisualSwitch;
    private NativeMethods.Rect monitorRect;
    private int hostWidth;
    private int hostHeight;
    private int captureWidth;
    private int captureHeight;
    private int materialWidth;
    private int materialHeight;
    private int materialX;
    private int materialY;
    private int sourceX;
    private int sourceY;
    private int sourceWidth;
    private int sourceHeight;
    private MaterialScope materialScope = MaterialScope.LocalOverscan;
    private int stillIntervalMs;
    private int captureMinUpdateMs;
    private int captureMinUpdateReadbackMs = -1;
    private bool captureMinUpdateSupported;
    private int panelX;
    private int panelY;
    private int captureFrames;
    private int renderedFrames;
    private int skippedFrames;
    private int savedSamples;
    private int processingFrame;
    private int recordingComposeBusy;
    private int recordingFramesQueued;
    private int recordingFramesDropped;
    private int recordingBackgroundUpdates;
    private int recordingBackgroundFailures;
    private int recordingGlassOnly;
    private long recordingStartTicks;
    private int recordingNextFrameOrdinal;
    private int materialGeneration;
    private int panelWidthValue;
    private int panelHeightValue;
    private int cornerRadiusValue;
    private int bottomMarginValue;
    private int stillOverscanX;
    private int stillOverscanY;
    private long firstFrameTicks = -1;
    private long lastRenderTicks = -1;
    private long lastPanelMoveTicks = -1;
    private long lastMaterialStartTicks = -1;
    private long lastCachedPresentTicks = -1;
    private long lastHighQualityTicks = -1;
    private int skippedByThrottle;
    private int cachedPresentFrames;
    private int skippedCachedByThrottle;
    private int movingMaterialFrames;
    private int stillMaterialFrames;
    private int fullScopeMaterialFrames;
    private int localScopeMaterialFrames;
    private int materialScopeSwitches;
    private int dirtyRegionFrames;
    private int dirtyRegionHitFrames;
    private int dirtyRegionEmptyFrames;
    private int skippedByDirtyRegion;
    private int skippedByOverlayDirtyRegion;
    private long dirtyRegionRectsTotal;
    private long dirtyRegionAreaTotal;
    private long dirtyRegionBoundingAreaTotal;
    private long dirtyRegionMaterialAreaTotal;
    private int dirtyRegionNearFullscreenFrames;
    private int dirtyRegionMaxRectsInFrame;
    private int dirtyRegionMaxAreaPermille;
    private int dirtyRegionMaxBoundingPermille;
    private int dirtyRegionLastCount;
    private int dirtyRegionLastAreaPermille;
    private int dirtyRegionLastBoundingPermille;
    private int dirtyRegionLastBoundingX;
    private int dirtyRegionLastBoundingY;
    private int dirtyRegionLastBoundingWidth;
    private int dirtyRegionLastBoundingHeight;
    private int dirtyRegionLastMaterialX;
    private int dirtyRegionLastMaterialY;
    private int dirtyRegionLastMaterialWidth;
    private int dirtyRegionLastMaterialHeight;
    private string dirtyRegionLastMode = "unknown";
    private string dirtyRegionLastDecision = "none";
    private long lastProbeLogTicks = -1;
    private int lastProbeCaptureFrames;
    private int lastProbeRenderedFrames;
    private int lastProbeSkippedFrames;
    private int lastProbeSkippedByThrottle;
    private int lastProbeCachedPresents;
    private int lastProbeDirtyFrames;
    private int lastProbeDirtyHits;
    private int lastProbeDirtyEmpty;
    private int lastProbeDirtySkipped;
    private int lastProbeOverlaySkipped;
    private long lastProbeDirtyRectsTotal;
    private int highQualitySettleFrames;
    private int glassStageValue = (int)GlassStage.Blur;
    private int modeSwitches;
    private int forceMaterialFrame;
    private int materialMotionVersion;
    private int materialPresentedMotionVersion;
    private int materialPresentedMotionFrameVersion;
    private int materialPresentedMotionFrameCount;
    private bool cursorCaptureDisabled;
    private bool dirtyRegionFilteringEnabled;
    private bool disposedCapture;
    private bool webDragging;
    private bool closeKeyWasDown;
    private bool recordKeyWasDown;
    private bool leftMouseWasDown;
    private bool panelSelected;
    private int hostContentVisible;
    private int hostMaterialReady;
    private int startupOverlaysReady;
    private bool recordingRequested;
    private int blurImplementationValue;
    private int dockHoverIndex = -1;
    private RecordingController? recorder;
    private byte[]? latestRecordingBackground;
    private int latestRecordingWidth;
    private int latestRecordingHeight;
    private string currentRecordingPath = string.Empty;
    private int webDragOffsetX;
    private int webDragOffsetY;
    private MaterialSettings lensSettings;
    private MaterialSettings blurSettings;
    private MaterialSettings surfaceSettings;
    private MaterialSettings acrylicSettings;
    private byte[]? wallpaperPixels;
    private int wallpaperWidth;
    private int wallpaperHeight;

    private int PanelWidth => Math.Clamp(panelWidthValue > 0 ? panelWidthValue : Math.Max(1, hostWidth / ConfiguredPanelWidthDivisor), 1, Math.Max(1, hostWidth));
    private int PanelHeight => Math.Clamp(panelHeightValue, 1, Math.Max(1, hostHeight));
    private int CornerRadius => Math.Clamp(cornerRadiusValue >= 0 ? cornerRadiusValue : PanelHeight / 2, 0, Math.Max(0, Math.Min(PanelWidth, PanelHeight) / 2));
    private int BottomMargin => Math.Max(0, bottomMarginValue);

    private BlurImplementation CurrentBlurImplementation => (BlurImplementation)Volatile.Read(ref blurImplementationValue);

    public PanelHostForm() : this(LiquidGlassConfig.LoadOrDefault())
    {
    }

    public PanelHostForm(LiquidGlassConfig config)
    {
        this.config = config ?? throw new ArgumentNullException(nameof(config));
        backgroundSource = config.BackgroundSource;
        blurImplementationValue = (int)NormalizeBlurImplementation(config.BlurBackend);

        ConfiguredPanelWidth = config.PanelWidth;
        ConfiguredPanelWidthDivisor = Math.Max(1, config.PanelWidthDivisor);
        ConfiguredPanelHeight = Math.Max(1, config.PanelHeight);
        ConfiguredCornerRadius = config.PanelRadius;
        ConfiguredBottomMargin = Math.Max(0, config.PanelBottomMargin);

        LensBlurAmount = config.Lens.BlurAmount;
        LensSaturation = config.Lens.Saturation;
        LensExposure = config.Lens.Exposure;
        LensTintAlpha = config.Lens.TintAlpha;
        LensContrast = config.Lens.Contrast;
        LensRefractionHeight = config.Lens.RefractionHeight;
        LensRefractionAmount = config.Lens.RefractionAmount;
        LensDepthEffect = config.Lens.DepthEffect;
        BlurContrast = config.Blur.Contrast;
        BlurTintAlpha = config.Blur.TintAlpha;
        BlurRefractionHeight = config.Blur.RefractionHeight;
        BlurRefractionAmount = config.Blur.RefractionAmount;
        BlurDepthEffect = config.Blur.DepthEffect;
        SurfaceBlurAmount = config.Surface.BlurAmount;
        SurfaceSaturation = config.Surface.Saturation;
        SurfaceExposure = config.Surface.Exposure;
        SurfaceContrast = config.Surface.Contrast;
        SurfaceRefractionHeight = config.Surface.RefractionHeight;
        SurfaceRefractionAmount = config.Surface.RefractionAmount;
        SurfaceDepthEffect = config.Surface.DepthEffect;
        AcrylicBlurAmount = config.Acrylic.BlurAmount;
        AcrylicSaturation = config.Acrylic.Saturation;
        AcrylicExposure = config.Acrylic.Exposure;
        AcrylicTintAlpha = config.Acrylic.TintAlpha;
        AcrylicContrast = config.Acrylic.Contrast;
        AcrylicRefractionHeight = config.Acrylic.RefractionHeight;
        AcrylicRefractionAmount = config.Acrylic.RefractionAmount;
        AcrylicDepthEffect = config.Acrylic.DepthEffect;

        InitialStillOverscanX = config.OverscanX;
        InitialStillOverscanY = config.OverscanY;
        OverscanAdjustStep = config.OverscanStep;
        NoiseStrength = config.NoiseStrength;
        MovingQualityWindow = TimeSpan.FromMilliseconds(config.MovingWindowMs);
        MovingMaterialInterval = TimeSpan.FromMilliseconds(config.MovingIntervalMs);
        InitialStillIntervalMs = Math.Clamp(config.StillIntervalMs, 0, 1000);
        InitialCaptureMinUpdateMs = Math.Clamp(config.CaptureMinUpdateMs, 0, 1000);
        CachedPresentInterval = TimeSpan.FromMilliseconds(config.CachedIntervalMs);
        HighQualitySettleDelay = TimeSpan.FromMilliseconds(config.SettleMs);
        RecordingFps = Math.Clamp(config.RecordingFps, 1, 60);
        RecordingQueueCapacity = Math.Clamp(config.RecordingQueueCapacity, 1, 12);
        RecordingDrawCursor = config.RecordingDrawCursor;
        FfmpegPath = string.IsNullOrWhiteSpace(config.FfmpegPath) ? "ffmpeg" : config.FfmpegPath;
        RecordingEncoder = config.NormalizedEncoder;

        stillIntervalMs = InitialStillIntervalMs;
        captureMinUpdateMs = InitialCaptureMinUpdateMs;
        panelWidthValue = ConfiguredPanelWidth;
        panelHeightValue = ConfiguredPanelHeight;
        cornerRadiusValue = ConfiguredCornerRadius;
        bottomMarginValue = ConfiguredBottomMargin;
        stillOverscanX = InitialStillOverscanX;
        stillOverscanY = InitialStillOverscanY;

        lensSettings = config.Lens.ToSettings();
        blurSettings = config.Blur.ToSettings();
        surfaceSettings = config.Surface.ToSettings();
        acrylicSettings = config.Acrylic.ToSettings();

        Text = BuildLabel;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = new System.Drawing.Rectangle(0, 0, 1, 1);
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;

        outputDir = AppPaths.ResolveOutputDirectory();
        recordingOutputDir = AppPaths.ResolveRecordingDirectory();
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(recordingOutputDir);
        File.WriteAllText(Path.Combine(outputDir, "startup.txt"), BuildLabel + Environment.NewLine + DateTime.Now.ToString("O") + Environment.NewLine);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle &= ~NativeMethods.WS_EX_APPWINDOW;
            cp.ExStyle |= NativeMethods.WS_EX_NOREDIRECTIONBITMAP | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Volatile.Write(ref hostContentVisible, 0);
        Volatile.Write(ref hostMaterialReady, 0);
        Volatile.Write(ref startupOverlaysReady, 0);
        NativeMethods.SetLayeredWindowAttributes(Handle, 0, 0, NativeMethods.LWA_ALPHA);
    }

    private void ShowHostContentOnce()
    {
        Volatile.Write(ref hostMaterialReady, 1);
        TryShowStartupContent();
    }

    private void MarkStartupOverlaysReady()
    {
        Volatile.Write(ref startupOverlaysReady, 1);
        TryShowStartupContent();
    }

    internal async Task AttachOverlayAsync(IGlassOverlay overlay)
    {
        if (attachedOverlays.Contains(overlay))
        {
            return;
        }

        attachedOverlays.Add(overlay);
        overlay.OnAttach(this);
        await overlay.InitializeAsync();
        overlay.OnPanelGeometryChanged(GetPanelGeometry());
        overlay.OnPanelStageChanged(CurrentGlassStage);
    }

    internal void DetachOverlay(IGlassOverlay overlay)
    {
        if (!attachedOverlays.Remove(overlay))
        {
            return;
        }

        try
        {
            overlay.OnDetach();
        }
        catch
        {
        }
    }

    internal void RequestSettings()
    {
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    internal bool RaiseInputFromShim(GlassInputEventArgs args)
    {
        InputReceived?.Invoke(this, args);
        return args.Handled;
    }

    private void TryShowStartupContent()
    {
        if (Interlocked.Exchange(ref hostContentVisible, 1) == 1 || !IsHandleCreated)
        {
            return;
        }

        if (Volatile.Read(ref hostMaterialReady) == 0 || Volatile.Read(ref startupOverlaysReady) == 0)
        {
            Volatile.Write(ref hostContentVisible, 0);
            return;
        }

        void ApplyVisibleAlpha()
        {
            if (!IsDisposed && IsHandleCreated)
            {
                RaiseGeometryChanged();
                NativeMethods.SetLayeredWindowAttributes(Handle, 0, 255, NativeMethods.LWA_ALPHA);
            }
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke((Action)ApplyVisibleAlpha);
            }
            catch
            {
            }

            return;
        }

        ApplyVisibleAlpha();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_NCHITTEST)
        {
            m.Result = new IntPtr(NativeMethods.HTTRANSPARENT);
            return;
        }

        base.WndProc(ref m);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        StartKeyPolling();

        IntPtr monitor = NativeMethods.MonitorFromWindow(Handle, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero)
        {
            monitor = NativeMethods.MonitorFromPoint(new NativeMethods.Point(Left, Top), NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        }

        monitorRect = NativeMethods.GetMonitorInfo(monitor);
        hostWidth = monitorRect.Right - monitorRect.Left;
        hostHeight = monitorRect.Bottom - monitorRect.Top;
        (int hwndWidth, int hwndHeight) = HostWindowSize();
        Bounds = new System.Drawing.Rectangle(monitorRect.Left, monitorRect.Top, hwndWidth, hwndHeight);
        panelX = Math.Clamp((hostWidth - PanelWidth) / 2, 0, Math.Max(0, hostWidth - PanelWidth));
        panelY = Math.Clamp(hostHeight - PanelHeight - BottomMargin, 0, Math.Max(0, hostHeight - PanelHeight));
        materialScope = MaterialScope.LocalOverscan;
        (materialX, materialY, materialWidth, materialHeight) = ComputeMaterialRect(panelX, panelY, materialScope);
        (sourceX, sourceY, sourceWidth, sourceHeight) = ComputeSourceRect(panelX, panelY, materialScope);

        NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HWND_TOPMOST,
            monitorRect.Left,
            monitorRect.Top,
            hwndWidth,
            hwndHeight,
            NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOCOPYBITS);
        ApplyHostRegion();

        try
        {
            HResult.ThrowIfFailed(
                DcompHostNative.DcompHostPresenterCreate(
                    Handle,
                    materialWidth,
                    materialHeight,
                    materialX,
                    materialY,
                    panelX,
                    panelY,
                    PanelWidth,
                    PanelHeight,
                    CornerRadius,
                    out presenter),
                "DcompHostPresenterCreate failed");
            PresentTransparentFrame();
            if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
            {
                LoadWallpaperBackground();
                PresentWallpaperFrame("startup");
            }
            else
            {
                await StartCaptureAsync();
            }
            foreach (IGlassOverlay overlay in OverlayProvider?.Invoke() ?? Array.Empty<IGlassOverlay>())
            {
                await AttachOverlayAsync(overlay);
            }

            OverlaysInitialized = true;
            inputPanel = new PanelInputForm(this, CornerRadius);
            inputPanel.Show(this);
            inputPanel.MoveTo(monitorRect.Left + panelX, monitorRect.Top + panelY, PanelWidth, PanelHeight, CornerRadius);
            resizeFrameOverlay = new ResizeFrameForm(this);
            resizeFrameOverlay.Show(this);
            resizeFrameOverlay.MoveTo(monitorRect.Left + panelX, monitorRect.Top + panelY, PanelWidth, PanelHeight, CornerRadius);
            resizeFrameOverlay.Hide();
            MarkStartupOverlaysReady();

            StartAutoSummary();
            HostReady?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(outputDir, "error.txt"), ex.ToString());
            MessageBox.Show(ex.ToString(), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        disposedCapture = true;
        StopInternalRecording("closed", showMessage: false);
        keyPollTimer?.Stop();
        keyPollTimer?.Dispose();
        keyPollTimer = null;
        summaryTimer?.Stop();
        summaryTimer?.Dispose();
        summaryTimer = null;
        CancelResizeFrameRestore();
        foreach (IGlassOverlay overlay in attachedOverlays.ToArray())
        {
            DetachOverlay(overlay);
        }

        attachedOverlays.Clear();
        resizeFrameOverlay?.Close();
        resizeFrameOverlay?.Dispose();
        resizeFrameOverlay = null;
        inputPanel?.Close();
        inputPanel?.Dispose();
        inputPanel = null;
        captureSession?.Dispose();
        framePool?.Dispose();
        canvasDevice?.Dispose();
        WriteSummary("closed");
        if (presenter != IntPtr.Zero)
        {
            UpdateNativeTimingSummaryLocked();
            DcompHostNative.DcompHostPresenterDestroy(presenter);
            presenter = IntPtr.Zero;
        }

        base.OnFormClosed(e);
    }

    // Throttle WGC frame production at the OS level. TimeSpan.Zero (0 ms) means
    // unlimited (default WGC ~display refresh). A nonzero value caps capture
    // rate, reducing whole-pipeline GPU cost when nothing in the panel area
    // visibly changes between frames. Property exists on Win11 24H2+; ignored
    // silently on older builds.

    public GlassStage CurrentGlassStage => (GlassStage)Volatile.Read(ref glassStageValue);
    public MaterialMode CurrentMaterialMode => GetMaterialSettings(CurrentGlassStage).Mode;

    internal BackgroundSource EffectiveBackgroundSource => backgroundSource;

    private (int Width, int Height) HostWindowSize()
    {
        // Keep the host from matching the monitor exactly. Windows 11 treats
        // exact monitor-sized borderless topmost windows as fullscreen apps
        // and may enable Do Not Disturb automatically.
        return (Math.Max(1, hostWidth - 1), Math.Max(1, hostHeight - 1));
    }

    public (int StillIntervalMs, int CaptureMinUpdateMs) GetPerformanceSettings()
    {
        return (Volatile.Read(ref stillIntervalMs), Volatile.Read(ref captureMinUpdateMs));
    }

    public (bool Supported, int ReadbackMs) GetCaptureMinUpdateStatus()
    {
        return (captureMinUpdateSupported, Volatile.Read(ref captureMinUpdateReadbackMs));
    }

    private (int X, int Y, int Width, int Height) ComputeMaterialRect(int x, int y, MaterialScope scope)
    {
        if (scope == MaterialScope.FullMonitor)
        {
            return (0, 0, hostWidth, hostHeight);
        }

        int samplingMargin = RequiredSamplingMargin();
        int marginX = Math.Max(Math.Max(0, stillOverscanX), samplingMargin);
        int marginY = Math.Max(Math.Max(0, stillOverscanY), samplingMargin);
        int width = Math.Min(hostWidth, PanelWidth + marginX * 2);
        int height = Math.Min(hostHeight, PanelHeight + marginY * 2);
        int centerX = x + PanelWidth / 2;
        int centerY = y + PanelHeight / 2;
        int materialLeft = Math.Clamp(centerX - width / 2, 0, Math.Max(0, hostWidth - width));
        int materialTop = Math.Clamp(centerY - height / 2, 0, Math.Max(0, hostHeight - height));
        return (materialLeft, materialTop, width, height);
    }

    private int RequiredSamplingMargin()
    {
        MaterialSettings settings = GetMaterialSettings(CurrentGlassStage);
        int refractionMargin = settings.Mode == MaterialMode.Liquid
            ? (int)Math.Ceiling(Math.Abs(settings.RefractionAmount))
            : 0;
        int blurMargin = BlurSamplingRadius(settings.BlurAmount, CurrentBlurImplementation);
        int maxMargin = Math.Max(0, Math.Max(hostWidth, hostHeight));
        return Math.Clamp(refractionMargin + blurMargin + MaterialEdgeSafetyMargin, 0, maxMargin);
    }

    private static int BlurSamplingRadius(float blurAmount, BlurImplementation implementation)
    {
        if (blurAmount <= 0.001f)
        {
            return 0;
        }

        return implementation switch
        {
            BlurImplementation.Box => BoxBlurSamplingRadius(blurAmount),
            BlurImplementation.ThreeBox => Math.Clamp(BoxBlurSamplingRadius(blurAmount) * 3, 1, 192),
            BlurImplementation.Gaussian => Math.Clamp((int)Math.Ceiling(blurAmount * 3.0f), 1, 64),
            _ => Math.Clamp((int)Math.Ceiling(blurAmount), 1, 64)
        };
    }

    private static int BoxBlurSamplingRadius(float blurAmount)
    {
        return Math.Clamp((int)Math.Floor(blurAmount * 0.94f + 0.5f), 1, 64);
    }

    private (int X, int Y, int Width, int Height) ComputeSourceRect(int x, int y, MaterialScope scope)
    {
        return ComputeMaterialRect(x, y, scope);
    }

}
