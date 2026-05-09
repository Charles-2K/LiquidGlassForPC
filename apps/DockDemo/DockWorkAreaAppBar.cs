using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LiquidGlassForPC;

namespace LiquidGlassForPC.DockDemo;

internal sealed class DockWorkAreaAppBar : Form
{
    private const uint ABM_NEW = 0x00000000;
    private const uint ABM_REMOVE = 0x00000001;
    private const uint ABM_QUERYPOS = 0x00000002;
    private const uint ABM_SETPOS = 0x00000003;
    private const uint ABE_BOTTOM = 3;
    private const int ABN_POSCHANGED = 1;
    private static readonly Color TransparentKeyColor = Color.FromArgb(7, 8, 9);

    private readonly uint callbackMessage;
    private readonly Dictionary<string, Rectangle> baselineWorkAreas = new(StringComparer.Ordinal);
    private bool registered;
    private Rectangle reservedRect = Rectangle.Empty;

    public DockWorkAreaAppBar()
    {
        callbackMessage = RegisterWindowMessage("LiquidGlassForPCDockWorkAreaAppBar");
        Text = "LiquidGlassForPC Dock Work Area";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        BackColor = TransparentKeyColor;
        TransparencyKey = TransparentKeyColor;
        Bounds = new Rectangle(-32000, -32000, 1, 1);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle &= ~DemoNativeMethods.WS_EX_APPWINDOW;
            cp.ExStyle |= DemoNativeMethods.WS_EX_TOOLWINDOW | DemoNativeMethods.WS_EX_NOACTIVATE | DemoNativeMethods.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    public void ReserveForDock(LiquidGlassPanel panel)
    {
        if (panel.PanelHwnd == IntPtr.Zero || IsDisposed)
        {
            return;
        }

        PanelGeometry geometry = panel.Geometry;
        Point origin = panel.MonitorOrigin;
        int dockTop = origin.Y + geometry.Y;
        Screen dockScreen = Screen.FromPoint(new Point(origin.X + geometry.X + Math.Max(1, geometry.Width) / 2, dockTop));
        Rectangle monitor = dockScreen.Bounds;
        Rectangle baselineWorkArea = GetBaselineWorkArea(dockScreen);
        int availableBottom = Math.Clamp(baselineWorkArea.Bottom, monitor.Top + 1, monitor.Bottom);
        int dockBottom = dockTop + Math.Max(1, geometry.Height);
        int dockBottomGap = Math.Max(0, monitor.Bottom - dockBottom);
        int maxBottom = Math.Clamp(dockTop - dockBottomGap, monitor.Top + 1, availableBottom);
        int reservedHeight = Math.Clamp(availableBottom - maxBottom, 1, monitor.Height);
        Rectangle nextRect = new(monitor.Left, availableBottom - reservedHeight, monitor.Width, reservedHeight);

        if (!IsHandleCreated)
        {
            CreateHandle();
        }

        if (!Visible)
        {
            Show();
        }

        EnsureRegistered();
        ApplyReservation(nextRect);
    }

    public void Release()
    {
        reservedRect = Rectangle.Empty;
        RemoveAppBar();
        if (Visible)
        {
            Hide();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == DemoNativeMethods.WM_NCHITTEST)
        {
            m.Result = new IntPtr(DemoNativeMethods.HTTRANSPARENT);
            return;
        }

        if (callbackMessage != 0 && m.Msg == callbackMessage && m.WParam.ToInt32() == ABN_POSCHANGED)
        {
            if (!reservedRect.IsEmpty)
            {
                ApplyReservation(reservedRect);
            }
        }

        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        RemoveAppBar();
        base.Dispose(disposing);
    }

    private void EnsureRegistered()
    {
        if (registered || !IsHandleCreated)
        {
            return;
        }

        AppBarData data = CreateAppBarData();
        registered = SHAppBarMessage(ABM_NEW, ref data) != IntPtr.Zero;
    }

    private void RemoveAppBar()
    {
        if (!registered || !IsHandleCreated)
        {
            registered = false;
            return;
        }

        AppBarData data = CreateAppBarData();
        SHAppBarMessage(ABM_REMOVE, ref data);
        registered = false;
    }

    private void ApplyReservation(Rectangle rect)
    {
        if (!registered || !IsHandleCreated)
        {
            return;
        }

        reservedRect = rect;
        AppBarData data = CreateAppBarData();
        data.uEdge = ABE_BOTTOM;
        data.rc = AppBarRect.FromRectangle(rect);
        SHAppBarMessage(ABM_QUERYPOS, ref data);

        int height = Math.Max(1, rect.Height);
        data.rc.Left = rect.Left;
        data.rc.Right = rect.Right;
        data.rc.Top = data.rc.Bottom - height;
        SHAppBarMessage(ABM_SETPOS, ref data);

        Rectangle applied = data.rc.ToRectangle();
        DemoNativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            applied.Left,
            applied.Top,
            Math.Max(1, applied.Width),
            Math.Max(1, applied.Height),
            DemoNativeMethods.SWP_NOACTIVATE | DemoNativeMethods.SWP_NOCOPYBITS | DemoNativeMethods.SWP_SHOWWINDOW);
    }

    private AppBarData CreateAppBarData()
        => new()
        {
            cbSize = (uint)Marshal.SizeOf<AppBarData>(),
            hWnd = Handle,
            uCallbackMessage = callbackMessage
        };

    private Rectangle GetBaselineWorkArea(Screen screen)
    {
        string key = $"{screen.Bounds.Left},{screen.Bounds.Top},{screen.Bounds.Width},{screen.Bounds.Height}";
        if (!baselineWorkAreas.TryGetValue(key, out Rectangle workArea))
        {
            workArea = screen.WorkingArea;
            baselineWorkAreas[key] = workArea;
        }

        return workArea;
    }

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref AppBarData pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string lpString);

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public AppBarRect rc;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public static AppBarRect FromRectangle(Rectangle rect)
            => new()
            {
                Left = rect.Left,
                Top = rect.Top,
                Right = rect.Right,
                Bottom = rect.Bottom
            };

        public Rectangle ToRectangle()
            => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }
}
