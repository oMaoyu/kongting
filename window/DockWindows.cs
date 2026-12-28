using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal sealed partial class DockWindows
{
    private const int ToolWindow = 0x80, AppWindow = 0x40000, NoActivate = 0x08000000;
    private const int Owner = 4, Cloaked = 14, Minimize = 6, Restore = 9;
    private readonly int self = Process.GetCurrentProcess().Id;
    private readonly Dictionary<string, string> icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IntPtr> handles = new Dictionary<string, IntPtr>();
    private IntPtr lastActive;

    public object[] Read()
    {
        var items = new List<object>();
        var current = ActiveWindow();
        handles.Clear();
        VisitApplications((window, pid, path, key) => {
            string id = pid + ":" + window.ToInt64();
            handles[id] = window;
            bool minimized = IsIconic(window);
            items.Add(new {
                id, key, name = NameFor(path), icon = IconFor(path),
                active = !minimized && window == current, minimized
            });
        });
        return items.ToArray();
    }

    private void VisitApplications(Action<IntPtr, int, string, string> visit)
    {
        EnumWindows((window, unused) => {
            if (!IsAppWindow(window)) return true;
            int pid;
            GetWindowThreadProcessId(window, out pid);
            if (pid == self) return true;
            string path = ImagePath(pid);
            if (path == null) return true;
            path = AppPath(path);
            string key = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (IsShell(key, window)) return true;
            visit(window, pid, path, key);
            return true;
        }, IntPtr.Zero);
    }

    // Steam 的库和商店窗口由 bin\cef\cef.win64 下的 WebHelper 承载。
    internal static string AppPath(string path)
    {
        if (!String.Equals(Path.GetFileName(path), "steamwebhelper.exe", StringComparison.OrdinalIgnoreCase)) return path;
        var client = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path), @"..\..\..\steam.exe"));
        return File.Exists(client) ? client : path;
    }

    internal string LaunchPath(string id)
    {
        var window = Resolve(id);
        if (window == IntPtr.Zero) return null;
        int pid;
        GetWindowThreadProcessId(window, out pid);
        return AppPath(ImagePath(pid));
    }

    internal IntPtr Resolve(string id)
    {
        IntPtr window;
        if (!handles.TryGetValue(id, out window)) return IntPtr.Zero;
        int pid;
        GetWindowThreadProcessId(window, out pid);
        return id == pid + ":" + window.ToInt64() && IsAppWindow(window) ? window : IntPtr.Zero;
    }

    public void Activate(string id, bool toggle = true)
    {
        var window = Resolve(id);
        if (window == IntPtr.Zero) return;
        if (IsIconic(window)) ShowWindowAsync(window, Restore);
        else if (toggle && ActiveWindow() == window)
        {
            ShowWindowAsync(window, Minimize);
            return;
        }
        SetForegroundWindow(window);
    }

    internal static bool ActivateSingleWindow(int processId)
    {
        IntPtr target = IntPtr.Zero;
        EnumWindows((window, unused) => {
            int owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner != processId || !IsAppWindow(window)) return true;
            // 同一实例下可能还有多个会话窗口，不替应用猜测主窗口。
            if (target != IntPtr.Zero) { target = IntPtr.Zero; return false; }
            target = window;
            return true;
        }, IntPtr.Zero);
        if (target == IntPtr.Zero) return false;
        if (IsIconic(target)) ShowWindowAsync(target, Restore);
        SetForegroundWindow(target);
        return true;
    }

    internal void WindowAction(string id, string action)
    {
        if (action == "activate") { Activate(id, false); return; }
        var window = Resolve(id);
        if (window == IntPtr.Zero) return;
        if (action == "close") PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE 由应用自行处理保存提示。
        else if (action == "minimize") ShowWindowAsync(window, Minimize);
    }

    // 单击底栏时前台窗口会先切换到空庭或桌面，保留单击前的活动应用。
    private IntPtr ActiveWindow()
    {
        var window = GetForegroundWindow();
        int pid;
        GetWindowThreadProcessId(window, out pid);
        if (window != IntPtr.Zero && pid != self && window != GetShellWindow())
            lastActive = window;
        return lastActive;
    }

    internal static bool IsAppWindow(IntPtr window)
    {
        if (!IsWindowVisible(window)) return false;
        int style = GetWindowLong(window, -20);
        if ((style & (ToolWindow | NoActivate)) != 0) return false;
        if ((style & AppWindow) == 0 && GetWindow(window, Owner) != IntPtr.Zero) return false;
        int cloaked;
        if (DwmGetWindowAttribute(window, Cloaked, out cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        // 常规轮询只判断是否有标题，用户展开窗口预览时才读取对应的名称。
        return GetWindowTextLength(window) > 0 || (style & AppWindow) != 0;
    }

    internal static bool IsShell(string key, IntPtr window)
    {
        switch (key)
        {
            case "explorer":
                var cls = new StringBuilder(64);
                GetClassName(window, cls, cls.Capacity);
                return cls.ToString() != "CabinetWClass" && cls.ToString() != "ExploreWClass";
            case "shellexperiencehost": case "startmenuexperiencehost": case "shellhost":
            case "searchhost": case "textinputhost": case "lockapp": case "widgets":
                return true;
            default: return false;
        }
    }

    internal static string ImagePath(int pid)
    {
        const int QueryLimitedInformation = 0x1000;
        IntPtr process = OpenProcess(QueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            int size = 1024;
            var path = new StringBuilder(size);
            return QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    internal string NameFor(string path)
    {
        string name;
        if (labels.TryGetValue(path, out name)) return name;
        try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (String.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
        labels[path] = name;
        return name;
    }

    public string IconFor(string path)
    {
        string result;
        if (icons.TryGetValue(path, out result)) return result;
        Icon icon = null;
        try { icon = Icon.ExtractAssociatedIcon(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (Win32Exception) { }
        using (icon)
        using (var bitmap = (icon ?? SystemIcons.Application).ToBitmap())
        using (var stream = new MemoryStream())
        {
            bitmap.Save(stream, ImageFormat.Png);
            result = "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
        }
        icons[path] = result;
        return result;
    }

    private delegate bool VisitWindow(IntPtr window, IntPtr data);
    [DllImport("user32")] private static extern bool EnumWindows(VisitWindow callback, IntPtr data);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32")] private static extern IntPtr GetWindow(IntPtr window, int relation);
    [DllImport("user32")] private static extern IntPtr GetShellWindow();
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr window);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("kernel32")] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
