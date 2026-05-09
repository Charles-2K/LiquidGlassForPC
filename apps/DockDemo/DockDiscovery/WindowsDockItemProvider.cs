using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LiquidGlassForPC.DockDemo;

[Flags]
internal enum DockAppSource
{
    None = 0,
    Pinned = 1,
    Running = 2
}

internal sealed record DockAppItem
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public DockAppSource Source { get; init; }
    public string? ShortcutPath { get; init; }
    public string? ExecutablePath { get; init; }
    public string? AppUserModelId { get; init; }
    public string? WindowTitle { get; init; }
    public IntPtr MainWindowHandle { get; init; }
    public int ProcessId { get; init; }
    public bool IsRunning => (Source & DockAppSource.Running) == DockAppSource.Running;
    public bool IsPinned => (Source & DockAppSource.Pinned) == DockAppSource.Pinned;
    public string? IconDataUri { get; init; }
}

internal sealed class WindowsDockItemProvider
{
    public string GetChangeSignature()
    {
        StringBuilder builder = new();
        builder.Append("pinned:");
        builder.Append(PinnedTaskbarShortcutReader.GetPinnedShortcutSignature());
        builder.Append("|running:");
        foreach (RunningWindowSignature signature in RunningWindowReader
            .GetRunningWindowSignatures()
            .OrderBy(item => item.Hwnd.ToInt64())
            .ThenBy(item => item.ProcessId))
        {
            builder
                .Append(signature.Hwnd.ToInt64().ToString("X"))
                .Append(':')
                .Append(signature.ProcessId)
                .Append(';');
        }

        return builder.ToString();
    }

    public IReadOnlyList<DockAppItem> GetDockItems()
    {
        List<DockAppItem> items = new();
        Dictionary<string, int> indexByKey = new(StringComparer.OrdinalIgnoreCase);

        foreach (PinnedTaskbarShortcutInfo pinned in PinnedTaskbarShortcutReader.GetPinnedShortcuts())
        {
            DockAppItem item = new()
            {
                Id = CreateStableId("pinned", pinned.ShortcutPath),
                DisplayName = pinned.DisplayName,
                Source = DockAppSource.Pinned,
                ShortcutPath = pinned.ShortcutPath,
                ExecutablePath = pinned.TargetPath,
                AppUserModelId = pinned.AppUserModelId,
                IconDataUri = pinned.IconDataUri
            };

            items.Add(item);
            foreach (string key in GetKeys(item))
            {
                indexByKey.TryAdd(key, items.Count - 1);
            }
        }

        foreach (RunningWindowInfo running in RunningWindowReader.GetRunningWindows())
        {
            DockAppItem runningItem = new()
            {
                Id = CreateStableId("window", running.Hwnd.ToString("X")),
                DisplayName = GetDisplayName(running),
                Source = DockAppSource.Running,
                ExecutablePath = running.ExecutablePath,
                AppUserModelId = running.AppUserModelId,
                WindowTitle = running.Title,
                MainWindowHandle = running.Hwnd,
                ProcessId = running.ProcessId,
                IconDataUri = running.IconDataUri
            };

            items.Add(runningItem);
            foreach (string key in GetKeys(runningItem))
            {
                indexByKey.TryAdd(key, items.Count - 1);
            }
        }

        return items;
    }

    private static int FindExistingIndex(DockAppItem item, Dictionary<string, int> indexByKey)
    {
        foreach (string key in GetKeys(item))
        {
            if (indexByKey.TryGetValue(key, out int index))
            {
                return index;
            }
        }

        return -1;
    }

