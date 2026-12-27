using System;
using System.Windows.Forms;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed class Surface : Form
{
    private IntPtr parent;
    private readonly WebView2 view;
    private bool floating;
    private Rectangle dockPopup;
    protected override bool ShowWithoutActivation { get { return floating; } }
    public CoreWebView2 Core { get { return view.CoreWebView2; } }

    public Surface(IntPtr desktop)
    {
        parent = desktop;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        BackColor = desktop == IntPtr.Zero ? Color.FromArgb(22, 27, 34) : Color.FromArgb(1, 2, 3);
        if (desktop != IntPtr.Zero)
        {
            TopLevel = false;
            // 禁止 WinForms 用色键填满客户区，否则 Windows 连控件上的点击也会穿透。
            SetStyle(ControlStyles.Opaque, true);
        }
        view = new WebView2 { Dock = DockStyle.Fill, AllowExternalDrop = false,
            DefaultBackgroundColor = desktop == IntPtr.Zero ? BackColor : Color.Transparent };
        Controls.Add(view);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (parent != IntPtr.Zero)
            {
                cp.Parent = parent;
                cp.Style = 0x46000000; // WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN
                cp.ExStyle |= 0x80000; // WS_EX_LAYERED，让系统直接合成 WebView 与下方的壁纸窗口。
            }
            else cp.ExStyle |= 0x80;
            return cp;
        }
    }

    public async Task LoadPage(CoreWebView2Environment env, string page, Action<string> message)
    {
        var hwnd = Handle;
        if (parent != IntPtr.Zero)
            SetLayeredWindowAttributes(hwnd, ColorTranslator.ToWin32(BackColor), 255, 3);
        await view.EnsureCoreWebView2Async(env);
        const string origin = "https://kutei.local/";
        Core.SetVirtualHostNameToFolderMapping("kutei.local", Path.Combine(Application.StartupPath, "assets"), CoreWebView2HostResourceAccessKind.Deny);
        Core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        Core.Settings.IsStatusBarEnabled = false;
        Core.Settings.IsZoomControlEnabled = false;
        Core.Settings.IsPinchZoomEnabled = false;
        Core.Settings.IsSwipeNavigationEnabled = false;
        Core.Settings.AreDefaultContextMenusEnabled = false;
        Core.NavigationStarting += (s, e) => { e.Cancel = !e.Uri.StartsWith(origin, StringComparison.Ordinal); };
        Core.NewWindowRequested += (s, e) => {
            e.Handled = true;
            if (e.IsUserInitiated && e.Uri.StartsWith(origin + "wallpapers/", StringComparison.Ordinal))
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + Path.Combine(Application.StartupPath, "assets", "wallpapers", Path.GetFileName(e.Uri)) + "\"");
        };
        Core.WebMessageReceived += (s, e) => { if (e.Source.StartsWith(origin, StringComparison.Ordinal)) message(e.WebMessageAsJson); };
        var ready = new TaskCompletionSource<bool>();
        Core.NavigationCompleted += (s, e) => ready.TrySetResult(e.IsSuccess);
        Core.Navigate(origin + page);
        if (!await ready.Task) throw new InvalidOperationException("本地界面加载失败");
        if (page == "quick.html")
        {
            // 只休眠已收起的搜索面板。底栏和桌面需要在后台接收设备或媒体更新。
            var idle = new Timer { Interval = 12000 };
            idle.Tick += async (s, e) => {
                idle.Stop();
                if (Visible || IsDisposed) return;
                try { await Core.TrySuspendAsync(); }
                catch (InvalidOperationException) { }
                catch (COMException) { }
            };
            VisibleChanged += (s, e) => {
                if (Disposing || IsDisposed) return;
                if (Visible) { idle.Stop(); Core.Resume(); view.Show(); }
                else idle.Start();
            };
            Disposed += (s,e) => idle.Dispose();
            view.Hide();
            idle.Start();
        }
        else if (parent == IntPtr.Zero)
        {
            Core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            VisibleChanged += (s, e) => Core.MemoryUsageTargetLevel = Visible
                ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
        }
    }

    public void ShowDesktop()
    {
        ShowDesktop(Screen.PrimaryScreen.Bounds);
    }

    public void ShowDesktop(Rectangle bounds)
    {
        if (GetParent(Handle) != parent) throw new InvalidOperationException("找不到桌面绘图层。");
        var point = bounds.Location;
        ScreenToClient(parent, ref point);
        Bounds = new Rectangle(point, bounds.Size);
        Show();
        SetWindowPos(Handle, IntPtr.Zero, point.X, point.Y, bounds.Width, bounds.Height, 0x10);
    }

    public void AlignDesktop(IntPtr target, Rectangle bounds)
    {
        // 动态壁纸启动时，资源管理器有时会把桌面层从 Progman 移到 WorkerW。
        if (target != parent)
        {
            if (SetParent(Handle, target) == IntPtr.Zero) return;
            parent = target;
        }
        ShowDesktop(bounds);
    }

    public void ShowPanel()
    {
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        var ratio = ScaleAt(screen.Location, Handle);
        int w = Math.Min(screen.Width - 24, (int)(686 * ratio));
        int h = Math.Min((int)(screen.Height * .74), (int)(512 * ratio));
        Bounds = new Rectangle(screen.Left + (screen.Width - w) / 2, screen.Top + (screen.Height - h) / 3, w, h);
        Show();
        FocusInput();
    }

    public void HidePanel()
    {
        // 仅隐藏父窗体不会让 WebView2 控制器进入不可见状态。
        view.Hide();
        Hide();
    }

    public void FocusInput()
    {
        Activate();
        SetForegroundWindow(Handle);
        view.Focus();
    }

    public Screen DockScreen { get; set; }

    internal static double ScaleAt(Point location, IntPtr window)
    {
        // 移动前窗口仍属于上一块屏幕，裁剪区域必须按目标屏幕计算。
        uint xDpi, yDpi;
        return GetDpiForMonitor(MonitorFromPoint(location, 2), 0, out xDpi, out yDpi) == 0
            ? xDpi / 96.0 : GetDpiForWindow(window) / 96.0;
    }

    public void LayoutDock(int popupHeight = 0, int popupLeft = 0)
    {
        var screen = (DockScreen ?? Screen.PrimaryScreen).Bounds;
        double dpi = ScaleAt(screen.Location, Handle);
        int width = Math.Min(screen.Width - 16, (int)(1152 * dpi));
        int bar = (int)Math.Round(66 * dpi);
        // 固定 WebView 尺寸，展开面板只改变可见区域。控制中心每多一块屏幕会多一行亮度。
        int capacity = 400 + (Screen.AllScreens.Length - 1) * 44;
        int height = (int)Math.Round((Math.Max(capacity, popupHeight) + 75) * dpi);
        var bounds = new Rectangle(screen.X + (screen.Width - width) / 2,
            screen.Bottom - height - (int)(10 * dpi), width, height);
        int panelBottom = height - (int)Math.Round(75 * dpi);
        int panelHeight = (int)Math.Round(popupHeight * dpi);
        var popup = popupHeight == 0 ? Rectangle.Empty : new Rectangle(
            (int)Math.Round(popupLeft * dpi), panelBottom - panelHeight,
            Math.Min(width, (int)Math.Round(320 * dpi)), panelHeight);
        if (Bounds == bounds && Region != null && dockPopup == popup) return;
        dockPopup = popup;
        Bounds = bounds;
        int arc = (int)(38 * dpi);
        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
        {
            RoundedBox(path, 0, height - bar, width, bar, arc);
            if (!popup.IsEmpty) RoundedBox(path, popup.X, popup.Y, popup.Width, popup.Height, arc);
            Region = new Region(path);
        }
    }

    public void ShowDock()
    {
        floating = true;
        LayoutDock();
        if (Visible) return;
        TopMost = true;
        Show();
    }

    private static void RoundedBox(System.Drawing.Drawing2D.GraphicsPath path, int x, int y, int width, int height, int arc)
    {
        path.AddArc(x, y, arc, arc, 180, 90);
        path.AddArc(x + width - arc, y, arc, arc, 270, 90);
        path.AddArc(x + width - arc, y + height - arc, arc, arc, 0, 90);
        path.AddArc(x, y + height - arc, arc, arc, 90, 90);
        path.CloseFigure();
    }

    public bool UnderCursor(Point point)
    {
        var hit = WindowFromPoint(point);
        return hit == Handle || IsChild(Handle, hit);
    }

    public static async Task<IntPtr> WaitForDesktop()
    {
        // 登录启动时，资源管理器可能还没创建桌面图标层。
        for (int i = 0; i < 30; i++)
        {
            var parent = DesktopParent();
            if (parent != IntPtr.Zero) return parent;
            await Task.Delay(1000);
        }
        throw new InvalidOperationException("请等待 Windows 桌面加载后再打开空庭。");
    }

    internal static IntPtr DesktopParent()
    {
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero) return IntPtr.Zero;
        if (FindWindowEx(shell, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return shell;
        var worker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            if (FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return worker;
        return IntPtr.Zero;
    }

    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32")] static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("shcore")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32")] static extern IntPtr FindWindowEx(IntPtr root, IntPtr prev, string cls, string title);
    [DllImport("user32")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32")] static extern IntPtr SetParent(IntPtr hwnd, IntPtr parent);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd, int key, byte alpha, uint flags);
    [DllImport("user32")] static extern bool ScreenToClient(IntPtr hwnd, ref Point p);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);
}
