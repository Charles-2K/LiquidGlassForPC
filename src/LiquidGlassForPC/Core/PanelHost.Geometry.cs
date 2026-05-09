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

internal sealed partial class PanelHostForm
{
    private System.Windows.Forms.Timer? resizeFrameRestoreTimer;

    private bool IsPanelResizeActive => inputPanel?.IsPanelResizeActive == true;

    private void MoveResizeFrameOverlay(bool force = false)
    {
        if (resizeFrameOverlay == null || resizeFrameOverlay.IsDisposed)
        {
            return;
        }

        if (!force && IsPanelResizeActive)
        {
            return;
        }

        int currentPanelX = Volatile.Read(ref panelX);
        int currentPanelY = Volatile.Read(ref panelY);
        resizeFrameOverlay.MoveTo(monitorRect.Left + currentPanelX, monitorRect.Top + currentPanelY, PanelWidth, PanelHeight, CornerRadius);
    }

    private void MoveInputPanelOverlay(bool force = false)
    {
        if (inputPanel == null || inputPanel.IsDisposed)
        {
            return;
        }

        if (!force && IsPanelResizeActive)
        {
            return;
        }

        int currentPanelX = Volatile.Read(ref panelX);
        int currentPanelY = Volatile.Read(ref panelY);
        inputPanel.MoveTo(monitorRect.Left + currentPanelX, monitorRect.Top + currentPanelY, PanelWidth, PanelHeight, CornerRadius);
    }

    public void SyncInputPanelOverlay()
    {
        ScheduleResizeFrameRestore();
    }

    private void RaiseTopMostSurfaces()
    {
        if (!IsDisposed && IsHandleCreated)
        {
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                Left,
                Top,
                Width,
                Height,
                NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOCOPYBITS);
        }

