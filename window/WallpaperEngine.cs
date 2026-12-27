using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

internal static class WallpaperEngine
{
    internal static List<Rectangle> ActiveAreas()
    {
        var areas = new List<Rectangle>();
        IntPtr shell = GetShellWindow();
        if (shell == IntPtr.Zero) return areas;
        Collect(shell, areas);
        // 新版 Windows 将 WorkerW 放在 Progman 内，旧版是同级的独立窗口。
        IntPtr worker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            if (IsWindowVisible(worker)) Collect(worker, areas);
        return areas;
    }

    private static void Collect(IntPtr host, List<Rectangle> areas)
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
                areas.Add(Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom));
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
