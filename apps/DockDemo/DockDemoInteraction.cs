using System;
using System.Drawing;
using System.Windows.Forms;
using LiquidGlassForPC;

namespace LiquidGlassForPC.DockDemo;

internal sealed class DockDemoInteraction
{
    private const int StageDoubleClickMaxMs = 200;
    private const int StageDoubleClickMoveTolerance = 6;
    private const int LongPressClickCancelMs = 420;
    private readonly LiquidGlassPanel panel;
    private readonly DockOverlay dock;
    private readonly DockSettings dockSettings;
    private bool dragging;
    private bool moved;
    private Point dragStart;
    private DateTime pointerDownAtUtc;
    private DateTime lastStageClickAtUtc = DateTime.MinValue;
    private Point lastStageClickScreen;
    private int pendingDockIndex = -1;

    public DockDemoInteraction(LiquidGlassPanel panel, DockOverlay dock, DockSettings dockSettings)
    {
        this.panel = panel;
        this.dock = dock;
        this.dockSettings = dockSettings;
    }

    public void OnInputReceived(object? sender, GlassInputEventArgs e)
    {
        switch (e.Kind)
        {
            case GlassInputKind.KeyDown:
                HandleKey(e);
                break;
            case GlassInputKind.PointerDown:
                HandlePointerDown(e);
                break;
            case GlassInputKind.PointerMove:
                HandlePointerMove(e);
                break;
            case GlassInputKind.PointerUp:
                HandlePointerUp(e);
                break;
        }
    }

    private void HandleKey(GlassInputEventArgs e)
    {
        if (e.KeyCode == Keys.R)
        {
            panel.ToggleRecording();
            e.Handled = true;
        }
    }

    private void HandlePointerDown(GlassInputEventArgs e)
    {
        if (!dockSettings.Enabled)
        {
            pendingDockIndex = GetNonDockControlIndex(e.LocalPosition.X, e.LocalPosition.Y, panel.Geometry, dock.NonDockItemCount, dockSettings);
            dock.SetDockHover(pendingDockIndex);
        }

        if (dockSettings.Enabled && dock.IsContextMenuOpen)
        {
            if (e.Button == MouseButtons.Left)
            {
                e.Handled = dock.HandleContextMenuPointerDown(e.ScreenPosition);
                return;
            }

            dock.HideContextMenu();
        }

        if (dockSettings.Enabled && e.Button == MouseButtons.Right)
        {
            int contextIndex = GetDockItemIndex(e.LocalPosition.X, e.LocalPosition.Y, panel.Geometry, dock.DockItemCount, dockSettings);
            if (contextIndex >= 0)
            {
                dock.ToggleDockItemTopMost(contextIndex);
                e.Handled = true;
            }

            return;
        }

        if (e.Button != MouseButtons.Left || !e.IsPanelHit || e.IsResizeHit)
        {
            return;
        }

        int dockIndex = dockSettings.Enabled
            ? GetDockItemIndex(e.LocalPosition.X, e.LocalPosition.Y, panel.Geometry, dock.DockItemCount, dockSettings)
            : pendingDockIndex;
        if (IsStageDoubleClick(e, dockIndex))
        {
            dock.SetDockHover(-1);
            panel.AdvanceStage();
            e.Handled = true;
            return;
        }

        pendingDockIndex = dockIndex;
        dragging = true;
        moved = false;
        dragStart = e.ScreenPosition;
        pointerDownAtUtc = DateTime.UtcNow;
        e.Handled = true;
    }

    private void HandlePointerMove(GlassInputEventArgs e)
    {
        if (!dragging)
        {
            if (!dockSettings.Enabled)
            {
                int nonDockHoverIndex = GetNonDockControlIndex(e.LocalPosition.X, e.LocalPosition.Y, panel.Geometry, dock.NonDockItemCount, dockSettings);
                dock.SetDockHover(nonDockHoverIndex);
                e.Handled = nonDockHoverIndex >= 0;
                return;
            }

            int hoverIndex = GetDockItemIndex(e.LocalPosition.X, e.LocalPosition.Y, panel.Geometry, dock.DockItemCount, dockSettings);
            dock.SetDockHover(hoverIndex);
            e.Handled = hoverIndex >= 0;
            return;
        }

        dock.SetDockHover(-1);
        if (!moved &&
            (Math.Abs(e.ScreenPosition.X - dragStart.X) > 3 ||
             Math.Abs(e.ScreenPosition.Y - dragStart.Y) > 3))
        {
            moved = true;
        }

        e.Handled = true;
    }

