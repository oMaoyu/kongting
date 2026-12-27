using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

internal sealed class Taskbar
{
    private const int GetState = 4, SetState = 10, AutoHide = 1;
    private int? previous;
    private Process guard;
    private IntPtr shell, hiddenIcons;
    public IntPtr Foreground { get; private set; }
    private bool startOpen;
    private DateTime allowStartUntil;

    public void Replace()
    {
        var data = AppBar();
        shell = data.window;
        if (shell == IntPtr.Zero) throw new InvalidOperationException("未找到系统任务栏。");
        if (!previous.HasValue)
        {
            int state = (int)SHAppBarMessage(GetState, ref data).ToUInt32();
            StartGuard(state);
            previous = state;
        }
        HideNative(ref data);
    }

    private void StartGuard(int state)
    {
        var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Kutei.Restore.exe");
        var process = Process.Start(new ProcessStartInfo(path) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
        });
        try
        {
            process.StandardInput.WriteLine(state);
            var response = process.StandardOutput.ReadLineAsync();
            if (!response.Wait(3000) || response.Result != "ready")
                throw new InvalidOperationException("任务栏恢复组件未就绪，请检查空庭安装目录。");
            guard = process;
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    public void ExplorerRestarted()
    {
        if (!previous.HasValue) return;
        var data = AppBar();
        shell = data.window;
        if (shell != IntPtr.Zero) HideNative(ref data);
    }

    private void HideNative(ref AppBarData data)
    {
        int state = (int)SHAppBarMessage(GetState, ref data).ToUInt32();
        if ((state & AutoHide) == 0)
        {
            // 先让 Windows 释放工作区，再隐藏任务栏窗口本身。
            data.parameter = new IntPtr(state | AutoHide);
            SHAppBarMessage(SetState, ref data);
        }
        UpdateVisibility();
    }

    public bool UpdateVisibility()
    {
        if (!previous.HasValue) return false;
        // 系统在松开 Win 后才弹出开始菜单，给前台窗口切换留出时间。
        if (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0)
            allowStartUntil = DateTime.UtcNow.AddMilliseconds(450);
        var current = GetForegroundWindow();
        if (current != Foreground)
        {
            Foreground = current;
            int pid;
            GetWindowThreadProcessId(current, out pid);
            startOpen = false;
            if (pid != 0)
            {
                try
                {
                    using (var process = Process.GetProcessById(pid))
                        startOpen = process.ProcessName.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase);
                }
                catch (ArgumentException) { }
            }
        }
        bool allow = startOpen || DateTime.UtcNow < allowStartUntil;
        if (IsWindowVisible(shell) != allow) ShowWindowAsync(shell, allow ? 4 : 0);
        SetSecondaryVisibility(allow);
        return allow;
    }

    private static void SetSecondaryVisibility(bool visible)
    {
        var bar = IntPtr.Zero;
        while ((bar = FindWindowEx(IntPtr.Zero, bar, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            if (IsWindowVisible(bar) != visible) ShowWindowAsync(bar, visible ? 4 : 0);
    }

    public void CoverDesktopIcons(IntPtr desktop, bool cover)
    {
        if (guard == null || (!cover && hiddenIcons == IntPtr.Zero)) return;
        // 只藏 SysListView32 时，外层视图仍可能遮住动态壁纸。保留图标列表本身的显隐偏好。
        var view = cover ? FindWindowEx(desktop, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
        if (view != hiddenIcons && !IsWindowVisible(view)) view = IntPtr.Zero;
        if (view == hiddenIcons) return;
        RestoreIcons(hiddenIcons);
        hiddenIcons = IntPtr.Zero;
        try { guard.StandardInput.WriteLine(view.ToInt64()); }
        catch (IOException) { return; }
        hiddenIcons = view;
        if (view != IntPtr.Zero) ShowWindowAsync(view, 0);
    }

    internal static void RestoreIcons(IntPtr icons)
    {
        if (icons != IntPtr.Zero && FindWindowEx(GetParent(icons), IntPtr.Zero, "SHELLDLL_DefView", null) == icons)
            ShowWindowAsync(icons, 4);
    }

    public void Restore()
    {
        if (!previous.HasValue) return;
        RestoreIcons(hiddenIcons);
        hiddenIcons = IntPtr.Zero;
        RestoreState(previous.Value);
        previous = null;
        try
        {
            guard.StandardInput.WriteLine("done");
            guard.WaitForExit(700);
        }
        catch (IOException) { }
        finally { guard.Dispose(); guard = null; }
    }

    internal static void RestoreState(int state)
    {
        var data = AppBar();
        ShowWindow(data.window, 4);
        SetSecondaryVisibility(true);
        data.parameter = new IntPtr(state);
        SHAppBarMessage(SetState, ref data);
    }

    private static AppBarData AppBar()
    {
        return new AppBarData {
            size = Marshal.SizeOf(typeof(AppBarData)),
            window = FindWindow("Shell_TrayWnd", null)
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int size;
        public IntPtr window;
        public uint callback, edge;
        public Rectangle bounds;
        public IntPtr parameter;
    }

    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(int message, ref AppBarData data);
    [DllImport("user32.dll")] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
}
