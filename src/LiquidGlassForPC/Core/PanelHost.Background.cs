using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LiquidGlassForPC;

internal sealed partial class PanelHostForm
{
    public (BackgroundSource Source, BackgroundSource EffectiveSource) GetDisplayModeSettings()
    {
        return (backgroundSource, EffectiveBackgroundSource);
    }

    public async Task SetDisplayModeAsync(BackgroundSource source)
    {
        BackgroundSource nextSource = source;
        bool sourceChanged = backgroundSource != nextSource || EffectiveBackgroundSource != nextSource;

        backgroundSource = nextSource;

        if (!sourceChanged)
        {
            return;
        }

        if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
        {
            StopLiveCapture();
            LoadWallpaperBackground();
            PresentWallpaperFrame("display mode changed");
        }
        else if (captureSession == null && framePool == null)
        {
            await StartCaptureAsync();
        }

        Log($"Display mode changed: background={backgroundSource} effective={EffectiveBackgroundSource}");
    }

    private void StopLiveCapture()
    {
        try
        {
            captureSession?.Dispose();
            framePool?.Dispose();
            canvasDevice?.Dispose();
        }
        catch
        {
        }

        captureSession = null;
        framePool = null;
        canvasDevice = null;
    }

    private void LoadWallpaperBackground()
    {
        wallpaperPixels = null;
        wallpaperWidth = Math.Max(1, hostWidth);
        wallpaperHeight = Math.Max(1, hostHeight);

        using Bitmap canvas = new(wallpaperWidth, wallpaperHeight, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(canvas))
        {
            graphics.Clear(GetDesktopFallbackColor());
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;

            string? path = GetDesktopWallpaperPath();
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                try
                {
                    using Image image = Image.FromFile(path);
                    DrawWallpaperImage(graphics, image, wallpaperWidth, wallpaperHeight);
                }
                catch (Exception ex)
                {
                    Log("Unable to load desktop wallpaper: " + ex.Message);
                }
            }
        }

