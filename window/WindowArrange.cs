using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class WindowArrange : IDisposable
{
    private const uint MoveStart = 0x000A, MoveEnd = 0x000B;
    private readonly Dictionary<IntPtr, Saved> previous = new Dictionary<IntPtr, Saved>();
    private readonly WinEvent callback;
    private IntPtr hook, moving;
    private Placement start;
    public bool Enabled { get; set; }
    public bool Dragging { get { return moving != IntPtr.Zero; } }

    public WindowArrange() { callback = Moved; }

    public void Start()
    {
        if (hook == IntPtr.Zero)
            hook = SetWinEventHook(MoveStart, MoveEnd, IntPtr.Zero, callback, 0, 0, 2); // WINEVENT_SKIPOWNPROCESS
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        hook = IntPtr.Zero;
    }

    private void Moved(IntPtr sender, uint evt, IntPtr window, int obj, int child, uint thread, uint tick)
    {
        if (window == IntPtr.Zero || obj != 0 || child != 0) return;
        if (evt == MoveStart)
        {
            start = new Placement { length = Marshal.SizeOf(typeof(Placement)) };
            moving = GetWindowPlacement(window, ref start) ? window : IntPtr.Zero;
            return;
        }
        if (evt != MoveEnd || window != moving) return;
        moving = IntPtr.Zero;
        if (!Enabled || GetAsyncKeyState(0x10) >= 0) return; // VK_SHIFT
        var point = Cursor.Position;
        var screen = Screen.FromPoint(point);
        string op = Edge(screen.Bounds, point, GetDpiForWindow(window) / 96.0);
        if (op != null) Place(window, op, screen.WorkingArea, start);
    }

    private static string Edge(Rectangle bounds, Point point, double scale)
    {
        int edge = (int)Math.Round(12 * scale), corner = (int)Math.Round(70 * scale);
        bool left = point.X < bounds.Left + edge;
        if (!left && point.X < bounds.Right - edge) return null;
        if (point.Y < bounds.Top + corner) return left ? "tl" : "tr";
        if (point.Y >= bounds.Bottom - corner) return left ? "bl" : "br";
        return left ? "left" : "right";
    }

    public bool IsTop(IntPtr handle)
    {
        return (GetWindowLong(handle, -20) & 8) != 0;
    }

    public bool Apply(IntPtr handle, string op)
    {
        return Place(handle, op, Screen.FromHandle(handle).WorkingArea, null);
    }

    internal bool TransferForeground()
    {
        var window = GetForegroundWindow();
        return Control.FromHandle(window) == null && Apply(window, "transfer");
    }

    internal static Screen NextScreen(IntPtr handle)
    {
        var screens = Screen.AllScreens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToArray();
        if (screens.Length < 2) return null;
        int index = Array.IndexOf(screens, Screen.FromHandle(handle));
        return screens[(index + 1) % screens.Length];
    }

    private static bool Transfer(IntPtr handle, Placement placement)
    {
        var from = Screen.FromHandle(handle);
        var to = NextScreen(handle);
        if (to == null || FullScreen.Covers(handle, from.Bounds)) return false;
        double scale = Surface.ScaleAt(to.Bounds.Location, handle) / Surface.ScaleAt(from.Bounds.Location, handle);
        var rect = placement.normal;
        var source = from.WorkingArea.Size;
        var dest = to.WorkingArea.Size;
        int w = Math.Min(dest.Width, (int)Math.Round((rect.right - rect.left) * scale));
        int h = Math.Min(dest.Height, (int)Math.Round((rect.bottom - rect.top) * scale));
        // WINDOWPLACEMENT 相对工作区，跨屏保留窗口中心的相对位置和逻辑尺寸。
        double x = ((rect.left + rect.right) * 0.5 - from.Bounds.Left) / source.Width;
        double y = ((rect.top + rect.bottom) * 0.5 - from.Bounds.Top) / source.Height;
        int left = to.Bounds.Left + Math.Max(0, Math.Min(dest.Width - w, (int)Math.Round(x * dest.Width - w / 2.0)));
        int top = to.Bounds.Top + Math.Max(0, Math.Min(dest.Height - h, (int)Math.Round(y * dest.Height - h / 2.0)));
        placement.normal = new Rect { left = left, top = top, right = left + w, bottom = top + h };
        placement.min = placement.max = new Point(-1,-1);
        if (placement.show != 3) placement.show = 4;
        return MoveToPlacement(handle, placement);
    }

    private static bool MoveToPlacement(IntPtr handle, Placement placement)
    {
        if (placement.show != 3) return SetWindowPlacement(handle, ref placement);
        // 已最大化时直接再次最大化，Windows 会留在原屏，只更新还原矩形。
        placement.show = 4;
        if (!SetWindowPlacement(handle, ref placement)) return false;
        placement.show = 3;
        return SetWindowPlacement(handle, ref placement);
    }

    private bool Place(IntPtr handle, string op, Rectangle work, Placement? beforeDrag)
    {
        if (handle == IntPtr.Zero || GetAncestor(handle, 2) != handle || !DockWindows.IsAppWindow(handle)) return false;
        int pid;
        GetWindowThreadProcessId(handle, out pid);
        string path = DockWindows.ImagePath(pid);
        if (path == null || DockWindows.IsShell(Path.GetFileNameWithoutExtension(path).ToLowerInvariant(), handle)) return false;
        const uint NoActivate = 0x10, NoMove = 2, NoSize = 1, NoZOrder = 4;
        if (op == "topmost")
            return SetWindowPos(handle, new IntPtr(IsTop(handle) ? -2 : -1), 0, 0, 0, 0, NoActivate | NoMove | NoSize);

        Saved saved;
        bool remembered = previous.TryGetValue(handle, out saved) && saved.pid == pid;
        if (op == "restore")
        {
            if (!remembered || !MoveToPlacement(handle, saved.placement)) return false;
            previous.Remove(handle);
            return true;
        }
        var current = new Placement { length = Marshal.SizeOf(typeof(Placement)) };
        if (!GetWindowPlacement(handle, ref current)) return false;
        if (!remembered) saved = new Saved { pid = pid, placement = beforeDrag ?? current };
        if (op == "transfer")
        {
            if (!Transfer(handle, current)) return false;
            previous[handle] = saved;
            return true;
        }
        if ((GetWindowLong(handle, -16) & 0x40000) == 0) return false; // WS_THICKFRAME
        var target = Slot(work, op);
        if (target.IsEmpty) return false;
        if (current.show == 2 || current.show == 3)
        {
            current.show = 4; // SW_SHOWNOACTIVATE
            if (!SetWindowPlacement(handle, ref current)) return false;
        }
        FitFrame(handle, ref target);
        if (!SetWindowPos(handle, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height, NoActivate | NoZOrder))
            return false;
        previous[handle] = saved;
        return true;
    }

    private static Rectangle Slot(Rectangle work, string op)
    {
        int x = work.Left + work.Width / 2, y = work.Top + work.Height / 2;
        switch (op)
        {
            case "left": return Rectangle.FromLTRB(work.Left, work.Top, x, work.Bottom);
            case "right": return Rectangle.FromLTRB(x, work.Top, work.Right, work.Bottom);
            case "tl": return Rectangle.FromLTRB(work.Left, work.Top, x, y);
            case "tr": return Rectangle.FromLTRB(x, work.Top, work.Right, y);
            case "bl": return Rectangle.FromLTRB(work.Left, y, x, work.Bottom);
            case "br": return Rectangle.FromLTRB(x, y, work.Right, work.Bottom);
            default: return Rectangle.Empty;
        }
    }

    private static void FitFrame(IntPtr handle, ref Rectangle target)
    {
        // GetWindowRect 包含不可见的调整大小边框，按 DWM 可见区域贴齐。
        Rect outer, frame;
        if (!GetWindowRect(handle, out outer) || DwmGetWindowAttribute(handle, 9, out frame, 16) != 0) return;
        target = Rectangle.FromLTRB(target.Left + outer.left - frame.left, target.Top + outer.top - frame.top,
            target.Right + outer.right - frame.right, target.Bottom + outer.bottom - frame.bottom);
    }

    private sealed class Saved { public int pid; public Placement placement; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int length, flags, show;
        public Point min, max;
        public Rect normal;
    }
    private delegate void WinEvent(IntPtr sender, uint evt, IntPtr window, int obj, int child, uint thread, uint tick);
    [DllImport("user32")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent handler, uint pid, uint thread, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr h);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] private static extern uint GetDpiForWindow(IntPtr handle);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern IntPtr GetAncestor(IntPtr handle, uint flag);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out int pid);
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32")] private static extern bool GetWindowPlacement(IntPtr handle, ref Placement value);
    [DllImport("user32")] private static extern bool SetWindowPlacement(IntPtr handle, ref Placement value);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr handle, out Rect value);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int w, int h, uint flags);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(IntPtr handle, int index, out Rect value, int size);
}
