using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("空庭")]
[assembly: AssemblyProduct("空庭")]
[assembly: AssemblyVersion("1.3.8.0")]

internal sealed partial class Kutei : Form
{
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
    private readonly Search search = new Search();
    private readonly CodexActivity activity = new CodexActivity(Environment.GetEnvironmentVariable("CODEX_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));
    private CodexActivity.Entry[] work = new CodexActivity.Entry[0];
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly Timer midnight = new Timer();
    private readonly NetEaseMedia music = new NetEaseMedia();
    private readonly Taskbar taskbar = new Taskbar();
    private readonly int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly SystemStatus system = new SystemStatus();
    private readonly Timer playerTimer = new Timer { Interval = 2500 };
    private bool followPlayer;
    private readonly Timer focusTimer = new Timer();
    private long focusDeadline;
    private int pausedSeconds;
    private string lastPlayer;
    private readonly string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kutei");
    private Surface desktop, panel;
    private ClipStore clips;
    private List<Search.Result> results = new List<Search.Result>();
    private CancellationTokenSource pending;
    private string theme = "steins", mode;
    private string scene = "normal";
    private DevLayout Development { get { return search.Development; } }
    private string DevLayoutFile { get { return Path.Combine(home, "development.json"); } }
    private string noteKey, selectionKey, privacyKey, transferKey;
    private DateTime indexed;
    private bool indexing;
    private bool listening;
    private ToolStripMenuItem showDesktop;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--codex-permission")
        {
            PermissionSignal.Forward();
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var mutex = new Mutex(true, @"Local\Kutei.Desktop", out first))
        {
            if (!first)
            {
                if (Array.IndexOf(args, "--login") >= 0) return;
                MessageBox.Show("空庭已在运行。将鼠标移到屏幕底边，点底栏右侧的「…」打开菜单。", "空庭");
                return;
            }
            using (var host = new Kutei())
            {
                var handle = host.Handle;
                host.BeginInvoke(new Action(host.Start));
                Application.Run();
            }
        }
    }

    private async void Start()
    {
        try
        {
            ReadPreferences();
            var parent = await Surface.WaitForDesktop();
            var envTask = CoreWebView2Environment.CreateAsync(null, Path.Combine(home, "View"));
            clips = new ClipStore(Path.Combine(home, "Clips"));
            search.LoadUsage(Path.Combine(home, "app-usage.tsv"));
            var appsTask = search.Apps.Load();
            var env = await envTask;
            desktop = new Surface(parent);
            focusTimer.Tick += (s, e) => ScheduleReminder();
            playerTimer.Tick += (s, e) => UpdatePlayer("read");
            panel = new Surface(IntPtr.Zero);
            panel.Deactivate += (s, e) => HidePanel();
            panel.FormClosing += (s, e) => {
                if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel(); }
            };
            await Task.WhenAll(appsTask, LoadDisplays(env, parent),
                panel.LoadPage(env, "quick.html", PanelMessage), LoadDock(env));
            SetupTray();
            LoadProjectBook();
            desktop.ShowDesktop();
            taskbar.Replace();
            UpdateWallpapers();
            UpdatePower();
            SyncPlayer();
            edgeTimer.Start();
            midnight.Tick += (s, e) => DayChanged();
            DayChanged();
            RefreshIndex();
            StartUtilities();
            StartChatAlerts();
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "空庭启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Application.ExitThread();
        }
    }

    private string ToolShortcut(int id, Keys key)
    {
        if (RegisterHotKey(Handle, id, 0x4003, (uint)key)) return "Ctrl + Alt + " + key;
        return RegisterHotKey(Handle, id, 0x4007, (uint)key) ? "Ctrl + Alt + Shift + " + key : "快捷键已占用";
    }

