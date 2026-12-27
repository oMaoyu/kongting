using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class FullScreen
{
    private const int Visible = 0x10000000, Minimized = 0x20000000, Caption = 0x00C00000, ThickFrame = 0x00040000;
    private static readonly int Self = Process.GetCurrentProcess().Id;

    public static bool CoversPrimary(IntPtr window)
    {
        return Covers(window, Screen.PrimaryScreen.Bounds);
    }

    public static bool Covers(IntPtr window, Rectangle bounds)
    {
        if (window == IntPtr.Zero || window == GetShellWindow()) return false;
        int style = GetWindowLong(window, -16);
        // 任务栏隐藏后，普通最大化窗口也可能占满主屏。
        if ((style & (Visible | Minimized | Caption | ThickFrame)) != Visible) return false;

        int pid;
        GetWindowThreadProcessId(window, out pid);
        if (pid == Self) return false;
        Rect frame;
        const int ExtendedFrameBounds = 9;
        if (DwmGetWindowAttribute(window, ExtendedFrameBounds, out frame, Marshal.SizeOf(typeof(Rect))) != 0
            && !GetWindowRect(window, out frame)) return false;
        if (!frame.Covers(bounds)) return false;

        string path = DockWindows.ImagePath(pid);
        switch (Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant())
        {
            case "explorer": case "startmenuexperiencehost": case "shellexperiencehost":
            case "shellhost": case "searchhost": case "textinputhost": case "lockapp": case "widgets":
                return false;
            default: return true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public bool Covers(Rectangle screen)
        {
            return Left <= screen.Left && Top <= screen.Top && Right >= screen.Right && Bottom >= screen.Bottom;
        }
    }

    [DllImport("user32")] private static extern IntPtr GetShellWindow();
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr window, out Rect frame);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect frame, int size);
}
