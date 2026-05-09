using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using LiquidGlassForPC;

namespace LiquidGlassForPC.DockDemo;

internal sealed class DockWindowBoundsGuard
{
    private const int MinimumWindowHeight = 180;
    private const int MinimumWindowWidth = 120;
    private static readonly HashSet<string> IgnoredWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd"
    };
    private readonly int currentProcessId = Environment.ProcessId;

    public void KeepWindowsAboveDock(LiquidGlassPanel panel)
    {
        if (panel.PanelHwnd == IntPtr.Zero)
        {
            return;
        }

        PanelGeometry geometry = panel.Geometry;
        Point origin = panel.MonitorOrigin;
        int dockTop = origin.Y + geometry.Y;
        Screen dockScreen = Screen.FromPoint(new Point(origin.X + geometry.X + Math.Max(1, geometry.Width) / 2, dockTop));
        Rectangle dockMonitor = dockScreen.Bounds;
        int dockBottom = dockTop + Math.Max(1, geometry.Height);
        int dockBottomGap = Math.Max(0, dockMonitor.Bottom - dockBottom);
        int maxBottom = Math.Clamp(dockTop - dockBottomGap, dockMonitor.Top + 1, dockMonitor.Bottom);

        DockDiscoveryNative.EnumWindows((hwnd, _) =>
        {
            TryKeepWindowAboveDock(hwnd, dockMonitor, maxBottom);
            return true;
        }, IntPtr.Zero);
    }

    private void TryKeepWindowAboveDock(IntPtr hwnd, Rectangle dockMonitor, int maxBottom)
    {
        if (hwnd == IntPtr.Zero ||
            DockDiscoveryNative.IsIconic(hwnd) ||
            !DockDiscoveryNative.IsWindowVisible(hwnd))
        {
            return;
        }

        string className = DockDiscoveryNative.GetWindowClassName(hwnd);
        if (IgnoredWindowClasses.Contains(className))
        {
            return;
        }

        DockDiscoveryNative.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || unchecked((int)pid) == currentProcessId)
        {
            return;
        }

        if (!DockDiscoveryNative.GetWindowRect(hwnd, out DockDiscoveryNative.WindowRect nativeRect))
        {
            return;
        }

        Rectangle rect = nativeRect.ToRectangle();
        if (!IsResizableCandidate(rect, dockMonitor))
        {
            return;
        }

        if (rect.Bottom <= maxBottom)
        {
            return;
        }

        if (DockDiscoveryNative.IsZoomed(hwnd))
        {
            return;
        }

        int nextY = rect.Top;
        int nextHeight = maxBottom - rect.Top;
        if (nextHeight < MinimumWindowHeight)
        {
            nextHeight = Math.Min(MinimumWindowHeight, Math.Max(1, dockMonitor.Height));
            nextY = Math.Max(dockMonitor.Top, maxBottom - nextHeight);
        }

        if (nextHeight <= 0)
        {
            return;
        }

        DockDiscoveryNative.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            rect.Left,
            nextY,
            rect.Width,
            nextHeight,
            DockDiscoveryNative.SWP_NOZORDER |
            DockDiscoveryNative.SWP_NOACTIVATE |
            DockDiscoveryNative.SWP_NOOWNERZORDER);
    }

    private static bool IsResizableCandidate(Rectangle rect, Rectangle dockMonitor)
    {
        return rect.Width >= MinimumWindowWidth &&
            rect.Height > 0 &&
            rect.IntersectsWith(dockMonitor);
    }
}
