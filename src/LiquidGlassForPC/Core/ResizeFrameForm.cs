using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiquidGlassForPC;

internal sealed class ResizeFrameForm : Form
{
    public const int SelectionOuterMargin = 8;
    private const int FramePad = 2;
    private const int HandleSize = 8;
    private const int FrameStrokeWidth = 2;
    private static readonly Color TransparentKeyColor = Color.FromArgb(4, 5, 6);
    private readonly PanelHostForm owner;
    private int panelWidth = 1;
    private int panelHeight = 1;

    public ResizeFrameForm(PanelHostForm owner)
    {
        this.owner = owner;
        Text = "LiquidGlassForPC Resize Frame";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = TransparentKeyColor;
        TransparencyKey = TransparentKeyColor;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle &= ~NativeMethods.WS_EX_APPWINDOW;
            cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }

    public void MoveTo(int x, int y, int width, int height, int radius)
    {
        if (!IsHandleCreated || width <= 0 || height <= 0)
        {
            return;
        }

        panelWidth = Math.Max(1, width);
        panelHeight = Math.Max(1, height);
        uint flags = NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOCOPYBITS;
        if (Visible)
        {
            flags |= NativeMethods.SWP_SHOWWINDOW;
        }

        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HWND_TOPMOST,
            x - SelectionOuterMargin,
            y - SelectionOuterMargin,
            panelWidth + SelectionOuterMargin * 2,
            panelHeight + SelectionOuterMargin * 2,
            flags);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.None;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Default;

        int left = SelectionOuterMargin - FramePad;
        int top = SelectionOuterMargin - FramePad;
        int width = Math.Max(1, panelWidth + FramePad * 2);
        int height = Math.Max(1, panelHeight + FramePad * 2);
        Rectangle rect = new(left, top, width, height);

        using Pen framePen = new(Color.FromArgb(145, 205, 255), FrameStrokeWidth);
        framePen.Alignment = PenAlignment.Inset;
        e.Graphics.DrawRectangle(framePen, rect);

        using SolidBrush handleBrush = new(Color.White);
        using Pen handlePen = new(Color.FromArgb(145, 205, 255), 1);
        DrawHandle(e.Graphics, handleBrush, handlePen, rect.Left, rect.Top);
        DrawHandle(e.Graphics, handleBrush, handlePen, rect.Right, rect.Top);
        DrawHandle(e.Graphics, handleBrush, handlePen, rect.Left, rect.Bottom);
        DrawHandle(e.Graphics, handleBrush, handlePen, rect.Right, rect.Bottom);
    }

    private static void DrawHandle(Graphics graphics, Brush brush, Pen pen, int centerX, int centerY)
    {
        int half = HandleSize / 2;
        Rectangle handle = new(centerX - half, centerY - half, HandleSize, HandleSize);
        graphics.FillRectangle(brush, handle);
        graphics.DrawRectangle(pen, handle);
    }
}
