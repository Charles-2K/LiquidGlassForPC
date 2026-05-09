using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

using LiquidGlassForPC;

namespace LiquidGlassForPC.DockDemo;

internal sealed class TuningPanelForm : Form
{
    private static readonly Color AcrylicFallbackColor = Color.FromArgb(243, 243, 243);
    private readonly LiquidGlassPanel owner;
    private readonly DockSettings dockSettings;
    private readonly WebView2 webView;
    private bool webReady;

    public TuningPanelForm(LiquidGlassPanel owner, DockSettings dockSettings)
    {
        this.owner = owner;
        this.dockSettings = dockSettings;
        Text = "Settings";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = false;
        MinimizeBox = false;
        MaximizeBox = false;
        KeyPreview = true;
        BackColor = AcrylicFallbackColor;
        Size = new Size(780, 620);
        MinimumSize = new Size(620, 460);

        webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.Transparent,
            TabStop = true
        };
        Controls.Add(webView);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                Hide();
            }
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle &= ~DemoNativeMethods.WS_EX_APPWINDOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DemoNativeMethods.ApplySystemAcrylicBackdrop(Handle, useDarkMode: false);
        DemoNativeMethods.SetWindowDisplayAffinity(Handle, DemoNativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!webReady)
        {
            await InitializeWebViewAsync();
        }
        else
        {
            PushStateToWebView();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            PushStateToWebView();
        }
    }

    public void RefreshFromOwner()
    {
        PushStateToWebView();
    }

    private async Task InitializeWebViewAsync()
    {
        await webView.EnsureCoreWebView2Async();
        webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
        webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        webView.CoreWebView2.WebMessageReceived += (_, e) => HandleWebMessage(e.TryGetWebMessageAsString());
        webView.CoreWebView2.NavigationCompleted += (_, _) =>
        {
            webReady = true;
            PushStateToWebView();
        };
        webView.CoreWebView2.NavigateToString(BuildSettingsHtml());
    }

    private void PushStateToWebView()
    {
        if (!webReady || webView.CoreWebView2 == null)
        {
            return;
        }

        string json = JsonSerializer.Serialize(BuildState());
        _ = webView.CoreWebView2.ExecuteScriptAsync($"window.applyHostState && window.applyHostState({json});");
    }

    private object BuildState()
    {
        PanelGeometry geometry = owner.Geometry;
        (int stillMs, int captureMs) = owner.GetPerformanceSettings();
        (bool captureSupported, int captureReadbackMs) = owner.GetCaptureMinUpdateStatus();
        (BackgroundSource source, BackgroundSource effectiveSource) = owner.GetDisplayModeSettings();
        return new
        {
            display = new
            {
                backgroundSource = source.ToString(),
                effectiveBackgroundSource = effectiveSource.ToString()
            },
            geometry = new
            {
                width = geometry.Width,
                height = geometry.Height,
                radius = geometry.Radius,
                padX = geometry.OverscanX,
                padY = geometry.OverscanY
            },
            performance = new
            {
                stillIntervalMs = stillMs,
                captureMinIntervalMs = captureMs,
                captureMinSupported = captureSupported,
                captureMinReadbackMs = captureReadbackMs
            },
            dock = new
            {
                enabled = dockSettings.Enabled ? "true" : "false",
                iconSize = dockSettings.IconSize,
                iconGap = dockSettings.IconGap
            },
            currentStage = owner.CurrentStage.ToString(),
            stages = new
            {
                lens = BuildStageState(GlassStage.Lens),
                blur = BuildStageState(GlassStage.Blur),
                surface = BuildStageState(GlassStage.Surface),
                acrylic = BuildStageState(GlassStage.Acrylic)
            }
        };
    }

    private object BuildStageState(GlassStage stage)
    {
        MaterialSettings settings = owner.GetStageSettings(stage);
        return new
        {
            blur = settings.BlurAmount,
            saturation = settings.Saturation,
            exposure = settings.Exposure,
            tintAlpha = settings.TintAlpha,
            contrast = settings.Contrast,
            refractionHeight = settings.RefractionHeight,
            refractionAmount = settings.RefractionAmount,
            depth = settings.DepthEffect,
            blurBackend = owner.BlurBackend.ToString()
        };
    }

    private void HandleWebMessage(string message)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(message);
            JsonElement root = document.RootElement;
            string type = GetString(root, "type", string.Empty);
            if (!root.TryGetProperty("values", out JsonElement values))
            {
                return;
            }

            switch (type)
            {
                case "geometry":
                    owner.SetTuningGeometry(
                        GetInt(values, "width", owner.Geometry.Width),
                        GetInt(values, "height", owner.Geometry.Height),
                        GetInt(values, "radius", owner.Geometry.Radius),
                        GetInt(values, "padX", owner.Geometry.OverscanX),
                        GetInt(values, "padY", owner.Geometry.OverscanY));
                    break;
                case "performance":
                    (int currentStill, int currentCapture) = owner.GetPerformanceSettings();
                    owner.SetPerformanceSettings(
                        GetInt(values, "stillIntervalMs", currentStill),
                        GetInt(values, "captureMinIntervalMs", currentCapture));
                    break;
                case "dock":
                    dockSettings.Enabled = GetBool(values, "enabled", dockSettings.Enabled);
                    dockSettings.IconSize = GetInt(values, "iconSize", dockSettings.IconSize);
                    dockSettings.IconGap = GetInt(values, "iconGap", dockSettings.IconGap);
                    break;
                case "display":
                    (BackgroundSource currentSource, _) = owner.GetDisplayModeSettings();
                    if (!Enum.TryParse(GetString(values, "backgroundSource", currentSource.ToString()), true, out BackgroundSource source))
                    {
                        source = currentSource;
                    }

                    owner.SetDisplayMode(source);
                    break;
                case "stage-select":
                    string selectedStageName = GetString(root, "stage", owner.CurrentStage.ToString());
                    if (Enum.TryParse(selectedStageName, true, out GlassStage selectedStage))
                    {
                        owner.SetStage(selectedStage);
                    }

                    break;
                case "stage":
                    string stageName = GetString(root, "stage", "Lens");
                    if (!Enum.TryParse(stageName, true, out GlassStage stage))
                    {
                        return;
                    }

                    owner.SetStageSettings(
                        stage,
                        new MaterialSettings(
                            stage == GlassStage.Acrylic ? MaterialMode.Acrylic : MaterialMode.Liquid,
                            GetFloat(values, "blur", 0.0f),
                            GetFloat(values, "saturation", 1.0f),
                            GetFloat(values, "exposure", 0.0f),
                            (byte)Math.Clamp(GetInt(values, "tintAlpha", 0), 0, 255),
                            GetFloat(values, "contrast", 1.0f),
                            GetFloat(values, "refractionHeight", 0.0f),
                            GetFloat(values, "refractionAmount", 0.0f),
                            GetFloat(values, "depth", 0.0f)));
                    if (stage == GlassStage.Acrylic && values.TryGetProperty("blurBackend", out _))
                    {
                        BlurImplementation currentBackend = owner.BlurBackend;
                        if (Enum.TryParse(GetString(values, "blurBackend", currentBackend.ToString()), true, out BlurImplementation backend))
                        {
                            owner.SetBlurBackend(backend);
                        }
                    }

                    break;
            }
        }
        catch
        {
        }
    }

    private static string GetString(JsonElement element, string name, string fallback)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;
    }

    private static int GetInt(JsonElement element, string name, int fallback)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return fallback;
        }

        if (value.TryGetInt32(out int result))
        {
            return result;
        }

        return value.TryGetDouble(out double doubleValue) ? (int)Math.Round(doubleValue) : fallback;
    }

    private static bool GetBool(JsonElement element, string name, bool fallback)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        return value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out bool result)
            ? result
            : fallback;
    }

    private static float GetFloat(JsonElement element, string name, float fallback)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.TryGetDouble(out double result)
            ? (float)result
            : fallback;
    }

    private static string BuildSettingsHtml()
    {
        return TuningHtml.Create();
    }
}
