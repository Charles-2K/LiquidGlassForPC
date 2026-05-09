using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

using LiquidGlassForPC;

namespace LiquidGlassForPC.DockDemo;

// Drop-in IGlassOverlay implementation for the default dock that ships with
// the library. Owns a DockOverlayForm, follows the panel via events, and
// translates dock button clicks back into IGlassPanelHandle calls.
//
// To replace the dock visuals: pass a custom HTML string to the constructor
// (the JS contract is just buttons whose data-action is one of "record" or
// "settings", plus optional setDockHoverFromHost / setRecordingActiveFromHost
// hooks). To replace the dock entirely, write your own IGlassOverlay and
// hand it to LiquidGlassPanel — IGlassPanelHandle is all you need.
internal sealed class DockOverlay : IGlassOverlay, IDisposable
{
    private const int NonDockControlItemCount = 2;
    private const long TopMostToggleDebounceMs = 500;
    private readonly List<DockAppItem> appItems;
    private readonly DockSettings dockSettings;
    private readonly DockOverlayForm form;
    private readonly Dictionary<string, Bitmap> recordingIconCache = new(StringComparer.Ordinal);
    private IGlassPanelHandle? panel;
    private int contextMenuAppIndex = -1;
    private int lastTopMostToggleAppIndex = -1;
    private long lastTopMostToggleTick;
    private bool layoutFrozen;
    private bool disposed;

    public DockOverlay() : this(Array.Empty<DockAppItem>(), new DockSettings())
    {
    }

    public DockOverlay(IReadOnlyList<DockAppItem> appItems, DockSettings dockSettings)
    {
        this.appItems = new List<DockAppItem>(appItems ?? Array.Empty<DockAppItem>());
        this.dockSettings = dockSettings;
        form = new DockOverlayForm(dockSettings.Enabled ? DockHtml.Create(this.appItems, dockSettings) : DockHtml.CreateControlsJson(), ActiveDockItemCount, dockSettings);
        this.dockSettings.Changed += OnDockSettingsChanged;
    }

    public Form? OverlayForm => form;

    public int DockItemCount => appItems.Count + 2;

    public int NonDockItemCount => NonDockControlItemCount;

    private int ActiveDockItemCount => dockSettings.Enabled ? DockItemCount : NonDockControlItemCount;

    public void OnAttach(IGlassPanelHandle p)
    {
        panel = p ?? throw new ArgumentNullException(nameof(p));
        p.GeometryChanged += OnGeometryChanged;
        p.DockHoverChanged += OnDockHoverChanged;
        p.RecordingChanged += OnRecordingChanged;
        form.Show(p as IWin32Window);
        DemoNativeMethods.SetWindowPos(
            form.Handle,
            DemoNativeMethods.HWND_TOPMOST,
            -32000,
            -32000,
            1,
            1,
            DemoNativeMethods.SWP_NOACTIVATE | DemoNativeMethods.SWP_NOCOPYBITS);
    }

    public async Task InitializeAsync()
    {
        if (panel == null) return;
        try
        {
            await form.InitializeAsync(OnWebMessage);
        }
        catch
        {
            // WebView2 may fail to initialise; fall through and let the panel
            // keep running without the dock rather than crashing the host.
            return;
        }

        // Initial real positioning is driven by the host's startup reveal. This
        // keeps the glass host and WebView dock visible on the same tick.
    }

    public void OnDetach()
    {
        dockSettings.Changed -= OnDockSettingsChanged;
        if (panel != null)
        {
            panel.GeometryChanged -= OnGeometryChanged;
            panel.DockHoverChanged -= OnDockHoverChanged;
            panel.RecordingChanged -= OnRecordingChanged;
            panel = null;
        }

        try { form.Close(); } catch { }
    }

    public void OnPanelGeometryChanged(PanelGeometry geometry) => UpdateForm(geometry);

    public void OnPanelStageChanged(GlassStage stage)
    {
    }

