using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LiquidGlassForPC;

internal sealed class PanelInputForm : Form
{
    private const int InputMargin = ResizeFrameForm.SelectionOuterMargin;
    private const int ResizeHitMargin = 8;
    private const int SelectionLongPressDelayMs = 420;
    private const int SelectionLongPressMoveTolerance = 6;
    private readonly PanelHostForm owner;
    private int cornerRadius;
    private int panelWidth = 1;
    private int panelHeight = 1;
    private bool dragging;
    private bool resizing;
    private bool moved;
    private bool hostCapturedPointer;
    private int dragOffsetX;
    private int dragOffsetY;
    private int dragStartScreenX;
    private int dragStartScreenY;
    private bool selectionLongPressPending;
    private bool releasePendingLongPressSelection;
    private System.Windows.Forms.Timer? selectionLongPressTimer;
    private int selectionLongPressStartScreenX;
    private int selectionLongPressStartScreenY;
    private ResizeEdges resizeEdges;
    private PanelGeometry resizeStartGeometry;
    private int resizeStartScreenX;
    private int resizeStartScreenY;

    public bool IsPanelResizeActive => resizing;

    public PanelInputForm(PanelHostForm owner, int cornerRadius)
    {
        this.owner = owner;
        this.cornerRadius = cornerRadius;

        Text = "LiquidGlassForPC Input";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        BackColor = Color.Black;

        MouseDown += OnInputMouseDown;
        MouseMove += OnInputMouseMove;
        MouseUp += OnInputMouseUp;
        MouseWheel += OnInputMouseWheel;
        MouseEnter += (_, _) => Focus();
        MouseLeave += (_, _) =>
        {
            CancelSelectionLongPress();
            if (!dragging && !resizing)
            {
                ClearHover();
                Cursor = Cursors.Default;
            }
        };
        KeyDown += (_, e) =>
        {
            if (owner.IsPanelSelected)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    owner.RequestClose();
                }

                return;
            }