    private static IEnumerable<string> GetKeys(DockAppItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.AppUserModelId))
        {
            yield return "aumid:" + item.AppUserModelId;
        }

        if (!string.IsNullOrWhiteSpace(item.ExecutablePath))
        {
            yield return "exe:" + NormalizePathForKey(item.ExecutablePath);
        }

        if (!string.IsNullOrWhiteSpace(item.ShortcutPath))
        {
            yield return "lnk:" + NormalizePathForKey(item.ShortcutPath);
        }
    }

    private static string GetDisplayName(RunningWindowInfo running)
    {
        if (!string.IsNullOrWhiteSpace(running.ExecutablePath))
        {
            try
            {
                return Path.GetFileNameWithoutExtension(running.ExecutablePath);
            }
            catch
            {
            }
        }

        return running.Title;
    }

    private static string NormalizePathForKey(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path;
        }
    }

    private static string CreateStableId(string prefix, string value)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value.ToUpperInvariant()));
        return prefix + ":" + Convert.ToHexString(bytes, 0, 8);
    }
}

internal static class DockAppLauncher
{
    private static readonly Dictionary<string, List<IntPtr>> topMostPinnedWindows = new(StringComparer.OrdinalIgnoreCase);

    public static void Invoke(DockAppItem item)
    {
        if (item.IsRunning && item.MainWindowHandle != IntPtr.Zero)
        {
            if (DockDiscoveryNative.GetForegroundWindow() == item.MainWindowHandle &&
                !DockDiscoveryNative.IsIconic(item.MainWindowHandle))
            {
                DockDiscoveryNative.ShowWindowAsync(item.MainWindowHandle, DockDiscoveryNative.SW_MINIMIZE);
                return;
            }

            if (DockDiscoveryNative.IsIconic(item.MainWindowHandle))
            {
                DockDiscoveryNative.ShowWindowAsync(item.MainWindowHandle, DockDiscoveryNative.SW_RESTORE);
            }

            DockDiscoveryNative.SetForegroundWindow(item.MainWindowHandle);
            return;
        }

        string? launchPath = !string.IsNullOrWhiteSpace(item.ShortcutPath) ? item.ShortcutPath : item.ExecutablePath;
        if (string.IsNullOrWhiteSpace(launchPath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = launchPath,
            UseShellExecute = true
        });
    }

