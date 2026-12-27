using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

internal sealed partial class Kutei
{
    private sealed class DesktopView
    {
        public string id, theme;
        public string wallpaperMode = "auto", wallpaper = "theme";
        public int wallpaperPid, failedWallpaperPid;
        public Rectangle bounds;
        public Surface surface;
        public bool ready, followsPlayer, meter, covered, eco;
        public bool? asleep;
    }

    private readonly List<DesktopView> displays = new List<DesktopView>();
    private CoreWebView2Environment displayEnvironment;
    private IntPtr displayParent;
    private DateTime nextWallpaperCheck;
    private int graphicsResetPending;
    private IDisposable graphicsWatcher;
    private readonly Timer meterTimer = new Timer { Interval = 66 };
    private bool battery = SystemStatus.OnBattery();
    private bool DisplaysAsleep { get { return displays.All(view => view.asleep == true); } }

    private async Task LoadDisplays(CoreWebView2Environment env, IntPtr parent)
    {
        displayEnvironment = env;
        displayParent = parent;
        meterTimer.Tick += (s, e) => SendLevels();
        await ArrangeDisplays(!Environment.GetCommandLineArgs().Contains("--resume"));
        desktop.VisibleChanged += ShowOtherDisplays;
        graphicsWatcher = WallpaperEngine.WatchResets(GraphicsReset);
    }

    private async void RefreshDisplays()
    {
        if (displayEnvironment == null || IsDisposed) return;
        try
        {
            await ArrangeDisplays(false);
            if (!IsDisposed) { UpdateWallpapers(); UpdatePower(); }
        }
        catch (Exception) { Report("显示器布局更新失败，请重新连接屏幕。"); }
    }

    private async Task ArrangeDisplays(bool startup)
    {
        var screens = Screen.AllScreens.Select(screen => new {
            screen.Primary, screen.Bounds, id = DisplayKey(screen.DeviceName)
        }).ToList();
        foreach (var old in displays.Where(view => view.surface != desktop &&
            !screens.Any(screen => !screen.Primary && screen.id == view.id)).ToList())
        {
            displays.Remove(old);
            old.surface.Dispose();
        }
        var loading = new List<Task>();
        foreach (var screen in screens)
        {
            var view = displays.Find(item => screen.Primary ? item.surface == desktop :
                item.surface != desktop && item.id == screen.id);
            if (view == null)
            {
                view = new DesktopView { id = screen.id, bounds = screen.Bounds,
                    surface = screen.Primary ? desktop : new Surface(displayParent) };
                displays.Add(view);
                loading.Add(LoadDisplay(view, startup));
                continue;
            }
            view.bounds = screen.Bounds;
            if (!view.ready) continue;
            if (view.id != screen.id)
            {
                view.id = screen.id;
                view.surface.Core.PostWebMessageAsJson(json.Serialize(new { type = "display", id = view.id }));
            }
            if (desktop.Visible) view.surface.ShowDesktop(view.bounds);
        }
        await Task.WhenAll(loading);
        BroadcastDesktop(json.Serialize(new { type = "screens", ids = displays.Select(v => v.id).ToArray() }));
        followPlayer = displays.Any(item => item.followsPlayer);
        SyncMeter();
    }