        wallpaperPixels = BitmapToBgra(canvas);
        Log($"Wallpaper background loaded: {wallpaperWidth}x{wallpaperHeight}");
    }

    private void PresentWallpaperFrame(string reason)
    {
        if (presenter == IntPtr.Zero)
        {
            return;
        }

        if (wallpaperPixels == null || wallpaperWidth != Math.Max(1, hostWidth) || wallpaperHeight != Math.Max(1, hostHeight))
        {
            LoadWallpaperBackground();
        }

        if (wallpaperPixels == null || wallpaperWidth <= 0 || wallpaperHeight <= 0)
        {
            return;
        }

        int currentPanelX = Volatile.Read(ref panelX);
        int currentPanelY = Volatile.Read(ref panelY);
        MaterialScope scope = MaterialScope.FullMonitor;
        (int nextMaterialX, int nextMaterialY, int nextMaterialWidth, int nextMaterialHeight) = ComputeMaterialRect(currentPanelX, currentPanelY, scope);
        (int nextSourceX, int nextSourceY, int nextSourceWidth, int nextSourceHeight) = ComputeSourceRect(currentPanelX, currentPanelY, scope);
        byte[] crop = ExtractWallpaperCrop(nextSourceX, nextSourceY, nextSourceWidth, nextSourceHeight);
        GlassStage stage = CurrentGlassStage;
        MaterialSettings settings = GetMaterialSettings(stage);

        lock (presenterLock)
        {
            EnsurePresenterMaterialRect(nextMaterialX, nextMaterialY, nextMaterialWidth, nextMaterialHeight, nextSourceX, nextSourceY, nextSourceWidth, nextSourceHeight, scope, currentPanelX, currentPanelY, presentTransparent: false);
            int hr = DcompHostNative.DcompHostPresenterPresentBgraMaterial(
                presenter,
                crop,
                nextSourceWidth,
                nextSourceHeight,
                nextSourceWidth * 4,
                (int)CurrentBlurImplementation,
                (int)settings.Mode,
                FrameCanFollowPanelFlag(stage),
                settings.BlurAmount,
                settings.Saturation,
                settings.Exposure,
                settings.TintAlpha / 255.0f,
                settings.RefractionHeight,
                settings.RefractionAmount,
                settings.DepthEffect,
                settings.Contrast);
            HResult.ThrowIfFailed(hr, "DcompHostPresenterPresentBgraMaterial failed");
            pendingMaterialVisualSwitch = false;
        }

        ShowHostContentOnce();
        Interlocked.Exchange(ref forceMaterialFrame, 0);
        Interlocked.Increment(ref renderedFrames);
        Interlocked.Increment(ref stillMaterialFrames);
        Log($"{reason}: wallpaper material presented {nextSourceX},{nextSourceY} {nextSourceWidth}x{nextSourceHeight}");
    }

    private void PresentCachedWallpaperFrame(string reason)
    {
        if (presenter == IntPtr.Zero)
        {
            return;
        }

        int currentPanelX = Volatile.Read(ref panelX);
        int currentPanelY = Volatile.Read(ref panelY);
        MaterialScope scope = MaterialScope.FullMonitor;
        (int nextMaterialX, int nextMaterialY, int nextMaterialWidth, int nextMaterialHeight) = ComputeMaterialRect(currentPanelX, currentPanelY, scope);
        (int nextSourceX, int nextSourceY, int nextSourceWidth, int nextSourceHeight) = ComputeSourceRect(currentPanelX, currentPanelY, scope);
        GlassStage stage = CurrentGlassStage;
        MaterialSettings settings = GetMaterialSettings(stage);

        lock (presenterLock)
        {
            EnsurePresenterMaterialRect(nextMaterialX, nextMaterialY, nextMaterialWidth, nextMaterialHeight, nextSourceX, nextSourceY, nextSourceWidth, nextSourceHeight, scope, currentPanelX, currentPanelY, presentTransparent: false);
            int cachedHr = DcompHostNative.DcompHostPresenterPresentCached(
                presenter,
                (int)CurrentBlurImplementation,
                (int)settings.Mode,
                FrameCanFollowPanelFlag(stage),
                settings.BlurAmount,
                settings.Saturation,
                settings.Exposure,
                settings.TintAlpha / 255.0f,
                settings.RefractionHeight,
                settings.RefractionAmount,
                settings.DepthEffect,
                settings.Contrast);
            if (cachedHr == 0)
            {
                pendingMaterialVisualSwitch = false;
                Interlocked.Increment(ref cachedPresentFrames);
                ShowHostContentOnce();
                return;
            }

            if (cachedHr < 0)
            {
                HResult.ThrowIfFailed(cachedHr, "DcompHostPresenterPresentCached failed");
            }
        }

        PresentWallpaperFrame(reason);
    }

    private byte[] ExtractWallpaperCrop(int x, int y, int width, int height)
    {
        byte[] source = wallpaperPixels ?? throw new InvalidOperationException("Wallpaper background is not loaded.");
        byte[] crop = new byte[Math.Max(1, width) * Math.Max(1, height) * 4];
        int safeWidth = Math.Max(1, width);
        int safeHeight = Math.Max(1, height);
        for (int row = 0; row < safeHeight; row++)
        {
            int srcY = Math.Clamp(y + row, 0, wallpaperHeight - 1);
            int srcX = Math.Clamp(x, 0, wallpaperWidth - 1);
            int copyPixels = Math.Min(safeWidth, wallpaperWidth - srcX);
            Buffer.BlockCopy(source, (srcY * wallpaperWidth + srcX) * 4, crop, row * safeWidth * 4, copyPixels * 4);
            if (copyPixels < safeWidth)
            {
                int lastPixelOffset = row * safeWidth * 4 + Math.Max(0, copyPixels - 1) * 4;
                for (int col = copyPixels; col < safeWidth; col++)
                {
                    Buffer.BlockCopy(crop, lastPixelOffset, crop, row * safeWidth * 4 + col * 4, 4);
                }
            }
        }

        return crop;
    }

    private static byte[] BitmapToBgra(Bitmap bitmap)
    {
        Rectangle rect = new(0, 0, bitmap.Width, bitmap.Height);
        BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] result = new byte[bitmap.Width * bitmap.Height * 4];
            for (int y = 0; y < bitmap.Height; y++)
            {
                IntPtr source = data.Scan0 + y * data.Stride;
                Marshal.Copy(source, result, y * bitmap.Width * 4, bitmap.Width * 4);
            }

            return result;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void DrawWallpaperImage(Graphics graphics, Image image, int width, int height)
    {
        string style = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallpaperStyle", "10")?.ToString() ?? "10";
        string tile = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "TileWallpaper", "0")?.ToString() ?? "0";
        Rectangle dest;
        if (tile == "1")
        {
            using TextureBrush brush = new(image, WrapMode.Tile);
            graphics.FillRectangle(brush, 0, 0, width, height);
            return;
        }

        if (style == "2")
        {
            dest = new Rectangle(0, 0, width, height);
        }
        else if (style == "6")
        {
            dest = FitRect(image.Width, image.Height, width, height);
        }
        else
        {
            dest = CoverRect(image.Width, image.Height, width, height);
        }

        graphics.DrawImage(image, dest);
    }

    private static Rectangle CoverRect(int imageWidth, int imageHeight, int width, int height)
    {
        double scale = Math.Max(width / (double)Math.Max(1, imageWidth), height / (double)Math.Max(1, imageHeight));
        int drawWidth = Math.Max(1, (int)Math.Round(imageWidth * scale));
        int drawHeight = Math.Max(1, (int)Math.Round(imageHeight * scale));
        return new Rectangle((width - drawWidth) / 2, (height - drawHeight) / 2, drawWidth, drawHeight);
    }

    private static Rectangle FitRect(int imageWidth, int imageHeight, int width, int height)
    {
        double scale = Math.Min(width / (double)Math.Max(1, imageWidth), height / (double)Math.Max(1, imageHeight));
        int drawWidth = Math.Max(1, (int)Math.Round(imageWidth * scale));
        int drawHeight = Math.Max(1, (int)Math.Round(imageHeight * scale));
        return new Rectangle((width - drawWidth) / 2, (height - drawHeight) / 2, drawWidth, drawHeight);
    }

    private static string? GetDesktopWallpaperPath()
    {
        StringBuilder builder = new(4096);
        if (NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETDESKWALLPAPER, (uint)builder.Capacity, builder, 0))
        {
            string path = builder.ToString();
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                return path;
            }
        }

        string fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft",
            "Windows",
            "Themes",
            "TranscodedWallpaper");
        return File.Exists(fallback) ? fallback : null;
    }

    private static Color GetDesktopFallbackColor()
    {
        string? value = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Colors", "Background", null)?.ToString();
        if (string.IsNullOrWhiteSpace(value))
        {
            return Color.Black;
        }

        string[] parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 &&
               int.TryParse(parts[0], out int r) &&
               int.TryParse(parts[1], out int g) &&
               int.TryParse(parts[2], out int b)
            ? Color.FromArgb(Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255))
            : Color.Black;
    }
}