    public static void Close(DockAppItem item)
    {
        if (item.MainWindowHandle == IntPtr.Zero)
        {
            return;
        }

        DockDiscoveryNative.PostMessage(item.MainWindowHandle, DockDiscoveryNative.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    public static bool CanPinTopMost(DockAppItem item)
        => item.IsRunning && ResolvePinWindows(item, includeRemembered: false).Count > 0;

    public static bool IsTopMostPinned(DockAppItem item)
    {
        return ResolvePinWindows(item, includeRemembered: true).Any(IsWindowTopMost);
    }

    public static void SetTopMostPinned(DockAppItem item, bool pinned)
    {
        List<IntPtr> windows = ResolvePinWindows(item, includeRemembered: !pinned);
        ApplyTopMostPinned(item, windows, pinned);
    }

    private static void ApplyTopMostPinned(DockAppItem item, List<IntPtr> windows, bool pinned)
    {
        if (windows.Count == 0)
        {
            return;
        }

        uint flags = DockDiscoveryNative.SWP_NOMOVE | DockDiscoveryNative.SWP_NOSIZE;
        if (!pinned)
        {
            flags |= DockDiscoveryNative.SWP_NOACTIVATE;
        }

        foreach (IntPtr hwnd in windows)
        {
            if (pinned && DockDiscoveryNative.IsIconic(hwnd))
            {
                DockDiscoveryNative.ShowWindowAsync(hwnd, DockDiscoveryNative.SW_RESTORE);
            }

            DockDiscoveryNative.SetWindowPos(
                hwnd,
                pinned ? DockDiscoveryNative.HWND_TOPMOST : DockDiscoveryNative.HWND_NOTOPMOST,
                0,
                0,
                0,
                0,
                flags);
        }

        if (pinned)
        {
            topMostPinnedWindows[item.Id] = windows;
            DockDiscoveryNative.SetForegroundWindow(ChooseForegroundWindow(item, windows));
        }
        else
        {
            topMostPinnedWindows.Remove(item.Id);
        }
    }

    public static void ToggleTopMostPinned(DockAppItem item)
    {
        List<IntPtr> windows = ResolvePrimaryPinWindows(item);
        if (windows.Count == 0)
        {
            return;
        }

        bool minimized = windows.Any(DockDiscoveryNative.IsIconic);
        bool pinned = windows.Any(IsWindowTopMost);
        ApplyTopMostPinned(item, windows, minimized || !pinned);
    }

    private static List<IntPtr> ResolvePrimaryPinWindows(DockAppItem item)
    {
        List<IntPtr> windows = new();
        if (!item.IsRunning || item.MainWindowHandle == IntPtr.Zero)
        {
            return windows;
        }

        AddUniqueWindow(windows, item.MainWindowHandle);
        return windows;
    }

    private static List<IntPtr> ResolvePinWindows(DockAppItem item, bool includeRemembered)
    {
        List<IntPtr> windows = new();
        if (!item.IsRunning)
        {
            return windows;
        }

        if (item.Source == DockAppSource.Running && item.MainWindowHandle != IntPtr.Zero)
        {
            AddUniqueWindow(windows, item.MainWindowHandle);
            return windows;
        }

        if (includeRemembered && topMostPinnedWindows.TryGetValue(item.Id, out List<IntPtr>? remembered))
        {
            foreach (IntPtr hwnd in remembered)
            {
                AddUniqueWindow(windows, hwnd);
            }
        }

        IntPtr shellWindow = DockDiscoveryNative.GetShellWindow();
        DockDiscoveryNative.EnumWindows((hwnd, _) =>
        {
            if (!RunningWindowReader.IsTaskbarCandidate(hwnd, shellWindow))
            {
                return true;
            }

            DockDiscoveryNative.GetWindowThreadProcessId(hwnd, out uint pid);
            bool processMatch = item.ProcessId != 0 && pid == unchecked((uint)item.ProcessId);
            string? appUserModelId = processMatch ? null : ShellPropertyReader.TryGetWindowAppUserModelId(hwnd);
            bool appIdMatch = !string.IsNullOrWhiteSpace(item.AppUserModelId) &&
                string.Equals(appUserModelId, item.AppUserModelId, StringComparison.OrdinalIgnoreCase);

            if (!processMatch && !appIdMatch)
            {
                return true;
            }

            if (hwnd == item.MainWindowHandle)
            {
                AddUniqueWindow(windows, hwnd);
                return true;
            }

            AddUniqueWindow(windows, hwnd);

            return true;
        }, IntPtr.Zero);

        if (windows.Count == 0)
        {
            AddUniqueWindow(windows, item.MainWindowHandle);
        }

        return windows;
    }

    private static void AddUniqueWindow(List<IntPtr> windows, IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && !windows.Contains(hwnd))
        {
            windows.Add(hwnd);
        }
    }

    private static bool IsWindowTopMost(IntPtr hwnd)
    {
        long exStyle = DockDiscoveryNative.GetWindowLongPtr(hwnd, DockDiscoveryNative.GWL_EXSTYLE).ToInt64();
        return (exStyle & DockDiscoveryNative.WS_EX_TOPMOST) != 0;
    }

    private static IntPtr ChooseForegroundWindow(DockAppItem item, List<IntPtr> windows)
    {
        IntPtr foreground = DockDiscoveryNative.GetForegroundWindow();
        if (windows.Contains(foreground))
        {
            return foreground;
        }

        if (windows.Contains(item.MainWindowHandle))
        {
            return item.MainWindowHandle;
        }

        return windows[0];
    }

    public static void SetTaskbarPinned(DockAppItem item, bool pinned)
    {
        string? path = !string.IsNullOrWhiteSpace(item.ShortcutPath) ? item.ShortcutPath : item.ExecutablePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        TryInvokeTaskbarPinVerb(path, pinned);
    }

    private static void TryInvokeTaskbarPinVerb(string path, bool pinned)
    {
        string? directory = Path.GetDirectoryName(path);
        string fileName = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }

        Type? shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType == null)
        {
            return;
        }

        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            if (shell == null)
            {
                return;
            }

            dynamic shellApp = shell;
            dynamic folder = shellApp.Namespace(directory);
            if (folder == null)
            {
                return;
            }