    private async Task LoadDisplay(DesktopView view, bool startup)
    {
        string page = "index.html?display=" + view.id + (view.surface == desktop ? "&primary=1" : "") +
            (startup ? "" : "&resume=1") + (privacyMode ? "&private=1" : "");
        try
        {
            await view.surface.LoadPage(displayEnvironment, page, text => DisplayMessage(view, text));
            if (view.surface.IsDisposed) return;
            view.ready = true;
            var core = view.surface.Core;
            // 所有桌面共享 WebView2 的 GPU 进程，只在主屏接收一次通知。
            if (view.surface == desktop)
                core.ProcessFailed += (s, e) => {
                    if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.GpuProcessExited) GraphicsReset();
                };
            core.PostWebMessageAsJson(json.Serialize(new { type = "privacy", enabled = privacyMode }));
            if (scene != "normal")
                core.PostWebMessageAsJson(json.Serialize(new { type = "scene", scene }));
            if (!privacyMode && lastPlayer != null) core.PostWebMessageAsJson(lastPlayer);
            if (desktop.Visible) view.surface.ShowDesktop(view.bounds);
        }
        catch (Exception)
        {
            if (view.surface == desktop) throw;
            displays.Remove(view);
            view.surface.Dispose();
            Report("副屏桌面加载失败，主屏仍可正常使用。");
        }
    }

    private void ShowOtherDisplays(object sender, EventArgs e)
    {
        foreach (var view in displays)
        {
            if (!view.ready || view.surface == desktop) continue;
            if (desktop.Visible) view.surface.ShowDesktop(view.bounds);
            else view.surface.Hide();
        }
    }

    private void GraphicsReset()
    {
        System.Threading.Interlocked.Exchange(ref graphicsResetPending, 1);
    }

    private void UpdateWallpapers()
    {
        if (!desktop.Visible) return;
        nextWallpaperCheck = DateTime.UtcNow.AddMilliseconds(1200);
        var parent = Surface.DesktopParent();
        if (parent == IntPtr.Zero) return;
        var areas = displays.Any(view => view.wallpaperMode == "auto") ? WallpaperEngine.ActiveAreas() : new List<WallpaperEngine.Area>();
        ApplyWallpapers(parent, areas);
    }

    private void ApplyWallpapers(IntPtr parent, List<WallpaperEngine.Area> areas)
    {
        bool reset = System.Threading.Interlocked.Exchange(ref graphicsResetPending, 0) != 0;
        bool moved = displayParent != parent;
        displayParent = parent;
        bool coverIcons = false;
        foreach (var view in displays)
        {
            if (!view.ready) continue;
            string source = WallpaperSource(view, areas, reset);
            // 切回主题时先让不透明的背景重新绘制，下一次检查再还原图标层。
            coverIcons |= source == "engine" || source == "system" || view.wallpaper == "engine" || view.wallpaper == "system";
            if (moved || source != view.wallpaper) view.surface.AlignDesktop(parent, view.bounds);
            if (source == view.wallpaper) continue;
            view.wallpaper = source;
            view.surface.Core.PostWebMessageAsJson(json.Serialize(new { type = "wallpaper", source }));
        }
        taskbar.CoverDesktopIcons(parent, coverIcons);
    }

    private static string WallpaperSource(DesktopView view, List<WallpaperEngine.Area> areas, bool reset)
    {
        if (view.wallpaperMode != "auto") return view.wallpaperMode;
        int pid = areas.Find(area => WallpaperEngine.Covers(area.bounds, view.bounds)).processId;
        // 驱动复位后，原进程重建的窗口仍可能全黑。保留上一次的进程号，跨过窗口短暂消失的间隔。
        if (reset) view.failedWallpaperPid = view.wallpaperPid != 0 ? view.wallpaperPid : pid;
        if (pid != 0)
        {
            view.wallpaperPid = pid;
            if (pid != view.failedWallpaperPid) view.failedWallpaperPid = 0;
        }
        if (view.failedWallpaperPid != 0) return "fallback";
        return pid != 0 ? "engine" : "theme";
    }

    private Surface DesktopAt(Point point)
    {
        var view = displays.Find(item => item.ready && item.bounds.Contains(point));
        return view != null ? view.surface : desktop;
    }

    private string ThemeAt(Point point)
    {
        var view = displays.Find(item => item.ready && item.bounds.Contains(point));
        return view == null ? theme : view.theme ?? theme;
    }

    private void DisplayMessage(DesktopView view, string text)
    {
        var data = json.Deserialize<Dictionary<string, string>>(text);
        switch (data["type"])
        {
            case "wallpaperMode":
                view.wallpaperMode = data["mode"];
                view.failedWallpaperPid = view.wallpaperPid = 0;
                if (view.ready) UpdateWallpapers();
                return;
            case "widgetDrag":
                MoveWidgets(Cursor.Position, Int32.Parse(data["dx"]), Int32.Parse(data["dy"]), Boolean.Parse(data["done"]));
                return;
            case "theme":
                view.theme = data["key"];
                if (view.surface == desktop) theme = view.theme;
                return;
            case "followPlayer":
                view.followsPlayer = data["enabled"] == "true";
                followPlayer = displays.Any(item => item.followsPlayer);
                SyncPlayer();
                return;
            case "meter":
                view.meter = data["enabled"] == "true";
                SyncMeter();
                return;
            default:
                DesktopMessage(text);
                return;
        }
    }

    private void MoveWidgets(Point point, int dx, int dy, bool done)
    {
        var target = displays.Find(v => v.ready && v.bounds.Contains(point));
        if (target == null) return;
        var bounds = target.bounds;
        BroadcastDesktop(json.Serialize(new {
            type = "widgetPosition", id = target.id, done,
            x = (point.X - bounds.Left) / (double)bounds.Width,
            y = (point.Y - bounds.Top) / (double)bounds.Height,
            dx = dx / 1000.0, dy = dy / 1000.0
        }));
    }

    private void BroadcastDesktop(string message)
    {
        foreach (var view in displays)
            if (view.ready) view.surface.Core.PostWebMessageAsJson(message);
    }

    private void UpdateDisplayPower()
    {
        bool changed = false;
        var foreground = taskbar.Foreground;
        bool eco = autoPower && battery;
        // 最大化窗口也会挡住壁纸，但不能像独占全屏那样收起底栏。
        var maximized = autoPower && IsZoomed(foreground) && foreground != GetShellWindow()
            ? Screen.FromHandle(foreground).Bounds : Rectangle.Empty;
        foreach (var view in displays)
        {
            if (!view.ready) continue;
            bool save = scene == "game" || !desktop.Visible ||
                (autoPower && FullScreen.Covers(foreground, view.bounds));
            bool covered = save || maximized == view.bounds;
            if (view.asleep == save && view.covered == covered && view.eco == eco) continue;
            changed = true;
            view.eco = eco;
            view.asleep = save;
            view.covered = covered;
            view.surface.Core.MemoryUsageTargetLevel = covered ? CoreWebView2MemoryUsageTargetLevel.Low :
                CoreWebView2MemoryUsageTargetLevel.Normal;
            view.surface.Core.PostWebMessageAsJson(json.Serialize(new { type = "power", saving = covered, eco }));
        }
        if (DisplaysAsleep != savingPower)
            desktop.Core.PostWebMessageAsJson(json.Serialize(new { type = "weatherPower", saving = DisplaysAsleep }));
        if (changed)
        {
            meterTimer.Interval = eco ? 100 : 66;
            playerTimer.Interval = eco ? 4000 : 2500;
            SyncMeter();
        }
    }

    private void SyncMeter()
    {
        if (displays.Any(view => view.ready && !view.covered && view.meter))
            meterTimer.Start();
        else
        {
            meterTimer.Stop();
            system.StopMeter();
        }
    }

    private void SendLevels()
    {
        if (privacyMode) return;
        var peaks = system.OutputPeaks();
        if (peaks == null) return;
        var message = json.Serialize(new { type = "levels", peaks });
        foreach (var view in displays)
            if (view.ready && !view.covered && view.meter) view.surface.Core.PostWebMessageAsJson(message);
    }

    private void DisposeDisplays()
    {
        if (graphicsWatcher != null) graphicsWatcher.Dispose();
        displayEnvironment = null;
        meterTimer.Dispose();
        system.StopMeter();
        if (desktop != null) desktop.VisibleChanged -= ShowOtherDisplays;
        foreach (var view in displays)
            if (view.surface != desktop) view.surface.Dispose();
        displays.Clear();
    }

    // Windows 重排显示器编号时使用接口标识找回原布局，页面仅接收摘要。
    private static string DisplayKey(string deviceName)
    {
        var device = new DisplayDevice { size = Marshal.SizeOf(typeof(DisplayDevice)) };
        string identity = EnumDisplayDevices(deviceName, 0, ref device, 1) && !String.IsNullOrEmpty(device.id)
            ? device.id : deviceName;
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(identity)), 0, 12).Replace("-", "");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string description;
        public int state;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string key;
    }

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string name, int index, ref DisplayDevice display, int flags);
    [DllImport("user32")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32")] private static extern IntPtr GetShellWindow();
}
