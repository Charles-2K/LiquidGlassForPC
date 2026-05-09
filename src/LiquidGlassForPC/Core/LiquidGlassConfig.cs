using System;
using System.IO;
using System.Xml.Serialization;

namespace LiquidGlassForPC;

// Tunable values for the PC liquid glass panel. Constructed in code or loaded
// from XML next to the executable.
public sealed class LiquidGlassConfig
{
    public int PanelWidth { get; set; } = 300;
    public int PanelWidthDivisor { get; set; } = 4;
    public int PanelHeight { get; set; } = 60;
    public int PanelRadius { get; set; } = -1;
    public int PanelBottomMargin { get; set; } = 6;

    public BackgroundSource BackgroundSource { get; set; } = BackgroundSource.LiveDesktop;
    public BlurImplementation BlurBackend { get; set; } = BlurImplementation.ThreeBox;

    public int OverscanX { get; set; } = 4;
    public int OverscanY { get; set; } = 4;
    public int OverscanStep { get; set; } = 16;

    public byte NoiseStrength { get; set; } = 0;

    public int MovingWindowMs { get; set; } = 180;
    public int MovingIntervalMs { get; set; } = 16;
    public int StillIntervalMs { get; set; } = 16;
    public int CaptureMinUpdateMs { get; set; } = 0;
    public int CachedIntervalMs { get; set; } = 16;
    public int SettleMs { get; set; } = 140;

    public int RecordingFps { get; set; } = 30;
    public int RecordingQueueCapacity { get; set; } = 3;
    public bool RecordingDrawCursor { get; set; } = true;
    public string FfmpegPath { get; set; } = "ffmpeg";
    public string RecordingEncoder { get; set; } = "h264_mf";

    public StageConfig Lens { get; set; } = new()
    {
        Mode = MaterialMode.Liquid,
        BlurAmount = 0.0f,
        Saturation = 1.0f,
        Exposure = 0.0f,
        TintAlpha = 0,
        Contrast = 1.0f,
        RefractionHeight = 32.0f,
        RefractionAmount = 64.0f,
        DepthEffect = 0.0f
    };

    public StageConfig Blur { get; set; } = new()
    {
        Mode = MaterialMode.Liquid,
        BlurAmount = 4.0f,
        Saturation = 1.50f,
        Exposure = 0.0f,
        TintAlpha = 0,
        Contrast = 1.0f,
        RefractionHeight = 32.0f,
        RefractionAmount = 64.0f,
        DepthEffect = 0.0f
    };

    public StageConfig Surface { get; set; } = new()
    {
        Mode = MaterialMode.Liquid,
        BlurAmount = 4.0f,
        Saturation = 1.50f,
        Exposure = 0.0f,
        TintAlpha = 128,
        Contrast = 1.0f,
        RefractionHeight = 32.0f,
        RefractionAmount = 64.0f,
        DepthEffect = 0.0f
    };

    public StageConfig Acrylic { get; set; } = new()
    {
        Mode = MaterialMode.Acrylic,
        BlurAmount = 30.0f,
        Saturation = 1.35f,
        Exposure = 0.08f,
        TintAlpha = 82,
        Contrast = 1.0f,
        RefractionHeight = 32.0f,
        RefractionAmount = 64.0f,
        DepthEffect = 0.0f
    };

    public const string DefaultFileName = "liquid-glass-for-pc.config.xml";

    public static LiquidGlassConfig LoadOrDefault(string? path = null)
    {
        path ??= ResolveDefaultPath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return new LiquidGlassConfig();
        }

        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            XmlSerializer serializer = new(typeof(LiquidGlassConfig));
            return (LiquidGlassConfig?)serializer.Deserialize(stream) ?? new LiquidGlassConfig();
        }
        catch
        {
            return new LiquidGlassConfig();
        }
    }

    public void SaveXml(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using FileStream stream = new(path, FileMode.Create, FileAccess.Write);
        XmlSerializer serializer = new(typeof(LiquidGlassConfig));
        serializer.Serialize(stream, this);
    }

    public static string? ResolveDefaultPath()
    {
        try
        {
            return Path.Combine(AppContext.BaseDirectory, DefaultFileName);
        }
        catch
        {
            return null;
        }
    }

    internal string NormalizedEncoder => NormalizeEncoder(RecordingEncoder);

    internal static string NormalizeEncoder(string encoder)
    {
        string normalized = (encoder ?? string.Empty).Trim();
        return normalized.ToLowerInvariant() switch
        {
            "h264mf" => "h264_mf",
            "hevcmf" => "hevc_mf",
            "" => "h264_mf",
            _ => normalized
        };
    }

    internal MaterialSettings StageSettings(GlassStage stage) => stage switch
    {
        GlassStage.Lens => Lens.ToSettings(),
        GlassStage.Blur => Blur.ToSettings(),
        GlassStage.Surface => Surface.ToSettings(),
        GlassStage.Acrylic => Acrylic.ToSettings(),
        _ => Surface.ToSettings()
    };
}

public sealed class StageConfig
{
    public MaterialMode Mode { get; set; }
    public float BlurAmount { get; set; }
    public float Saturation { get; set; }
    public float Exposure { get; set; }
    public byte TintAlpha { get; set; }
    public float Contrast { get; set; } = 1.0f;
    public float RefractionHeight { get; set; }
    public float RefractionAmount { get; set; }
    public float DepthEffect { get; set; }

    internal MaterialSettings ToSettings() => new(
        Mode,
        BlurAmount,
        Saturation,
        Exposure,
        TintAlpha,
        Contrast,
        RefractionHeight,
        RefractionAmount,
        DepthEffect);
}
