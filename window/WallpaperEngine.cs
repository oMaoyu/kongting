using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;

internal static class WallpaperEngine
{
    internal struct Area
    {
        internal readonly Rectangle bounds;
        internal readonly int processId;

        internal Area(Rectangle bounds, int processId)
        {
            this.bounds = bounds;
            this.processId = processId;
        }
    }

    internal static IDisposable WatchResets(Action reset)
    {
        // 只订阅启动后的驱动恢复事件。系统日志不可用时仍由 WebView2 通知。
        const string query = "*[System[(Provider[@Name='Display'] and EventID=4101) or " +
            "(Provider[@Name='nvlddmkm'] and EventID=153)]]";
        EventLogWatcher watcher = null;
        try
        {
            watcher = new EventLogWatcher(new EventLogQuery("System", PathType.LogName, query));
            watcher.EventRecordWritten += (s, e) => {
                using (var record = e.EventRecord)
                {
                    if (record == null) return;
                    try
                    {
                        if (IsResetEvent(record.Id, record.Properties.Select(p => p.Value))) reset();
                    }
                    catch (EventLogException) { }
                }
            };
            watcher.Enabled = true;
            return watcher;
        }
        catch (EventLogException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
        if (watcher != null) watcher.Dispose();
        return null;
    }

    internal static bool IsResetEvent(int id, IEnumerable<object> values)
    {
        // NVIDIA 的 153 也包含一般错误，只有明确的 TDR 通知才触发回退。
        return id == 4101 || (id == 153 && values.OfType<string>().Any(
            value => value.IndexOf("TDR occurred", StringComparison.OrdinalIgnoreCase) >= 0));
    }

    internal static List<Area> ActiveAreas()
    {
        var areas = new List<Area>();
        IntPtr shell = GetShellWindow();
        if (shell == IntPtr.Zero) return areas;
        Collect(shell, areas);
        // 新版 Windows 将 WorkerW 放在 Progman 内，旧版是同级的独立窗口。
        IntPtr worker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            if (IsWindowVisible(worker)) Collect(worker, areas);
        return areas;
    }

    private static void Collect(IntPtr host, List<Area> areas)
    {
        int owner;
        GetWindowThreadProcessId(host, out owner);
        EnumChildWindows(host, (window, value) => {
            if (!IsWindowVisible(window)) return true;
            int pid;
            GetWindowThreadProcessId(window, out pid);
            if (pid == owner || pid == self) return true;
            Rect r;
            if (GetWindowRect(window, out r) && IsRenderer(DockWindows.ImagePath(pid)))
                areas.Add(new Area(Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom), pid));
            return true;
        }, IntPtr.Zero);
    }

    private static readonly int self = System.Diagnostics.Process.GetCurrentProcess().Id;

    internal static bool IsRenderer(string path)
    {
        switch (Path.GetFileName(path ?? "").ToLowerInvariant())
        {
            case "wallpaper32.exe": case "wallpaper64.exe": case "webwallpaper32.exe":
                return true;
            default: return false;
        }
    }

    internal static bool Covers(Rectangle area, Rectangle screen)
    {
        return area.Width >= screen.Width / 2 && area.Height >= screen.Height / 2 &&
            area.Contains(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int left, top, right, bottom; }
    private delegate bool WindowVisitor(IntPtr hwnd, IntPtr value);
    [DllImport("user32")] private static extern IntPtr GetShellWindow();
    [DllImport("user32")] private static extern IntPtr FindWindowEx(IntPtr root, IntPtr prev, string cls, string title);
    [DllImport("user32")] private static extern bool EnumChildWindows(IntPtr parent, WindowVisitor visit, IntPtr value);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
}