    public void DrawForRecording(Graphics graphics, RecordingFrameContext context)
    {
        if (!dockSettings.Enabled || !form.Visible || form.Width <= 1 || form.Height <= 1)
        {
            return;
        }

        DockRecordingVisualState state = form.GetRecordingVisualState();
        Rectangle window = new(
            state.WindowBounds.Left - context.MonitorOrigin.X,
            state.WindowBounds.Top - context.MonitorOrigin.Y,
            state.WindowBounds.Width,
            state.WindowBounds.Height);
        if (window.Width <= 1 || window.Height <= 1)
        {
            return;
        }

        GraphicsState saved = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        int itemSize = dockSettings.IconSize;
        int itemGap = dockSettings.IconGap;
        int itemCount = DockItemCount;
        float dockWidth = itemCount * itemSize + Math.Max(0, itemCount - 1) * itemGap;
        float dockLeft = window.Left + (window.Width - dockWidth) * 0.5f;
        float dockTop = window.Top + (window.Height - itemSize) * 0.5f;

        DrawDockControlItem(graphics, dockLeft, dockTop, 0, itemSize, itemGap, "Record", "DockRecord.png", HoverAmount(state, 0), state.RecordingActive);
        for (int appIndex = 0; appIndex < appItems.Count; appIndex++)
        {
            DrawDockAppItem(graphics, dockLeft, dockTop, appIndex + 1, itemSize, itemGap, appItems[appIndex], HoverAmount(state, appIndex + 1));
        }

        DrawDockControlItem(graphics, dockLeft, dockTop, itemCount - 1, itemSize, itemGap, "Settings", "DockSettings.png", HoverAmount(state, itemCount - 1), active: false);
        DrawContextMenu(graphics, window, state);
        graphics.Restore(saved);
    }

    public void SetDockHover(int index)
        => form.SetDockHover(index);

    public bool IsContextMenuOpen => dockSettings.Enabled && form.IsContextMenuOpen;

    public void SetLayoutFrozen(bool frozen)
    {
        layoutFrozen = frozen;
        if (!layoutFrozen && panel != null)
        {
            UpdateForm(panel.Geometry);
        }
    }

    public void SetAppItems(IReadOnlyList<DockAppItem> nextItems, bool updateLayoutBeforeData)
    {
        IReadOnlyList<DockAppItem> safeItems = nextItems ?? Array.Empty<DockAppItem>();
        if (AreSameAppItems(appItems, safeItems))
        {
            return;
        }

        appItems.Clear();
        appItems.AddRange(safeItems);
        contextMenuAppIndex = -1;
        form.HideContextMenu();
        if (updateLayoutBeforeData)
        {
            ApplyCurrentLayout();
        }

        form.SetDockItemsJson(CurrentItemsJson());
    }

    public void ApplyCurrentLayout()
    {
        form.SetDockItemCount(ActiveDockItemCount);
        form.SetDockItemsJson(CurrentItemsJson());
        if (panel != null)
        {
            UpdateForm(panel.Geometry);
        }
    }

    public void ToggleDockItemTopMost(int index)
    {
        if (!dockSettings.Enabled || index <= 0 || index >= DockItemCount - 1)
        {
            return;
        }

        ToggleDockAppTopMost(index - 1);
    }

    public bool ShowContextMenu(int index, Point screenPosition)
    {
        if (!dockSettings.Enabled || index <= 0 || index >= DockItemCount - 1)
        {
            HideContextMenu();
            return false;
        }

        int appIndex = index - 1;
        if (appIndex < 0 || appIndex >= appItems.Count)
        {
            HideContextMenu();
            return false;
        }

        DockAppItem item = appItems[appIndex];
        contextMenuAppIndex = appIndex;
        bool canPinTopMost = DockAppLauncher.CanPinTopMost(item);
        form.ShowContextMenu(
            index,
            screenPosition,
            item.IsRunning && item.MainWindowHandle != IntPtr.Zero,
            canPinTopMost,
            canPinTopMost && DockAppLauncher.IsTopMostPinned(item));
        return true;
    }

    public bool HandleContextMenuPointerDown(Point screenPosition)
    {
        if (!dockSettings.Enabled)
        {
            HideContextMenu();
            return false;
        }

        DockContextMenuHit hit = form.HitContextMenu(screenPosition);
        if (hit == DockContextMenuHit.None)
        {
            return false;
        }

        int appIndex = contextMenuAppIndex;
        HideContextMenu();
        if (appIndex < 0 || appIndex >= appItems.Count)
        {
            return true;
        }

        if (hit == DockContextMenuHit.Close)
        {
            CloseDockApp(appIndex);
        }
        else if (hit == DockContextMenuHit.PinToggle)
        {
            ToggleDockAppTopMost(appIndex);
        }

        return true;
    }

    public void HideContextMenu()
    {
        contextMenuAppIndex = -1;
        form.HideContextMenu();
    }

