using System;
using System.Runtime.InteropServices;

namespace LiquidGlassForPC;

internal static class DcompHostNative
{
    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterCreate(IntPtr hwnd, int materialWidth, int materialHeight, int materialX, int materialY, int panelX, int panelY, int panelWidth, int panelHeight, int radius, out IntPtr presenter);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterSetLayout(IntPtr presenter, int materialX, int materialY, int panelX, int panelY, int width, int height, int radius);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterSetLayoutDeferred(IntPtr presenter, int materialX, int materialY, int panelX, int panelY, int width, int height, int radius);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterSetMaterialRectDeferred(IntPtr presenter, int materialX, int materialY, int materialWidth, int materialHeight, int panelX, int panelY, int panelWidth, int panelHeight, int radius);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterSetMaterialAndSourceRectDeferred(IntPtr presenter, int materialX, int materialY, int materialWidth, int materialHeight, int sourceX, int sourceY, int sourceWidth, int sourceHeight, int panelX, int panelY, int panelWidth, int panelHeight, int radius);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterPresentBgra(IntPtr presenter, byte[] bgra, int width, int height, int stride);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterPresentSurface(
        IntPtr presenter,
        IntPtr direct3dSurface,
        int sourceX,
        int sourceY,
        int blurImplementation,
        int mode,
        int canFollowPanel,
        float blurRadius,
        float saturation,
        float exposure,
        float tintAlpha,
        float refractionHeight,
        float refractionAmount,
        float depthEffect,
        float contrast);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterPresentBgraMaterial(
        IntPtr presenter,
        byte[] bgra,
        int width,
        int height,
        int stride,
        int blurImplementation,
        int mode,
        int canFollowPanel,
        float blurRadius,
        float saturation,
        float exposure,
        float tintAlpha,
        float refractionHeight,
        float refractionAmount,
        float depthEffect,
        float contrast);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterPresentCached(
        IntPtr presenter,
        int blurImplementation,
        int mode,
        int canFollowPanel,
        float blurRadius,
        float saturation,
        float exposure,
        float tintAlpha,
        float refractionHeight,
        float refractionAmount,
        float depthEffect,
        float contrast);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterGetLastTiming(IntPtr presenter, out NativeTimingSnapshot timing);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern int DcompHostPresenterReadbackBgra(IntPtr presenter, byte[] bgra, int width, int height, int stride);

    [DllImport("DcompHostPresenter.dll", CallingConvention = CallingConvention.StdCall, SetLastError = false)]
    public static extern void DcompHostPresenterDestroy(IntPtr presenter);
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeTimingSnapshot
{
    public uint Size;
    public uint Sequence;
    public uint Valid;
    public uint UsedSharedTexture;
    public uint CachedPresent;
    public uint MaterialWidth;
    public uint MaterialHeight;
    public uint HalfWidth;
    public uint HalfHeight;
    public uint QuarterWidth;
    public uint QuarterHeight;
    public double GpuTotalMs;
    public double GpuDownsampleHalfMs;
    public double GpuDownsampleQuarterMs;
    public double GpuUpsampleHalfMs;
    public double GpuMaterialMs;
    public double CpuTotalMs;
    public double CpuInputCopyMs;
    public double CpuSharedSyncMs;
    public double CpuRenderMs;
    public double CpuPresentMs;
}

internal static class HResult
{
    public static void ThrowIfFailed(int hr, string message)
    {
        if (hr < 0)
        {
            throw new InvalidOperationException($"{message} (HRESULT 0x{hr:X8})");
        }
    }
}
