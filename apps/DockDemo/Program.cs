using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Xml.Serialization;
using LiquidGlassForPC;

namespace LiquidGlassForPC.DockDemo;

internal static class Program
{
    private const int DockItemSize = 38;
    private const int DockGap = 14;
    private const int DockOuterPadding = 24;
    private const int DockPanelMaterialPollMs = 15;
    private const int DockPanelMaterialFallbackMs = 800;
    private const int DockPanelWidthAnimationMs = 120;
    private const int DockRemovalShrinkDelayMs = 220;

    [STAThread]
    private static void Main()
    {
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
        ApplicationConfiguration.Initialize();
        WindowsDockItemProvider appProvider = new();
        IReadOnlyList<DockAppItem> discoveredApps = LoadDockApps(appProvider);
        string dockDiscoverySignature = appProvider.GetChangeSignature();
        LiquidGlassConfig config = LoadConfig();
        DockSettings dockSettings = new();
        IReadOnlyList<DockAppItem> dockApps = LimitDockAppsForScreen(discoveredApps, config.PanelWidth);
        ExpandPanelForDock(config, dockApps.Count + 2, dockSettings);
        using LiquidGlassPanel panel = new(config);
        using DockOverlay dock = new(dockApps, dockSettings);
        using TaskbarVisibilityController taskbar = TaskbarVisibilityController.HideVisibleTaskbars();
        using DockWorkAreaAppBar workAreaAppBar = new();
        DockDemoInteraction interaction = new(panel, dock, dockSettings);
        DockWindowBoundsGuard windowBoundsGuard = new();
        TuningPanelForm? tuningPanel = null;

        dockSettings.Changed += (_, _) =>
        {
            if (!dockSettings.Enabled)
            {
                ApplyDockDesktopBehavior(panel, dockSettings, taskbar, workAreaAppBar, windowBoundsGuard);
                tuningPanel?.RefreshFromOwner();
                return;
            }

            PanelGeometry geometry = panel.Geometry;
            int nextWidth = CalculateDockPanelWidth(dock.DockItemCount, dockSettings, geometry.Width);
            panel.SetTuningGeometry(nextWidth, geometry.Height, geometry.Radius, geometry.OverscanX, geometry.OverscanY);
            ApplyDockDesktopBehavior(panel, dockSettings, taskbar, workAreaAppBar, windowBoundsGuard);
            tuningPanel?.RefreshFromOwner();
        };
        panel.AttachOverlay(dock);
        panel.InputReceived += interaction.OnInputReceived;
        panel.SettingsRequested += (_, _) => ToggleSettings(panel, dockSettings, () => tuningPanel, value => tuningPanel = value);
        panel.GeometryChanged += (_, _) =>
        {
            tuningPanel?.RefreshFromOwner();
            ApplyDockDesktopBehavior(panel, dockSettings, taskbar, workAreaAppBar, windowBoundsGuard);
        };
        panel.StageChanged += (_, _) => tuningPanel?.RefreshFromOwner();
        panel.Ready += (_, _) => ApplyDockDesktopBehavior(panel, dockSettings, taskbar, workAreaAppBar, windowBoundsGuard);
        panel.Closed += (_, _) => Application.ExitThread();
        using System.Windows.Forms.Timer dockRefreshTimer = new() { Interval = 500 };
        dockRefreshTimer.Tick += (_, _) =>
        {
            if (!dockSettings.Enabled)
            {
                return;
            }

            ApplyDockDesktopBehavior(panel, dockSettings, taskbar, workAreaAppBar, windowBoundsGuard);
            string nextDiscoverySignature = appProvider.GetChangeSignature();
            if (string.Equals(dockDiscoverySignature, nextDiscoverySignature, StringComparison.Ordinal))
            {
                return;
            }

            dockDiscoverySignature = nextDiscoverySignature;
            IReadOnlyList<DockAppItem> nextApps = LimitDockAppsForScreen(PreserveDockOrder(dockApps, LoadDockApps(appProvider)), panel.Geometry.Width);
            if (AreSameDockApps(dockApps, nextApps))
            {
                return;
            }

            int currentDockItemCount = dock.DockItemCount;
            int nextDockItemCount = nextApps.Count + 2;
            PanelGeometry geometry = panel.Geometry;
            int nextWidth = CalculateDockPanelWidth(nextDockItemCount, dockSettings, geometry.Width);
            dockApps = nextApps;
            if (nextDockItemCount > currentDockItemCount)
            {
                dock.SetLayoutFrozen(true);
                AnimatePanelWidthFromCenter(
                    panel,
                    nextWidth,
                    DockPanelWidthAnimationMs,
                    () =>
                    {
                        dock.SetAppItems(dockApps, updateLayoutBeforeData: true);
                        dock.SetLayoutFrozen(false);
                        tuningPanel?.RefreshFromOwner();
                    });
            }
            else if (nextDockItemCount < currentDockItemCount)
            {
                dock.SetAppItems(dockApps, updateLayoutBeforeData: false);
                SetPanelWidthAfter(
                    panel,
                    nextWidth,
                    DockRemovalShrinkDelayMs,
                    () =>
                    {
                        dock.ApplyCurrentLayout();
                        tuningPanel?.RefreshFromOwner();
                    });
            }
            else
            {
                dock.SetAppItems(dockApps, updateLayoutBeforeData: false);
                tuningPanel?.RefreshFromOwner();
            }
        };
        dockRefreshTimer.Start();
        panel.Show();

        tuningPanel?.Dispose();
    }

