using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

internal sealed partial class Kutei
{
    private readonly Timer edgeTimer = new Timer { Interval = 50 };
    private readonly DockWindows windows = new DockWindows();
    private readonly List<object> pins = new List<object>();
    private readonly Dictionary<string, string> shortcuts = new Dictionary<string, string>();
    private Surface dock;
    private readonly FileShelf shelf = new FileShelf();
    private DateTime atRightEdge, hideShelf;
    private string weather;
    private object[] dockItems;
    private DateTime refreshDock, hideDock;
    private bool fromDesktop;
    private bool autoPower = true, savingPower;
    private DateTime nextPowerCheck;
    private System.Drawing.Point lastPointer;
    private DateTime idleAt;
    private readonly TrayCatalog backgroundApps = new TrayCatalog();
    private readonly DockWindows trayIcons = new DockWindows();
    private TrayMenu trayMenu;
    private Task<object[]> trayScan;
    private object[] traySnapshot;
    private DateTime trayUpdated;
    private string popup;
    private int popupLeft, popupHeight;
    private DateTime nextPopupRefresh;
    private string popupList;
    private WifiCatalog.Entry[] wifiNetworks;
    private WifiCatalog.Entry wifiTarget;
    private bool wifiJoining;

    private async Task LoadDock(CoreWebView2Environment env)
    {
        dock = new Surface(IntPtr.Zero);
        dock.LayoutDock();
        InitPeek();
        dock.Deactivate += (s, e) => ClosePopup();
        dock.VisibleChanged += (s, e) => { if (!dock.Visible) ClosePopup(); };
        dock.FormClosing += (s, e) => {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; dock.Hide(); }
        };
        await dock.LoadPage(env, "dock.html", DockMessage);
        dock.Core.Settings.IsPasswordAutosaveEnabled = false;
        LoadPins();
        WarmTray();
        edgeTimer.Tick += (s, e) => {
            var point = Cursor.Position;
            var now = DateTime.UtcNow;
            if (lastPointer != point) { lastPointer = point; idleAt = now.AddSeconds(2); }
            if (trayMenu != null && !trayMenu.Track(point)) trayMenu = null;
            int interval = trayMenu != null ? 16 : savingPower ? 250 : now > idleAt && !dock.Visible && !shelf.Visible ? 110 : 40;
            if (edgeTimer.Interval != interval) edgeTimer.Interval = interval;
            island.FollowChat(point);
            CheckEdge(point);
        };
    }

    private void CheckEdge(System.Drawing.Point point)
    {
        var now = DateTime.UtcNow;
        if (now >= nextWallpaperCheck) UpdateWallpapers();
        bool startOpen = taskbar.UpdateVisibility();
        if (prefs.idleDesktop)
        {
            bool paused = startOpen || scene == "game" || snipping || mode != null || arrange.Dragging ||
                tray.ContextMenuStrip.Visible || pinMenu.Visible || trayMenu != null;
            windows.UpdateIdle(paused ? 0 : DockWindows.IdleMilliseconds(), windows.ApplicationWindows);
        }
        if (autoPower && mode == null && now >= nextPowerCheck) UpdatePower();
        if (startOpen || windows.ShowingDesktop)
        {
            if (dock.Visible) dock.Hide();
            if (shelf.Visible) shelf.HideShelf();
            return;
        }
        if (arrange.Dragging && Control.MouseButtons == MouseButtons.Left && !shelf.Visible && !dock.Visible)
        {
            atRightEdge = DateTime.MinValue;
            return;
        }
        if (snipping || mode != null || tray.ContextMenuStrip.Visible || pinMenu.Visible || (DisplaysAsleep && !shelf.Visible && !dock.Visible)) return;
        var sourceScreen = dock.Visible && dock.DockScreen != null ? dock.DockScreen : Screen.FromPoint(point);
        var screen = sourceScreen.Bounds;
        if (shelf.Visible)
        {
            if (shelf.UnderCursor(point)) hideShelf = now.AddMilliseconds(900);
            else if (now > hideShelf) shelf.HideShelf();
            return;
        }
        if (!privacyMode && !dock.Visible && screen.Contains(point) && point.X >= screen.Right - 2
            && Math.Abs(point.Y - screen.Top - screen.Height / 2) < screen.Height / 4)
        {
            if (autoPower && FullScreen.Covers(taskbar.Foreground, screen)) { atRightEdge = DateTime.MinValue; return; }
            if (atRightEdge == DateTime.MinValue) atRightEdge = now;
            else if ((now - atRightEdge).TotalMilliseconds >= 250) OpenShelf(false);
            return;
        }
        atRightEdge = DateTime.MinValue;
        int distance = screen.Bottom - point.Y;
        if (!dock.Visible)
        {
            if (!screen.Contains(point) || distance > screen.Height / 12) return;
            fromDesktop = DesktopAt(point).UnderCursor(point);
            if (!fromDesktop && distance > 3) return;
            if (autoPower && FullScreen.Covers(taskbar.Foreground, screen)) return;
            dock.DockScreen = sourceScreen;
            RefreshDock();
            dock.ShowDock();
            hideDock = now.AddMilliseconds(1100);
            return;
        }
        if (wifiTarget != null) return;
        if (center != null && center.busy) hideDock = now.AddSeconds(2);
        if (TrackPeek(point)) hideDock = now.AddMilliseconds(650);
        bool draggingVolume = (popup == "audio" || popup == "mixer" || center != null) && Control.MouseButtons == MouseButtons.Left;
        bool overDock = point.Y >= dock.Bottom - screen.Height / 12 || (popup != null && dock.UnderCursor(point));
        if (draggingVolume || (screen.Contains(point) && overDock))
            hideDock = now.AddMilliseconds(650);
        if (now > hideDock) dock.Hide();
        else if (now >= refreshDock) RefreshDock();
        if (popup != null && now >= nextPopupRefresh) RefreshPopup();
    }

    private void OpenShelf(bool focus = true)
    {
        atRightEdge = DateTime.MinValue;
        dock.Hide();
        if (privacyMode) return;
        shelf.ShowShelf(ThemeAt(Cursor.Position), displayEnvironment);
        if (focus) shelf.Activate();
        hideShelf = DateTime.UtcNow.AddSeconds(4);
    }

    private void OpenDockPopup(string action)
    {
        fromDesktop = false;
        dock.DockScreen = Screen.FromPoint(Cursor.Position);
        ClosePopup();
        RefreshDock();
        dock.ShowDock();
        dock.FocusInput();
        hideDock = DateTime.UtcNow.AddSeconds(5);
        dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "openPopup", action }));
    }

    private ToolStripMenuItem IdleDesktopOption()
    {
        var option = new ToolStripMenuItem("空闲 5 分钟显示桌面") { Checked = prefs.idleDesktop, CheckOnClick = true };
        option.Click += (s,e) => {
            prefs.idleDesktop = option.Checked;
            if (!prefs.idleDesktop) windows.RestoreDesktopWindows();
            try { WritePreferences(); }
            catch (Exception) { Report("空闲设置未能保存，本次运行仍生效。"); }
        };
        return option;
    }

    private ToolStripMenuItem PowerOption()
    {
        string file = Path.Combine(home, "auto-power.enabled");
        autoPower = !File.Exists(file) || File.ReadAllText(file) != "0";
        var option = new ToolStripMenuItem("全屏自动节能") { Checked = autoPower, CheckOnClick = true };
        option.CheckedChanged += (s, e) => {
            autoPower = option.Checked;
            UpdatePower();
            try { File.WriteAllText(file, autoPower ? "1" : "0"); }
            catch (IOException) { Report("无法保存节能设置。"); }
        };
        option.ToolTipText = "全屏时暂停桌面绘制，使用电池时降低动效和音乐刷新频率";
        return option;
    }

    private void UpdatePower()
    {
        UpdateDisplayPower();
        nextPowerCheck = DateTime.UtcNow.AddMilliseconds(500);
        bool save = DisplaysAsleep;
        if (save == savingPower) return;
        savingPower = save;
        if (save) { dock.Hide(); shelf.HideShelf(); }
        edgeTimer.Interval = save ? 250 : 40;
        SyncWorkNotices();
        SyncSoundMonitor();
        SyncPlayer();
    }

    private void RefreshDock()
    {
        bool opening = !dock.Visible;
        if (opening && DateTime.UtcNow >= trayUpdated.AddSeconds(3)) WarmTray();
        var items = windows.Read();
        // 匿名对象按字段比较，窗口状态没变时只发送系统读数，省去整组 PNG。
        bool appsChanged = opening || dockItems == null || !items.SequenceEqual(dockItems);
        var data = new {
            type = "dock", theme = ThemeAt((dock.DockScreen ?? Screen.PrimaryScreen).Bounds.Location), weather = privacyMode ? "" : weather, focusDeadline, pausedSeconds, info = system.Read(opening),
            opening, privacyMode, pins = appsChanged ? pins : null, items = appsChanged ? items : null
        };
        dock.Core.PostWebMessageAsJson(json.Serialize(data));
        dockItems = items;
        refreshDock = DateTime.UtcNow.AddMilliseconds(opening ? 400 : 1300);
    }

    private async void WarmTray()
    {
        try { await UpdateTray(); }
        catch (Exception) { /* 打开面板时再重读并提示错误。 */ }
    }

    private async Task UpdateTray()
    {
        if (trayScan == null)
            trayScan = Task.Run(() => backgroundApps.Read()
                .Where(e => !String.Equals(e.path, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                .Select(e => new {
                    e.id, e.pid, name = trayIcons.NameFor(e.path) + (e.number > 0 ? " " + e.number : ""),
                    icon = String.Equals(Path.GetFileName(e.path), "QQ.exe", StringComparison.OrdinalIgnoreCase)
                        ? trayIcons.IconFor(e.path) : e.icon
                }).ToArray<object>());
        try
        {
            traySnapshot = await trayScan;
            trayUpdated = DateTime.UtcNow;
        }
        finally { trayScan = null; }
    }

    private void ShowTraySnapshot()
    {
        int rows = Math.Min(4, Math.Max(1, (traySnapshot.Length + 3) / 4));
        ShowPopup("tray", traySnapshot, 56 + rows * 70, null);
    }

    private async void RefreshPopup(bool scan = false)
    {
        string type = popup;
        double interval = 3;
        nextPopupRefresh = DateTime.MaxValue;
        try
        {
            if (type == "controls")
            {
                interval = 5;
                await ReadCenter(center);
                return;
            }
            if (type == "mixer")
            {
                interval = 2;
                var apps = system.MixerApps().Select(a => new {
                    a.id, a.volume, a.muted, name = windows.NameFor(a.path), icon = windows.IconFor(a.path)
                }).OrderBy(a => a.name).ToArray();
                ShowPopup(type, apps, 132 + Math.Min(4, Math.Max(1, apps.Length)) * 60, null);
                return;
            }
            if (type == "audio")
            {
                interval = 2;
                var outputs = system.Outputs();
                int rows = Math.Min(5, Math.Max(1, outputs.Length));
                ShowPopup(type, outputs, 132 + rows * 44, null);
                return;
            }
            if (type == "wifi")
            {
                interval = scan ? 3.5 : 5;
                var networks = await Task.Run(() => WifiCatalog.Read());
                if (popup != type) return;
                wifiNetworks = networks;
                int rows = Math.Min(6, Math.Max(1, networks.Length));
                ShowPopup(type, networks, 58 + rows * 48, null, scan);
                // 先展示缓存，只在打开和手动刷新时请求一次扫描。用底栏定时器读取异步结果。
                if (scan) await Task.Run(() => WifiCatalog.Scan());
                return;
            }
            if (traySnapshot != null && popupList == null) ShowTraySnapshot();
            if (DateTime.UtcNow < trayUpdated.AddSeconds(1)) return;
            await UpdateTray();
            ShowTraySnapshot();
        }
        catch (Exception error)
        {
            if (popup != type) return;
            if (type == "controls")
            {
                center.notice = "部分设备暂时不可用";
                ShowCenter(center);
                return;
            }
            if (type == "mixer")
            {
                ShowPopup(type, new object[0], 192, "暂时无法读取应用音量");
                return;
            }
            if (type == "audio")
            {
                ShowPopup(type, new object[0], 176, "暂时无法读取输出设备");
                return;
            }
            if (type == "wifi")
            {
                wifiNetworks = null;
                var win = error as System.ComponentModel.Win32Exception;
                string reason = win != null && win.NativeErrorCode == 5
                    ? "系统未允许读取附近网络" : "暂时无法读取 Wi-Fi 列表";
                ShowPopup(type, new object[0], 106, reason);
                return;
            }
            ClosePopup();
            dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "error", message = "暂时读不到系统托盘" }));
        }
        finally
        {
            if (popup == type) nextPopupRefresh = DateTime.UtcNow.AddSeconds(interval);
        }
    }

    private void ShowPopup(string type, object items, int height, string error, bool scanning = false)
    {
        if (popup != type) return;
        string message = json.Serialize(new { type, items, left = popupLeft, height, error, scanning });
        if (message == popupList) return;
        if (popupList == null && hideDock < DateTime.UtcNow.AddMilliseconds(1100))
            hideDock = DateTime.UtcNow.AddMilliseconds(1100);
        popupList = message;
        popupHeight = height;
        dock.Core.PostWebMessageAsJson(message);
    }

    private void ClosePopup()
    {
        if (popup == null) return;
        if (popup == "mixer") system.CloseMixer();
        if (center != null)
        {
            if (center.answer != null) center.answer.TrySetResult(false);
            center = null;
        }
        popup = null;
        popupList = null;
        wifiTarget = null;
        wifiNetworks = null;
        if (dock.Visible) dock.LayoutDock();
        dock.Core.PostWebMessageAsJson("{\"type\":\"popupClosed\"}");
    }

    private void SelectWifi(string id)
    {
        if (popup != "wifi" || wifiNetworks == null) return;
        var entry = wifiNetworks.FirstOrDefault(n => n.id == id);
        if (entry == null || entry.connected) return;
        popup = "wifiEdit";
        wifiTarget = entry;
        dock.FocusInput();
        ShowPopup(popup, new[] { entry }, 249, null);
    }

    private async Task JoinWifi(Dictionary<string, string> request)
    {
        var entry = wifiTarget;
        if (entry == null) return;
        if (wifiJoining)
        {
            dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "wifiResult", connected = false, message = "正在连接，请稍后重试" }));
            return;
        }
        wifiJoining = true;
        WifiCatalog.JoinResult result;
        try
        {
            result = await Task.Run(() => WifiCatalog.Join(entry, request["saved"] == "true",
                request["password"], request["remember"] == "true"));
        }
        catch (Exception)
        {
            result = new WifiCatalog.JoinResult { message = "暂时无法连接，请稍后重试" };
        }
        finally { wifiJoining = false; }
        if (wifiTarget != entry) return;
        dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "wifiResult", result.connected, result.message }));
        if (result.connected) RefreshDock();
    }

    private async void DockMessage(string text)
    {
        var request = json.Deserialize<Dictionary<string,string>>(text);
        string action = request["type"];
        try
        {
            if (action == "popupReady")
            {
                if (dock.Visible && popup == request["panel"] && popupHeight == Int32.Parse(request["height"]))
                    dock.LayoutDock(popupHeight, popupLeft);
                return;
            }
            if (PeekMessage(action, request)) return;
            if (action == "control") { await CenterMessage(request); return; }
            if (action == "controls")
            {
                bool opened = center != null;
                ClosePopup();
                if (opened) return;
                popup = action;
                popupLeft = Int32.Parse(request["left"]);
                center = new ControlCenter { choosing = request["page"] == "mic" };
                ShowCenter(center);
                RefreshPopup();
                return;
            }
            if (action == "audioTab")
            {
                if (popup != "audio" && popup != "mixer") return;
                if (popup == "mixer") system.CloseMixer();
                popup = request["tab"] == "mixer" ? "mixer" : "audio";
                RefreshPopup();
                return;
            }
            if (action == "appVolume" || action == "appMute")
            {
                if (popup != "mixer") return;
                if (action == "appVolume") system.SetAppVolume(request["id"], Int32.Parse(request["value"]));
                else { system.ToggleAppMute(request["id"]); RefreshPopup(); }
                return;
            }
            if (action == "tray" || action == "wifi" || action == "audio" || action == "mixer")
            {
                bool closing = popup == action || (action == "wifi" && wifiTarget != null) || (action == "audio" && popup == "mixer");
                ClosePopup();
                if (!closing)
                {
                    popup = action;
                    popupLeft = Int32.Parse(request["left"]);
                    if (action == "audio" || action == "mixer") refreshDock = DateTime.MinValue;
                    RefreshPopup(action == "wifi");
                }
                return;
            }
            if (action == "volume")
            {
                system.SetVolume(Int32.Parse(request["value"]));
                return;
            }
            if (action == "mute")
            {
                system.ToggleMute();
                refreshDock = DateTime.MinValue;
                return;
            }
            if (action == "audioSelect")
            {
                if (popup != "audio") return;
                bool switched = system.SelectOutput(request["id"]);
                RefreshPopup();
                refreshDock = DateTime.MinValue;
                if (!switched) dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "error", message = "未能切换，请检查设备连接" }));
                return;
            }
            if (action == "wifiRefresh")
            {
                if (popup == "wifi") RefreshPopup(true);
                return;
            }
            if (action == "wifiSelect") { SelectWifi(request["id"]); return; }
            if (action == "wifiJoin") { await JoinWifi(request); return; }
            if (action == "wifiBack")
            {
                if (wifiTarget == null) return;
                wifiTarget = null;
                popup = "wifi";
                hideDock = DateTime.UtcNow.AddMilliseconds(1100);
                RefreshPopup();
                return;
            }
            ClosePopup();
            switch (action)
            {
                case "trayAction":
                    if (trayMenu != null) trayMenu.Cancel();
                    var invoked = await Task.Run(() => TrayActions.Invoke(backgroundApps, request["id"], request["button"] == "right"));
                    if (invoked != null)
                    {
                        dock.Hide();
                        trayMenu = new TrayMenu(invoked.pid);
                    }
                    else dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "error", message = "未能定位该图标，请重新展开托盘" }));
                    return;
                case "search": case "clips": case "activity": OpenPanel(action); return;
                case "snip": case "stick": case "shelf": RunCommand(action, fromDesktop); return;
                case "toggleFocus":
                    RunCommand("focus", true);
                    return;
                case "pinMenu":
                    var point = Cursor.Position;
                    if (await BuildPinMenu(request["key"], request["name"], request["ids"]) && dock.Visible)
                        pinMenu.Show(point, ToolStripDropDownDirection.AboveRight);
                    return;
                case "activate": windows.Activate(request["id"]); break;
                case "launch": LaunchDockApp(request["key"]); break;
                case "network": RunCommand(action, true); break;
                case "performance": ShowTools("health"); return;
                case "games": ShowTools("games"); return;
                case "taskmgr": RunCommand("taskmgr", true); break;
                case "menu":
                    tray.ContextMenuStrip.Show(Cursor.Position, ToolStripDropDownDirection.AboveLeft);
                    return;
                case "desktop":
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
                    shell.ToggleDesktop();
                    dock.Hide();
                    return;
                case "settings": case "clean":
                    RunCommand(action, fromDesktop);
                    dock.Hide();
                    return;
                case "hide": dock.Hide(); return;
            }
            refreshDock = DateTime.UtcNow.AddMilliseconds(150);
        }
        catch (Exception)
        {
            dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "error", message = "操作未完成，请重试" }));
        }
    }
}
