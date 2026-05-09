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
    private async Task StartCaptureAsync()
    {
        ResetOutput();
        Log("Package identity: " + ResolvePackageIdentityForLog());
        Log("GraphicsCaptureSession.IsSupported: " + GraphicsCaptureSession.IsSupported());
        if (!GraphicsCaptureSession.IsSupported())
        {
            throw new InvalidOperationException("Windows Graphics Capture is not supported on this machine.");
        }

        AppCapabilityAccessStatus programmatic = await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Programmatic);
        Log("RequestAccessAsync(Programmatic): " + programmatic);
        if (programmatic != AppCapabilityAccessStatus.Allowed)
        {
            throw new InvalidOperationException("Programmatic capture access was not allowed: " + programmatic);
        }

        AppCapabilityAccessStatus borderless = await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
        Log("RequestAccessAsync(Borderless): " + borderless);

        bool affinityOk = NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        Log("SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE): " + affinityOk + " lastError=" + Marshal.GetLastWin32Error());

        Microsoft.UI.DisplayId uiDisplayId = Win32Interop.GetDisplayIdFromMonitor(NativeMethods.MonitorFromWindow(Handle, NativeMethods.MONITOR_DEFAULTTONEAREST));
        var displayId = new Windows.Graphics.DisplayId(uiDisplayId.Value);
        GraphicsCaptureItem item = GraphicsCaptureItem.TryCreateFromDisplayId(displayId)
            ?? throw new InvalidOperationException("GraphicsCaptureItem.TryCreateFromDisplayId returned null.");

        Log($"Capture item size: {item.Size.Width}x{item.Size.Height}");
        captureWidth = item.Size.Width;
        captureHeight = item.Size.Height;

        canvasDevice = new CanvasDevice();
        framePool = Direct3D11CaptureFramePool.Create(
            canvasDevice,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            2,
            item.Size);

        captureSession = framePool.CreateCaptureSession(item);
        ConfigureCaptureSession(captureSession);
        try
        {
            captureSession.IsBorderRequired = false;
            Log("session.IsBorderRequired set to false; readback=" + captureSession.IsBorderRequired);
        }
        catch (Exception ex)
        {
            Log("Unable to set IsBorderRequired=false: " + ex.Message);
        }

        framePool.FrameArrived += OnFrameArrived;
        stopwatch.Restart();
        captureSession.StartCapture();
        Log("StartCapture.");
    }

    private static string ResolvePackageIdentityForLog()
    {
        try
        {
            return Package.Current.Id.FamilyName;
        }
        catch
        {
            return "unpackaged";
        }
    }

    private void ConfigureCaptureSession(GraphicsCaptureSession session)
    {
        ApplyCaptureMinUpdateInterval(session);

        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
        {
            try
            {
                session.IsCursorCaptureEnabled = false;
                cursorCaptureDisabled = !session.IsCursorCaptureEnabled;
                Log("session.IsCursorCaptureEnabled set to false; readback=" + session.IsCursorCaptureEnabled);
            }
            catch (Exception ex)
            {
                Log("Unable to set IsCursorCaptureEnabled=false: " + ex.Message);
            }
        }
        else
        {
            Log("IsCursorCaptureEnabled is not supported on this OS.");
        }

        bool dirtyRegionSupported =
            ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "DirtyRegionMode") &&
            ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.Direct3D11CaptureFrame", "DirtyRegions");
        if (!dirtyRegionSupported)
        {
            Log("Dirty region filtering is not supported on this OS.");
            return;
        }

        try
        {
            session.DirtyRegionMode = GraphicsCaptureDirtyRegionMode.ReportAndRender;
            dirtyRegionFilteringEnabled = true;
            Log("session.DirtyRegionMode set to ReportAndRender; readback=" + session.DirtyRegionMode);
        }
        catch (Exception ex)
        {
            Log("Unable to set DirtyRegionMode=ReportAndRender: " + ex.Message);
        }
    }

    private void ApplyCaptureMinUpdateInterval(GraphicsCaptureSession session)
    {
        bool supported = ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "MinUpdateInterval");
        captureMinUpdateSupported = supported;
        if (!supported)
        {
            Volatile.Write(ref captureMinUpdateReadbackMs, -1);
            return;
        }

        try
        {
            int ms = Math.Clamp(Volatile.Read(ref captureMinUpdateMs), 0, 1000);
            session.MinUpdateInterval = TimeSpan.FromMilliseconds(ms);
            int readback = (int)Math.Round(session.MinUpdateInterval.TotalMilliseconds);
            Volatile.Write(ref captureMinUpdateReadbackMs, readback);
            Log($"session.MinUpdateInterval set to {ms}ms; readback={readback}ms");
        }
        catch (Exception ex)
        {
            Volatile.Write(ref captureMinUpdateReadbackMs, -2);
            Log("Unable to set MinUpdateInterval: " + ex.Message);
        }
    }

    private async void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        if (disposedCapture)
        {
            DrainFrame(sender);
            return;
        }

        int frameIndex = Interlocked.Increment(ref captureFrames);
        long nowTicks = stopwatch.ElapsedTicks;
        Interlocked.CompareExchange(ref firstFrameTicks, nowTicks, -1);

        bool needsInitialMaterialFrame = Volatile.Read(ref renderedFrames) == 0;
        bool forceRenderMaterialFrame = Volatile.Read(ref forceMaterialFrame) == 1;
        if (!needsInitialMaterialFrame && !forceRenderMaterialFrame && !ShouldRenderMaterial(nowTicks))
        {
            Interlocked.Increment(ref skippedByThrottle);
            DrainFrame(sender);
            return;
        }

        if (Interlocked.Exchange(ref processingFrame, 1) == 1)
        {
            Interlocked.Increment(ref skippedFrames);
            DrainFrame(sender);
            return;
        }

        try
        {
            using Direct3D11CaptureFrame? frame = sender.TryGetNextFrame();
            if (frame == null || canvasDevice == null)
            {
                return;
            }

            if (!recordingRequested && !forceRenderMaterialFrame && ShouldSkipFrameByDirtyRegion(frame, nowTicks, frameIndex))
            {
                return;
            }

            await RenderFrameAsync(canvasDevice, frame, frameIndex);
        }
        catch (Exception ex)
        {
            Log("Frame render failed: " + ex);
        }
        finally
        {
            Interlocked.Exchange(ref processingFrame, 0);
        }
    }

    private Task RenderFrameAsync(CanvasDevice device, Direct3D11CaptureFrame frame, int captureFrameIndex)
    {
        long nowTicks = stopwatch.ElapsedTicks;
        bool moving = IsMovingAt(nowTicks);
        int motionVersionAtStart = Volatile.Read(ref materialMotionVersion);
        long lastMoveAtStart = Volatile.Read(ref lastPanelMoveTicks);
        bool satisfiesMotionRequest =
            motionVersionAtStart > 0 &&
            lastMoveAtStart >= 0 &&
            nowTicks >= lastMoveAtStart &&
            moving;
        MaterialScope desiredScope = DesiredMaterialScope(nowTicks);
        bool highQualitySettle = !moving && ShouldRenderHighQualitySettle();
        GlassStage stage = CurrentGlassStage;
        MaterialSettings settings = GetMaterialSettings(stage);

        int generationAtStart = Volatile.Read(ref materialGeneration);
        WinRT.IObjectReference surfaceRef = WinRT.MarshalInspectable<Windows.Graphics.DirectX.Direct3D11.IDirect3DSurface>.CreateMarshaler(frame.Surface, true);
        IntPtr surfaceUnknown = WinRT.MarshalInspectable<Windows.Graphics.DirectX.Direct3D11.IDirect3DSurface>.GetAbi(surfaceRef);
        int committedPanelX;
        int committedPanelY;
        MaterialScope renderScope = desiredScope;
        lock (presenterLock)
        {
            try
            {
                committedPanelX = Volatile.Read(ref panelX);
                committedPanelY = Volatile.Read(ref panelY);
                MaterialScope sourceScope = DesiredSourceScope(nowTicks);
                (int renderMaterialX, int renderMaterialY, int renderMaterialWidth, int renderMaterialHeight) = ComputeMaterialRect(committedPanelX, committedPanelY, desiredScope);
                (int renderSourceX, int renderSourceY, int renderSourceWidth, int renderSourceHeight) = ComputeSourceRect(committedPanelX, committedPanelY, sourceScope);
                EnsurePresenterMaterialRect(renderMaterialX, renderMaterialY, renderMaterialWidth, renderMaterialHeight, renderSourceX, renderSourceY, renderSourceWidth, renderSourceHeight, desiredScope, committedPanelX, committedPanelY, presentTransparent: false);
                renderScope = materialScope;
                HResult.ThrowIfFailed(
                    DcompHostNative.DcompHostPresenterPresentSurface(
                        presenter,
                        surfaceUnknown,
                        sourceX,
                        sourceY,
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
                        settings.Contrast),
                    "DcompHostPresenterPresentSurface failed");
                Interlocked.Exchange(ref forceMaterialFrame, 0);
                pendingMaterialVisualSwitch = false;
            }
            finally
            {
                WinRT.MarshalInspectable<Windows.Graphics.DirectX.Direct3D11.IDirect3DSurface>.DisposeMarshaler(surfaceRef);
            }
        }
        ApplyHostRegion(committedPanelX, committedPanelY);
        ShowHostContentOnce();
        UpdateRecordingBackground(device, frame, captureFrameIndex);

        int rendered = Interlocked.Increment(ref renderedFrames);
        if (moving)
        {
            Interlocked.Increment(ref movingMaterialFrames);
        }
        else
        {
            Interlocked.Increment(ref stillMaterialFrames);
            if (highQualitySettle)
            {
                Interlocked.Increment(ref highQualitySettleFrames);
                Interlocked.Exchange(ref lastHighQualityTicks, stopwatch.ElapsedTicks);
            }
        }
        if (renderScope == MaterialScope.FullMonitor)
        {
            Interlocked.Increment(ref fullScopeMaterialFrames);
        }
        else
        {
            Interlocked.Increment(ref localScopeMaterialFrames);
        }
        RecordRenderTiming();
        if (satisfiesMotionRequest)
        {
            int presentedCount;
            if (Volatile.Read(ref materialPresentedMotionFrameVersion) == motionVersionAtStart)
            {
                presentedCount = Interlocked.Increment(ref materialPresentedMotionFrameCount);
            }
            else
            {
                Volatile.Write(ref materialPresentedMotionFrameVersion, motionVersionAtStart);
                Volatile.Write(ref materialPresentedMotionFrameCount, 1);
                presentedCount = 1;
            }

            if (presentedCount >= 2 &&
                Volatile.Read(ref materialPresentedMotionVersion) < motionVersionAtStart)
            {
                Volatile.Write(ref materialPresentedMotionVersion, motionVersionAtStart);
                RaiseMaterialFramePresented(motionVersionAtStart);
            }
        }

        if (generationAtStart != Volatile.Read(ref materialGeneration))
        {
            Log("Material presented after panel moved during render.");
        }

        if (rendered == 1 || rendered % SaveEveryNRenderedFrames == 0)
        {
            Log($"GPU material frame rendered={rendered} capture={captureFrameIndex} stage={stage} mode={settings.Mode}");
        }

        return Task.CompletedTask;
    }

    private bool ShouldSkipFrameByDirtyRegion(Direct3D11CaptureFrame frame, long nowTicks, int captureFrameIndex)
    {
        if (Volatile.Read(ref renderedFrames) == 0)
        {
            return false;
        }

        if (!dirtyRegionFilteringEnabled || IsMovingAt(nowTicks) || pendingMaterialVisualSwitch)
        {
            return false;
        }

        string frameDirtyMode = "unknown";
        try
        {
            frameDirtyMode = frame.DirtyRegionMode.ToString();
        }
        catch
        {
            // Older OS projections can expose DirtyRegions without reporting the mode.
        }

        IReadOnlyList<RectInt32> dirtyRegions;
        try
        {
            dirtyRegions = frame.DirtyRegions;
        }
        catch (Exception ex)
        {
            dirtyRegionFilteringEnabled = false;
            Log("DirtyRegions read failed; dirty region filtering disabled: " + ex.Message);
            return false;
        }

        Interlocked.Increment(ref dirtyRegionFrames);

        int currentPanelX = Volatile.Read(ref panelX);
        int currentPanelY = Volatile.Read(ref panelY);
        MaterialScope desiredScope = DesiredMaterialScope(nowTicks);
        (int testX, int testY, int testWidth, int testHeight) = ComputeMaterialRect(currentPanelX, currentPanelY, desiredScope);
        long materialArea = (long)testWidth * testHeight;

        if (dirtyRegions.Count == 0)
        {
            int empty = Interlocked.Increment(ref dirtyRegionEmptyFrames);
            int skipped = Interlocked.Increment(ref skippedByDirtyRegion);
            RecordDirtyRegionProbe(
                frameDirtyMode,
                "skip-empty",
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                materialArea,
                testX,
                testY,
                testWidth,
                testHeight);
            if (empty <= 3 || skipped % 120 == 0)
            {
                Log($"Dirty region skip capture={captureFrameIndex}: empty dirty list material={testX},{testY} {testWidth}x{testHeight}");
            }

            return true;
        }

        long dirtyArea = 0;
        int bboxLeft = int.MaxValue;
        int bboxTop = int.MaxValue;
        int bboxRight = int.MinValue;
        int bboxBottom = int.MinValue;
        bool hitsMaterial = false;
        foreach (RectInt32 dirty in dirtyRegions)
        {
            if (dirty.Width <= 0 || dirty.Height <= 0)
            {
                continue;
            }

            dirtyArea += (long)dirty.Width * dirty.Height;
            bboxLeft = Math.Min(bboxLeft, dirty.X);
            bboxTop = Math.Min(bboxTop, dirty.Y);
            bboxRight = Math.Max(bboxRight, dirty.X + dirty.Width);
            bboxBottom = Math.Max(bboxBottom, dirty.Y + dirty.Height);
            if (Intersects(testX, testY, testWidth, testHeight, dirty.X, dirty.Y, dirty.Width, dirty.Height))
            {
                hitsMaterial = true;
            }
        }

        int bboxWidth = bboxRight > bboxLeft ? bboxRight - bboxLeft : 0;
        int bboxHeight = bboxBottom > bboxTop ? bboxBottom - bboxTop : 0;
        long bboxArea = (long)bboxWidth * bboxHeight;
        if (hitsMaterial)
        {
            if (LooksLikeOverlayOnlyDirty(dirtyRegions.Count, dirtyArea, bboxLeft, bboxTop, bboxWidth, bboxHeight, testX, testY, testWidth, testHeight))
            {
                int skipped = Interlocked.Increment(ref skippedByDirtyRegion);
                int overlaySkipped = Interlocked.Increment(ref skippedByOverlayDirtyRegion);
                RecordDirtyRegionProbe(
                    frameDirtyMode,
                    "skip-overlay",
                    dirtyRegions.Count,
                    dirtyArea,
                    bboxArea,
                    bboxLeft == int.MaxValue ? 0 : bboxLeft,
                    bboxTop == int.MaxValue ? 0 : bboxTop,
                    bboxWidth,
                    bboxHeight,
                    materialArea,
                    testX,
                    testY,
                    testWidth,
                    testHeight);
                if (overlaySkipped <= 5 || skipped % 120 == 0)
                {
                    Log($"Dirty region overlay skip capture={captureFrameIndex}: dirtyCount={dirtyRegions.Count} bbox={bboxLeft},{bboxTop} {bboxWidth}x{bboxHeight} material={testX},{testY} {testWidth}x{testHeight}");
                }

                return true;
            }

            Interlocked.Increment(ref dirtyRegionHitFrames);
            RecordDirtyRegionProbe(
                frameDirtyMode,
                "render-hit",
                dirtyRegions.Count,
                dirtyArea,
                bboxArea,
                bboxLeft == int.MaxValue ? 0 : bboxLeft,
                bboxTop == int.MaxValue ? 0 : bboxTop,
                bboxWidth,
                bboxHeight,
                materialArea,
                testX,
                testY,
                testWidth,
                testHeight);
            return false;
        }

        int skipCount = Interlocked.Increment(ref skippedByDirtyRegion);
        RecordDirtyRegionProbe(
            frameDirtyMode,
            "skip-miss",
            dirtyRegions.Count,
            dirtyArea,
            bboxArea,
            bboxLeft == int.MaxValue ? 0 : bboxLeft,
            bboxTop == int.MaxValue ? 0 : bboxTop,
            bboxWidth,
            bboxHeight,
            materialArea,
            testX,
            testY,
            testWidth,
            testHeight);
        if (skipCount <= 5 || skipCount % 120 == 0)
        {
            RectInt32 first = dirtyRegions[0];
            Log($"Dirty region skip capture={captureFrameIndex}: dirtyCount={dirtyRegions.Count} first={first.X},{first.Y} {first.Width}x{first.Height} bbox={bboxLeft},{bboxTop} {bboxWidth}x{bboxHeight} material={testX},{testY} {testWidth}x{testHeight}");
        }

        return true;
    }

    private static bool LooksLikeOverlayOnlyDirty(int dirtyCount, long dirtyArea, int bboxLeft, int bboxTop, int bboxWidth, int bboxHeight, int materialXValue, int materialYValue, int materialWidthValue, int materialHeightValue)
    {
        if (dirtyCount <= 0 || dirtyCount > 3 || bboxWidth <= 0 || bboxHeight <= 0)
        {
            return false;
        }

        int tolerance = 8;
        bool bboxMatchesMaterial =
            Math.Abs(bboxLeft - materialXValue) <= tolerance &&
            Math.Abs(bboxTop - materialYValue) <= tolerance &&
            Math.Abs(bboxWidth - materialWidthValue) <= tolerance * 2 &&
            Math.Abs(bboxHeight - materialHeightValue) <= tolerance * 2;
        if (!bboxMatchesMaterial)
        {
            return false;
        }

        long materialArea = (long)materialWidthValue * materialHeightValue;
        long bboxArea = (long)bboxWidth * bboxHeight;
        return dirtyArea <= materialArea * 13 / 10 && bboxArea <= materialArea * 13 / 10;
    }

    private void RecordDirtyRegionProbe(
        string frameDirtyMode,
        string decision,
        int dirtyCount,
        long dirtyArea,
        long boundingArea,
        int boundingX,
        int boundingY,
        int boundingWidth,
        int boundingHeight,
        long materialArea,
        int materialXValue,
        int materialYValue,
        int materialWidthValue,
        int materialHeightValue)
    {
        long monitorArea = (long)hostWidth * hostHeight;
        int dirtyAreaPermille = ToPermille(dirtyArea, monitorArea);
        int boundingAreaPermille = ToPermille(boundingArea, monitorArea);
        bool nearFullscreen = dirtyAreaPermille >= 900 || boundingAreaPermille >= 900;

        lock (dirtyProbeLock)
        {
            dirtyRegionRectsTotal += dirtyCount;
            dirtyRegionAreaTotal += dirtyArea;
            dirtyRegionBoundingAreaTotal += boundingArea;
            dirtyRegionMaterialAreaTotal += materialArea;
            if (nearFullscreen)
            {
                dirtyRegionNearFullscreenFrames++;
            }

            dirtyRegionMaxRectsInFrame = Math.Max(dirtyRegionMaxRectsInFrame, dirtyCount);
            dirtyRegionMaxAreaPermille = Math.Max(dirtyRegionMaxAreaPermille, dirtyAreaPermille);
            dirtyRegionMaxBoundingPermille = Math.Max(dirtyRegionMaxBoundingPermille, boundingAreaPermille);
            dirtyRegionLastCount = dirtyCount;
            dirtyRegionLastAreaPermille = dirtyAreaPermille;
            dirtyRegionLastBoundingPermille = boundingAreaPermille;
            dirtyRegionLastBoundingX = boundingX;
            dirtyRegionLastBoundingY = boundingY;
            dirtyRegionLastBoundingWidth = boundingWidth;
            dirtyRegionLastBoundingHeight = boundingHeight;
            dirtyRegionLastMaterialX = materialXValue;
            dirtyRegionLastMaterialY = materialYValue;
            dirtyRegionLastMaterialWidth = materialWidthValue;
            dirtyRegionLastMaterialHeight = materialHeightValue;
            dirtyRegionLastMode = frameDirtyMode;
            dirtyRegionLastDecision = decision;
        }
    }

    private static bool Intersects(int ax, int ay, int aw, int ah, int bx, int by, int bw, int bh)
    {
        if (aw <= 0 || ah <= 0 || bw <= 0 || bh <= 0)
        {
            return false;
        }

        return ax < bx + bw &&
               ax + aw > bx &&
               ay < by + bh &&
               ay + ah > by;
    }

    private static void DrainFrame(Direct3D11CaptureFramePool framePool)
    {
        using Direct3D11CaptureFrame? frame = framePool.TryGetNextFrame();
    }

    private async Task SaveSampleAsync(CanvasDevice device, byte[] pixels, int width, int height, int renderedFrameIndex, int captureFrameIndex)
    {
        int sampleIndex = Interlocked.Increment(ref savedSamples);
        string path = Path.Combine(outputDir, $"sample_{sampleIndex:00}_render_{renderedFrameIndex:0000}_capture_{captureFrameIndex:0000}_panel_{panelX}_{panelY}.png");

        using CanvasBitmap masked = CanvasBitmap.CreateFromBytes(
            device,
            pixels,
            width,
            height,
            DirectXPixelFormat.B8G8R8A8UIntNormalized);

        await masked.SaveAsync(path, CanvasBitmapFileFormat.Png);
        Log("Saved " + Path.GetFileName(path));
    }

}