    private void SetupTray()
    {
        var menu = new ContextMenuStrip();
        bool primary = RegisterHotKey(Handle, 1, 0x4001, (uint)Keys.Space);
        bool backup = !primary && RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.Space);
        bool history = RegisterHotKey(Handle, 2, 0x4003, (uint)Keys.V);
        noteKey = ToolShortcut(3, Keys.N);
        string snipKey = ToolShortcut(4, Keys.A), pinKey = ToolShortcut(5, Keys.T);
        string shortcut = primary ? "Alt + Space" : backup ? "Ctrl + Alt + Space" : "快捷键已占用";
        string clipKey = history ? "Ctrl + Alt + V" : "快捷键已占用";
        menu.Items.Add("搜索    " + shortcut, null, (s,e) => OpenPanel("search"));
        menu.Items.Add("剪贴板    " + clipKey, null, (s,e) => OpenPanel("clips"));
        menu.Items.Add("备忘录    " + noteKey, null, (s,e) => OpenPanel("notes"));
        menu.Items.Add("区域截图    " + snipKey, null, (s,e) => StartSnip());
        menu.Items.Add("剪贴板贴图    " + pinKey, null, (s,e) => PinClipboard());
        var toggleShots = menu.Items.Add("隐藏全部贴图", null, (s,e) => ToggleShots());
        menu.Opening += (s,e) => {
            toggleShots.Visible = shots.Count > 0;
            toggleShots.Text = shots.Exists(f => f.Visible) ? "隐藏全部贴图" : "显示全部贴图";
        };
        var workItem = menu.Items.Add("Codex 工作状态", null, (s,e) => OpenPanel("activity"));
        menu.Items.Add("工具箱", null, (s,e) => ShowTools("home"));
        selectionKey = ToolShortcut(7, Keys.Q);
        privacyKey = ToolShortcut(8, Keys.P);
        transferKey = ToolShortcut(9, Keys.M);
        menu.Items.Add("划词工具    " + selectionKey, null, (s,e) => ShowTools("text"));
        menu.Items.Add("切换隐私模式    " + privacyKey, null, (s,e) => SwitchPrivacy());
        menu.Items.Add("文件抽屉", null, (s,e) => OpenShelf());
        menu.Items.Add("固定应用到底栏…", null, (s,e) => PickDockApp());
        menu.Items.Add("工作场景", null, (s,e) => OpenPanel("scenes"));
        var reviewItem = menu.Items.Add("Git 审阅", null, (s,e) => {
            try { RunCommand("review", true); }
            catch (Exception) { Report("无法打开 Git 审阅，请检查程序文件。"); }
        });
        menu.Items.Add("刷新应用和文件索引", null, (s,e) => RefreshIndex(true));
        var monitor = new ToolStripMenuItem("记录今天的复制内容") { CheckOnClick = true };
        monitor.CheckedChanged += (s,e) => {
            if (monitor.Checked) listening = AddClipboardFormatListener(Handle);
            else { RemoveClipboardFormatListener(Handle); listening = false; }
            if (monitor.Checked && !listening) monitor.Checked = false;
        };
        menu.Items.Add(monitor);
        string preference = Path.Combine(home, "clipboard.enabled");
        monitor.Checked = !File.Exists(preference) || File.ReadAllText(preference) != "0";
        monitor.CheckedChanged += (s,e) => {
            try { File.WriteAllText(preference, monitor.Checked ? "1" : "0"); }
            catch (IOException) { Report("无法保存剪贴板设置。"); }
        };
        menu.Items.Add(new ToolStripSeparator());
        var choose = new ToolStripMenuItem("切换主题");
        var themes = new Dictionary<string,string> {
            {"steins","命运石之门"}, {"stage","舞台少女"}, {"pokemon","宝可梦"}
        };
        foreach (var pair in themes)
        {
            choose.DropDownItems.Add(pair.Value, null, (s,e) => {
                if (!desktop.Visible) ToggleDesktop();
                DesktopAt(Cursor.Position).Core.PostWebMessageAsJson(json.Serialize(new { type = "theme", key = pair.Key }));
            });
        }
        menu.Items.Add(choose);
        menu.Items.Add(DeveloperMenu(workItem, reviewItem));
        menu.Items.Add(PowerOption());
        menu.Items.Add(IdleDesktopOption());
        var startup = new ToolStripMenuItem("开机自启") { Checked = StartsAtLogin() };
        startup.Click += (s, e) => {
            try
            {
                SetStartup(!startup.Checked);
                startup.Checked = !startup.Checked;
            }
            catch (Exception) { Report("无法更改开机自启，请检查当前用户的启动文件夹。"); }
        };
        menu.Items.Add(startup);
        showDesktop = new ToolStripMenuItem("显示原桌面", null, (s,e) => ToggleDesktop());
        menu.Items.Add(showDesktop);
        menu.Items.Add("退出空庭", null, (s,e) => Application.ExitThread());
        tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        tray.Text = "空庭   " + shortcut + " 搜索   " + clipKey + " 剪贴板";
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (s,e) => { if (e.Button == MouseButtons.Left) OpenPanel("search"); };
        tray.Visible = true;
        BroadcastDesktop(json.Serialize(new { type = "keys", shortcut, clipKey, noteKey }));
        dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "keys", snipKey, pinKey }));
    }

    private static readonly string StartupShortcut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "空庭.lnk");

    private static bool StartsAtLogin()
    {
        if (!File.Exists(StartupShortcut)) return false;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        return String.Equals((string)shell.CreateShortcut(StartupShortcut).TargetPath,
            Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
    }

    private static void SetStartup(bool enabled)
    {
        if (!enabled)
        {
            if (!StartsAtLogin()) throw new InvalidOperationException();
            File.Delete(StartupShortcut);
            return;
        }
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        dynamic link = shell.CreateShortcut(StartupShortcut);
        link.TargetPath = Application.ExecutablePath;
        link.WorkingDirectory = Application.StartupPath;
        link.Arguments = "--login";
        link.Save();
    }

    private void ToggleDesktop()
    {
        if (desktop.Visible)
        {
            windows.RestoreDesktopWindows();
            edgeTimer.Stop();
            shelf.HideShelf();
            dock.Hide();
            taskbar.Restore();
            desktop.Hide();
        }
        else
        {
            desktop.ShowDesktop();
            taskbar.Replace();
            UpdateWallpapers();
            edgeTimer.Start();
        }
        UpdatePower();
        showDesktop.Text = desktop.Visible ? "显示原桌面" : "显示空庭";
    }

    private void OpenPanel(string target, bool editPinned = false, string project = null)
    {
        shelf.HideShelf();
        dock.Hide();
        if (target == "activity" && !Development.CodexEnabled) return;
        if (privacyMode && (target == "notes" || target == "activity" || target == "clips" || target == "desk"))
        {
            ShowTools("home");
            return;
        }
        mode = target;
        panel.ShowPanel();
        Send(new { type = "show", mode, theme = ThemeAt(Cursor.Position), privacyMode, selectionKey, privacyKey, noteKey,
            codex = Development.CodexEnabled, git = Development.ReviewEnabled, editor = DevLayout.EditorLabel,
            editPinned, project, count = search.Files.Count, loading = indexing });
        if (mode == "search" && DateTime.Now - indexed > TimeSpan.FromMinutes(1)) RefreshIndex();
    }

    private void HidePanel()
    {
        if (mode == null) return;
        mode = null;
        if (pending != null) pending.Cancel();
        StopProjectQuery();
        results = new List<Search.Result>();
        Send(new {type = "hide"});
        panel.HidePanel();
    }

    private void Send(object payload)
    {
        panel.Core.PostWebMessageAsJson(json.Serialize(payload));
    }

    private void DesktopMessage(string text)
    {
        var data = json.Deserialize<Dictionary<string,string>>(text);
        switch(data["type"])
        {
            case "theme": theme = data["key"]; break;
            case "weather": weather = data["label"]; break;
            case "localSong":
                if (prefs.island && !privacyMode && !snipping && !savingPower)
                    island.Flash(ThemeAt(Cursor.Position), "本地音乐", data["name"]);
                break;
            case "music": UpdatePlayer(data["action"]); break;
            case "followPlayer":
                followPlayer = data["enabled"] == "true";
                SyncPlayer();
                break;
            case "focus":
                focusDeadline = Int64.Parse(data["deadline"]);
                pausedSeconds = Int32.Parse(data["paused"]);
                ScheduleReminder();
                refreshDock = DateTime.MinValue;
                break;
            case "search": case "clips": case "notes": OpenPanel(data["type"]); break;
            case "editPinned": OpenPanel("notes", true); break;
            case "exit": Application.ExitThread(); break;
        }
    }

    private void ScheduleReminder()
    {
        focusTimer.Stop();
        if (focusDeadline == 0) return;
        long delay = focusDeadline - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (delay > 0)
        {
            focusTimer.Interval = (int)Math.Min(delay, Int32.MaxValue);
            focusTimer.Start();
            return;
        }
        focusDeadline = 0;
        refreshDock = DateTime.MinValue;
        BroadcastDesktop("{\"type\":\"focusEnded\"}");
        if (privacyMode) return;
        tray.ShowBalloonTip(5000, "空庭 · 专注结束", "休息一下，放松眼睛。", ToolTipIcon.Info);
    }

    private void SyncPlayer()
    {
        if ((followPlayer || prefs.island) && desktop.Visible && !DisplaysAsleep && !privacyMode) UpdatePlayer("read");
        else playerTimer.Stop();
    }

    private void RunCommand(string action, bool onDesktop)
    {
        switch (action)
        {
            case "privacy": SwitchPrivacy(); break;
            case "review":
                Process.Start(Path.Combine(Application.StartupPath, "空庭 Git 审阅.exe"));
                break;
            case "shelf": OpenShelf(); break;
            case "snip": StartSnip(); break;
            case "stick": PinClipboard(); break;
            case "audio": case "wifi": case "mixer": case "controls": case "mic": case "bluetooth": case "brightness":
                OpenDockPopup(action);
                break;
            case "game": case "immersive": case "develop": case "rest": case "normal":
                ApplyScene(action, theme);
                break;
            case "focus":
                desktop.Core.PostWebMessageAsJson("{\"type\":\"toggleFocus\"}");
                break;
            case "mute": system.ToggleMute(); break;
            case "windows": Process.Start("ms-settings:"); break;
            case "display": Process.Start("ms-settings:display"); break;
            case "network": Process.Start("ms-settings:network-status"); break;
            case "taskmgr": Process.Start("taskmgr.exe"); break;
            case "explorer": Process.Start("explorer.exe"); break;
            case "settings": case "clean":
                if (!desktop.Visible) ToggleDesktop();
                if (!onDesktop)
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
                    shell.MinimizeAll();
                }
                DesktopAt(Cursor.Position).Core.PostWebMessageAsJson(json.Serialize(new { type = action, open = !onDesktop }));
                break;
        }
    }

    private async void ApplyScene(string target, string restTheme)
    {
        try
        {
            if (!desktop.Visible) ToggleDesktop();
            scene = target;
            BroadcastDesktop(json.Serialize(new { type = "scene", scene, restTheme }));
            UpdatePower();
            if (target == "develop")
            {
                var issue = await Development.Restore(DevLayoutFile, search.Apps);
                if (issue != null) Report(issue);
            }
            if (target == "rest") UpdatePlayer("open");
            if (target == "game" && !privacyMode) tray.ShowBalloonTip(3000, "空庭 · 游戏模式", "按搜索快捷键，输入「日常模式」即可恢复。", ToolTipIcon.Info);
        }
        catch (Exception) { Report("场景未能全部恢复，请检查应用是否已安装。"); }
    }

    private async void UpdatePlayer(string action)
    {
        playerTimer.Stop();
        var result = await music.Run(action);
        if (IsDisposed) return;
        var message = json.Serialize(result);
        if (action != "read" || lastPlayer != message)
        {
            BroadcastDesktop(message);
            if (prefs.island && !privacyMode) TrackSong(message);
        }
        lastPlayer = action == "read" ? message : null;
        if ((followPlayer || prefs.island) && desktop.Visible && !DisplaysAsleep && !privacyMode) playerTimer.Start();
    }

    private async void RefreshIndex(bool full = false)
    {
        if (indexing) return;
        indexing = true;
        if (mode == "search") Send(new { type = "status", count = search.Files.Count, loading = true });
        try
        {
            var files = Task.Run(() => { search.RefreshGames(); search.Files.Load(full); });
            var projects = Development.ReviewEnabled ? Task.Run(() => ReviewProjects.Refresh(full)) : Task.CompletedTask;
            if (full) await Task.WhenAll(files, projects, search.Apps.Load());
            else await Task.WhenAll(files, projects);
            indexed = DateTime.Now;
            UpdateCatalog();
        }
        catch (Exception) { Report("无法完成索引，请稍后刷新。"); }
        indexing = false;
        if (mode == "search") Send(new { type = "status", count = search.Files.Count, loading = false });
    }

    private async Task Find(string query, int request)
    {
        if (pending != null) pending.Cancel();
        StopProjectQuery();
        pending = new CancellationTokenSource();
        var token = pending.Token;
        var matches = await Task.Run(() => search.Find(query, token), token);
        if (token.IsCancellationRequested || mode != "search") return;
        bool deferred = matches.Count != 0 && matches[0].kind != "web" && matches[0].exactShortcut;
        if (deferred)
        {
            results = new List<Search.Result> { matches[0] };
            SendResults(request, true);
            await Task.Delay(75, token);
            matches = await Task.Run(() => search.WithFiles(matches, query, token), token);
            if (token.IsCancellationRequested || mode != "search") return;
        }
        results = matches;
        SendResults(request, false);
        if (query != "最近截图" && query != "最近下载" && query != "最近文件") return;
        foreach (var item in matches)
        {
            if (!QuickPreview.IsPicture(item.path)) continue;
            var preview = await Task.Run(() => QuickPreview.Read(item, true), token);
            if (token.IsCancellationRequested || mode != "search") return;
            Send(new { type = "thumbnail", request, item.id, preview });
        }
    }

    private void SendResults(int request, bool partial)
    {
        foreach (var result in results)
        {
            if (result.kind == "app")
            {
                result.executable = search.Apps.Executable(result.name);
                if (result.executable != null)
                {
                    var key = Path.GetFileNameWithoutExtension(result.executable).ToLowerInvariant();
                    if (key != "explorer") result.dockPinned = shortcuts.ContainsKey(key);
                }
            }
            if (result.kind == "command" && result.path == "focus")
                result.name = focusDeadline > 0 ? "暂停专注" : pausedSeconds > 0 ? "继续专注" : "开始专注";
        }
        Send(new { type = "results", request, items = results, partial, count = search.Files.Count, loading = indexing });
    }

    private async void PanelMessage(string text)
    {
        try
        {
            var data = json.Deserialize<Dictionary<string,object>>(text);
            string action = (string)data["type"];
            if (action.StartsWith("desk", StringComparison.Ordinal) || action.StartsWith("alias", StringComparison.Ordinal))
            {
                if (!privacyMode && mode != null) await DeskMessage(action, data);
                return;
            }
            switch (action)
            {
                case "close": HidePanel(); break;
                case "editFile":
                    var file = results[(int)data["id"]];
                    if (file.kind == "file" || file.kind == "folder")
                    {
                        if (file.kind == "folder" || DeskProject.IsWorkspace(file.path)) OpenInEditor(FindProject(file.path));
                        else DevLayout.OpenEditor(file.path, false);
                        HidePanel();
                    }
                    break;
                case "utility": await UtilityAction(data); break;
                case "content": await ContentSearch((string)data["text"], (int)data["request"]); break;
                case "clipTools": if (!privacyMode) OpenTextTools(clips.TextForTools((string)data["id"])); break;
                case "workReview": case "workProject": case "workSave": ProjectAction(action,(string)data["id"]); break;
                case "index": RefreshIndex(true); break;
                case "activity":
                    if (mode == null || !Development.CodexEnabled) break;
                    mode = "activity";
                    if (pending != null) pending.Cancel();
                    await RefreshActivity((int)data["request"]);
                    break;
                case "workNotices":
                    SetWorkNotices((bool)data["enabled"]);
                    break;
                case "workThread": case "workFolder":
                    var entry = Array.Find(work, row => row.id == (string)data["id"]);
                    if (entry == null) { Report("会话已变更，请刷新。"); break; }
                    if (action == "workFolder")
                    {
                        if (!Directory.Exists(entry.folder)) { Report("找不到项目目录。"); break; }
                        Process.Start("explorer.exe", "\"" + entry.folder + "\"");
                    }
                    else OpenWorkThread(entry.id);
                    HidePanel();
                    break;
                case "scenes":
                    mode = "scenes";
                    if (pending != null) pending.Cancel();
                    Send(new { type = "scenes", current = scene, resume = LastProjectTitle, notice = File.Exists(DevLayoutFile) ? "已记住开发窗口布局" : "" });
                    break;
                case "saveLayout":
                    int saved = Development.Save(DevLayoutFile);
                    Send(new { type = "scenes", current = scene, notice = saved == 0 ? "请先打开开发应用，再记住布局" : "已记住 " + saved + " 个开发窗口的位置和大小" });
                    break;
                case "scene":
                    HidePanel();
                    ApplyScene((string)data["name"], (string)data["theme"]);
                    break;
                case "notes":
                    mode = "notes";
                    if (pending != null) pending.Cancel();
                    break;
                case "search": mode = "search"; await Find((string)data["query"], (int)data["request"]); break;
                case "preview":
                    var item = results[(int)data["id"]];
                    var preview = await Task.Run(() => QuickPreview.Read(item));
                    if (mode == "search") Send(new { type = "preview", request = data["request"], item.id, preview });
                    break;
                case "pinDock":
                    var target = results[(int)data["id"]];
                    if (target.dockPinned.HasValue && target.name == (string)data["name"])
                    {
                        var key = Path.GetFileNameWithoutExtension(target.executable).ToLowerInvariant();
                        SetDockPin(key, target.dockPinned.Value ? null : target.executable, target.name);
                        await Find((string)data["query"], (int)data["request"]);
                    }
                    break;
                case "pinApp":
                    var app = results[(int)data["id"]];
                    if (app.kind == "app")
                    {
                        search.TogglePin(app.name);
                        await Find((string)data["query"], (int)data["request"]);
                    }
                    break;
                case "open": case "locate": case "path": UseResult(results[(int)data["id"]], action); break;
                case "clips":
                    mode = "clips";
                    if (pending != null) pending.Cancel();
                    clips.Expire();
                    var list = clips.List((string)data["query"], (bool)data["favorites"], (int)data["offset"]);
                    Send(new {type = "history", request = data["request"], data = list});
                    break;
                case "copy": clips.Copy((string)data["id"]); HidePanel(); break;
                case "pinClip":
                    var image = clips.Picture((string)data["id"]);
                    HidePanel();
                    PinImage(image);
                    break;
                case "toggle": clips.Toggle((string)data["id"]); ClipsChanged(); break;
                case "delete": clips.Remove((string)data["id"]); ClipsChanged(); break;
                case "clear": clips.ClearToday(); ClipsChanged(); break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { Report("操作未完成，请检查项目是否仍存在或刷新索引。"); }
    }

    private async Task RefreshActivity(int request)
    {
        string notice = "";
        try { await ReadWork(); }
        catch (FileNotFoundException) { notice = "暂未找到本机 Codex 记录"; }
        catch (Exception) { notice = "暂时无法读取 Codex 状态"; }
        if (mode == "activity" && !IsDisposed)
            Send(new { type = "activity", request, items = notice == "" ? work : null, notice, notices = workNotices });
    }

    private void UseResult(Search.Result item, string action)
    {
        if (item.kind == "web")
        {
            if (action != "open" || item.path.Length == 0) return;
            try
            {
                var start = WebSearch.Launch(item);
                if (start == null) { Report("暂不支持此浏览器，请在「别名」中添加网站搜索"); return; }
                Process.Start(start);
                HidePanel();
            }
            catch (Exception) { Report("无法打开搜索，请检查默认浏览器设置"); }
            return;
        }
        if (item.kind == "game")
        {
            if (action == "open" || action == "locate") OpenGame(item.steamId, action == "locate");
            return;
        }
        if (item.kind == "command")
        {
            if (action != "open") return;
            if (item.path == "desk") { OpenPanel("desk"); return; }
            if (item.path == "resume") { ResumeProject(); return; }
            if (item.path == "aliases") { ShowAliases(); return; }
            if (item.path.StartsWith("tools.")) { ShowTools(item.path.Substring(6)); return; }
            if (item.path == "clips" || item.path == "notes" || item.path == "scenes" || item.path == "activity") OpenPanel(item.path);
            else
            {
                HidePanel();
                RunCommand(item.path, false);
            }
            return;
        }
        if (item.kind == "deskProject" && action == "open") { OpenPanel("desk", false, item.path); return; }
        if (item.kind == "editor" && action == "open") { OpenInEditor(FindProject(item.path)); HidePanel(); return; }
        if (item.kind == "level")
        {
            system.SetVolume(Int32.Parse(item.path));
            HidePanel();
            OpenDockPopup("audio");
            return;
        }
        if ((item.kind == "workspace" || item.kind == "source") && action == "open") { OpenProjectResult(item.kind,item.path); return; }
        if (item.kind == "reminder") { if (privacyMode) ShowTools("home"); else SaveReminder(item.path); return; }
        if (item.kind == "textTool") { if (privacyMode) ShowTools("home"); else ShowTools("text", item.path, true); return; }
        if (item.kind == "calc") Clipboard.SetText(item.name);
        else if (item.kind == "app")
        {
            if (action == "locate") { search.Apps.Locate(item.name); HidePanel(); return; }
            if (action != "open") return;
            search.Apps.Open(item.name);
            search.RecordApp(item.name);
        }
        else if (action == "path") Clipboard.SetText(item.path);
        else if (action == "locate") Process.Start("explorer.exe", "/select,\"" + item.path + "\"");
        else if (item.kind == "project")
        {
            ReviewProjects.Open(item.path);
            RecordOpen(FindProject(item.path), null);
        }
        else if (item.kind == "file" && DeskProject.IsWorkspace(item.path)) OpenInEditor(FindProject(item.path));
        else Process.Start(new ProcessStartInfo(item.path) { UseShellExecute = true });
        HidePanel();
    }

    private void Report(string message)
    {
        if (mode != null) Send(new { type = "error", message });
        else if (!privacyMode) tray.ShowBalloonTip(3000, "空庭", message, ToolTipIcon.Warning);
    }

    private void ClipsChanged()
    {
        if (mode == "clips") Send(new { type = "changed" });
    }

    private void DayChanged()
    {
        midnight.Stop();
        try { if (clips.Expire()) ClipsChanged(); }
        catch (Exception) { Report("剪贴板清理未完成，请检查本地存储。"); }
        midnight.Interval = Math.Max(100, (int)(DateTime.Today.AddDays(1) - DateTime.Now).TotalMilliseconds + 100);
        midnight.Start();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == shellMessage && shellMessage != 0 && shownCallback != null)
            ChatShellEvent(m.WParam.ToInt32(), m.LParam);
        if (m.Msg == taskbarCreated && taskbarCreated != 0) taskbar.ExplorerRestarted();
        if (m.Msg == 0x0312 && !snipping)
        {
            if (windows.ShowingDesktop) windows.RestoreDesktopWindows();
            int key = m.WParam.ToInt32();
            if (key == 4) { StartSnip(); return; }
            if (key == 5) { PinClipboard(); return; }
            if (key == 7) { ReadSelection(); return; }
            if (key == 8) { SwitchPrivacy(); return; }
            if (key == 9)
            {
                if (!arrange.TransferForeground())
                    Report(Screen.AllScreens.Length < 2 ? "请先连接另一块屏幕。" : "请选择可移动的普通应用窗口。");
                return;
            }
            string target = key == 1 ? "search" : key == 2 ? "clips" : key == 3 ? "notes" : "activity";
            if (target == mode) HidePanel(); else OpenPanel(target);
        }
        if (m.Msg == 0x031D && listening && !privacyMode) CaptureClipboard();
        if (m.Msg == 0x0218 && (m.WParam.ToInt32() == 10 || m.WParam.ToInt32() == 18))
        {
            battery = SystemStatus.OnBattery();
            if (dock != null && desktop != null && displays.Count > 0) UpdatePower();
        }
        // 系统从睡眠恢复或校时后，按原来的结束时刻重新计算提醒。
        if (m.Msg == 0x001E || (m.Msg == 0x0218 && m.WParam.ToInt32() == 18)) { ScheduleReminder(); CheckReminders(); }
        if (m.Msg == 0x0016 && m.WParam != IntPtr.Zero) taskbar.Restore(); // WM_ENDSESSION
        if (m.Msg == 0x007E && desktop != null)
            BeginInvoke(new Action(RefreshDisplays));
    }

    private async void CaptureClipboard()
    {
        try { if (await clips.CaptureAsync()) ClipsChanged(); }
        catch (Exception) { Report("本次复制内容未能保存。"); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            taskbar.Restore();
            StopProjectQuery();
            SaveSession();
            windows.RestoreDesktopWindows();
            sessionTimer.Dispose();
            edgeTimer.Dispose();
            StopChatAlerts();
            StopUtilities();
            DisposeDisplays();
            StopWorkNotices();
            workDelay.Dispose();
            ReleaseLowEnergy();
            if (center != null && center.answer != null) center.answer.TrySetResult(false);
            shelf.Dispose();
            pinMenu.Dispose();
            if (dock != null) dock.Dispose();
            system.Dispose();
            midnight.Dispose();
            focusTimer.Dispose();
            playerTimer.Dispose();
            if (listening) RemoveClipboardFormatListener(Handle);
            for (int id = 1; id <= 9; id++) UnregisterHotKey(Handle, id);
            if (overlay != null) overlay.Dispose();
            foreach (var shot in shots.ToArray()) shot.Dispose();
            tray.Dispose();
            if (panel != null) panel.Dispose();
            if (desktop != null) desktop.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32")] static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32")] static extern bool RemoveClipboardFormatListener(IntPtr h);
}