            GlassInputEventArgs args = CreateKeyEvent(e.KeyCode);
            owner.RaiseInputFromShim(args);
            if (!args.Handled && e.KeyCode == Keys.Escape)
            {
                owner.RequestClose();
            }
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelSelectionLongPress();
        }

        base.Dispose(disposing);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle &= ~NativeMethods.WS_EX_APPWINDOW;
            cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.SetLayeredWindowAttributes(Handle, 0, 1, NativeMethods.LWA_ALPHA);
        NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }

    public void MoveTo(int x, int y, int width, int height, int radius)
    {
        cornerRadius = radius;
        panelWidth = Math.Max(1, width);
        panelHeight = Math.Max(1, height);
        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HWND_TOPMOST,
            x - InputMargin,
            y - InputMargin,
            panelWidth + InputMargin * 2,
            panelHeight + InputMargin * 2,
            NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOCOPYBITS);
    }

    public void SetGlassStage(GlassStage stage)
    {
    }

    public void ClearHover()
    {
        owner.SetDockHoverFromInput(-1);
    }

    private void OnInputMouseDown(object? sender, MouseEventArgs e)
    {
        CancelSelectionLongPress();
        int panelLocalX = ToPanelLocalX(e.X);
        int panelLocalY = ToPanelLocalY(e.Y);
        bool inInteractive = PointInInteractiveLocal(panelLocalX, panelLocalY);
        if (!inInteractive)
        {
            CancelSelectionLongPress();
            return;
        }

        ResizeEdges hitEdges = owner.IsPanelSelected ? HitTestResizeEdges(panelLocalX, panelLocalY) : ResizeEdges.None;
        bool inPanel = owner.PointInPanelLocal(panelLocalX, panelLocalY);
        bool resizeHit = hitEdges != ResizeEdges.None;

        if (owner.IsPanelSelected)
        {
            releasePendingLongPressSelection = false;
            ClearHover();
            if (e.Button != MouseButtons.Left || (!inPanel && !resizeHit))
            {
                return;
            }

            if (resizeHit)
            {
                BeginInternalResize(hitEdges);
            }
            else
            {
                BeginInternalDrag(panelLocalX, panelLocalY);
            }

            return;
        }

        GlassInputEventArgs args = CreatePointerEvent(GlassInputKind.PointerDown, e, inPanel, resizeHit);
        owner.RaiseInputFromShim(args);

        if (e.Button == MouseButtons.Left && !owner.IsPanelSelected)
        {
            hostCapturedPointer = true;
            Capture = true;
            StartSelectionLongPress();
        }

        if (e.Button == MouseButtons.Left && args.Handled)
        {
            hostCapturedPointer = true;
            Capture = true;
        }

        if (e.Button != MouseButtons.Left || args.Handled || (!inPanel && !resizeHit))
        {
            return;
        }

        if (!owner.IsPanelSelected)
        {
            return;
        }

        resizeEdges = hitEdges;
        if (resizeEdges == ResizeEdges.None)
        {
            return;
        }

        BeginInternalResize(resizeEdges);
    }

    private void OnInputMouseMove(object? sender, MouseEventArgs e)
    {
        int panelLocalX = ToPanelLocalX(e.X);
        int panelLocalY = ToPanelLocalY(e.Y);
        CancelSelectionLongPressIfMoved();

        if (resizing)
        {
            Point resizeScreen = Cursor.Position;
            owner.ResizePanelFromScreen(resizeScreen.X, resizeScreen.Y, resizeEdges, resizeStartGeometry, resizeStartScreenX, resizeStartScreenY);
            return;
        }

        if (dragging)
        {
            ClearHover();
            Point screen = Cursor.Position;
            if (Math.Abs(screen.X - dragStartScreenX) > 3 || Math.Abs(screen.Y - dragStartScreenY) > 3)
            {
                moved = true;
            }

            if (moved)
            {
                owner.SetPanelPositionFromScreen(screen.X, screen.Y, dragOffsetX, dragOffsetY);
            }

            Cursor = Cursors.Default;
            return;
        }

        if (owner.IsPanelSelected)
        {
            ResizeEdges hoverEdges = HitTestResizeEdges(panelLocalX, panelLocalY);
            ClearHover();
            Cursor = CursorForEdges(hoverEdges);
            return;
        }

        GlassInputEventArgs args = CreatePointerEvent(
            GlassInputKind.PointerMove,
            e,
            owner.PointInPanelLocal(panelLocalX, panelLocalY),
            false);
        owner.RaiseInputFromShim(args);
        Cursor = Cursors.Default;
    }

    private void OnInputMouseWheel(object? sender, MouseEventArgs e)
    {
        int direction = Math.Sign(e.Delta);
        if (direction == 0)
        {
            return;
        }

        int panelLocalX = ToPanelLocalX(e.X);
        int panelLocalY = ToPanelLocalY(e.Y);
        if (owner.IsPanelSelected)
        {
            AdjustSourceOverscanFromWheel(e);
            return;
        }

        GlassInputEventArgs args = CreatePointerEvent(
            GlassInputKind.PointerWheel,
            e,
            owner.PointInPanelLocal(panelLocalX, panelLocalY),
            false);
        owner.RaiseInputFromShim(args);
        if (args.Handled)
        {
            return;
        }

        AdjustSourceOverscanFromWheel(e);
    }

    private void AdjustSourceOverscanFromWheel(MouseEventArgs e)
    {
        int direction = Math.Sign(e.Delta);
        if (direction == 0)
        {
            return;
        }

        Keys modifiers = ModifierKeys;
        bool ctrl = (modifiers & Keys.Control) == Keys.Control;
        bool shift = (modifiers & Keys.Shift) == Keys.Shift;
        int stepX = ctrl || !shift ? direction : 0;
        int stepY = shift || !ctrl ? direction : 0;
        owner.AdjustSourceOverscanSteps(stepX, stepY);
    }

    private void OnInputMouseUp(object? sender, MouseEventArgs e)
    {
        CancelSelectionLongPress();
        int panelLocalX = ToPanelLocalX(e.X);
        int panelLocalY = ToPanelLocalY(e.Y);

        if (dragging)
        {
            dragging = false;
            hostCapturedPointer = false;
            Capture = false;

            Point dragLocal = PointToClient(Cursor.Position);
            panelLocalX = ToPanelLocalX(dragLocal.X);
            panelLocalY = ToPanelLocalY(dragLocal.Y);
            Cursor = ClientRectangle.Contains(dragLocal) ? CursorForEdges(HitTestResizeEdges(panelLocalX, panelLocalY)) : Cursors.Default;
            return;
        }

        if (!resizing)
        {
            if (!owner.IsPanelSelected || releasePendingLongPressSelection)
            {
                owner.RaiseInputFromShim(CreatePointerEvent(
                    GlassInputKind.PointerUp,
                    e,
                    owner.PointInPanelLocal(panelLocalX, panelLocalY),
                    false));
            }

            releasePendingLongPressSelection = false;
            if (hostCapturedPointer)
            {
                hostCapturedPointer = false;
                Capture = false;
            }

            return;
        }

        resizing = false;
        hostCapturedPointer = false;
        resizeEdges = ResizeEdges.None;
        Capture = false;
        owner.SyncInputPanelOverlay();

        Point local = PointToClient(Cursor.Position);
        panelLocalX = ToPanelLocalX(local.X);
        panelLocalY = ToPanelLocalY(local.Y);
        Cursor = ClientRectangle.Contains(local) ? CursorForEdges(HitTestResizeEdges(panelLocalX, panelLocalY)) : Cursors.Default;
    }

    private void StartSelectionLongPress()
    {
        CancelSelectionLongPress();
        Point screen = Cursor.Position;
        selectionLongPressStartScreenX = screen.X;
        selectionLongPressStartScreenY = screen.Y;
        selectionLongPressPending = true;
        selectionLongPressTimer = new System.Windows.Forms.Timer { Interval = SelectionLongPressDelayMs };
        selectionLongPressTimer.Tick += OnSelectionLongPressTimerTick;
        selectionLongPressTimer.Start();
    }

    private void OnSelectionLongPressTimerTick(object? sender, EventArgs e)
    {
        CancelSelectionLongPress();
        if (dragging || resizing || !IsHandleCreated)
        {
            return;
        }

        Point screen = Cursor.Position;
        if (Math.Abs(screen.X - selectionLongPressStartScreenX) > SelectionLongPressMoveTolerance ||
            Math.Abs(screen.Y - selectionLongPressStartScreenY) > SelectionLongPressMoveTolerance)
        {
            return;
        }

        owner.SelectPanel();
        releasePendingLongPressSelection = hostCapturedPointer;
        ClearHover();
        Cursor = Cursors.Default;
    }

    private void CancelSelectionLongPressIfMoved()
    {
        if (!selectionLongPressPending)
        {
            return;
        }

        Point screen = Cursor.Position;
        if (Math.Abs(screen.X - selectionLongPressStartScreenX) > SelectionLongPressMoveTolerance ||
            Math.Abs(screen.Y - selectionLongPressStartScreenY) > SelectionLongPressMoveTolerance)
        {
            CancelSelectionLongPress();
        }
    }

    private void CancelSelectionLongPress()
    {
        if (selectionLongPressTimer != null)
        {
            selectionLongPressTimer.Stop();
            selectionLongPressTimer.Tick -= OnSelectionLongPressTimerTick;
            selectionLongPressTimer.Dispose();
            selectionLongPressTimer = null;
        }

        selectionLongPressPending = false;
    }

    private void BeginInternalDrag(int panelLocalX, int panelLocalY)
    {
        owner.BeginPanelDrag();
        dragging = true;
        moved = false;
        dragOffsetX = panelLocalX;
        dragOffsetY = panelLocalY;
        Point screen = Cursor.Position;
        dragStartScreenX = screen.X;
        dragStartScreenY = screen.Y;
        Capture = true;
    }

    private void BeginInternalResize(ResizeEdges edges)
    {
        resizeEdges = edges;
        if (resizeEdges == ResizeEdges.None)
        {
            return;
        }

        owner.BeginPanelDrag();
        resizing = true;
        hostCapturedPointer = false;
        owner.SetResizeFrameVisible(false);
        resizeStartGeometry = owner.GetPanelGeometry();
        Point screen = Cursor.Position;
        resizeStartScreenX = screen.X;
        resizeStartScreenY = screen.Y;
        Capture = true;
        Cursor = CursorForEdges(resizeEdges);
    }

    private GlassInputEventArgs CreatePointerEvent(GlassInputKind kind, MouseEventArgs e, bool inPanel, bool isResizeHit)
    {
        // During captured drags this transparent shim is moved every frame.
        // MouseEventArgs client coordinates can be relative to the shim's
        // previous position; Cursor.Position is the same source the original
        // in-host drag path used and tracks the physical pointer directly.
        Point screen = Cursor.Position;
        return new GlassInputEventArgs(
            kind,
            new Point(ToPanelLocalX(e.X), ToPanelLocalY(e.Y)),
            screen,
            e.Button,
            e.Clicks,
            e.Delta,
            Keys.None,
            ModifierKeys,
            inPanel,
            isResizeHit);
    }

    private GlassInputEventArgs CreateKeyEvent(Keys keyCode)
    {
        Point screen = Cursor.Position;
        Point client = PointToClient(screen);
        return new GlassInputEventArgs(
            GlassInputKind.KeyDown,
            new Point(ToPanelLocalX(client.X), ToPanelLocalY(client.Y)),
            screen,
            MouseButtons.None,
            0,
            0,
            keyCode,
            ModifierKeys,
            false,
            false);
    }

    private ResizeEdges HitTestResizeEdges(int x, int y)
    {
        if (panelWidth <= 0 || panelHeight <= 0 ||
            x < -InputMargin || x > panelWidth + InputMargin ||
            y < -InputMargin || y > panelHeight + InputMargin)
        {
            return ResizeEdges.None;
        }

        ResizeEdges edges = ResizeEdges.None;
        if (x <= ResizeHitMargin)
        {
            edges |= ResizeEdges.Left;
        }
        else if (x >= panelWidth - ResizeHitMargin)
        {
            edges |= ResizeEdges.Right;
        }

        if (y <= ResizeHitMargin)
        {
            edges |= ResizeEdges.Top;
        }
        else if (y >= panelHeight - ResizeHitMargin)
        {
            edges |= ResizeEdges.Bottom;
        }

        return edges;
    }

    private static int ToPanelLocalX(int x)
    {
        return x - InputMargin;
    }

    private static int ToPanelLocalY(int y)
    {
        return y - InputMargin;
    }

    private bool PointInInteractiveLocal(int x, int y)
    {
        return x >= -InputMargin &&
            y >= -InputMargin &&
            x < panelWidth + InputMargin &&
            y < panelHeight + InputMargin;
    }

    private static Cursor CursorForEdges(ResizeEdges edges)
    {
        bool left = (edges & ResizeEdges.Left) != 0;
        bool right = (edges & ResizeEdges.Right) != 0;
        bool top = (edges & ResizeEdges.Top) != 0;
        bool bottom = (edges & ResizeEdges.Bottom) != 0;
        if ((left && top) || (right && bottom))
        {
            return Cursors.SizeNWSE;
        }

        if ((right && top) || (left && bottom))
        {
            return Cursors.SizeNESW;
        }

        if (left || right)
        {
            return Cursors.SizeWE;
        }

        return top || bottom ? Cursors.SizeNS : Cursors.Default;
    }

    private void ApplyRoundedRegion(int width, int height)
    {
        if (!IsHandleCreated || width <= 0 || height <= 0)
        {
            return;
        }

        using GraphicsPath path = CreateRoundedRectanglePath(new Rectangle(0, 0, width, height), cornerRadius);
        Region? oldRegion = Region;
        Region = new Region(path);
        oldRegion?.Dispose();
    }

    private static GraphicsPath CreateRoundedRectanglePath(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(rect);
            path.CloseFigure();
            return path;
        }

        var arc = new Rectangle(rect.Left, rect.Top, diameter, diameter);
        path.AddArc(arc, 180, 90);
        arc.X = rect.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = rect.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = rect.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }
}
