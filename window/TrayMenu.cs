using System;
using System.Drawing;
using System.Runtime.InteropServices;

// UIA 可以打开没有前台焦点的 Win32 菜单。此时 Windows 不会替它处理外部点击。
internal sealed class TrayMenu
{
    private readonly int pid;
    private readonly DateTime findUntil = DateTime.UtcNow.AddMilliseconds(650);
    private uint thread;
    private IntPtr owner;

    internal TrayMenu(int processId) { pid = processId; }

    internal bool Track(Point point)
    {
        if (thread == 0)
        {
            if (pid == 0 || DateTime.UtcNow > findUntil) return false;
            thread = FindMenuThread();
            if (thread == 0) return true;
            owner = MenuOwner(thread);
        }
        if (owner == IntPtr.Zero || MenuOwner(thread) != owner) return false;
        bool click = GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;
        bool escape = GetAsyncKeyState(0x1B) < 0;
        if (!click && !escape) return true;
        if (!ShouldCancel(MenuOwner(0) == owner, click, click && OverMenu(point), escape)) return true;
        Cancel();
        return false;
    }

    internal static bool ShouldCancel(bool foreground, bool click, bool inside, bool escape)
    {
        return !foreground && (escape || (click && !inside));
    }

    internal void Cancel()
    {
        if (owner != IntPtr.Zero && MenuOwner(thread) == owner)
            PostMessage(owner, 0x001F, IntPtr.Zero, IntPtr.Zero); // WM_CANCELMODE
    }

    private uint FindMenuThread()
    {
        IntPtr menu = IntPtr.Zero;
        while ((menu = FindWindowEx(IntPtr.Zero, menu, "#32768", null)) != IntPtr.Zero)
        {
            int process;
            uint id = GetWindowThreadProcessId(menu, out process);
            if (pid == process && IsWindowVisible(menu)) return id;
        }
        return 0;
    }

    private bool OverMenu(Point point)
    {
        // 子菜单有独立的 HWND，和主菜单共用线程。
        var hit = WindowFromPoint(point);
        int process;
        return GetWindowThreadProcessId(hit, out process) == thread && process == pid &&
            GetClassLongPtr(hit, -32).ToInt64() == 32768; // GCW_ATOM
    }

    private static IntPtr MenuOwner(uint id)
    {
        var info = new GuiThreadInfo { size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
        return GetGUIThreadInfo(id, ref info) ? info.menuOwner : IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int size, flags;
        public IntPtr active, focus, capture, menuOwner, move, caret;
        public int left, top, right, bottom;
    }

    [DllImport("user32")] private static extern IntPtr FindWindowEx(IntPtr root, IntPtr after, string cls, string title);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr(IntPtr window, int index);
    [DllImport("user32")] private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
}
