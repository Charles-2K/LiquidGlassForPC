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
    public void ToggleRecording()
    {
        if (recordingRequested)
        {
            StopInternalRecording("manual stop", showMessage: true);
            return;
        }

        StartInternalRecording(glassOnly: false);
    }

    public void ToggleGlassOnlyRecording()
    {
        if (recordingRequested)
        {
            StopInternalRecording("manual stop", showMessage: true);
            return;
        }

        StartInternalRecording(glassOnly: true);
    }

    private void StartInternalRecording(bool glassOnly)
    {
        Directory.CreateDirectory(recordingOutputDir);
        recordingRequested = true;
        currentRecordingPath = "pending first captured frame";
        Volatile.Write(ref recordingGlassOnly, glassOnly ? 1 : 0);
        Interlocked.Exchange(ref recordingFramesQueued, 0);
        Interlocked.Exchange(ref recordingFramesDropped, 0);
        Interlocked.Exchange(ref recordingComposeBusy, 0);
        Interlocked.Exchange(ref recordingBackgroundFailures, 0);
        Volatile.Write(ref recordingStartTicks, stopwatch.ElapsedTicks);
        Volatile.Write(ref recordingNextFrameOrdinal, 0);
        RaiseRecordingChanged(true);
        recordingTimer?.Stop();
        recordingTimer?.Dispose();
        recordingTimer = new System.Windows.Forms.Timer { Interval = Math.Max(1, 1000 / RecordingFps) };
        recordingTimer.Tick += (_, _) => QueueRecordingCompositeFrame();
        recordingTimer.Start();
        Log($"Recording requested: mode={(glassOnly ? "glass-only" : "composited")} fps={RecordingFps} queue={RecordingQueueCapacity}");
        WriteSummary("recording requested");
    }

    private void StopInternalRecording(string reason, bool showMessage)
    {
        recordingRequested = false;
        recordingTimer?.Stop();
        recordingTimer?.Dispose();
        recordingTimer = null;

        RecordingController? stopped = recorder;
        recorder = null;
        RaiseRecordingChanged(false);
        if (stopped == null)
        {
            Log($"Recording stopped before encoder start ({reason}).");
            currentRecordingPath = string.Empty;
            WriteSummary("recording stopped before encoder start");
            if (showMessage)
            {
                OpenRecordingOutputFolder();
            }

            return;
        }

        string path = stopped.OutputPath;
        try
        {
            stopped.Dispose();
        }
        catch (Exception ex)
        {
            Log("Recording stop failed: " + ex.Message);
        }

        int framesWritten = stopped.FramesWritten;
        int droppedByController = stopped.FramesDropped;
        Log($"Recording stopped ({reason}): {path} written={framesWritten} queued={recordingFramesQueued} dropped={recordingFramesDropped + droppedByController}");
        WriteSummary("recording stopped");
        if (showMessage)
        {
            OpenRecordingOutputFolder();
        }
    }

    private void UpdateRecordingBackground(CanvasDevice device, Direct3D11CaptureFrame frame, int captureFrameIndex)
    {
        bool recordingActive = recordingRequested;
        int warmCacheStride = Math.Max(1, RecordingFps * 2);
        if (!recordingActive && latestRecordingBackground != null && captureFrameIndex % warmCacheStride != 0)
        {
            return;
        }

        try
        {
            using CanvasBitmap bitmap = CanvasBitmap.CreateFromDirect3D11Surface(device, frame.Surface);
            byte[] pixels = bitmap.GetPixelBytes();
            lock (recordingBackgroundLock)
            {
                latestRecordingBackground = pixels;
                latestRecordingWidth = (int)bitmap.SizeInPixels.Width;
                latestRecordingHeight = (int)bitmap.SizeInPixels.Height;
            }

            Interlocked.Increment(ref recordingBackgroundUpdates);
        }
        catch (Exception ex)
        {
            int failures = Interlocked.Increment(ref recordingBackgroundFailures);
            if (failures == 1 || failures % 30 == 0)
            {
                Log("Recording background readback failed: " + ex.Message);
            }
        }
    }

    private async void QueueRecordingCompositeFrame()
    {
        if (!recordingRequested)
        {
            return;
        }

        if (Interlocked.Exchange(ref recordingComposeBusy, 1) == 1)
        {
            Interlocked.Increment(ref recordingFramesDropped);
            return;
        }

        byte[]? background;
        int width;
        int height;
        lock (recordingBackgroundLock)
        {
            if (latestRecordingBackground == null)
            {
                Interlocked.Exchange(ref recordingComposeBusy, 0);
                return;
            }

            width = latestRecordingWidth;
            height = latestRecordingHeight;
            background = (byte[])latestRecordingBackground.Clone();
        }

        Point cursorOnFrame = GetCursorOnFrame();
        RecordingFrameState state = BuildRecordingFrameState(cursorOnFrame);
        RecordingFrameContext context = BuildRecordingFrameContext(width, height, cursorOnFrame);
        RecordingController? activeRecorder = recorder;
        if (activeRecorder == null)
        {
            activeRecorder = StartEncoderForActualFrame(width, height);
            if (activeRecorder == null)
            {
                Interlocked.Exchange(ref recordingComposeBusy, 0);
                return;
            }
        }

        int repeatCount = ComputeRecordingFrameRepeatCount();
        bool glassOnly = Volatile.Read(ref recordingGlassOnly) == 1;
        if (glassOnly)
        {
            try
            {
                _ = Task.Run(() =>
                {
                    try
                    {
                        if (!TryCompositeGpuMaterialFrame(background, width, height))
                        {
                            Interlocked.Increment(ref recordingFramesDropped);
                            return;
                        }

                        if (activeRecorder.TryWriteFrame(background, repeatCount))
                        {
                            Interlocked.Add(ref recordingFramesQueued, repeatCount);
                        }
                        else
                        {
                            Interlocked.Increment(ref recordingFramesDropped);
                        }
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref recordingFramesDropped);
                        Log("Glass-only recording frame failed: " + ex.Message);
                    }
                    finally
                    {
                        Interlocked.Exchange(ref recordingComposeBusy, 0);
                    }
                });
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref recordingComposeBusy, 0);
                Log("Glass-only recording dispatch failed: " + ex.Message);
            }

            return;
        }

        List<RecordingOverlayFrame> overlayFrames = new();
        IGlassOverlay[] overlays = attachedOverlays.ToArray();
        bool delegatedToWorker = false;
        try
        {
            await CaptureRecordingOverlayFramesAsync(overlays, context, overlayFrames);
            if (!recordingRequested || recorder != activeRecorder)
            {
                return;
            }

            delegatedToWorker = true;
        }
        catch (Exception ex)
        {
            Log("Recording overlay capture failed: " + ex.Message);
        }
        finally
        {
            if (!delegatedToWorker)
            {
                DisposeRecordingOverlayFrames(overlayFrames);
                Interlocked.Exchange(ref recordingComposeBusy, 0);
            }
        }

        if (!delegatedToWorker)
        {
            return;
        }

        try
        {
            _ = Task.Run(() =>
            {
                try
                {
                    if (!TryCompositeGpuMaterialFrame(background, width, height))
                    {
                        Interlocked.Increment(ref recordingFramesDropped);
                        return;
                    }

                    RecordingComposer.DrawOverlaysOnly(background, width, height, state, overlayFrames, overlays, context);
                    if (activeRecorder.TryWriteFrame(background, repeatCount))
                    {
                        Interlocked.Add(ref recordingFramesQueued, repeatCount);
                    }
                    else
                    {
                        Interlocked.Increment(ref recordingFramesDropped);
                    }
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref recordingFramesDropped);
                    Log("Recording composite failed: " + ex.Message);
                }
                finally
                {
                    DisposeRecordingOverlayFrames(overlayFrames);
                    Interlocked.Exchange(ref recordingComposeBusy, 0);
                }
            });
        }
        catch (Exception ex)
        {
            DisposeRecordingOverlayFrames(overlayFrames);
            Interlocked.Exchange(ref recordingComposeBusy, 0);
            Log("Recording composite dispatch failed: " + ex.Message);
        }
    }

    private bool TryCompositeGpuMaterialFrame(byte[] background, int frameWidth, int frameHeight)
    {
        byte[] materialPixels;
        int currentMaterialX;
        int currentMaterialY;
        int currentMaterialWidth;
        int currentMaterialHeight;
        lock (presenterLock)
        {
            if (presenter == IntPtr.Zero || materialWidth <= 0 || materialHeight <= 0)
            {
                Log("GPU recording frame skipped: presenter unavailable.");
                return false;
            }

            currentMaterialX = materialX;
            currentMaterialY = materialY;
            currentMaterialWidth = materialWidth;
            currentMaterialHeight = materialHeight;
            materialPixels = new byte[checked(currentMaterialWidth * currentMaterialHeight * 4)];
            int hr = DcompHostNative.DcompHostPresenterReadbackBgra(
                presenter,
                materialPixels,
                currentMaterialWidth,
                currentMaterialHeight,
                currentMaterialWidth * 4);
            if (hr != 0)
            {
                Log($"GPU recording readback failed: HRESULT 0x{hr:X8}");
                return false;
            }
        }

        CompositePremultipliedBgra(
            background,
            frameWidth,
            frameHeight,
            materialPixels,
            currentMaterialWidth,
            currentMaterialHeight,
            currentMaterialX,
            currentMaterialY);
        return true;
    }

    private static void CompositePremultipliedBgra(
        byte[] destination,
        int destinationWidth,
        int destinationHeight,
        byte[] source,
        int sourceWidth,
        int sourceHeight,
        int destinationX,
        int destinationY)
    {
        int left = Math.Max(0, destinationX);
        int top = Math.Max(0, destinationY);
        int right = Math.Min(destinationWidth, destinationX + sourceWidth);
        int bottom = Math.Min(destinationHeight, destinationY + sourceHeight);
        if (left >= right || top >= bottom)
        {
            return;
        }

        for (int y = top; y < bottom; y++)
        {
            int sourceY = y - destinationY;
            int destinationRow = y * destinationWidth * 4;
            int sourceRow = sourceY * sourceWidth * 4;
            for (int x = left; x < right; x++)
            {
                int sourceIndex = sourceRow + (x - destinationX) * 4;
                byte alpha = source[sourceIndex + 3];
                if (alpha == 0)
                {
                    continue;
                }

                int destinationIndex = destinationRow + x * 4;
                if (alpha == 255)
                {
                    destination[destinationIndex + 0] = source[sourceIndex + 0];
                    destination[destinationIndex + 1] = source[sourceIndex + 1];
                    destination[destinationIndex + 2] = source[sourceIndex + 2];
                    destination[destinationIndex + 3] = 255;
                    continue;
                }

                int inverseAlpha = 255 - alpha;
                destination[destinationIndex + 0] = CompositePremultipliedByte(source[sourceIndex + 0], destination[destinationIndex + 0], inverseAlpha);
                destination[destinationIndex + 1] = CompositePremultipliedByte(source[sourceIndex + 1], destination[destinationIndex + 1], inverseAlpha);
                destination[destinationIndex + 2] = CompositePremultipliedByte(source[sourceIndex + 2], destination[destinationIndex + 2], inverseAlpha);
                destination[destinationIndex + 3] = 255;
            }
        }
    }

    private static byte CompositePremultipliedByte(byte source, byte destination, int inverseAlpha)
        => (byte)Math.Clamp(source + (destination * inverseAlpha + 127) / 255, 0, 255);

    private Point GetCursorOnFrame()
    {
        Point cursor = Cursor.Position;
        return new Point(cursor.X - monitorRect.Left, cursor.Y - monitorRect.Top);
    }

    private RecordingFrameState BuildRecordingFrameState(Point cursorOnFrame)
    {
        return new RecordingFrameState(
            Volatile.Read(ref panelX),
            Volatile.Read(ref panelY),
            PanelWidth,
            PanelHeight,
            panelSelected,
            cursorOnFrame,
            RecordingDrawCursor);
    }

    private RecordingFrameContext BuildRecordingFrameContext(int frameWidth, int frameHeight, Point cursorOnFrame)
        => new(
            frameWidth,
            frameHeight,
            GetPanelGeometry(),
            CurrentGlassStage,
            recordingRequested,
            cursorOnFrame,
            new Point(monitorRect.Left, monitorRect.Top));

    private int ComputeRecordingFrameRepeatCount()
    {
        long startTicks = Volatile.Read(ref recordingStartTicks);
        if (startTicks <= 0)
        {
            return 1;
        }

        double elapsedSeconds = Math.Max(0.0, (stopwatch.ElapsedTicks - startTicks) / (double)Stopwatch.Frequency);
        int targetFrameOrdinal = Math.Max(1, (int)Math.Floor(elapsedSeconds * RecordingFps) + 1);
        while (true)
        {
            int current = Volatile.Read(ref recordingNextFrameOrdinal);
            int repeatCount = Math.Min(Math.Max(1, targetFrameOrdinal - current), Math.Max(1, RecordingFps));
            if (Interlocked.CompareExchange(ref recordingNextFrameOrdinal, current + repeatCount, current) == current)
            {
                return repeatCount;
            }
        }
    }

    private async Task CaptureRecordingOverlayFramesAsync(
        IReadOnlyList<IGlassOverlay> overlays,
        RecordingFrameContext context,
        List<RecordingOverlayFrame> frames)
    {
        foreach (IGlassOverlay overlay in overlays)
        {
            IReadOnlyList<RecordingOverlayFrame> captured;
            try
            {
                captured = await overlay.CaptureRecordingFramesAsync(context, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log($"Recording overlay capture failed for {overlay.GetType().Name}: " + ex.Message);
                continue;
            }

            foreach (RecordingOverlayFrame frame in captured)
            {
                frames.Add(frame);
            }
        }
    }

    private static void DisposeRecordingOverlayFrames(IEnumerable<RecordingOverlayFrame> frames)
    {
        foreach (RecordingOverlayFrame frame in frames)
        {
            frame.Dispose();
        }
    }

    private RecordingController? StartEncoderForActualFrame(int width, int height)
    {
        try
        {
            Directory.CreateDirectory(recordingOutputDir);
            string path = Path.Combine(recordingOutputDir, $"record_{DateTime.Now:yyyyMMdd_HHmmss}_{width}x{height}.mp4");
            RecordingController activeRecorder = RecordingController.Start(
                FfmpegPath,
                path,
                width,
                height,
                RecordingFps,
                RecordingEncoder,
                RecordingQueueCapacity,
                Log);
            recorder = activeRecorder;
            currentRecordingPath = path;
            Log($"Recording encoder started from actual frame size: {width}x{height}");
            WriteSummary("recording encoder started");
            return activeRecorder;
        }
        catch (Exception ex)
        {
            recordingRequested = false;
            recorder = null;
            currentRecordingPath = string.Empty;
            recordingTimer?.Stop();
            recordingTimer?.Dispose();
            recordingTimer = null;
            RaiseRecordingChanged(false);
            Log("Recording encoder start failed: " + ex);
            MessageBox.Show(
                "Unable to start internal recording. Install ffmpeg or set LIQUID_GLASS_FFMPEG to ffmpeg.exe.\n\n" + ex.Message,
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return null;
        }
    }

}