            dynamic item = folder.ParseName(fileName);
            if (item == null)
            {
                return;
            }

            foreach (dynamic verb in item.Verbs())
            {
                string name = ((string)verb.Name).Replace("&", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
                bool isPin = name.Contains("pin", StringComparison.Ordinal) && name.Contains("taskbar", StringComparison.Ordinal) && !name.Contains("unpin", StringComparison.Ordinal);
                bool isUnpin = name.Contains("unpin", StringComparison.Ordinal) && name.Contains("taskbar", StringComparison.Ordinal);
                if ((pinned && isPin) || (!pinned && isUnpin))
                {
                    verb.DoIt();
                    return;
                }
            }
        }
        catch
        {
        }
        finally
        {
            if (shell != null)
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }
}

internal sealed record PinnedTaskbarShortcutInfo(
    string ShortcutPath,
    string DisplayName,
    string? TargetPath,
    string? AppUserModelId,
    string? IconDataUri);

internal static class PinnedTaskbarShortcutReader
{
    public static IReadOnlyList<PinnedTaskbarShortcutInfo> GetPinnedShortcuts()
    {
        string pinnedFolder = GetPinnedFolder();

        if (!Directory.Exists(pinnedFolder))
        {
            return Array.Empty<PinnedTaskbarShortcutInfo>();
        }

        List<PinnedTaskbarShortcutInfo> shortcuts = new();
        foreach (string shortcutPath in Directory.EnumerateFiles(pinnedFolder, "*.lnk", SearchOption.TopDirectoryOnly))
        {
            ShellLinkInfo link = ShellLinkResolver.Resolve(shortcutPath);
            shortcuts.Add(new PinnedTaskbarShortcutInfo(
                shortcutPath,
                link.DisplayName,
                NormalizePath(link.TargetPath),
                link.AppUserModelId,
                DockIconExtractor.TryGetFileIconDataUri(shortcutPath)));
        }

        return shortcuts;
    }

    public static string GetPinnedShortcutSignature()
    {
        string pinnedFolder = GetPinnedFolder();
        if (!Directory.Exists(pinnedFolder))
        {
            return string.Empty;
        }

        StringBuilder builder = new();
        foreach (string shortcutPath in Directory.EnumerateFiles(pinnedFolder, "*.lnk", SearchOption.TopDirectoryOnly).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                FileInfo info = new(shortcutPath);
                builder
                    .Append(info.Name)
                    .Append(':')
                    .Append(info.Length)
                    .Append(':')
                    .Append(info.LastWriteTimeUtc.Ticks)
                    .Append(';');
            }
            catch
            {
                builder.Append(Path.GetFileName(shortcutPath)).Append(":error;");
            }
        }

        return builder.ToString();
    }

    private static string GetPinnedFolder()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft",
            "Internet Explorer",
            "Quick Launch",
            "User Pinned",
            "TaskBar");

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }
}

internal sealed record RunningWindowSignature(
    IntPtr Hwnd,
    int ProcessId);

internal sealed record RunningWindowInfo(
    IntPtr Hwnd,
    int ProcessId,
    string Title,
    string? ExecutablePath,
    string? AppUserModelId,
    string? IconDataUri);

