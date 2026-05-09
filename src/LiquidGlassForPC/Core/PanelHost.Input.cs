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
    internal bool IsPanelSelected => panelSelected;

    public int BeginPanelDrag()
    {
        Interlocked.Exchange(ref lastPanelMoveTicks, stopwatch.ElapsedTicks);
        int motionVersion = Interlocked.Increment(ref materialMotionVersion);
        Volatile.Write(ref materialPresentedMotionFrameVersion, motionVersion);
        Volatile.Write(ref materialPresentedMotionFrameCount, 0);
        Interlocked.Exchange(ref forceMaterialFrame, 1);

        if (presenter == IntPtr.Zero)
        {
            return motionVersion;
        }

        int currentPanelX = Volatile.Read(ref panelX);
        int currentPanelY = Volatile.Read(ref panelY);
        long nowTicks = stopwatch.ElapsedTicks;
        MaterialScope dragScope = DesiredMaterialScope(nowTicks);
        MaterialScope dragSourceScope = DesiredSourceScope(nowTicks);
        (int fullX, int fullY, int fullWidth, int fullHeight) = ComputeMaterialRect(currentPanelX, currentPanelY, dragScope);
        (int fullSourceX, int fullSourceY, int fullSourceWidth, int fullSourceHeight) = ComputeSourceRect(currentPanelX, currentPanelY, dragSourceScope);
        lock (presenterLock)
        {
            EnsurePresenterMaterialRect(fullX, fullY, fullWidth, fullHeight, fullSourceX, fullSourceY, fullSourceWidth, fullSourceHeight, dragScope, currentPanelX, currentPanelY, presentTransparent: false);
        }

        return motionVersion;
    }

    public void RequestClose()
    {
        if (panelSelected)
        {
            Close();
        }
    }

    public void SelectPanel()
    {
        if (panelSelected)
        {
            MoveResizeFrameOverlay();
            return;
        }

        panelSelected = true;
        SetResizeFrameVisible(true);
    }

    public void DeselectPanel()
    {
        if (!panelSelected)
        {
            return;
        }

        panelSelected = false;
        closeKeyWasDown = false;
        recordKeyWasDown = false;
        Volatile.Write(ref dockHoverIndex, -1);
        SetResizeFrameVisible(false);
        inputPanel?.ClearHover();
        RaiseDockHoverChanged(-1);
    }

    public void SetDockHoverFromInput(int index)
    {
        Volatile.Write(ref dockHoverIndex, index);
        RaiseDockHoverChanged(index);
    }

    private void StartKeyPolling()
    {
        keyPollTimer = new System.Windows.Forms.Timer { Interval = 40 };
        keyPollTimer.Tick += (_, _) =>
        {
            PollSelectionShortcuts();
        };
        keyPollTimer.Start();
    }

    private void PollSelectionShortcuts()
    {
        bool escapeDown = (NativeMethods.GetAsyncKeyState((int)Keys.Escape) & 0x8000) != 0;
        if (panelSelected && escapeDown && !closeKeyWasDown)
        {
            Close();
        }

        closeKeyWasDown = escapeDown;
        if (panelSelected)
        {
            PollShortcut(Keys.R, ref recordKeyWasDown, ToggleRecording);
        }
        else
        {
            recordKeyWasDown = false;
        }

        bool leftDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0;
        if (panelSelected && leftDown && !leftMouseWasDown)
        {
            Point screen = Cursor.Position;
            if (!PointInPanelScreen(screen))
            {
                DeselectPanel();
            }
        }

        leftMouseWasDown = leftDown;
    }

    private bool PointInPanelScreen(Point screen)
    {
        int x = screen.X - monitorRect.Left - Volatile.Read(ref panelX);
        int y = screen.Y - monitorRect.Top - Volatile.Read(ref panelY);
        if (PointInPanelLocal(x, y))
        {
            return true;
        }

        return panelSelected &&
            x >= -ResizeFrameForm.SelectionOuterMargin &&
            y >= -ResizeFrameForm.SelectionOuterMargin &&
            x < PanelWidth + ResizeFrameForm.SelectionOuterMargin &&
            y < PanelHeight + ResizeFrameForm.SelectionOuterMargin;
    }

    private static void PollShortcut(Keys key, ref bool wasDown, Action action)
    {
        bool isDown = (NativeMethods.GetAsyncKeyState((int)key) & 0x8000) != 0;
        if (isDown && !wasDown)
        {
            action();
        }

        wasDown = isDown;
    }

    private void OpenRecordingOutputFolder()
        => OpenFolder(recordingOutputDir, "recording output folder");

    private void OpenFolder(string directory, string label)
    {
        try
        {
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log($"Open {label} failed: " + ex.Message);
        }
    }

    public void SetResizeFrameVisible(bool visible)
    {
        if (resizeFrameOverlay == null || resizeFrameOverlay.IsDisposed)
        {
            return;
        }

        if (visible)
        {
            if (!panelSelected)
            {
                return;
            }

            CancelResizeFrameRestore();
            MoveResizeFrameOverlay();
            resizeFrameOverlay.Show();
            RaiseGeometryChanged();
            inputPanel?.MoveTo(
                monitorRect.Left + Volatile.Read(ref panelX),
                monitorRect.Top + Volatile.Read(ref panelY),
                PanelWidth,
                PanelHeight,
                CornerRadius);
        }
        else
        {
            CancelResizeFrameRestore();
            resizeFrameOverlay.Hide();
        }
    }

}