        MoveResizeFrameOverlay(force: true);
        RaiseGeometryChanged();
        MoveInputPanelOverlay(force: true);
    }

    private void CancelResizeFrameRestore()
    {
        System.Windows.Forms.Timer? timer = resizeFrameRestoreTimer;
        if (timer == null)
        {
            return;
        }

        resizeFrameRestoreTimer = null;
        timer.Stop();
        timer.Dispose();
    }

    private void ScheduleResizeFrameRestore()
    {
        CancelResizeFrameRestore();
        bool hasInputOverlay = inputPanel is { IsDisposed: false };
        bool hasResizeFrame = resizeFrameOverlay is { IsDisposed: false };
        if (!hasInputOverlay && !hasResizeFrame)
        {
            return;
        }

        resizeFrameRestoreTimer = new System.Windows.Forms.Timer { Interval = 120 };
        resizeFrameRestoreTimer.Tick += (_, _) =>
        {
            CancelResizeFrameRestore();
            MoveInputPanelOverlay(force: true);
            if (!panelSelected || IsPanelResizeActive || resizeFrameOverlay == null || resizeFrameOverlay.IsDisposed)
            {
                return;
            }

            MoveResizeFrameOverlay(force: true);
            resizeFrameOverlay.Show();
        };
        resizeFrameRestoreTimer.Start();
    }

    public void SetPanelPositionFromScreen(int screenX, int screenY, int offsetX, int offsetY)
    {
        SetPanelPosition(screenX - monitorRect.Left - offsetX, screenY - monitorRect.Top - offsetY);
    }

    public void SetPanelPosition(int x, int y)
    {
        SetPanelGeometry(x, y, PanelWidth, PanelHeight, cornerRadiusValue, markMoving: true, allowCachedPresent: true);
    }

    public void SetPanelBoundsFromScreen(int screenX, int screenY, int width, int height, int radius)
    {
        SetPanelGeometry(
            screenX - monitorRect.Left,
            screenY - monitorRect.Top,
            width,
            height,
            radius,
            markMoving: true,
            allowCachedPresent: true);
    }

    public void SetPanelGeometryFromPanelCoordinates(int x, int y, int width, int height, int radius)
    {
        SetPanelGeometry(x, y, width, height, radius, markMoving: true, allowCachedPresent: true);
    }

    public PanelGeometry GetPanelGeometry()
    {
        return new PanelGeometry(
            Volatile.Read(ref panelX),
            Volatile.Read(ref panelY),
            PanelWidth,
            PanelHeight,
            cornerRadiusValue,
            stillOverscanX,
            stillOverscanY,
            BottomMargin);
    }

    public void SetPanelGeometryFromHost(int width, int height, int radius, int overscanX, int overscanY)
    {
        int targetOverscanX = Math.Clamp(overscanX, 0, Math.Max(0, hostWidth));
        int targetOverscanY = Math.Clamp(overscanY, 0, Math.Max(0, hostHeight));
        AdjustSourceOverscan(targetOverscanX - stillOverscanX, targetOverscanY - stillOverscanY);
        SetPanelGeometry(Volatile.Read(ref panelX), Volatile.Read(ref panelY), width, height, radius, markMoving: true, allowCachedPresent: true);
    }

    public void SetPerformanceSettings(int stillMs, int captureMinMs)
    {
        int clampedStill = Math.Clamp(stillMs, 0, 1000);
        int clampedCapture = Math.Clamp(captureMinMs, 0, 1000);
        Volatile.Write(ref stillIntervalMs, clampedStill);
        int previousCapture = Interlocked.Exchange(ref captureMinUpdateMs, clampedCapture);
        if (previousCapture != clampedCapture && captureSession != null)
        {
            ApplyCaptureMinUpdateInterval(captureSession);
        }
    }

    public void ResizePanelFromScreen(int screenX, int screenY, ResizeEdges edges, PanelGeometry startGeometry, int startScreenX, int startScreenY)
    {
        int deltaX = screenX - startScreenX;
        int deltaY = screenY - startScreenY;
        bool horizontal = (edges & (ResizeEdges.Left | ResizeEdges.Right)) != 0;
        bool vertical = (edges & (ResizeEdges.Top | ResizeEdges.Bottom)) != 0;
        if (horizontal && vertical && startGeometry.Width > 0 && startGeometry.Height > 0)
        {
            ResizePanelProportionally(deltaX, deltaY, edges, startGeometry);
            return;
        }

        int nextX = startGeometry.X;
        int nextY = startGeometry.Y;
        int nextWidth = startGeometry.Width;
        int nextHeight = startGeometry.Height;

        if ((edges & ResizeEdges.Left) != 0)
        {
            nextX = startGeometry.X + deltaX;
            nextWidth = startGeometry.Width - deltaX;
        }
        else if ((edges & ResizeEdges.Right) != 0)
        {
            nextWidth = startGeometry.Width + deltaX;
        }

        if ((edges & ResizeEdges.Top) != 0)
        {
            nextY = startGeometry.Y + deltaY;
            nextHeight = startGeometry.Height - deltaY;
        }
        else if ((edges & ResizeEdges.Bottom) != 0)
        {
            nextHeight = startGeometry.Height + deltaY;
        }

        SetPanelGeometry(nextX, nextY, nextWidth, nextHeight, startGeometry.Radius, markMoving: true, allowCachedPresent: true);
    }

    private void ResizePanelProportionally(int deltaX, int deltaY, ResizeEdges edges, PanelGeometry startGeometry)
    {
        bool left = (edges & ResizeEdges.Left) != 0;
        bool right = (edges & ResizeEdges.Right) != 0;
        bool top = (edges & ResizeEdges.Top) != 0;
        bool bottom = (edges & ResizeEdges.Bottom) != 0;

        int rawWidth = left ? startGeometry.Width - deltaX : startGeometry.Width + deltaX;
        int rawHeight = top ? startGeometry.Height - deltaY : startGeometry.Height + deltaY;
        double scaleX = rawWidth / (double)startGeometry.Width;
        double scaleY = rawHeight / (double)startGeometry.Height;
        double scale = Math.Abs(scaleX - 1.0) >= Math.Abs(scaleY - 1.0) ? scaleX : scaleY;
        double minScale = Math.Max(MinPanelWidth / (double)startGeometry.Width, MinPanelHeight / (double)startGeometry.Height);
        scale = Math.Max(minScale, scale);

        int nextWidth = Math.Max(MinPanelWidth, (int)Math.Round(startGeometry.Width * scale));
        int nextHeight = Math.Max(MinPanelHeight, (int)Math.Round(startGeometry.Height * scale));
        int nextX = right ? startGeometry.X : startGeometry.X + startGeometry.Width - nextWidth;
        int nextY = bottom ? startGeometry.Y : startGeometry.Y + startGeometry.Height - nextHeight;

        SetPanelGeometry(nextX, nextY, nextWidth, nextHeight, startGeometry.Radius, markMoving: true, allowCachedPresent: true);
    }

    private void SetPanelGeometry(int x, int y, int width, int height, int radius, bool markMoving, bool allowCachedPresent)
    {
        int maxWidth = Math.Max(1, hostWidth);
        int maxHeight = Math.Max(1, hostHeight);
        int nextWidth = Math.Clamp(width, Math.Min(MinPanelWidth, maxWidth), maxWidth);
        int nextHeight = Math.Clamp(height, Math.Min(MinPanelHeight, maxHeight), maxHeight);
        int nextX = Math.Clamp(x, 0, Math.Max(0, hostWidth - nextWidth));
        int nextY = Math.Clamp(y, 0, Math.Max(0, hostHeight - nextHeight));
        int nextRadius = radius < 0 ? -1 : Math.Clamp(radius, 0, Math.Max(0, Math.Min(nextWidth, nextHeight) / 2));

        if (nextX == Volatile.Read(ref panelX) &&
            nextY == Volatile.Read(ref panelY) &&
            nextWidth == PanelWidth &&
            nextHeight == PanelHeight &&
            nextRadius == cornerRadiusValue)
        {
            return;
        }

        panelWidthValue = nextWidth;
        panelHeightValue = nextHeight;
        cornerRadiusValue = nextRadius;
        Volatile.Write(ref panelX, nextX);
        Volatile.Write(ref panelY, nextY);
        if (markMoving)
        {
            Interlocked.Exchange(ref lastPanelMoveTicks, stopwatch.ElapsedTicks);
        }

        Interlocked.Increment(ref materialGeneration);

        if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
        {
            PresentCachedWallpaperFrame("geometry changed");
            MoveResizeFrameOverlay();
            RaiseGeometryChanged();
            MoveInputPanelOverlay();
            UpdateSourceRectOverlay();
            ApplyHostRegion(nextX, nextY);
            return;
        }

        if (presenter != IntPtr.Zero)
        {
            long nowTicks = stopwatch.ElapsedTicks;
            MaterialScope nextScope = DesiredMaterialScope(nowTicks);
            MaterialScope nextSourceScope = DesiredSourceScope(nowTicks);
            (int nextMaterialX, int nextMaterialY, int nextMaterialWidth, int nextMaterialHeight) = ComputeMaterialRect(nextX, nextY, nextScope);
            (int nextSourceX, int nextSourceY, int nextSourceWidth, int nextSourceHeight) = ComputeSourceRect(nextX, nextY, nextSourceScope);
            GlassStage stage = CurrentGlassStage;
            MaterialSettings settings = GetMaterialSettings(stage);
            bool shouldPresentCached = allowCachedPresent && (markMoving || ShouldPresentCached(nowTicks));
            if (!shouldPresentCached)
            {
                Interlocked.Increment(ref skippedCachedByThrottle);
            }
            lock (presenterLock)
            {
                EnsurePresenterMaterialRect(nextMaterialX, nextMaterialY, nextMaterialWidth, nextMaterialHeight, nextSourceX, nextSourceY, nextSourceWidth, nextSourceHeight, nextScope, nextX, nextY, presentTransparent: false);
                if (!pendingMaterialVisualSwitch && shouldPresentCached)
                {
                    int cachedHr =
                        DcompHostNative.DcompHostPresenterPresentCached(
                            presenter,
                            (int)CurrentBlurImplementation,
                            (int)settings.Mode,
                            FrameCanFollowPanelFlag(stage),
                            settings.BlurAmount,
                            settings.Saturation,
                            settings.Exposure,
                            settings.TintAlpha / 255.0f,
                            settings.RefractionHeight,
                            settings.RefractionAmount,
                            settings.DepthEffect,
                            settings.Contrast);
                    HResult.ThrowIfFailed(cachedHr, "DcompHostPresenterPresentCached failed");
                    if (cachedHr == 0)
                    {
                        Interlocked.Increment(ref cachedPresentFrames);
                    }
                    else
                    {
                        HResult.ThrowIfFailed(
                            DcompHostNative.DcompHostPresenterSetLayout(presenter, materialX, materialY, nextX, nextY, PanelWidth, PanelHeight, CornerRadius),
                            "DcompHostPresenterSetLayout failed");
                    }
                }
                else
                {
                    HResult.ThrowIfFailed(
                        DcompHostNative.DcompHostPresenterSetLayout(presenter, materialX, materialY, nextX, nextY, PanelWidth, PanelHeight, CornerRadius),
                        "DcompHostPresenterSetLayout failed");
                }
            }
        }

        // Order matters: resize frame first, dock next, then the input shim.
        // The selected frame should sit below WebView chrome, while the 1-alpha
        // input shim stays topmost so hit-testing remains reliable.
        MoveResizeFrameOverlay();
        RaiseGeometryChanged();
        MoveInputPanelOverlay();
        UpdateSourceRectOverlay();
        ApplyHostRegion(nextX, nextY);
    }

    public void AdjustSourceOverscan(int deltaX, int deltaY)
    {
        if (deltaX == 0 && deltaY == 0)
        {
            return;
        }

        int nextOverscanX = Math.Clamp(stillOverscanX + deltaX, 0, Math.Max(0, hostWidth));
        int nextOverscanY = Math.Clamp(stillOverscanY + deltaY, 0, Math.Max(0, hostHeight));
        if (nextOverscanX == stillOverscanX && nextOverscanY == stillOverscanY)
        {
            return;
        }

        stillOverscanX = nextOverscanX;
        stillOverscanY = nextOverscanY;
        Interlocked.Increment(ref materialGeneration);

        if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
        {
            PresentWallpaperFrame("overscan changed");
            UpdateSourceRectOverlay();
            Log($"Source overscan adjusted: X={stillOverscanX} Y={stillOverscanY}");
            return;
        }

        if (presenter != IntPtr.Zero)
        {
            long nowTicks = stopwatch.ElapsedTicks;
            int currentPanelX = Volatile.Read(ref panelX);
            int currentPanelY = Volatile.Read(ref panelY);
            MaterialScope nextScope = DesiredMaterialScope(nowTicks);
            MaterialScope nextSourceScope = DesiredSourceScope(nowTicks);
            (int nextMaterialX, int nextMaterialY, int nextMaterialWidth, int nextMaterialHeight) = ComputeMaterialRect(currentPanelX, currentPanelY, nextScope);
            (int nextSourceX, int nextSourceY, int nextSourceWidth, int nextSourceHeight) = ComputeSourceRect(currentPanelX, currentPanelY, nextSourceScope);

            lock (presenterLock)
            {
                EnsurePresenterMaterialRect(nextMaterialX, nextMaterialY, nextMaterialWidth, nextMaterialHeight, nextSourceX, nextSourceY, nextSourceWidth, nextSourceHeight, nextScope, currentPanelX, currentPanelY, presentTransparent: false);
                HResult.ThrowIfFailed(
                    DcompHostNative.DcompHostPresenterSetLayout(presenter, materialX, materialY, currentPanelX, currentPanelY, PanelWidth, PanelHeight, CornerRadius),
                    "DcompHostPresenterSetLayout failed");
            }
        }

        UpdateSourceRectOverlay();
        Log($"Source overscan adjusted: X={stillOverscanX} Y={stillOverscanY}");
    }

    public void AdjustSourceOverscanSteps(int stepX, int stepY)
    {
        AdjustSourceOverscan(stepX * OverscanAdjustStep, stepY * OverscanAdjustStep);
    }

    private void UpdateSourceRectOverlay()
    {
    }

    public bool PointInPanelLocal(int x, int y)
    {
        if (x < 0 || x >= PanelWidth || y < 0 || y >= PanelHeight)
        {
            return false;
        }

        int innerLeft = CornerRadius;
        int innerRight = PanelWidth - CornerRadius;
        int innerTop = CornerRadius;
        int innerBottom = PanelHeight - CornerRadius;

        if ((x >= innerLeft && x < innerRight) || (y >= innerTop && y < innerBottom))
        {
            return true;
        }

        int cx = x < innerLeft ? innerLeft : innerRight - 1;
        int cy = y < innerTop ? innerTop : innerBottom - 1;
        int dx = x - cx;
        int dy = y - cy;
        return dx * dx + dy * dy <= CornerRadius * CornerRadius;
    }

    private void ApplyHostRegion()
    {
        ApplyHostRegion(Volatile.Read(ref panelX), Volatile.Read(ref panelY));
    }

    private void ApplyHostRegion(int x, int y)
    {
        // The visual host stays monitor-sized and mouse-transparent. Avoid
        // SetWindowRgn because dynamic regions can clip DirectComposition out of
        // phase during fast drags.
    }

    private void PresentTransparentFrame()
    {
        byte[] pixels = new byte[materialWidth * materialHeight * 4];
        HResult.ThrowIfFailed(
            DcompHostNative.DcompHostPresenterPresentBgra(presenter, pixels, materialWidth, materialHeight, materialWidth * 4),
            "Initial transparent present failed");
    }

    private MaterialScope DesiredMaterialScope(long nowTicks)
    {
        if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
        {
            return MaterialScope.FullMonitor;
        }

        return IsMovingAt(nowTicks) ? MaterialScope.FullMonitor : MaterialScope.LocalOverscan;
    }

    private MaterialScope DesiredSourceScope(long nowTicks)
    {
        if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
        {
            return MaterialScope.FullMonitor;
        }

        return MaterialScope.LocalOverscan;
    }

    private bool EnsurePresenterMaterialRect(int x, int y, int width, int height, int nextSourceX, int nextSourceY, int nextSourceWidth, int nextSourceHeight, MaterialScope scope, int currentPanelX, int currentPanelY, bool presentTransparent)
    {
        bool sameMaterial =
            presenter != IntPtr.Zero &&
            materialX == x &&
            materialY == y &&
            materialWidth == width &&
            materialHeight == height &&
            sourceX == nextSourceX &&
            sourceY == nextSourceY &&
            sourceWidth == nextSourceWidth &&
            sourceHeight == nextSourceHeight &&
            materialScope == scope;

        if (presenter != IntPtr.Zero)
        {
            bool sizeChanged = materialWidth != width || materialHeight != height;
            bool sourceSizeChanged = sourceWidth != nextSourceWidth || sourceHeight != nextSourceHeight;
            if (!sameMaterial)
            {
                UpdateNativeTimingSummaryLocked();
                materialX = x;
                materialY = y;
                materialWidth = width;
                materialHeight = height;
                sourceX = nextSourceX;
                sourceY = nextSourceY;
                sourceWidth = nextSourceWidth;
                sourceHeight = nextSourceHeight;
                materialScope = scope;
                Interlocked.Exchange(ref lastCachedPresentTicks, -1);
                Interlocked.Exchange(ref lastMaterialStartTicks, -1);
                Interlocked.Increment(ref materialScopeSwitches);
                if (sizeChanged)
                {
                    pendingMaterialVisualSwitch = true;
                }
            }

            HResult.ThrowIfFailed(
                DcompHostNative.DcompHostPresenterSetMaterialAndSourceRectDeferred(
                    presenter,
                    x,
                    y,
                    width,
                    height,
                    nextSourceX,
                    nextSourceY,
                    nextSourceWidth,
                    nextSourceHeight,
                    currentPanelX,
                    currentPanelY,
                    PanelWidth,
                    PanelHeight,
                    CornerRadius),
                "DcompHostPresenterSetMaterialRectDeferred failed");

            if (!sameMaterial)
            {
                string sourceChange = sourceSizeChanged ? " source-size" : "";
                Log($"Material scope switched to {scope}{sourceChange}: material={materialX},{materialY} {materialWidth}x{materialHeight} source={sourceX},{sourceY} {sourceWidth}x{sourceHeight}");
            }

            return !sameMaterial;
        }

        materialX = x;
        materialY = y;
        materialWidth = width;
        materialHeight = height;
        sourceX = nextSourceX;
        sourceY = nextSourceY;
        sourceWidth = nextSourceWidth;
        sourceHeight = nextSourceHeight;
        materialScope = scope;
        Interlocked.Exchange(ref lastCachedPresentTicks, -1);
        Interlocked.Exchange(ref lastMaterialStartTicks, -1);
        Interlocked.Increment(ref materialScopeSwitches);

        HResult.ThrowIfFailed(
            DcompHostNative.DcompHostPresenterCreate(
                Handle,
                materialWidth,
                materialHeight,
                materialX,
                materialY,
                currentPanelX,
                currentPanelY,
                PanelWidth,
                PanelHeight,
                CornerRadius,
                out presenter),
            "DcompHostPresenterCreate failed");

        if (presentTransparent)
        {
            PresentTransparentFrame();
        }

        Log($"Material scope switched to {scope}: {materialX},{materialY} {materialWidth}x{materialHeight}");
        return true;
    }

}