internal static class RunningWindowReader
{
    public static IReadOnlyList<RunningWindowSignature> GetRunningWindowSignatures()
    {
        List<RunningWindowSignature> windows = new();
        IntPtr shellWindow = DockDiscoveryNative.GetShellWindow();

        DockDiscoveryNative.EnumWindows((hwnd, _) =>
        {
            if (!IsTaskbarCandidate(hwnd, shellWindow))
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(GetWindowTitle(hwnd)))
            {
                return true;
            }

            DockDiscoveryNative.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0)
            {
                return true;
            }

            windows.Add(new RunningWindowSignature(hwnd, unchecked((int)pid)));
            return true;
        }, IntPtr.Zero);

        return windows;
    }

    public static IReadOnlyList<RunningWindowInfo> GetRunningWindows()
    {
        List<RunningWindowInfo> windows = new();
        IntPtr shellWindow = DockDiscoveryNative.GetShellWindow();

        DockDiscoveryNative.EnumWindows((hwnd, _) =>
        {
            if (!IsTaskbarCandidate(hwnd, shellWindow))
            {
                return true;
            }

            string title = GetWindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title))
            {
                return true;
            }

            DockDiscoveryNative.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0)
            {
                return true;
            }

            string? executablePath = TryGetProcessPath(pid);
            string? appUserModelId = ShellPropertyReader.TryGetWindowAppUserModelId(hwnd);
            string? icon = DockIconExtractor.TryGetWindowIconDataUri(hwnd, executablePath);
            windows.Add(new RunningWindowInfo(hwnd, unchecked((int)pid), title, executablePath, appUserModelId, icon));
            return true;
        }, IntPtr.Zero);

        return windows;
    }

    public static bool IsTaskbarCandidate(IntPtr hwnd, IntPtr shellWindow)
    {
        if (hwnd == IntPtr.Zero || hwnd == shellWindow || !DockDiscoveryNative.IsWindowVisible(hwnd))
        {
            return false;
        }

        long style = DockDiscoveryNative.GetWindowLongPtr(hwnd, DockDiscoveryNative.GWL_EXSTYLE).ToInt64();
        if ((style & DockDiscoveryNative.WS_EX_TOOLWINDOW) != 0)
        {
            return false;
        }

        return DockDiscoveryNative.DwmGetWindowAttribute(hwnd, DockDiscoveryNative.DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        int length = DockDiscoveryNative.GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(length + 1);
        DockDiscoveryNative.GetWindowText(hwnd, builder, builder.Capacity);
        return builder.ToString().Trim();
    }

    private static string? TryGetProcessPath(uint pid)
    {
        IntPtr process = DockDiscoveryNative.OpenProcess(DockDiscoveryNative.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            int capacity = 32767;
            var builder = new StringBuilder(capacity);
            return DockDiscoveryNative.QueryFullProcessImageName(process, 0, builder, ref capacity)
                ? NormalizePath(builder.ToString())
                : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            DockDiscoveryNative.CloseHandle(process);
        }
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }
}

internal static class DockIconExtractor
{
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, string?> FileIconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string?> WindowIconCache = new(StringComparer.OrdinalIgnoreCase);

    public static string? TryGetWindowIconDataUri(IntPtr hwnd, string? executablePath)
    {
        string cacheKey = hwnd.ToInt64().ToString("X") + "|" + (executablePath ?? string.Empty);
        lock (CacheLock)
        {
            if (WindowIconCache.TryGetValue(cacheKey, out string? cached))
            {
                return cached;
            }
        }

        IntPtr icon = GetWindowIcon(hwnd);
        string? result;
        if (icon != IntPtr.Zero)
        {
            result = IconHandleToDataUri(icon, destroyHandle: false);
        }
        else
        {
            result = string.IsNullOrWhiteSpace(executablePath) ? null : TryGetFileIconDataUri(executablePath);
        }

        lock (CacheLock)
        {
            WindowIconCache[cacheKey] = result;
        }

        return result;
    }

    public static string? TryGetFileIconDataUri(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string cacheKey = NormalizeIconPath(path);
        lock (CacheLock)
        {
            if (FileIconCache.TryGetValue(cacheKey, out string? cached))
            {
                return cached;
            }
        }

        DockDiscoveryNative.ShFileInfo info = default;
        IntPtr result = DockDiscoveryNative.SHGetFileInfo(
            path,
            DockDiscoveryNative.FILE_ATTRIBUTE_NORMAL,
            ref info,
            (uint)Marshal.SizeOf<DockDiscoveryNative.ShFileInfo>(),
            DockDiscoveryNative.SHGFI_ICON | DockDiscoveryNative.SHGFI_LARGEICON);

        if (result == IntPtr.Zero || info.IconHandle == IntPtr.Zero)
        {
            lock (CacheLock)
            {
                FileIconCache[cacheKey] = null;
            }

            return null;
        }

        string? dataUri = IconHandleToDataUri(info.IconHandle, destroyHandle: true);
        lock (CacheLock)
        {
            FileIconCache[cacheKey] = dataUri;
        }

        return dataUri;
    }