    public void InvokeDockAction(int index)
    {
        if (panel == null)
        {
            return;
        }

        if (!dockSettings.Enabled)
        {
            if (index == 0)
            {
                panel.ToggleGlassOnlyRecording();
            }
            else if (index == 1)
            {
                panel.ToggleSettings();
            }

            return;
        }

        if (index == 0)
        {
            panel.ToggleRecording();
            return;
        }

        if (index == DockItemCount - 1)
        {
            panel.ToggleSettings();
            return;
        }

        int appIndex = index - 1;
        if (appIndex >= 0 && appIndex < appItems.Count)
        {
            try
            {
                DockAppLauncher.Invoke(appItems[appIndex]);
            }
            catch
            {
            }
        }
    }

    private void OnWebMessage(string message)
    {
        if (panel == null || string.IsNullOrEmpty(message)) return;
        switch (message)
        {
            case "record":
                InvokeDockAction(0);
                break;
            case "settings":
                InvokeDockAction(dockSettings.Enabled ? DockItemCount - 1 : 1);
                break;
            case "context:closed":
                break;
            default:
                if (message.StartsWith("app:", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(message.AsSpan(4), out int appIndex))
                {
                    InvokeDockAction(appIndex + 1);
                }
                else if (message.StartsWith("context:close:", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(message.AsSpan("context:close:".Length), out int closeIndex))
                {
                    CloseDockApp(closeIndex);
                }
                else if (message.StartsWith("context:pin:", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(message.AsSpan("context:pin:".Length), out int pinIndex))
                {
                    SetDockAppTopMost(pinIndex, true);
                }
                else if (message.StartsWith("context:unpin:", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(message.AsSpan("context:unpin:".Length), out int unpinIndex))
                {
                    SetDockAppTopMost(unpinIndex, false);
                }
                else if (message.StartsWith("context:toggle-pin:", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(message.AsSpan("context:toggle-pin:".Length), out int togglePinIndex))
                {
                    ToggleDockAppTopMost(togglePinIndex);
                }

                break;
        }
    }

    private void CloseDockApp(int appIndex)
    {
        if (appIndex < 0 || appIndex >= appItems.Count)
        {
            return;
        }

        try { DockAppLauncher.Close(appItems[appIndex]); } catch { }
    }

    private void ToggleDockAppTopMost(int appIndex)
    {
        if (appIndex < 0 || appIndex >= appItems.Count)
        {
            return;
        }

        if (ShouldIgnoreDuplicateTopMostToggle(appIndex))
        {
            return;
        }

        DockAppItem item = appItems[appIndex];
        try { DockAppLauncher.ToggleTopMostPinned(item); } catch { }
        PushTopMostPinnedState(appIndex);
        panel?.RaiseTopMost();
    }

    private bool ShouldIgnoreDuplicateTopMostToggle(int appIndex)
    {
        long now = Environment.TickCount64;
        if (appIndex == lastTopMostToggleAppIndex &&
            now - lastTopMostToggleTick >= 0 &&
            now - lastTopMostToggleTick < TopMostToggleDebounceMs)
        {
            return true;
        }

        lastTopMostToggleAppIndex = appIndex;
        lastTopMostToggleTick = now;
        return false;
    }

    private void SetDockAppTopMost(int appIndex, bool pinned)
    {
        if (appIndex < 0 || appIndex >= appItems.Count)
        {
            return;
        }

        try { DockAppLauncher.SetTopMostPinned(appItems[appIndex], pinned); } catch { }
        PushTopMostPinnedState(appIndex);
        panel?.RaiseTopMost();
    }

    private void PushTopMostPinnedState(int appIndex)
    {
        if (appIndex < 0 || appIndex >= appItems.Count)
        {
            return;
        }

        bool pinned = false;
        try { pinned = DockAppLauncher.IsTopMostPinned(appItems[appIndex]); } catch { }
        form.SetDockItemTopMostPinned(appIndex + 1, pinned);
    }

    private void OnGeometryChanged(object? sender, PanelGeometry geometry)
    {
        if (!layoutFrozen)
        {
            UpdateForm(geometry);
        }
    }

    private void OnDockHoverChanged(object? sender, int index) => form.SetDockHover(index);

    private void OnRecordingChanged(object? sender, bool active) => form.SetRecordingActive(active);

    private void OnDockSettingsChanged(object? sender, EventArgs e)
    {
        if (!dockSettings.Enabled)
        {
            form.SetDockHover(-1);
            HideContextMenu();
            ApplyCurrentLayout();
            form.ApplyDockSettings();
            return;
        }

        ApplyCurrentLayout();
        form.ApplyDockSettings();
        if (panel != null)
        {
            UpdateForm(panel.Geometry);
        }
    }

    private void UpdateForm(PanelGeometry geometry)
    {
        if (panel == null) return;

        Point origin = panel.MonitorOrigin;
        form.MoveTo(origin.X + geometry.X, origin.Y + geometry.Y, geometry.Width, geometry.Height);
    }

    private string CurrentItemsJson()
        => dockSettings.Enabled ? DockHtml.CreateItemsJson(appItems) : DockHtml.CreateControlsJson();

    private static bool AreSameAppItems(IReadOnlyList<DockAppItem> current, IReadOnlyList<DockAppItem> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        return !current.Where((item, index) => !AreSameAppItem(item, next[index])).Any();
    }

    private static bool AreSameAppItem(DockAppItem left, DockAppItem right)
        => string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase) &&
           left.Source == right.Source &&
           left.MainWindowHandle == right.MainWindowHandle &&
           left.ProcessId == right.ProcessId &&
           string.Equals(left.DisplayName, right.DisplayName, StringComparison.Ordinal) &&
           string.Equals(left.WindowTitle, right.WindowTitle, StringComparison.Ordinal) &&
           string.Equals(left.IconDataUri, right.IconDataUri, StringComparison.Ordinal);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        dockSettings.Changed -= OnDockSettingsChanged;
        OnDetach();
        foreach (Bitmap bitmap in recordingIconCache.Values)
        {
            bitmap.Dispose();
        }

        recordingIconCache.Clear();
        try { form.Dispose(); } catch { }
    }

    private static float HoverAmount(DockRecordingVisualState state, int index)
    {
        double t = EaseOutCubic(state.HoverTransition);
        if (index == state.HoverDockIndex)
        {
            return (float)t;
        }

        if (index == state.PreviousHoverDockIndex)
        {
            return (float)(1.0 - t);
        }

        return 0.0f;
    }

    private static double EaseOutCubic(double value)
    {
        double t = Math.Clamp(value, 0.0, 1.0);
        double inv = 1.0 - t;
        return 1.0 - inv * inv * inv;
    }

    private void DrawDockControlItem(Graphics graphics, float dockLeft, float dockTop, int index, int itemSize, int itemGap, string label, string assetName, float hoverAmount, bool active)
    {
        float centerX = dockLeft + index * (itemSize + itemGap) + itemSize * 0.5f;
        float centerY = dockTop + itemSize * 0.5f;
        string effectiveLabel = active && label == "Record" ? "Stop" : label;
        DrawDockLabel(graphics, effectiveLabel, centerX, dockTop, hoverAmount, itemSize);
        DrawDockIconSurface(graphics, centerX, centerY, hoverAmount, iconGraphics =>
        {
            Bitmap? icon = GetAssetIcon(assetName);
            if (icon != null)
            {
                DrawBitmapCentered(iconGraphics, icon, itemSize);
            }
            else if (label == "Settings")
            {
                DrawGearIcon(iconGraphics);
            }
            else
            {
                DrawRecordIcon(iconGraphics);
            }
        });
    }

    private void DrawDockAppItem(Graphics graphics, float dockLeft, float dockTop, int index, int itemSize, int itemGap, DockAppItem item, float hoverAmount)
    {
        float centerX = dockLeft + index * (itemSize + itemGap) + itemSize * 0.5f;
        float centerY = dockTop + itemSize * 0.5f;
        string label = string.IsNullOrWhiteSpace(item.DisplayName) ? item.WindowTitle ?? "App" : item.DisplayName;
        DrawDockLabel(graphics, label, centerX, dockTop, hoverAmount, itemSize);
        DrawDockIconSurface(graphics, centerX, centerY, hoverAmount, iconGraphics =>
        {
            Bitmap? icon = GetDataUriIcon(item.IconDataUri);
            if (icon != null)
            {
                DrawBitmapCentered(iconGraphics, icon, itemSize);
            }
            else
            {
                DrawFallbackIcon(iconGraphics, label, itemSize);
            }
        });

        bool topMostPinned = false;
        try { topMostPinned = item.IsRunning && DockAppLauncher.IsTopMostPinned(item); } catch { }
        if (item.IsRunning || topMostPinned)
        {
            float dotRadius = Math.Max(2.5f, itemSize * 0.065f);
            float dotY = dockTop + itemSize + 5.0f;
            Color dotColor = topMostPinned ? Color.FromArgb(255, 48, 209, 88) : Color.FromArgb(210, 255, 255, 255);
            using SolidBrush dotBrush = new(dotColor);
            graphics.FillEllipse(dotBrush, centerX - dotRadius, dotY - dotRadius, dotRadius * 2.0f, dotRadius * 2.0f);
        }
    }

    private static void DrawDockIconSurface(Graphics graphics, float centerX, float centerY, float hoverAmount, Action<Graphics> drawIcon)
    {
        GraphicsState saved = graphics.Save();
        graphics.TranslateTransform(centerX, centerY - hoverAmount);
        float scale = 1.0f + 0.14f * hoverAmount;
        graphics.ScaleTransform(scale, scale);
        drawIcon(graphics);
        graphics.Restore(saved);
    }

    private static void DrawDockLabel(Graphics graphics, string label, float centerX, float dockTop, float hoverAmount, int itemSize)
    {
        if (hoverAmount <= 0.01f)
        {
            return;
        }

        using Font font = new("Segoe UI", 8.25f, FontStyle.Bold, GraphicsUnit.Point);
        SizeF textSize = graphics.MeasureString(label, font);
        float width = MathF.Ceiling(textSize.Width) + 14.0f;
        float height = 21.0f;
        float labelBottomAboveIcon = 8.0f * 1.14f + (1.14f - 1.0f) * itemSize * 0.5f;
        RectangleF rect = new(centerX - width * 0.5f, dockTop - labelBottomAboveIcon - height + (1.0f - hoverAmount) * 4.0f, width, height);
        using GraphicsPath path = RoundedRect(rect, 6.0f);
        using SolidBrush fill = new(Color.FromArgb((int)Math.Round(232 * hoverAmount), 19, 21, 25));
        using Pen stroke = new(Color.FromArgb((int)Math.Round(42 * hoverAmount), 255, 255, 255), 1.0f);
        graphics.FillPath(fill, path);
        graphics.DrawPath(stroke, path);
        using SolidBrush textBrush = new(Color.FromArgb((int)Math.Round(240 * hoverAmount), 255, 255, 255));
        using StringFormat format = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(label, font, textBrush, rect, format);
    }

    private void DrawContextMenu(Graphics graphics, Rectangle window, DockRecordingVisualState state)
    {
        if (state.ContextMenuBounds.IsEmpty)
        {
            return;
        }

        Rectangle rect = new(
            window.Left + state.ContextMenuBounds.Left,
            window.Top + state.ContextMenuBounds.Top,
            state.ContextMenuBounds.Width,
            state.ContextMenuBounds.Height);
        using GraphicsPath path = RoundedRect(rect, 6.0f);
        using SolidBrush fill = new(Color.FromArgb(245, 19, 21, 25));
        using Pen stroke = new(Color.FromArgb(42, 255, 255, 255), 1.0f);
        graphics.FillPath(fill, path);
        graphics.DrawPath(stroke, path);

        int padding = Math.Max(3, (int)Math.Round(5.0 * form.ContextMenuScale));
        int buttonHeight = Math.Max(18, (int)Math.Round(28.0 * form.ContextMenuScale));
        Rectangle closeRect = new(rect.Left + padding, rect.Top + padding, rect.Width - padding * 2, buttonHeight);
        Rectangle pinRect = new(rect.Left + padding, closeRect.Bottom, rect.Width - padding * 2, buttonHeight);
        DrawContextMenuButton(graphics, closeRect, "Close", state.ContextMenuCanClose);
        DrawContextMenuButton(graphics, pinRect, state.ContextMenuPinned ? "Unpin" : "Pin Top", state.ContextMenuCanPin);
    }

    private static void DrawContextMenuButton(Graphics graphics, Rectangle rect, string label, bool enabled)
    {
        Color color = enabled ? Color.FromArgb(240, 255, 255, 255) : Color.FromArgb(86, 255, 255, 255);
        using Font font = new("Segoe UI", 8.25f, FontStyle.Bold, GraphicsUnit.Point);
        using SolidBrush brush = new(color);
        using StringFormat format = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(label, font, brush, rect, format);
    }

    private Bitmap? GetAssetIcon(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
        return GetOrLoadBitmap("asset:" + fileName, () =>
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using Bitmap loaded = new(path);
            return new Bitmap(loaded);
        });
    }

    private Bitmap? GetDataUriIcon(string? iconDataUri)
    {
        if (string.IsNullOrWhiteSpace(iconDataUri))
        {
            return null;
        }

        return GetOrLoadBitmap(iconDataUri, () =>
        {
            const string marker = "base64,";
            int markerIndex = iconDataUri.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (markerIndex < 0)
            {
                return null;
            }

            byte[] bytes = Convert.FromBase64String(iconDataUri[(markerIndex + marker.Length)..]);
            using MemoryStream stream = new(bytes);
            using Bitmap loaded = new(stream);
            return new Bitmap(loaded);
        });
    }

    private Bitmap? GetOrLoadBitmap(string key, Func<Bitmap?> load)
    {
        if (recordingIconCache.TryGetValue(key, out Bitmap? cached))
        {
            return cached;
        }

        try
        {
            Bitmap? loaded = load();
            if (loaded != null)
            {
                recordingIconCache[key] = loaded;
            }

            return loaded;
        }
        catch
        {
            return null;
        }
    }

    private static void DrawBitmapCentered(Graphics graphics, Bitmap icon, int itemSize)
    {
        int glyphSize = Math.Max(18, (int)Math.Round(itemSize * 0.68));
        RectangleF rect = new(-glyphSize * 0.5f, -glyphSize * 0.5f, glyphSize, glyphSize);
        graphics.DrawImage(icon, rect);
    }

    private static void DrawFallbackIcon(Graphics graphics, string label, int itemSize)
    {
        int glyphSize = Math.Max(18, (int)Math.Round(itemSize * 0.68));
        RectangleF rect = new(-glyphSize * 0.5f, -glyphSize * 0.5f, glyphSize, glyphSize);
        using GraphicsPath path = RoundedRect(rect, Math.Max(5.0f, glyphSize * 0.23f));
        using SolidBrush fill = new(Color.FromArgb(224, 47, 111, 237));
        graphics.FillPath(fill, path);
        using Font font = new("Segoe UI", Math.Max(8.0f, glyphSize * 0.38f), FontStyle.Bold, GraphicsUnit.Pixel);
        using SolidBrush textBrush = new(Color.White);
        using StringFormat format = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(Initial(label), font, textBrush, rect, format);
    }

    private static string Initial(string label)
    {
        foreach (char ch in label)
        {
            if (char.IsLetterOrDigit(ch))
            {
                return char.ToUpperInvariant(ch).ToString();
            }
        }

        return "?";
    }

    private static void DrawRecordIcon(Graphics graphics)
    {
        using Pen pen = new(Color.FromArgb(230, 255, 255, 255), 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using SolidBrush fill = new(Color.FromArgb(230, 255, 255, 255));
        graphics.DrawEllipse(pen, -10.5f, -10.5f, 21.0f, 21.0f);
        graphics.FillEllipse(fill, -5.0f, -5.0f, 10.0f, 10.0f);
    }

    private static void DrawActiveRecordIcon(Graphics graphics)
    {
        using Pen pen = new(Color.FromArgb(255, 255, 69, 58), 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using SolidBrush fill = new(Color.FromArgb(255, 255, 69, 58));
        graphics.DrawEllipse(pen, -10.5f, -10.5f, 21.0f, 21.0f);
        graphics.FillEllipse(fill, -9.0f, -9.0f, 18.0f, 18.0f);
        using GraphicsPath stopPath = RoundedRect(new RectangleF(-5.0f, -5.0f, 10.0f, 10.0f), 2.4f);
        using SolidBrush stopBrush = new(Color.White);
        graphics.FillPath(stopBrush, stopPath);
    }

    private static void DrawGearIcon(Graphics graphics)
    {
        using Pen pen = new(Color.FromArgb(232, 255, 255, 255), 2.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphics.DrawEllipse(pen, -3.5f, -3.5f, 7.0f, 7.0f);
        graphics.DrawEllipse(pen, -9.0f, -9.0f, 18.0f, 18.0f);
        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4.0;
            float x1 = MathF.Cos((float)angle) * 10.5f;
            float y1 = MathF.Sin((float)angle) * 10.5f;
            float x2 = MathF.Cos((float)angle) * 12.8f;
            float y2 = MathF.Sin((float)angle) * 12.8f;
            graphics.DrawLine(pen, x1, y1, x2, y2);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        GraphicsPath path = new();
        float diameter = Math.Min(Math.Min(rect.Width, rect.Height), Math.Max(0.0f, radius) * 2.0f);
        if (diameter <= 0.1f)
        {
            path.AddRectangle(rect);
            path.CloseFigure();
            return path;
        }

        RectangleF arc = new(rect.Left, rect.Top, diameter, diameter);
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
