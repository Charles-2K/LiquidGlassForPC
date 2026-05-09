using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LiquidGlassForPC;

internal readonly record struct RecordingFrameState(
    int PanelX,
    int PanelY,
    int PanelWidth,
    int PanelHeight,
    bool PanelSelected,
    Point Cursor,
    bool DrawCursor);

internal static class RecordingComposer
{
    public static void DrawOverlaysOnly(
        byte[] pixels,
        int width,
        int height,
        RecordingFrameState state,
        IReadOnlyList<RecordingOverlayFrame> overlayFrames,
        IReadOnlyList<IGlassOverlay> overlays,
        RecordingFrameContext context)
    {
        using Bitmap bitmap = new(width, height, PixelFormat.Format32bppArgb);
        Rectangle bounds = new(0, 0, width, height);
        BitmapData data = bitmap.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            DrawRecordingOverlayFrames(graphics, overlayFrames);
            DrawRecordingOverlays(graphics, overlays, context);
            if (state.PanelSelected)
            {
                DrawResizeFrame(graphics, state);
            }

            if (state.DrawCursor)
            {
                DrawCursor(graphics, state.Cursor);
            }
        }

        data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void DrawRecordingOverlayFrames(Graphics graphics, IReadOnlyList<RecordingOverlayFrame> frames)
    {
        if (frames.Count == 0)
        {
            return;
        }

        List<RecordingOverlayFrame> ordered = new(frames);
        ordered.Sort((left, right) => left.ZIndex.CompareTo(right.ZIndex));
        foreach (RecordingOverlayFrame frame in ordered)
        {
            if (frame.Destination.Width <= 0 || frame.Destination.Height <= 0)
            {
                continue;
            }

            graphics.DrawImage(frame.Bitmap, frame.Destination);
        }
    }

    private static void DrawRecordingOverlays(Graphics graphics, IReadOnlyList<IGlassOverlay> overlays, RecordingFrameContext context)
    {
        foreach (IGlassOverlay overlay in overlays)
        {
            overlay.DrawForRecording(graphics, context);
        }
    }

    private static void DrawResizeFrame(Graphics graphics, RecordingFrameState state)
    {
        const int framePad = 2;
        const int handleSize = 8;
        Rectangle rect = new(state.PanelX - framePad, state.PanelY - framePad, System.Math.Max(1, state.PanelWidth + framePad * 2), System.Math.Max(1, state.PanelHeight + framePad * 2));
        using Pen framePen = new(Color.FromArgb(145, 205, 255), 2) { Alignment = PenAlignment.Inset };
        graphics.SmoothingMode = SmoothingMode.None;
        graphics.DrawRectangle(framePen, rect);
        using SolidBrush handleBrush = new(Color.White);
        using Pen handlePen = new(Color.FromArgb(145, 205, 255), 1);
        DrawHandle(graphics, handleBrush, handlePen, rect.Left, rect.Top, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, rect.Right, rect.Top, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, rect.Left, rect.Bottom, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, rect.Right, rect.Bottom, handleSize);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
    }

    private static void DrawHandle(Graphics graphics, Brush brush, Pen pen, int centerX, int centerY, int size)
    {
        int half = size / 2;
        Rectangle rect = new(centerX - half, centerY - half, size, size);
        graphics.FillRectangle(brush, rect);
        graphics.DrawRectangle(pen, rect);
    }

    private static void DrawCursor(Graphics graphics, Point cursor)
    {
        if (cursor.X < -32 || cursor.Y < -32)
        {
            return;
        }

        PointF[] points =
        {
            new(cursor.X, cursor.Y),
            new(cursor.X, cursor.Y + 24),
            new(cursor.X + 6, cursor.Y + 18),
            new(cursor.X + 10, cursor.Y + 28),
            new(cursor.X + 15, cursor.Y + 26),
            new(cursor.X + 11, cursor.Y + 16),
            new(cursor.X + 20, cursor.Y + 16)
        };
        using GraphicsPath path = new();
        path.AddPolygon(points);
        using Pen outline = new(Color.FromArgb(220, 0, 0, 0), 3.0f) { LineJoin = LineJoin.Round };
        using Pen stroke = new(Color.White, 1.2f) { LineJoin = LineJoin.Round };
        using SolidBrush fill = new(Color.White);
        graphics.FillPath(fill, path);
        graphics.DrawPath(outline, path);
        graphics.DrawPath(stroke, path);
    }
}