    private static string NormalizeIconPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    private static IntPtr GetWindowIcon(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        IntPtr icon = SendGetIcon(hwnd, DockDiscoveryNative.ICON_BIG);
        if (icon != IntPtr.Zero)
        {
            return icon;
        }

        icon = SendGetIcon(hwnd, DockDiscoveryNative.ICON_SMALL2);
        if (icon != IntPtr.Zero)
        {
            return icon;
        }

        icon = DockDiscoveryNative.GetClassLongPtr(hwnd, DockDiscoveryNative.GCLP_HICON);
        return icon != IntPtr.Zero ? icon : DockDiscoveryNative.GetClassLongPtr(hwnd, DockDiscoveryNative.GCLP_HICONSM);
    }

    private static IntPtr SendGetIcon(IntPtr hwnd, int iconKind)
    {
        DockDiscoveryNative.SendMessageTimeout(hwnd, DockDiscoveryNative.WM_GETICON, new IntPtr(iconKind), IntPtr.Zero, DockDiscoveryNative.SMTO_ABORTIFHUNG, 100, out IntPtr result);
        return result;
    }

    private static string? IconHandleToDataUri(IntPtr iconHandle, bool destroyHandle)
    {
        try
        {
            using Icon icon = (Icon)Icon.FromHandle(iconHandle).Clone();
            using Bitmap bitmap = icon.ToBitmap();
            using MemoryStream stream = new();
            bitmap.Save(stream, ImageFormat.Png);
            return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
        }
        catch
        {
            return null;
        }
        finally
        {
            if (destroyHandle)
            {
                DockDiscoveryNative.DestroyIcon(iconHandle);
            }
        }
    }
}

internal sealed record ShellLinkInfo(string ShortcutPath, string DisplayName, string? TargetPath, string? AppUserModelId);

internal static class ShellLinkResolver
{
    private const int MaxPath = 32767;

    public static ShellLinkInfo Resolve(string shortcutPath)
    {
        object? shellLinkObject = null;
        try
        {
            shellLinkObject = new ShellLink();
            ((IPersistFile)shellLinkObject).Load(shortcutPath, 0);
            var shellLink = (IShellLinkW)shellLinkObject;
            var target = new StringBuilder(MaxPath);
            shellLink.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            string? appUserModelId = ShellPropertyReader.TryGetAppUserModelId(shellLinkObject);
            return new ShellLinkInfo(shortcutPath, Path.GetFileNameWithoutExtension(shortcutPath), EmptyToNull(target.ToString()), appUserModelId);
        }
        catch
        {
            return new ShellLinkInfo(shortcutPath, Path.GetFileNameWithoutExtension(shortcutPath), null, null);
        }
        finally
        {
            if (shellLinkObject != null)
            {
                Marshal.FinalReleaseComObject(shellLinkObject);
            }
        }
    }

    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

internal static class ShellPropertyReader
{
    private const ushort VT_LPWSTR = 31;
    private static readonly PropertyKey AppUserModelIdKey = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    public static string? TryGetAppUserModelId(object shellObject)
    {
        return shellObject is IPropertyStore propertyStore ? TryGetString(propertyStore, AppUserModelIdKey) : null;
    }

    public static string? TryGetWindowAppUserModelId(IntPtr hwnd)
    {
        Guid iid = typeof(IPropertyStore).GUID;
        int hr = DockDiscoveryNative.SHGetPropertyStoreForWindow(hwnd, ref iid, out IPropertyStore store);
        if (hr < 0)
        {
            return null;
        }

        try
        {
            return TryGetString(store, AppUserModelIdKey);
        }
        finally
        {
            Marshal.FinalReleaseComObject(store);
        }
    }