    private void HandlePointerUp(GlassInputEventArgs e)
    {
        if (!dragging)
        {
            return;
        }

        dragging = false;
        bool longPress = (DateTime.UtcNow - pointerDownAtUtc).TotalMilliseconds >= LongPressClickCancelMs;

        if (!moved && !longPress)
        {
            if (dockSettings.Enabled || pendingDockIndex >= 0)
            {
                InvokeDockAction(pendingDockIndex);
            }
        }

        pendingDockIndex = -1;
        dock.SetDockHover(GetActiveControlIndex(e.LocalPosition.X, e.LocalPosition.Y));
        e.Handled = true;
    }

    private void InvokeDockAction(int index)
    {
        dock.InvokeDockAction(index);
    }

    private bool IsStageDoubleClick(GlassInputEventArgs e, int dockIndex)
    {
        if (dockIndex >= 0)
        {
            lastStageClickAtUtc = DateTime.MinValue;
            return false;
        }

        DateTime now = DateTime.UtcNow;
        bool fastEnough = (now - lastStageClickAtUtc).TotalMilliseconds <= StageDoubleClickMaxMs;
        bool closeEnough =
            Math.Abs(e.ScreenPosition.X - lastStageClickScreen.X) <= StageDoubleClickMoveTolerance &&
            Math.Abs(e.ScreenPosition.Y - lastStageClickScreen.Y) <= StageDoubleClickMoveTolerance;

        lastStageClickAtUtc = now;
        lastStageClickScreen = e.ScreenPosition;

        if (!fastEnough || !closeEnough)
        {
            return false;
        }

        lastStageClickAtUtc = DateTime.MinValue;
        return true;
    }

    private static int GetDockItemIndex(int x, int y, PanelGeometry geometry, int dockItemCount, DockSettings dockSettings)
    {
        if (!dockSettings.Enabled || dockItemCount <= 0)
        {
            return -1;
        }

        return GetCenteredItemIndex(x, y, geometry, dockItemCount, dockSettings.IconSize, dockSettings.IconGap);
    }

    private static int GetNonDockControlIndex(int x, int y, PanelGeometry geometry, int itemCount, DockSettings dockSettings)
        => GetCenteredItemIndex(x, y, geometry, itemCount, dockSettings.IconSize, dockSettings.IconGap);

    private int GetActiveControlIndex(int x, int y)
        => dockSettings.Enabled
            ? GetDockItemIndex(x, y, panel.Geometry, dock.DockItemCount, dockSettings)
            : GetNonDockControlIndex(x, y, panel.Geometry, dock.NonDockItemCount, dockSettings);

    private static int GetCenteredItemIndex(int x, int y, PanelGeometry geometry, int dockItemCount, int itemSize, int itemGap)
    {
        if (dockItemCount <= 0)
        {
            return -1;
        }

        int dockTop = (geometry.Height - itemSize) / 2;
        if (y < dockTop - 6 || y >= dockTop + itemSize + 6)
        {
            return -1;
        }

        int dockWidth = dockItemCount * itemSize + Math.Max(0, dockItemCount - 1) * itemGap;
        int dockLeft = Math.Max(0, (geometry.Width - dockWidth) / 2);
        if (x < dockLeft || x >= dockLeft + dockWidth)
        {
            return -1;
        }

        int relativeX = x - dockLeft;
        int stride = itemSize + itemGap;
        int index = relativeX / stride;
        if (index < 0 || index >= dockItemCount)
        {
            return -1;
        }

        return relativeX % stride < itemSize ? index : -1;
    }
}
