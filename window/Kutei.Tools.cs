using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using UIAutomationClient;
using Timer = System.Windows.Forms.Timer;

internal sealed partial class Kutei
{
    private sealed class Reminder
    {
        public string id, title;
        public long at;
        public bool shown;
    }
    private sealed class Preferences
    {
        public bool island = true, snap = true, privacy = false;
        public bool idleDesktop;
        public bool? codex, git;
        public List<Reminder> reminders = new List<Reminder>();
        public Dictionary<string, SoundPreset> presets = new Dictionary<string, SoundPreset>();
    }
    private readonly WindowArrange arrange = new WindowArrange();
    private readonly Timer reminderTimer = new Timer();
    private readonly Island island = new Island();
    private Preferences prefs = new Preferences();
    private bool privacyMode { get { return prefs.privacy; } }
    private readonly List<PinnedShot> concealed = new List<PinnedShot>();
    private string ToolsFile { get { return Path.Combine(home, "utilities.dat"); } }

    private void ReadPreferences()
    {
        if (!File.Exists(ToolsFile)) return;
        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(ToolsFile),null,DataProtectionScope.CurrentUser);
            prefs = json.Deserialize<Preferences>(Encoding.UTF8.GetString(bytes));
        }
        catch (Exception) { prefs = new Preferences(); }
    }

    private void WritePreferences()
    {
        var bytes = Encoding.UTF8.GetBytes(json.Serialize(prefs));
        File.WriteAllBytes(ToolsFile, ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
    }

    private void StartUtilities()
    {
        arrange.Enabled = prefs.snap;
        arrange.Start();
        soundTimer.Tick += (s,e) => ObserveSound();
        SyncSoundMonitor();
        reminderTimer.Tick += (s,e) => CheckReminders();
        CheckReminders();
    }

    private void StopUtilities()
    {
        arrange.Dispose();
        soundTimer.Dispose();
        reminderTimer.Dispose();
        island.Dispose();
    }

    private void SwitchPrivacy()
    {
        HideTools();
        prefs.privacy = !prefs.privacy;
        UpdateCatalog();
        island.Hide();
        if (privacyMode)
        {
            shelf.HideShelf();
            chatAlerts.Clear();
            PublishChatAlerts();
            concealed.AddRange(shots.Where(s => s.Visible));
            foreach (var pin in concealed) pin.Hide();
        }
        else
        {
            foreach (var pin in concealed) if (!pin.IsDisposed) pin.Show();
            concealed.Clear();
        }
        SyncWorkNotices();
        SyncSoundMonitor();
        SyncPlayer();
        BroadcastDesktop(json.Serialize(new { type = "privacy", enabled = privacyMode }));
        island.Flash(ThemeAt(Cursor.Position), "空庭", privacyMode ? "隐私模式已开启" : "已恢复桌面");
        try { WritePreferences(); }
        catch (IOException) { Report("隐私设置未能保存"); }
        CheckReminders();
    }

    private void ShowTools(string page, string value = "", bool autoFormat = false)
    {
        OpenPanel("tools");
        Send(new { type = "toolStart", page, value, autoFormat });
    }

    private void OpenTextTools(string text)
    {
        if (!privacyMode) ShowTools("text", text);
    }

    private async void ReadSelection()
    {
        if (privacyMode) return;
        var selected = await Task.Run(() => {
            try
            {
                IUIAutomation ui = new CUIAutomation();
                var el = ui.GetFocusedElement();
                if (el == null || el.CurrentIsPassword != 0) return "";
                var pattern = el.GetCurrentPattern(UIA_PatternIds.UIA_TextPatternId) as IUIAutomationTextPattern;
                if (pattern == null) return "";
                var ranges = pattern.GetSelection();
                var builder = new StringBuilder();
                for (int i=0; i<ranges.Length && builder.Length < 100000; i++)
                {
                    string part = ranges.GetElement(i).GetText(100000-builder.Length);
                    if (i > 0) builder.AppendLine();
                    builder.Append(part);
                }
                return builder.ToString();
            }
            catch (Exception) { return ""; }
        });
        if (!IsDisposed) OpenTextTools(selected);
    }

    private async Task ContentSearch(string text, int request)
    {
        if (pending != null) pending.Cancel();
        pending = new CancellationTokenSource();
        var token = pending.Token;
        var found = await Task.Run(() => search.FindContent(text, token), token);
        if (token.IsCancellationRequested || mode != "search") return;
        results = found;
        Send(new { type = "results", request, items = results, count = search.Files.Count, loading = indexing });
    }

    private void SaveReminder(string value)
    {
        string title;
        var at = Search.ReminderTime(value.Trim(), DateTime.Now, out title);
        if (at == DateTime.MinValue || String.IsNullOrWhiteSpace(title)) { Report("试试「30分钟后提醒我看部署结果」或「明天9点提醒我开会」"); return; }
        prefs.reminders.Add(new Reminder { id = Guid.NewGuid().ToString("N"), title = title, at = at.Ticks });
        WritePreferences();
        CheckReminders();
        if (mode == "tools") ListReminders();
        else
        {
            HidePanel();
            if (!privacyMode) island.Flash(ThemeAt(Cursor.Position), "已设提醒", at.ToString("MM-dd HH:mm") + "  " + title);
        }
    }

    private void ListReminders()
    {
        Send(new { type = "toolData", page = "reminders", data = prefs.reminders.OrderBy(x=>x.at)
            .Select(x=>new { x.id, x.title, time = new DateTime(x.at).ToString("MM-dd HH:mm:ss"), due = x.at <= DateTime.Now.Ticks }).ToArray() });
    }

    private void CheckReminders()
    {
        reminderTimer.Stop();
        var next = prefs.reminders.Where(x=>!x.shown).OrderBy(x=>x.at).FirstOrDefault();
        if (next == null) return;
        double delay = (new DateTime(next.at) - DateTime.Now).TotalMilliseconds;
        if (delay <= 0 && !privacyMode && !snipping && !savingPower)
        {
            next.shown = true;
            island.Flash(ThemeAt(Cursor.Position), "提醒  ·  点击查看", next.title, () => ShowTools("reminders"));
            try { WritePreferences(); }
            catch (IOException) { Report("未能保存提醒状态"); }
            if (mode == "tools") ListReminders();
            delay = 11000;
        }
        reminderTimer.Interval = (int)Math.Min(3600000, delay <= 0 ? 5000 : Math.Max(100, delay));
        reminderTimer.Start();
    }

    private async Task UtilityAction(Dictionary<string,object> data)
    {
        string op = (string)data["op"];
        string value = data.ContainsKey("value") ? (string)data["value"] : "";
        if (op == "page")
        {
            mode = "tools";
            if (pending != null) pending.Cancel();
            await ToolPage(value);
            return;
        }
        if (op == "privacy") { SwitchPrivacy(); return; }
        if (op == "launchGame" || op == "gameFolder")
        {
            OpenGame(UInt32.Parse(value), op == "gameFolder");
            return;
        }
        if (op == "snap" || op == "island")
        {
            if (op == "snap") arrange.Enabled = prefs.snap = !prefs.snap;
            else { prefs.island = !prefs.island; SyncSoundMonitor(); SyncPlayer(); }
            WritePreferences();
            await ToolPage("home");
            return;
        }
        if (op == "editor")
        {
            using (var chooser = new OpenFileDialog { Filter = "应用程序|*.exe", Title = "选择开发编辑器" })
            {
                if (chooser.ShowDialog() == DialogResult.OK) DevLayout.SetEditor(chooser.FileName);
            }
            ShowTools("home");
            return;
        }
        if (op == "autoEditor") { DevLayout.SetEditor(null); await ToolPage("home"); return; }
        if (op == "window")
        {
            if (arrange.Apply(windows.Resolve((string)data["id"]),value)) HidePanel();
            else Report("当前窗口不支持此操作");
            return;
        }
        if (op == "saveSound" || op == "forgetSound") { SoundAction(op,data); await ToolPage("sound"); return; }
        if (op == "website")
        {
            int port = (int)data["port"];
            var target = LocalMonitor.Listeners().FirstOrDefault(r => r.pid == (int)data["pid"] && r.port == port && r.host == value);
            if (target == null || target.host == null) { Report("服务已停止或地址已变化"); return; }
            Process.Start(((bool)data["tls"] ? "https://" : "http://") + target.host + ":" + port);
            HidePanel();
            return;
        }
        if (privacyMode) return;
        switch (op)
        {
            case "copyText": Clipboard.SetText(value); HidePanel(); break;
            case "remind": SaveReminder(value); break;
            case "done": case "later":
                var reminder = prefs.reminders.First(x=>x.id == value);
                if (op == "done") prefs.reminders.Remove(reminder);
                else { reminder.shown = false; reminder.at = DateTime.Now.AddMinutes(10).Ticks; }
                WritePreferences();
                CheckReminders();
                ListReminders();
                break;
            case "url":
                Uri url;
                if (!Uri.TryCreate(value,UriKind.Absolute,out url) || (url.Scheme != "https" && url.Scheme != "http")) return;
                Process.Start(url.AbsoluteUri);
                HidePanel();
                break;
            case "locate":
                if (!File.Exists(value) && !Directory.Exists(value)) { Report("找不到这个路径"); break; }
                Process.Start("explorer.exe","/select,\"" + value + "\"");
                HidePanel();
                break;
            case "source":
                var source = ReviewProjects.SourceLocation(value, Development.ReviewEnabled);
                if (source == null) { Report("未找到文件位置，请提供完整路径和行号"); break; }
                OpenProjectResult("source",source.path);
                break;
        }
    }

    private void OpenGame(uint id, bool folder)
    {
        var game = search.Games.FirstOrDefault(g => g.Id == id);
        if (game == null || !Directory.Exists(game.Path)) { Report("游戏目录已变化，请刷新游戏中心"); return; }
        if (folder) Process.Start("explorer.exe", "\"" + game.Path + "\"");
        else SteamGames.Launch(id);
        HidePanel();
    }

    private async Task ToolPage(string page)
    {
        object payload = null;
        switch (page)
        {
            case "home": payload = new { prefs.island, prefs.snap, privacyMode, editor = DevLayout.EditorLabel,
                custom = DevLayout.EditorPath.Length > 0, reminders = prefs.reminders.Count }; break;
            case "services": payload = await Task.Run(() => LocalMonitor.Services()); break;
            case "games":
                payload = await Task.Run(() => {
                    search.RefreshGames();
                    return search.Games.Select(g => new {
                        id = g.Id, name = g.Name, original = g.OriginalName,
                        drive = Path.GetPathRoot(g.Path).TrimEnd('\\'), cover = SteamGames.Cover(g.Header)
                    }).ToArray();
                });
                break;
            case "health":
                system.Read();
                var monitor = Task.Run(() => HardwareSensors.Read());
                var sample = await Task.Run(() => LocalMonitor.Health());
                var sensors = await monitor;
                if (IsDisposed) return;
                payload = new { info = system.Read(), sample, sensors };
                break;
            case "sound": payload = SoundPage(); break;
            case "windows":
                var items = windows.Read().Select(o => {
                    dynamic row = o;
                    var handle = windows.Resolve((string)row.id);
                    var title = new StringBuilder(256);
                    GetWindowText(handle,title,title.Capacity);
                    var next = WindowArrange.NextScreen(handle);
                    string destination = next == null ? null : next.Primary ? "主屏" : Screen.AllScreens.Length == 2 ?
                        "副屏" : "屏幕 " + (Array.IndexOf(Screen.AllScreens, next) + 1);
                    return new { id = (string)row.id, name = (string)row.name, title = privacyMode ? "" : title.ToString(), destination,
                        icon = (string)row.icon, top = arrange.IsTop(handle) };
                }).ToArray();
                payload = new { items, transferKey = Screen.AllScreens.Length > 1 ? transferKey : null };
                break;
            case "reminders": if (!privacyMode) ListReminders(); return;
        }
        if (mode == "tools" && !IsDisposed) Send(new { type = "toolData", page, data = payload });
    }

    [DllImport("user32",CharSet=CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder title, int size);
}
