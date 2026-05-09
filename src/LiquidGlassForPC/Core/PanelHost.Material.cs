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
    private static readonly GlassStage[] GlassStageCycleOrder =
    [
        GlassStage.Blur,
        GlassStage.Surface,
        GlassStage.Acrylic,
        GlassStage.Lens
    ];

    public void AdvanceGlassStage()
    {
        GlassStage current = CurrentGlassStage;
        int currentIndex = Array.IndexOf(GlassStageCycleOrder, current);
        GlassStage next = GlassStageCycleOrder[(currentIndex + 1 + GlassStageCycleOrder.Length) % GlassStageCycleOrder.Length];
        SetGlassStage(next);
    }

    private void SetMaterialMode(MaterialMode mode)
    {
        SetGlassStage(mode == MaterialMode.Acrylic ? GlassStage.Acrylic : GlassStage.Surface);
    }

    internal void SetGlassStage(GlassStage stage)
    {
        int next = (int)stage;
        int previous = Interlocked.Exchange(ref glassStageValue, next);
        if (previous == next)
        {
            return;
        }

        Interlocked.Increment(ref modeSwitches);
        Interlocked.Exchange(ref lastMaterialStartTicks, -1);
        Interlocked.Exchange(ref forceMaterialFrame, 1);
        Interlocked.Increment(ref materialGeneration);
        Log("Glass stage changed to " + stage);
        inputPanel?.SetGlassStage(stage);
        RaiseStageChanged(stage);
        if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
        {
            PresentWallpaperFrame("stage changed");
        }
    }

    public void BeginDragFromScreen(int screenX, int screenY)
    {
        webDragging = true;
        webDragOffsetX = screenX - monitorRect.Left - Volatile.Read(ref panelX);
        webDragOffsetY = screenY - monitorRect.Top - Volatile.Read(ref panelY);
        BeginPanelDrag();
    }

    public void MoveDragFromScreen(int screenX, int screenY)
    {
        if (!webDragging)
        {
            return;
        }

        SetPanelPositionFromScreen(screenX, screenY, webDragOffsetX, webDragOffsetY);
    }

    public void EndDragFromScreen()
    {
        webDragging = false;
    }

    private MaterialSettings GetMaterialSettings(GlassStage stage)
    {
        return stage switch
        {
            GlassStage.Lens => lensSettings,
            GlassStage.Blur => blurSettings,
            GlassStage.Surface => surfaceSettings,
            GlassStage.Acrylic => acrylicSettings,
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, null)
        };
    }

    public MaterialSettings GetStageSettings(GlassStage stage)
    {
        return GetMaterialSettings(stage);
    }

    public BlurImplementation GetBlurBackend()
    {
        return CurrentBlurImplementation;
    }

    public void SetBlurBackend(BlurImplementation implementation)
    {
        BlurImplementation normalized = NormalizeBlurImplementation(implementation);
        int previous = Interlocked.Exchange(ref blurImplementationValue, (int)normalized);
        if (previous == (int)normalized)
        {
            return;
        }

        Interlocked.Exchange(ref lastMaterialStartTicks, -1);
        Interlocked.Exchange(ref forceMaterialFrame, 1);
        Interlocked.Increment(ref materialGeneration);
        Log("Blur backend changed to " + normalized);
        if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
        {
            PresentWallpaperFrame("blur backend changed");
        }
        else
        {
            PresentCachedWithCurrentSettings("blur backend changed");
        }
    }

    public void SetStageSettings(GlassStage stage, MaterialSettings settings)
    {
        MaterialSettings normalized = NormalizeStageSettings(stage, settings);
        switch (stage)
        {
            case GlassStage.Lens:
                lensSettings = normalized;
                break;
            case GlassStage.Blur:
                blurSettings = normalized;
                break;
            case GlassStage.Surface:
                surfaceSettings = normalized;
                break;
            case GlassStage.Acrylic:
                acrylicSettings = normalized;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(stage), stage, null);
        }

        Interlocked.Exchange(ref lastMaterialStartTicks, -1);
        Interlocked.Exchange(ref forceMaterialFrame, 1);
        Interlocked.Increment(ref materialGeneration);
        if (stage == CurrentGlassStage)
        {
            if (EffectiveBackgroundSource == BackgroundSource.DesktopWallpaper)
            {
                PresentWallpaperFrame("stage settings changed");
            }
            else
            {
                PresentCachedWithCurrentSettings("stage settings changed");
            }
        }
    }

    private static MaterialSettings NormalizeStageSettings(GlassStage stage, MaterialSettings settings)
    {
        return new MaterialSettings(
            stage == GlassStage.Acrylic ? MaterialMode.Acrylic : MaterialMode.Liquid,
            Math.Clamp(settings.BlurAmount, 0.0f, 100.0f),
            Math.Clamp(settings.Saturation, 0.0f, 4.0f),
            Math.Clamp(settings.Exposure, -2.0f, 2.0f),
            (byte)Math.Clamp((int)settings.TintAlpha, 0, 255),
            Math.Clamp(settings.Contrast, 0.0f, 4.0f),
            Math.Clamp(settings.RefractionHeight, 0.0f, 200.0f),
            Math.Clamp(settings.RefractionAmount, -200.0f, 200.0f),
            Math.Clamp(settings.DepthEffect, -4.0f, 4.0f));
    }

    private static BlurImplementation NormalizeBlurImplementation(BlurImplementation implementation)
    {
        return implementation switch
        {
            BlurImplementation.Dual => BlurImplementation.Dual,
            BlurImplementation.Box => BlurImplementation.Box,
            BlurImplementation.Gaussian => BlurImplementation.Gaussian,
            BlurImplementation.ThreeBox => BlurImplementation.ThreeBox,
            _ => BlurImplementation.ThreeBox
        };
    }

    private static int FrameCanFollowPanelFlag(GlassStage stage)
    {
        return stage == GlassStage.Acrylic ? 1 : 0;
    }

    private void PresentCachedWithCurrentSettings(string reason)
    {
        if (presenter == IntPtr.Zero)
        {
            return;
        }

        GlassStage stage = CurrentGlassStage;
        MaterialSettings settings = GetMaterialSettings(stage);
        lock (presenterLock)
        {
            if (presenter == IntPtr.Zero)
            {
                return;
            }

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
                Interlocked.Increment(ref cachedPresentFrames);
            }
            else if (cachedHr < 0)
            {
                Log($"{reason}: cached present failed HRESULT 0x{cachedHr:X8}");
            }
        }
    }

    private bool ShouldRenderMaterial(long nowTicks)
    {
        bool moving = IsMovingAt(nowTicks);
        TimeSpan interval = moving ? MovingMaterialInterval : TimeSpan.FromMilliseconds(Volatile.Read(ref stillIntervalMs));
        long intervalTicks = interval.Ticks * Stopwatch.Frequency / TimeSpan.TicksPerSecond;
        if (intervalTicks <= 0)
        {
            intervalTicks = 1;
        }

        long previous = Volatile.Read(ref lastMaterialStartTicks);
        if (previous > 0 && nowTicks - previous < intervalTicks)
        {
            return false;
        }

        return Interlocked.CompareExchange(ref lastMaterialStartTicks, nowTicks, previous) == previous;
    }

    private bool ShouldPresentCached(long nowTicks)
    {
        if (CachedPresentInterval.TotalMilliseconds < 0)
        {
            return false;
        }

        long intervalTicks = CachedPresentInterval.Ticks * Stopwatch.Frequency / TimeSpan.TicksPerSecond;
        if (intervalTicks <= 0)
        {
            return true;
        }

        long previous = Volatile.Read(ref lastCachedPresentTicks);
        if (previous > 0 && nowTicks - previous < intervalTicks)
        {
            return false;
        }

        return Interlocked.CompareExchange(ref lastCachedPresentTicks, nowTicks, previous) == previous;
    }

    private bool IsMovingNow()
    {
        return IsMovingAt(stopwatch.ElapsedTicks);
    }

    private bool IsMovingAt(long nowTicks)
    {
        if (Volatile.Read(ref materialPresentedMotionVersion) < Volatile.Read(ref materialMotionVersion))
        {
            return true;
        }

        long lastMove = Volatile.Read(ref lastPanelMoveTicks);
        if (lastMove < 0)
        {
            return false;
        }

        long movingWindowTicks = MovingQualityWindow.Ticks * Stopwatch.Frequency / TimeSpan.TicksPerSecond;
        return nowTicks - lastMove <= movingWindowTicks;
    }

    private bool ShouldRenderHighQualitySettle()
    {
        long lastMove = Volatile.Read(ref lastPanelMoveTicks);
        if (lastMove < 0)
        {
            return false;
        }

        long nowTicks = stopwatch.ElapsedTicks;
        long settleTicks = HighQualitySettleDelay.Ticks * Stopwatch.Frequency / TimeSpan.TicksPerSecond;
        if (nowTicks - lastMove < settleTicks)
        {
            return false;
        }

        long lastHighQuality = Volatile.Read(ref lastHighQualityTicks);
        return lastHighQuality < lastMove;
    }

}