    private static string? TryGetString(IPropertyStore propertyStore, PropertyKey key)
    {
        PropVariant variant = default;
        try
        {
            propertyStore.GetValue(ref key, out variant);
            if (variant.VariantType != VT_LPWSTR || variant.Value == IntPtr.Zero)
            {
                return null;
            }

            string? value = Marshal.PtrToStringUni(variant.Value);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch
        {
            return null;
        }
        finally
        {
            DockDiscoveryNative.PropVariantClear(ref variant);
        }
    }
}

internal static class DockDiscoveryNative
{
    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public static readonly IntPtr HWND_NOTOPMOST = new(-2);

    public const int GWL_EXSTYLE = -20;
    public const int GCLP_HICON = -14;
    public const int GCLP_HICONSM = -34;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_TOPMOST = 0x00000008;
    public const int ICON_BIG = 1;
    public const int ICON_SMALL2 = 2;
    public const int WM_GETICON = 0x007F;
    public const uint WM_CLOSE = 0x0010;
    public const int DWMWA_CLOAKED = 14;
    public const int SW_MINIMIZE = 6;
    public const int SW_RESTORE = 9;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_NOOWNERZORDER = 0x0200;
    public const uint SWP_ASYNCWINDOWPOS = 0x4000;
    public const uint SMTO_ABORTIFHUNG = 0x0002;
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    public const uint SHGFI_ICON = 0x000000100;
    public const uint SHGFI_LARGEICON = 0x000000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ShFileInfo
    {
        public IntPtr IconHandle;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public Rectangle ToRectangle()
            => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll", SetLastError = true)] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)] private static extern int GetWindowLong32(IntPtr hwnd, int index);
    public static IntPtr GetWindowLongPtr(IntPtr hwnd, int index) => IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : new IntPtr(GetWindowLong32(hwnd, index));
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW", SetLastError = true)] private static extern IntPtr GetClassLongPtr64(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetClassLongW", SetLastError = true)] private static extern uint GetClassLong32(IntPtr hwnd, int index);
    public static IntPtr GetClassLongPtr(IntPtr hwnd, int index) => IntPtr.Size == 8 ? GetClassLongPtr64(hwnd, index) : new IntPtr(GetClassLong32(hwnd, index));
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr hwnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr hwndInsertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll", PreserveSig = true)] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int pvAttribute, int cbAttribute);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder exeName, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr handle);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);
    [DllImport("shell32.dll", PreserveSig = true)] public static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid, out IPropertyStore propertyStore);
    [DllImport("ole32.dll")] public static extern int PropVariantClear(ref PropVariant pvar);

    public static string GetWindowClassName(IntPtr hwnd)
    {
        StringBuilder builder = new(256);
        int length = GetClassName(hwnd, builder, builder.Capacity);
        return length > 0 ? builder.ToString() : string.Empty;
    }
}

[ComImport]
[Guid("00021401-0000-0000-C000-000000000046")]
internal sealed class ShellLink;

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214F9-0000-0000-C000-000000000046")]
internal interface IShellLinkW
{
    void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
    void GetIDList(out IntPtr ppidl);
    void SetIDList(IntPtr pidl);
    void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
    void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
    void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
    void GetHotkey(out short pwHotkey);
    void SetHotkey(short wHotkey);
    void GetShowCmd(out int piShowCmd);
    void SetShowCmd(int iShowCmd);
    void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
    void Resolve(IntPtr hwnd, uint fFlags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("0000010B-0000-0000-C000-000000000046")]
internal interface IPersistFile
{
    void GetClassID(out Guid pClassID);
    [PreserveSig] int IsDirty();
    void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
    void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
    void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
    void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("00000138-0000-0000-C000-000000000046")]
internal interface IPropertyStore
{
    void GetCount(out uint cProps);
    void GetAt(uint iProp, out PropertyKey pkey);
    void GetValue(ref PropertyKey key, out PropVariant pv);
    void SetValue(ref PropertyKey key, ref PropVariant pv);
    void Commit();
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;

    public PropertyKey(Guid formatId, uint propertyId)
    {
        FormatId = formatId;
        PropertyId = propertyId;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public ushort VariantType;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public IntPtr Value;
    public IntPtr Value2;
}
