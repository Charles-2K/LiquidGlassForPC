using System;
using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

using LiquidGlassForPC;

namespace LiquidGlassForPC.DockDemo;

// Capture-excluded WebView dock that follows the panel. The form itself is
// pure presentation: hit-testing happens in PanelInputShim, message dispatch
// happens in DockOverlay. Construct this directly only if you need the raw
// form; most callers should use DockOverlay instead.
internal sealed class DockOverlayForm : Form
{
    private const int DockHorizontalPadding = 160;
    private const int DockWindowHeight = 260;
    private const int ContextMenuWidthCss = 92;
    private const int ContextMenuHeightCss = 66;
    private const int ContextMenuPaddingCss = 5;
    private const int ContextMenuButtonHeightCss = 28;
    private const double DockHoverScale = 1.14;
    private const int DockLabelBottomAboveIconCss = 8;
    private static readonly Color TransparentKeyColor = Color.FromArgb(1, 2, 3);
    private readonly string html;
    private int dockItemCount;
    private readonly DockSettings dockSettings;
    private WebView2? webView;
    private Action<string>? messageHandler;
    private bool webReady;
    private string? pendingDockItemsJson;
    private int overlayX;
    private int overlayY;
    private int overlayWidth;
    private int overlayHeight;
    private int maxWindowWidth = 1;
    private Rectangle contextMenuBounds = Rectangle.Empty;
    private double contextMenuScale = 1.0;
    private bool contextMenuCanClose;
    private bool contextMenuCanPin;
    private bool contextMenuPinned;
    private int hoverDockIndex = -1;
    private int previousHoverDockIndex = -1;
    private long hoverChangedTicks;
    private bool recordingActive;

    public DockOverlayForm() : this(DockHtml.Create(Array.Empty<DockAppItem>(), new DockSettings()), 2, new DockSettings())
    {
    }

