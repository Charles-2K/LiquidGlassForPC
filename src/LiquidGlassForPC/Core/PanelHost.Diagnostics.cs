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
    private static int ToPermille(long value, long total)
    {
        if (value <= 0 || total <= 0)
        {
            return 0;
        }

        long scaled = value * 1000 / total;
        if (scaled < 0)
        {
            return 0;
        }

        return scaled > 1000 ? 1000 : (int)scaled;
    }

    private static string FormatPermille(int permille)
    {
        return $"{permille / 10.0:0.0}%";
    }

    private string BuildDirtyProbeSummary()
    {
        int frames = Volatile.Read(ref dirtyRegionFrames);
        long rectsTotal;
        long areaTotal;
        long boundingAreaTotal;
        long materialAreaTotal;
        int nearFullscreen;
        int maxRects;
        int maxAreaPermille;
        int maxBoundingPermille;
        int lastCount;
        int lastAreaPermille;
        int lastBoundingPermille;
        int lastBoundingX;
        int lastBoundingY;
        int lastBoundingWidth;
        int lastBoundingHeight;
        int lastMaterialX;
        int lastMaterialY;
        int lastMaterialWidth;
        int lastMaterialHeight;
        string lastMode;
        string lastDecision;
        lock (dirtyProbeLock)
        {
            rectsTotal = dirtyRegionRectsTotal;
            areaTotal = dirtyRegionAreaTotal;
            boundingAreaTotal = dirtyRegionBoundingAreaTotal;
            materialAreaTotal = dirtyRegionMaterialAreaTotal;
            nearFullscreen = dirtyRegionNearFullscreenFrames;
            maxRects = dirtyRegionMaxRectsInFrame;
            maxAreaPermille = dirtyRegionMaxAreaPermille;
            maxBoundingPermille = dirtyRegionMaxBoundingPermille;
            lastCount = dirtyRegionLastCount;
            lastAreaPermille = dirtyRegionLastAreaPermille;
            lastBoundingPermille = dirtyRegionLastBoundingPermille;
            lastBoundingX = dirtyRegionLastBoundingX;
            lastBoundingY = dirtyRegionLastBoundingY;
            lastBoundingWidth = dirtyRegionLastBoundingWidth;
            lastBoundingHeight = dirtyRegionLastBoundingHeight;
            lastMaterialX = dirtyRegionLastMaterialX;
            lastMaterialY = dirtyRegionLastMaterialY;
            lastMaterialWidth = dirtyRegionLastMaterialWidth;
            lastMaterialHeight = dirtyRegionLastMaterialHeight;
            lastMode = dirtyRegionLastMode;
            lastDecision = dirtyRegionLastDecision;
        }

        long monitorArea = (long)hostWidth * hostHeight;
        long sampleArea = monitorArea * Math.Max(1, frames);
        int avgAreaPermille = ToPermille(areaTotal, sampleArea);
        int avgBoundingPermille = ToPermille(boundingAreaTotal, sampleArea);
        int avgMaterialPermille = ToPermille(materialAreaTotal, sampleArea);
        double avgRects = frames == 0 ? 0 : (double)rectsTotal / frames;

        return $"""
Dirty region last mode/decision: {lastMode} / {lastDecision}
Dirty region rects total/avg/max/last: {rectsTotal} / {avgRects:0.00} / {maxRects} / {lastCount}
Dirty region area avg/max/last: {FormatPermille(avgAreaPermille)} / {FormatPermille(maxAreaPermille)} / {FormatPermille(lastAreaPermille)}
Dirty region bbox avg/max/last: {FormatPermille(avgBoundingPermille)} / {FormatPermille(maxBoundingPermille)} / {FormatPermille(lastBoundingPermille)}
Dirty region fullscreen-like frames: {nearFullscreen}
Dirty region overlay-shaped skipped: {skippedByOverlayDirtyRegion}
Dirty region avg material area: {FormatPermille(avgMaterialPermille)}
Dirty region last bbox: {lastBoundingX},{lastBoundingY} {lastBoundingWidth}x{lastBoundingHeight}
Dirty region last material: {lastMaterialX},{lastMaterialY} {lastMaterialWidth}x{lastMaterialHeight}
""";
    }

    private void LogProbeSnapshot()
    {
        long nowTicks = stopwatch.ElapsedTicks;
        int captureNow = Volatile.Read(ref captureFrames);
        int renderedNow = Volatile.Read(ref renderedFrames);
        int skippedNow = Volatile.Read(ref skippedFrames);
        int skippedThrottleNow = Volatile.Read(ref skippedByThrottle);
        int cachedNow = Volatile.Read(ref cachedPresentFrames);
        int dirtyNow = Volatile.Read(ref dirtyRegionFrames);
        int dirtyHitsNow = Volatile.Read(ref dirtyRegionHitFrames);
        int dirtyEmptyNow = Volatile.Read(ref dirtyRegionEmptyFrames);
        int dirtySkippedNow = Volatile.Read(ref skippedByDirtyRegion);
        int overlaySkippedNow = Volatile.Read(ref skippedByOverlayDirtyRegion);

        long rectsTotal;
        int lastCount;
        int lastAreaPermille;
        int lastBoundingPermille;
        int lastBoundingX;
        int lastBoundingY;
        int lastBoundingWidth;
        int lastBoundingHeight;
        int lastMaterialX;
        int lastMaterialY;
        int lastMaterialWidth;
        int lastMaterialHeight;
        string lastMode;
        string lastDecision;
        lock (dirtyProbeLock)
        {
            rectsTotal = dirtyRegionRectsTotal;
            lastCount = dirtyRegionLastCount;
            lastAreaPermille = dirtyRegionLastAreaPermille;
            lastBoundingPermille = dirtyRegionLastBoundingPermille;
            lastBoundingX = dirtyRegionLastBoundingX;
            lastBoundingY = dirtyRegionLastBoundingY;
            lastBoundingWidth = dirtyRegionLastBoundingWidth;
            lastBoundingHeight = dirtyRegionLastBoundingHeight;
            lastMaterialX = dirtyRegionLastMaterialX;
            lastMaterialY = dirtyRegionLastMaterialY;
            lastMaterialWidth = dirtyRegionLastMaterialWidth;
            lastMaterialHeight = dirtyRegionLastMaterialHeight;
            lastMode = dirtyRegionLastMode;
            lastDecision = dirtyRegionLastDecision;
        }

        if (lastProbeLogTicks < 0)
        {
            lastProbeLogTicks = nowTicks;
            lastProbeCaptureFrames = captureNow;
            lastProbeRenderedFrames = renderedNow;
            lastProbeSkippedFrames = skippedNow;
            lastProbeSkippedByThrottle = skippedThrottleNow;
            lastProbeCachedPresents = cachedNow;
            lastProbeDirtyFrames = dirtyNow;
            lastProbeDirtyHits = dirtyHitsNow;
            lastProbeDirtyEmpty = dirtyEmptyNow;
            lastProbeDirtySkipped = dirtySkippedNow;
            lastProbeOverlaySkipped = overlaySkippedNow;
            lastProbeDirtyRectsTotal = rectsTotal;
            Log($"Probe baseline: mode={lastMode} decision={lastDecision} scope={materialScope} material={materialX},{materialY} {materialWidth}x{materialHeight}");
            return;
        }

        double elapsedMs = (nowTicks - lastProbeLogTicks) * 1000.0 / Stopwatch.Frequency;
        if (elapsedMs <= 0)
        {
            elapsedMs = 1;
        }

        int captureDelta = captureNow - lastProbeCaptureFrames;
        int renderDelta = renderedNow - lastProbeRenderedFrames;
        int skippedDelta = skippedNow - lastProbeSkippedFrames;
        int throttleDelta = skippedThrottleNow - lastProbeSkippedByThrottle;
        int cachedDelta = cachedNow - lastProbeCachedPresents;
        int dirtyDelta = dirtyNow - lastProbeDirtyFrames;
        int hitDelta = dirtyHitsNow - lastProbeDirtyHits;
        int emptyDelta = dirtyEmptyNow - lastProbeDirtyEmpty;
        int dirtySkipDelta = dirtySkippedNow - lastProbeDirtySkipped;
        int overlaySkipDelta = overlaySkippedNow - lastProbeOverlaySkipped;
        long rectsDelta = rectsTotal - lastProbeDirtyRectsTotal;

        Log($"Probe {elapsedMs / 1000.0:0.00}s: capture+{captureDelta} render+{renderDelta} throttle+{throttleDelta} busySkip+{skippedDelta} cached+{cachedDelta} dirty+{dirtyDelta} hit+{hitDelta} empty+{emptyDelta} dirtySkip+{dirtySkipDelta} overlaySkip+{overlaySkipDelta} rects+{rectsDelta} last={lastMode}/{lastDecision} lastCount={lastCount} lastArea={FormatPermille(lastAreaPermille)} lastBboxArea={FormatPermille(lastBoundingPermille)} bbox={lastBoundingX},{lastBoundingY} {lastBoundingWidth}x{lastBoundingHeight} material={lastMaterialX},{lastMaterialY} {lastMaterialWidth}x{lastMaterialHeight} scope={materialScope}");

        lastProbeLogTicks = nowTicks;
        lastProbeCaptureFrames = captureNow;
        lastProbeRenderedFrames = renderedNow;
        lastProbeSkippedFrames = skippedNow;
        lastProbeSkippedByThrottle = skippedThrottleNow;
        lastProbeCachedPresents = cachedNow;
        lastProbeDirtyFrames = dirtyNow;
        lastProbeDirtyHits = dirtyHitsNow;
        lastProbeDirtyEmpty = dirtyEmptyNow;
        lastProbeDirtySkipped = dirtySkippedNow;
        lastProbeOverlaySkipped = overlaySkippedNow;
        lastProbeDirtyRectsTotal = rectsTotal;
    }

    private void StartAutoSummary()
    {
        summaryTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        summaryTimer.Tick += (_, _) =>
        {
            LogProbeSnapshot();
            WriteSummary("auto summary");
        };
        summaryTimer.Start();
        LogProbeSnapshot();
        WriteSummary("startup summary");
    }

    private void RecordRenderTiming()
    {
        long nowTicks = stopwatch.ElapsedTicks;
        long previous = Interlocked.Exchange(ref lastRenderTicks, nowTicks);
        if (previous > 0)
        {
            double intervalMs = (nowTicks - previous) * 1000.0 / Stopwatch.Frequency;
            lock (metricsLock)
            {
                renderIntervalsMs.Add(intervalMs);
            }
        }
    }

    private void ResetOutput()
    {
        Directory.CreateDirectory(outputDir);
        foreach (string file in Directory.GetFiles(outputDir, "sample_*.png"))
        {
            File.Delete(file);
        }

        File.Delete(Path.Combine(outputDir, "summary.txt"));
        File.Delete(Path.Combine(outputDir, "log.txt"));
    }

    private void WriteSummary(string reason)
    {
        try
        {
            double[] intervals;
            lock (metricsLock)
            {
                intervals = renderIntervalsMs.ToArray();
            }

            double firstFrameMs = firstFrameTicks < 0 ? -1 : firstFrameTicks * 1000.0 / Stopwatch.Frequency;
            double avg = intervals.Length == 0 ? 0 : intervals.Average();
            double min = intervals.Length == 0 ? 0 : intervals.Min();
            double max = intervals.Length == 0 ? 0 : intervals.Max();
            int gapsOver50 = intervals.Count(v => v > 50);
            int gapsOver100 = intervals.Count(v => v > 100);
            GlassStage stage = CurrentGlassStage;
            MaterialSettings settings = GetMaterialSettings(stage);
            MaterialSettings lens = GetMaterialSettings(GlassStage.Lens);
            MaterialSettings blur = GetMaterialSettings(GlassStage.Blur);
            MaterialSettings surface = GetMaterialSettings(GlassStage.Surface);
            MaterialSettings acrylic = GetMaterialSettings(GlassStage.Acrylic);
            string nativeTiming = GetNativeTimingSummary();
            string dirtyProbeSummary = BuildDirtyProbeSummary();
            RecordingController? activeRecorder = recorder;
            int activeRecordingWritten = activeRecorder?.FramesWritten ?? 0;
            int activeRecordingDropped = activeRecorder?.FramesDropped ?? 0;

            File.WriteAllText(Path.Combine(outputDir, "summary.txt"), $"""
{BuildLabel}

Reason: {reason}
Duration: {stopwatch.Elapsed.TotalSeconds:0.000}s
Capture frames received: {captureFrames}
Rendered material frames: {renderedFrames}
Rendered full-scope material frames: {fullScopeMaterialFrames}
Rendered local-scope material frames: {localScopeMaterialFrames}
Skipped frames: {skippedFrames}
Skipped by material throttle: {skippedByThrottle}
Cached presents: {cachedPresentFrames}
Skipped cached by throttle: {skippedCachedByThrottle}
Moving material frames: {movingMaterialFrames}
Still material frames: {stillMaterialFrames}
High-quality settle frames: {highQualitySettleFrames}
Glass stage switches: {modeSwitches}
Material scope switches: {materialScopeSwitches}
Dirty region filtering enabled: {dirtyRegionFilteringEnabled}
Dirty region frames/hits/empty/skipped/overlay-skipped: {dirtyRegionFrames} / {dirtyRegionHitFrames} / {dirtyRegionEmptyFrames} / {skippedByDirtyRegion} / {skippedByOverlayDirtyRegion}
{dirtyProbeSummary}
Cursor capture disabled: {cursorCaptureDisabled}
Saved samples: {savedSamples}
Recording active: {recordingRequested}
Recording path: {(string.IsNullOrWhiteSpace(currentRecordingPath) ? "none" : currentRecordingPath)}
Recording encoder/fps/queue: {RecordingEncoder} / {RecordingFps} / {RecordingQueueCapacity}
Recording background updates/failures: {recordingBackgroundUpdates} / {recordingBackgroundFailures}
Recording frames queued/written/dropped: {recordingFramesQueued} / {activeRecordingWritten} / {recordingFramesDropped + activeRecordingDropped}
First frame latency: {firstFrameMs:0.000}ms
Render interval avg/min/max: {avg:0.000}ms / {min:0.000}ms / {max:0.000}ms
Render gaps >50ms: {gapsOver50}
Render gaps >100ms: {gapsOver100}

Monitor: left={monitorRect.Left} top={monitorRect.Top} right={monitorRect.Right} bottom={monitorRect.Bottom}
Host: {hostWidth}x{hostHeight}, fixed top-level HWND
Bottom tab: {panelX},{panelY} {PanelWidth}x{PanelHeight}, radius={CornerRadius}, bottom margin={BottomMargin}
Panel config: width={panelWidthValue} divisor={ConfiguredPanelWidthDivisor} height={panelHeightValue} radius={cornerRadiusValue}
Display mode: background={backgroundSource}, effective background={EffectiveBackgroundSource}
Background sampling: live desktop via WGC, or static wallpaper BGRA when selected in Display settings
CPU noise: {NoiseStrength}
Current stage: {stage}
Current native mode: {settings.Mode}
Current blur implementation: {CurrentBlurImplementation}
Current blur/saturation/exposure/tint/contrast: {settings.BlurAmount:0.0} / {settings.Saturation:0.00} / {settings.Exposure:0.00} / {settings.TintAlpha} / {settings.Contrast:0.00}
Current refraction height/amount/depth: {settings.RefractionHeight:0.0} / {settings.RefractionAmount:0.0} / {settings.DepthEffect:0.00}
Lens blur/saturation/exposure/tint/contrast: {lens.BlurAmount:0.0} / {lens.Saturation:0.00} / {lens.Exposure:0.00} / {lens.TintAlpha} / {lens.Contrast:0.00}
Blur stage blur/saturation/exposure/tint/contrast: {blur.BlurAmount:0.0} / {blur.Saturation:0.00} / {blur.Exposure:0.00} / {blur.TintAlpha} / {blur.Contrast:0.00}
Surface blur/saturation/exposure/tint/contrast: {surface.BlurAmount:0.0} / {surface.Saturation:0.00} / {surface.Exposure:0.00} / {surface.TintAlpha} / {surface.Contrast:0.00}
Acrylic blur/saturation/exposure/tint/contrast: {acrylic.BlurAmount:0.0} / {acrylic.Saturation:0.00} / {acrylic.Exposure:0.00} / {acrylic.TintAlpha} / {acrylic.Contrast:0.00}
Moving material interval: {MovingMaterialInterval.TotalMilliseconds:0.0}ms
Still material interval: {Volatile.Read(ref stillIntervalMs)}ms
Capture min update interval: {Volatile.Read(ref captureMinUpdateMs)}ms
Cached present interval: {CachedPresentInterval.TotalMilliseconds:0.0}ms
High-quality settle delay: {HighQualitySettleDelay.TotalMilliseconds:0.0}ms
Source overscan X/Y: {stillOverscanX} / {stillOverscanY}
Material scope: {materialScope}
Material: {materialX},{materialY} {materialWidth}x{materialHeight}
Source/filter: {sourceX},{sourceY} {sourceWidth}x{sourceHeight}
    Presenter: selectable blur backend, local still material, full-monitor moving output with local overscan blur source, cursor capture disabled, dirty-region ReportAndRender overlay gate, deferred swapchain visual switch, premultiplied material swapchain, global-position rounded SDF mask, scissored cached final pass
Input: separate 1-alpha rounded top-level HWND for drag and double-click stage cycling
Output: {outputDir}

{nativeTiming}

Controls:
- Drag the bottom tab.
- Mouse wheel over the tab adjusts source padding X/Y. Ctrl+wheel adjusts X only. Shift+wheel adjusts Y only.
- Click the tab to select it; click outside to clear selection.
- Drag the selected pale-blue frame edge to resize the tab. Drag a white corner handle to scale proportionally.
- Click the dock record icon, or press R while the tab is selected, to start or stop the internal MP4 recorder.
- Click the dock settings icon to open or close the live tuning panel.
- Double-click the tab cycles: Blur -> Surface -> Acrylic -> Lens.
- Right-click the tab writes this summary and opens the output folder.
- Esc closes only while the tab is selected.

Pass signals:
- Visual host HWND stays monitor-sized and mouse-transparent.
- Desktop outside the panel remains clickable because only the rounded input HWND accepts mouse events.
- Drag keeps full-monitor output stable, while live blur/refraction source stays local overscan-sized; wallpaper mode also renders local wallpaper crops.
- Blur backend is selectable from settings.
- Cursor capture is disabled; dirty regions that miss the material rect or look like overlay-only dirt skip GPU material work.
- No yellow capture border appears.
- No self-capture appears.
- No square backing rectangle appears outside the rounded panel.
""");
        }
        catch
        {
            // Best-effort shutdown diagnostics only.
        }
    }

    private string GetNativeTimingSummary()
    {
        if (presenter == IntPtr.Zero)
        {
            return lastNativeTimingSummary;
        }

        lock (presenterLock)
        {
            if (presenter == IntPtr.Zero)
            {
                return lastNativeTimingSummary;
            }

            UpdateNativeTimingSummaryLocked();
            return lastNativeTimingSummary;
        }
    }

    private void UpdateNativeTimingSummaryLocked()
    {
        if (presenter == IntPtr.Zero)
        {
            return;
        }

        int hr = DcompHostNative.DcompHostPresenterGetLastTiming(presenter, out NativeTimingSnapshot timing);
        if (hr == 1)
        {
            return;
        }

        if (hr < 0)
        {
            lastNativeTimingSummary = $"Native timing: unavailable (HRESULT 0x{hr:X8})";
            return;
        }

        lastNativeTimingSummary = FormatNativeTimingSummary(timing);
    }

    private static string FormatNativeTimingSummary(NativeTimingSnapshot timing)
    {
        string passKind = timing.CachedPresent != 0 ? "cached" : "surface";
        string valid = timing.Valid != 0 ? "valid" : "invalid";
        string sourceKind = timing.UsedSharedTexture != 0 ? "shared texture" : "same device";
        return $"""
Native timing:
Timing sequence/kind/valid: {timing.Sequence} / {passKind} / {valid}
Timing source path: {sourceKind}
Timing material/half/quarter: {timing.MaterialWidth}x{timing.MaterialHeight} / {timing.HalfWidth}x{timing.HalfHeight} / {timing.QuarterWidth}x{timing.QuarterHeight}
GPU total/downHalf/downQuarter/upHalf/material: {timing.GpuTotalMs:0.000}ms / {timing.GpuDownsampleHalfMs:0.000}ms / {timing.GpuDownsampleQuarterMs:0.000}ms / {timing.GpuUpsampleHalfMs:0.000}ms / {timing.GpuMaterialMs:0.000}ms
CPU total/inputCopy/sharedSync/render/present: {timing.CpuTotalMs:0.000}ms / {timing.CpuInputCopyMs:0.000}ms / {timing.CpuSharedSyncMs:0.000}ms / {timing.CpuRenderMs:0.000}ms / {timing.CpuPresentMs:0.000}ms
""";
    }

    private void Log(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(outputDir, "log.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine);
        }
        catch
        {
            // Best-effort diagnostics only.
        }
    }

}
