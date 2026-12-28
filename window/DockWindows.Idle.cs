using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class DockWindows
{
    private sealed class IdleWindow
    {
        public IntPtr handle;
        public int pid;
        public bool maximized;
    }

    private readonly List<IdleWindow> idleWindows = new List<IdleWindow>();
    private IntPtr idleForeground;
    private bool idleChecked;
    internal bool ShowingDesktop { get; private set; }

    internal static uint IdleMilliseconds()
    {
        var input = new LastInput { size = Marshal.SizeOf(typeof(LastInput)) };
        if (!GetLastInputInfo(ref input)) return 0;
        return unchecked((uint)Environment.TickCount - input.tick);
    }

    internal IEnumerable<IntPtr> ApplicationWindows()
    {
        var windows = new List<IntPtr>();
        VisitApplications((handle, pid, path, key) => windows.Add(handle));
        return windows;
    }

    internal bool UpdateIdle(uint milliseconds, Func<IEnumerable<IntPtr>> applications)
    {
        if (milliseconds < 5 * 60 * 1000)
        {
            if (idleChecked) RestoreDesktopWindows();
            return false;
        }
        // 同一段空闲只处理一次，避免反复收起新弹出的窗口。
        if (idleChecked) return ShowingDesktop;
        idleChecked = true;
        idleForeground = GetForegroundWindow();
        if (idleForeground == IntPtr.Zero) return false;
        var candidates = new List<IdleWindow>();
        foreach (var window in applications())
        {
            if (IsIconic(window)) continue;
            if (FullScreen.Covers(window, Screen.FromHandle(window).Bounds)) return false;
            const int MinimizeBox = 0x20000;
            if ((GetWindowLong(window, -16) & MinimizeBox) == 0) continue;
            int pid;
            GetWindowThreadProcessId(window, out pid);
            candidates.Add(new IdleWindow { handle = window, pid = pid, maximized = IsZoomed(window) });
        }
        const int ShowMinNoActive = 7;
        foreach (var item in candidates)
            if (ShowWindowAsync(item.handle, ShowMinNoActive)) idleWindows.Add(item);
        ShowingDesktop = true;
        return true;
    }

    internal void RestoreDesktopWindows()
    {
        idleChecked = ShowingDesktop = false;
        // EnumWindows 从前向后枚举，还原时让原来的前台窗口最后获得焦点。
        const int ShowMaximized = 3, ShowNoActivate = 4;
        for (int i = idleWindows.Count - 1; i >= 0; i--)
        {
            var item = idleWindows[i];
            int pid;
            GetWindowThreadProcessId(item.handle, out pid);
            if (pid != item.pid || !IsIconic(item.handle) || !IsWindowVisible(item.handle)) continue;
            ShowWindowAsync(item.handle, item.maximized ? ShowMaximized : ShowNoActivate);
            if (item.handle == idleForeground) SetForegroundWindow(item.handle);
        }
        idleWindows.Clear();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public int size; public uint tick; }
    [DllImport("user32")] private static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32")] private static extern bool IsZoomed(IntPtr window);
}
