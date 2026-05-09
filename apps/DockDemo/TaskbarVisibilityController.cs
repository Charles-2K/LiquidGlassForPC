using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiquidGlassForPC.DockDemo;

internal sealed class TaskbarVisibilityController : IDisposable
{
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private readonly List<IntPtr> hiddenTaskbars = new();
    private bool disposed;

    private TaskbarVisibilityController()
    {
        Application.ApplicationExit += OnApplicationExit;
        Application.ThreadExit += OnThreadExit;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    public static TaskbarVisibilityController HideVisibleTaskbars()
    {
        TaskbarVisibilityController controller = new();
        controller.HideTaskbars();
        return controller;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Application.ApplicationExit -= OnApplicationExit;
        Application.ThreadExit -= OnThreadExit;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        RestoreAllTaskbars();
        hiddenTaskbars.Clear();
    }

    public void SetHidden(bool hidden)
    {
        if (disposed)
        {
            return;
        }

        if (hidden)
        {
            HideTaskbars();
            return;
        }

        RestoreAllTaskbars();
        hiddenTaskbars.Clear();
    }

    private void HideTaskbars()
    {
        HideIfVisible(FindWindow("Shell_TrayWnd", null));

        IntPtr previous = IntPtr.Zero;
        while (true)
        {
            IntPtr hwnd = FindWindowEx(IntPtr.Zero, previous, "Shell_SecondaryTrayWnd", null);
            if (hwnd == IntPtr.Zero)
            {
                break;
            }

            HideIfVisible(hwnd);
            previous = hwnd;
        }
    }

    private void HideIfVisible(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd))
        {
            return;
        }

        if (hiddenTaskbars.Contains(hwnd))
        {
            return;
        }

        ShowWindow(hwnd, SW_HIDE);
        hiddenTaskbars.Add(hwnd);
    }

    private void OnApplicationExit(object? sender, EventArgs e) => RestoreAllTaskbars();

    private void OnThreadExit(object? sender, EventArgs e) => RestoreAllTaskbars();

    private void OnProcessExit(object? sender, EventArgs e) => RestoreAllTaskbars();

    private static void RestoreAllTaskbars()
    {
        ShowIfFound(FindWindow("Shell_TrayWnd", null));

        IntPtr previous = IntPtr.Zero;
        while (true)
        {
            IntPtr hwnd = FindWindowEx(IntPtr.Zero, previous, "Shell_SecondaryTrayWnd", null);
            if (hwnd == IntPtr.Zero)
            {
                break;
            }

            ShowIfFound(hwnd);
            previous = hwnd;
        }
    }

    private static void ShowIfFound(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            ShowWindow(hwnd, SW_SHOW);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);
}