    private static LiquidGlassConfig LoadConfig()
    {
        string? path = LiquidGlassConfig.ResolveDefaultPath();
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            return LiquidGlassConfig.LoadOrDefault(path);
        }

        try
        {
            using Stream? stream = typeof(Program).Assembly.GetManifestResourceStream("LiquidGlassForPC.DockDemo.liquid-glass-for-pc.config.xml");
            if (stream != null)
            {
                XmlSerializer serializer = new(typeof(LiquidGlassConfig));
                return (LiquidGlassConfig?)serializer.Deserialize(stream) ?? new LiquidGlassConfig();
            }
        }
        catch
        {
        }

        return new LiquidGlassConfig();
    }

    private static void ApplyDockDesktopBehavior(
        LiquidGlassPanel panel,
        DockSettings dockSettings,
        TaskbarVisibilityController taskbar,
        DockWorkAreaAppBar workAreaAppBar,
        DockWindowBoundsGuard windowBoundsGuard)
    {
        if (!dockSettings.Enabled)
        {
            workAreaAppBar.Release();
            taskbar.SetHidden(false);
            return;
        }

        taskbar.SetHidden(true);
        workAreaAppBar.ReserveForDock(panel);
        windowBoundsGuard.KeepWindowsAboveDock(panel);
    }

    private static IReadOnlyList<DockAppItem> LoadDockApps(WindowsDockItemProvider provider)
    {
        try
        {
            return provider.GetDockItems();
        }
        catch
        {
            return Array.Empty<DockAppItem>();
        }
    }

    private static void ExpandPanelForDock(LiquidGlassConfig config, int dockItemCount, DockSettings dockSettings)
    {
        int maxWidth = Math.Max(config.PanelWidth, (Screen.PrimaryScreen?.WorkingArea.Width ?? 1200) - 96);
        int requestedWidth = dockItemCount * dockSettings.IconSize + Math.Max(0, dockItemCount - 1) * dockSettings.IconGap + DockOuterPadding;
        config.PanelWidth = Math.Min(Math.Max(config.PanelWidth, requestedWidth), maxWidth);
        if (config.PanelRadius < 0)
        {
            config.PanelRadius = config.PanelHeight / 2;
        }
    }

    private static int CalculateDockPanelWidth(int dockItemCount, DockSettings dockSettings, int currentWidth)
    {
        int maxWidth = Math.Max(currentWidth, (Screen.PrimaryScreen?.WorkingArea.Width ?? 1200) - 96);
        int requestedWidth = dockItemCount * dockSettings.IconSize + Math.Max(0, dockItemCount - 1) * dockSettings.IconGap + DockOuterPadding;
        return Math.Clamp(requestedWidth, 120, maxWidth);
    }

    private static IReadOnlyList<DockAppItem> LimitDockAppsForScreen(IReadOnlyList<DockAppItem> apps, int configuredWidth)
    {
        int maxWidth = Math.Max(configuredWidth, (Screen.PrimaryScreen?.WorkingArea.Width ?? 1200) - 96);
        int maxDockItems = Math.Max(2, (maxWidth - DockOuterPadding + DockGap) / (DockItemSize + DockGap));
        int maxApps = Math.Max(0, maxDockItems - 2);
        return apps.Count <= maxApps ? apps : apps.Take(maxApps).ToArray();
    }

    private static void SetPanelWidthAfter(LiquidGlassPanel panel, int width, int delayMs, Action onFinished)
    {
        System.Windows.Forms.Timer timer = new() { Interval = Math.Max(1, delayMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            AnimatePanelWidthFromCenter(panel, width, DockPanelWidthAnimationMs, onFinished);
        };
        timer.Start();
    }

    private static void AnimatePanelWidthFromCenter(LiquidGlassPanel panel, int targetWidth, int durationMs, Action onFinished)
    {
        int targetMotionVersion = 0;
        int materialReady = 0;
        int started = 0;
        System.Windows.Forms.Timer? waitTimer = null;
        EventHandler<int>? materialPresented = null;

        void StartAnimation()
        {
            if (System.Threading.Interlocked.Exchange(ref started, 1) == 1)
            {
                return;
            }

            if (waitTimer != null)
            {
                waitTimer.Stop();
                waitTimer.Dispose();
            }

            if (materialPresented != null)
            {
                panel.MaterialFramePresented -= materialPresented;
            }

            StartPanelWidthAnimationFromCenter(panel, targetWidth, durationMs, onFinished);
        }

        materialPresented = (_, version) =>
        {
            int target = System.Threading.Volatile.Read(ref targetMotionVersion);
            if (target > 0 && version >= target)
            {
                System.Threading.Interlocked.Exchange(ref materialReady, 1);
            }
        };

        panel.MaterialFramePresented += materialPresented;
        int motionVersion = panel.PrepareMotion();
        System.Threading.Volatile.Write(ref targetMotionVersion, motionVersion);
        if (motionVersion <= 0 || panel.PresentedMotionVersion >= motionVersion)
        {
            StartAnimation();
            return;
        }

        DateTimeOffset waitStartedAt = DateTimeOffset.UtcNow;
        waitTimer = new System.Windows.Forms.Timer { Interval = DockPanelMaterialPollMs };
        waitTimer.Tick += (_, _) =>
        {
            bool hasPresented =
                System.Threading.Volatile.Read(ref materialReady) == 1 ||
                panel.PresentedMotionVersion >= motionVersion;
            bool timedOut = (DateTimeOffset.UtcNow - waitStartedAt).TotalMilliseconds >= DockPanelMaterialFallbackMs;
            if (hasPresented || timedOut)
            {
                StartAnimation();
            }
        };
        waitTimer.Start();
    }

    private static void StartPanelWidthAnimationFromCenter(LiquidGlassPanel panel, int targetWidth, int durationMs, Action onFinished)
    {
        PanelGeometry startGeometry = panel.Geometry;
        int startWidth = startGeometry.Width;
        if (startWidth == targetWidth || durationMs <= 0)
        {
            SetPanelWidthFromCenter(panel, targetWidth);
            onFinished();
            return;
        }

        double center = startGeometry.X + startGeometry.Width / 2.0;
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        System.Windows.Forms.Timer timer = new() { Interval = 15 };
        timer.Tick += (_, _) =>
        {
            double elapsedMs = (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds;
            double t = Math.Clamp(elapsedMs / durationMs, 0.0, 1.0);
            double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
            int width = (int)Math.Round(startWidth + (targetWidth - startWidth) * eased);
            int x = (int)Math.Round(center - width / 2.0);
            panel.SetGeometry(x, startGeometry.Y, width, startGeometry.Height, startGeometry.Radius);
            if (t >= 1.0)
            {
                timer.Stop();
                timer.Dispose();
                SetPanelWidthFromCenter(panel, targetWidth);
                onFinished();
            }
        };
        timer.Start();
    }

    private static void SetPanelWidthFromCenter(LiquidGlassPanel panel, int targetWidth)
    {
        PanelGeometry geometry = panel.Geometry;
        double center = geometry.X + geometry.Width / 2.0;
        int x = (int)Math.Round(center - targetWidth / 2.0);
        panel.SetGeometry(x, geometry.Y, targetWidth, geometry.Height, geometry.Radius);
    }

    private static IReadOnlyList<DockAppItem> PreserveDockOrder(IReadOnlyList<DockAppItem> current, IReadOnlyList<DockAppItem> discovered)
    {
        Dictionary<string, DockAppItem> nextById = new(discovered.Count, StringComparer.OrdinalIgnoreCase);
        foreach (DockAppItem item in discovered)
        {
            nextById[item.Id] = item;
        }

        List<DockAppItem> ordered = new(discovered.Count);
        foreach (DockAppItem item in current)
        {
            if (nextById.Remove(item.Id, out DockAppItem? refreshed))
            {
                ordered.Add(refreshed);
            }
        }

        foreach (DockAppItem item in discovered)
        {
            if (nextById.Remove(item.Id))
            {
                InsertNearCenter(ordered, item);
            }
        }

        return ordered;
    }

    private static void InsertNearCenter(List<DockAppItem> items, DockAppItem item)
    {
        int index = Math.Clamp(items.Count / 2, 0, items.Count);
        items.Insert(index, item);
    }

    private static bool AreSameDockApps(IReadOnlyList<DockAppItem> current, IReadOnlyList<DockAppItem> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        for (int i = 0; i < current.Count; i++)
        {
            DockAppItem left = current[i];
            DockAppItem right = next[i];
            if (!string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase) ||
                left.Source != right.Source ||
                left.MainWindowHandle != right.MainWindowHandle ||
                left.ProcessId != right.ProcessId ||
                !string.Equals(left.DisplayName, right.DisplayName, StringComparison.Ordinal) ||
                !string.Equals(left.WindowTitle, right.WindowTitle, StringComparison.Ordinal) ||
                !string.Equals(left.IconDataUri, right.IconDataUri, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static void ToggleSettings(LiquidGlassPanel panel, DockSettings dockSettings, Func<TuningPanelForm?> getTuningPanel, Action<TuningPanelForm?> setTuningPanel)
    {
        TuningPanelForm? tuningPanel = getTuningPanel();
        if (tuningPanel is { IsDisposed: false, Visible: true })
        {
            tuningPanel.Hide();
            return;
        }

        if (tuningPanel == null || tuningPanel.IsDisposed)
        {
            tuningPanel = new TuningPanelForm(panel, dockSettings);
            setTuningPanel(tuningPanel);
        }

        tuningPanel.RefreshFromOwner();
        if (!tuningPanel.Visible)
        {
            PanelGeometry geometry = panel.Geometry;
            Point origin = panel.MonitorOrigin;
            Screen screen = Screen.FromHandle(panel.PanelHwnd);
            int x = origin.X + Math.Clamp(geometry.X + 24, 16, Math.Max(16, screen.Bounds.Width - tuningPanel.Width - 16));
            int y = origin.Y + Math.Clamp(geometry.Y - tuningPanel.Height - 16, 16, Math.Max(16, screen.Bounds.Height - tuningPanel.Height - 16));
            tuningPanel.StartPosition = FormStartPosition.Manual;
            tuningPanel.Location = new Point(x, y);
            tuningPanel.Show();
        }

        tuningPanel.BringToFront();
        tuningPanel.Activate();
    }
}