    public DockOverlayForm(string html, int dockItemCount, DockSettings dockSettings)
    {
        this.html = html ?? DockHtml.Create(Array.Empty<DockAppItem>(), dockSettings);
        this.dockItemCount = Math.Max(2, dockItemCount);
        this.dockSettings = dockSettings;
        Text = "LiquidGlassForPC Dock";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000);
        Size = new Size(1, 1);
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = TransparentKeyColor;
        TransparencyKey = TransparentKeyColor;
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

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == DemoNativeMethods.WM_NCHITTEST)
        {
            m.Result = new IntPtr(DemoNativeMethods.HTTRANSPARENT);
            return;
        }

        base.WndProc(ref m);
    }

    public async Task InitializeAsync(Action<string> onMessage)
    {
        messageHandler = onMessage;
        TaskCompletionSource<bool> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        webView = new WebView2
        {
            Name = "LiquidGlassForPCDockWebView",
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.Transparent,
            TabStop = false
        };

        Controls.Add(webView);
        webView.BringToFront();

        await webView.EnsureCoreWebView2Async();
        webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
        webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        webView.CoreWebView2.WebMessageReceived += (_, e) => messageHandler?.Invoke(e.TryGetWebMessageAsString());
        webView.CoreWebView2.NavigationCompleted += (_, _) =>
        {
            webReady = true;
            PushOverlayRect();
            PushDockItems();
            ExcludeFromCapture();
            ready.TrySetResult(true);
        };
        webView.CoreWebView2.NavigateToString(html);
        ExcludeFromCapture();
        await Task.WhenAny(ready.Task, Task.Delay(1200));
    }

    public void MoveTo(int x, int y, int width, int height)
    {
        int dockWidth = dockItemCount * dockSettings.IconSize + Math.Max(0, dockItemCount - 1) * dockSettings.IconGap;
        int requestedWindowWidth = dockWidth + DockHorizontalPadding;
        int windowWidth;
        if (dockSettings.Enabled)
        {
            maxWindowWidth = Math.Max(maxWindowWidth, requestedWindowWidth);
            windowWidth = maxWindowWidth;
        }
        else
        {
            windowWidth = Math.Max(Math.Max(1, width), requestedWindowWidth);
        }

        int windowHeight = dockSettings.Enabled ? DockWindowHeight : Math.Max(Math.Max(1, height), DockWindowHeight);
        int windowX = x + Math.Max(1, width) / 2 - windowWidth / 2;
        int windowY = y + Math.Max(1, height) / 2 - windowHeight / 2;
        overlayX = 0;
        overlayY = 0;
        overlayWidth = windowWidth;
        overlayHeight = windowHeight;
        DemoNativeMethods.SetWindowPos(
            Handle,
            DemoNativeMethods.HWND_TOPMOST,
            windowX,
            windowY,
            windowWidth,
            windowHeight,
            DemoNativeMethods.SWP_SHOWWINDOW | DemoNativeMethods.SWP_NOACTIVATE | DemoNativeMethods.SWP_NOCOPYBITS);
        ExcludeFromCapture();
        PushOverlayRect();
    }

    public void SetDockVisible(bool visible)
    {
        if (visible)
        {
            return;
        }

        HideContextMenu();
        if (Visible)
        {
            Hide();
        }
    }

    public void ExcludeFromCapture()
    {
        if (IsHandleCreated)
        {
            DemoNativeMethods.SetWindowDisplayAffinity(Handle, DemoNativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }

        if (webView?.IsHandleCreated == true)
        {
            ExcludeWindowTree(webView.Handle);
        }
    }

    public void SetDockHover(int index)
    {
        int nextHoverDockIndex = index >= 0 && index < dockItemCount ? index : -1;
        if (hoverDockIndex != nextHoverDockIndex)
        {
            previousHoverDockIndex = hoverDockIndex;
            hoverDockIndex = nextHoverDockIndex;
            hoverChangedTicks = Stopwatch.GetTimestamp();
        }

        if (webView?.CoreWebView2 == null)
        {
            return;
        }

        _ = webView.CoreWebView2.ExecuteScriptAsync($"window.setDockHoverFromHost && window.setDockHoverFromHost({hoverDockIndex})");
    }

    public void SetRecordingActive(bool active)
    {
        recordingActive = active;
        if (webView?.CoreWebView2 == null)
        {
            return;
        }

        _ = webView.CoreWebView2.ExecuteScriptAsync($"window.setRecordingActiveFromHost && window.setRecordingActiveFromHost({JsonSerializer.Serialize(active)})");
    }

    public void SetDockItemTopMostPinned(int index, bool pinned)
    {
        if (webView?.CoreWebView2 == null)
        {
            return;
        }

        int safeIndex = index >= 0 && index < dockItemCount ? index : -1;
        if (safeIndex < 0)
        {
            return;
        }

        _ = webView.CoreWebView2.ExecuteScriptAsync($"window.setDockItemTopMostPinnedFromHost && window.setDockItemTopMostPinnedFromHost({safeIndex}, {JsonSerializer.Serialize(pinned)})");
    }

    public void ApplyDockSettings()
    {
        if (webView?.CoreWebView2 == null)
        {
            return;
        }

        string json = JsonSerializer.Serialize(new
        {
            enabled = dockSettings.Enabled,
            iconSize = dockSettings.IconSize,
            iconGap = dockSettings.IconGap
        });
        _ = webView.CoreWebView2.ExecuteScriptAsync($"window.applyDockSettings && window.applyDockSettings({json})");
    }

    public void SetDockItemCount(int nextDockItemCount)
    {
        dockItemCount = Math.Max(2, nextDockItemCount);
    }

    public void SetDockItemsJson(string itemsJson)
    {
        pendingDockItemsJson = itemsJson;
        PushDockItems();
    }

    public void ShowContextMenu(int index, Point screenPosition, bool canClose, bool canPin, bool isPinned)
    {
        if (webView?.CoreWebView2 == null)
        {
            return;
        }

        uint dpi = DemoNativeMethods.GetDpiForWindow(Handle);
        contextMenuScale = dpi == 0 ? 1.0 : dpi / 96.0;
        double cssWidth = ClientSize.Width / contextMenuScale;
        double cssHeight = ClientSize.Height / contextMenuScale;
        const int marginCss = 4;
        int itemSize = dockSettings.IconSize;
        int itemGap = dockSettings.IconGap;
        int dockWidth = dockItemCount * itemSize + Math.Max(0, dockItemCount - 1) * itemGap;
        double dockLeft = Math.Max(0, (cssWidth - dockWidth) / 2.0);
        double dockTop = Math.Max(0, (cssHeight - itemSize) / 2.0);
        double itemLeft = dockLeft + index * (itemSize + itemGap);
        double itemCenter = itemLeft + itemSize / 2.0;
        double labelBottomAboveIcon = DockHoverScale * DockLabelBottomAboveIconCss + (DockHoverScale - 1.0) * itemSize / 2.0;
        int menuCssX = (int)Math.Round(Math.Clamp(
            itemCenter - ContextMenuWidthCss / 2.0,
            marginCss,
            Math.Max(marginCss, cssWidth - ContextMenuWidthCss - marginCss)));
        int menuCssY = (int)Math.Round(Math.Clamp(
            dockTop - labelBottomAboveIcon - ContextMenuHeightCss,
            marginCss,
            Math.Max(marginCss, cssHeight - ContextMenuHeightCss - marginCss)));
        int menuX = (int)Math.Round(menuCssX * contextMenuScale);
        int menuY = (int)Math.Round(menuCssY * contextMenuScale);
        int menuWidth = (int)Math.Round(ContextMenuWidthCss * contextMenuScale);
        int menuHeight = (int)Math.Round(ContextMenuHeightCss * contextMenuScale);
        contextMenuBounds = new Rectangle(menuX, menuY, menuWidth, menuHeight);
        contextMenuCanClose = canClose;
        contextMenuCanPin = canPin;
        contextMenuPinned = isPinned;
        string json = JsonSerializer.Serialize(new
        {
            index,
            x = menuCssX,
            y = menuCssY,
            canClose,
            canPin,
            isPinned
        });
        _ = webView.CoreWebView2.ExecuteScriptAsync($"window.showDockContextMenuFromHost && window.showDockContextMenuFromHost({json})");
    }

    public void HideContextMenu()
    {
        if (webView?.CoreWebView2 != null)
        {
            _ = webView.CoreWebView2.ExecuteScriptAsync("window.hideDockContextMenuFromHost && window.hideDockContextMenuFromHost()");
        }

        contextMenuBounds = Rectangle.Empty;
        contextMenuPinned = false;
    }

    public bool IsContextMenuOpen => !contextMenuBounds.IsEmpty;

    public double ContextMenuScale => contextMenuScale;

    public DockRecordingVisualState GetRecordingVisualState()
        => new(
            Bounds,
            hoverDockIndex,
            previousHoverDockIndex,
            ComputeHoverTransition(),
            recordingActive,
            contextMenuBounds,
            contextMenuCanClose,
            contextMenuCanPin,
            contextMenuPinned);

    private double ComputeHoverTransition()
    {
        if (hoverChangedTicks <= 0)
        {
            return 1.0;
        }

        double elapsedMs = (Stopwatch.GetTimestamp() - hoverChangedTicks) * 1000.0 / Stopwatch.Frequency;
        return Math.Clamp(elapsedMs / 120.0, 0.0, 1.0);
    }

    public DockContextMenuHit HitContextMenu(Point screenPosition)
    {
        if (contextMenuBounds.IsEmpty)
        {
            return DockContextMenuHit.None;
        }

        Point local = PointToClient(screenPosition);
        if (!contextMenuBounds.Contains(local))
        {
            return DockContextMenuHit.Dismiss;
        }

        int relativeY = local.Y - contextMenuBounds.Y;
        int padding = (int)Math.Round(ContextMenuPaddingCss * contextMenuScale);
        int buttonHeight = (int)Math.Round(ContextMenuButtonHeightCss * contextMenuScale);
        if (relativeY >= padding && relativeY < padding + buttonHeight)
        {
            return contextMenuCanClose ? DockContextMenuHit.Close : DockContextMenuHit.Dismiss;
        }

        if (relativeY >= padding + buttonHeight && relativeY < padding + buttonHeight * 2)
        {
            return contextMenuCanPin ? DockContextMenuHit.PinToggle : DockContextMenuHit.Dismiss;
        }

        return DockContextMenuHit.Dismiss;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        BringToFront();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        webView?.Dispose();
        webView = null;
        base.OnFormClosed(e);
    }

    private void PushOverlayRect()
    {
        if (!webReady || webView?.CoreWebView2 == null)
        {
            return;
        }

        // overlayX/Y/Width/Height are device pixels (Win32 SetWindowPos units).
        // WebView interprets translate3d / width / height as CSS px = device px / dpi-scale.
        // Without this conversion the dock surface is over-sized and shifted on non-100% scaling.
        uint dpi = DemoNativeMethods.GetDpiForWindow(Handle);
        double scale = dpi == 0 ? 1.0 : dpi / 96.0;
        int cssX = (int)Math.Round(overlayX / scale);
        int cssY = (int)Math.Round(overlayY / scale);
        int cssWidth = (int)Math.Round(overlayWidth / scale);
        int cssHeight = (int)Math.Round(overlayHeight / scale);
        webView.CoreWebView2.PostWebMessageAsString($"rect:{cssX}:{cssY}:{cssWidth}:{cssHeight}");
    }

    private void PushDockItems()
    {
        if (!webReady || webView?.CoreWebView2 == null || string.IsNullOrWhiteSpace(pendingDockItemsJson))
        {
            return;
        }

        string itemsJson = pendingDockItemsJson;
        pendingDockItemsJson = null;
        _ = webView.CoreWebView2.ExecuteScriptAsync($"window.setDockDataFromHost && window.setDockDataFromHost({itemsJson})");
    }

    private static void ExcludeWindowTree(IntPtr hwnd)
    {
        DemoNativeMethods.SetWindowDisplayAffinity(hwnd, DemoNativeMethods.WDA_EXCLUDEFROMCAPTURE);
        DemoNativeMethods.EnumChildWindows(
            hwnd,
            (child, _) =>
            {
                DemoNativeMethods.SetWindowDisplayAffinity(child, DemoNativeMethods.WDA_EXCLUDEFROMCAPTURE);
                return true;
            },
            IntPtr.Zero);
    }
}

internal enum DockContextMenuHit
{
    None,
    Dismiss,
    Close,
    PinToggle
}
