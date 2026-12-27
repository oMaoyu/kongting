using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

internal sealed partial class Search
{
    internal sealed class Result
    {
        public int id;
        public bool pinned;
        public bool? dockPinned;
        internal string executable, template;
        public string name, path, kind, alias;
        internal uint steamId;
        internal int score;
        // 只有完整的应用名、别名和命令能用输入法的确认键直接启动。
        public bool exactShortcut { get { return score == AliasScore || (kind == "app" || kind == "command") && score >= 1500; } }
    }

    internal readonly FileCatalog Files = new FileCatalog();
    internal readonly AppCatalog Apps = new AppCatalog();
    internal volatile SteamGames.Game[] Games = new SteamGames.Game[0];
    internal void RefreshGames() { Games = SteamGames.Read(); }
    internal readonly DevLayout Development = new DevLayout();
    private readonly AppUsage usage = new AppUsage();
    private static readonly string[][] Commands = {
        new[] { "desk", "项目工作台", "项目", "工作台", "projects", "workbench" },
        new[] { "resume", "恢复上次现场", "继续上次", "恢复现场", "上次项目", "resume" },
        new[] { "aliases", "搜索别名", "别名", "管理别名", "alias" },
        new[] { "tools.home", "工具箱", "工具", "灵动岛", "编辑器", "tools" },
        new[] { "tools.text", "文本工具", "划词", "翻译", "JSON", "颜色", "取色转换", "代码格式化" },
        new[] { "tools.services", "本地服务", "端口", "localhost", "服务", "port" },
        new[] { "tools.health", "健康中心", "耗电", "进程", "磁盘", "内存", "CPU", "GPU", "显卡", "硬件监控", "温度", "风扇", "显存" },
        new[] { "tools.windows", "窗口管理", "窗口置顶", "分屏", "吸附", "置顶", "移屏", "跨屏", "切屏", "换屏" },
        new[] { "tools.games", "游戏中心", "Steam 游戏中心", "游戏库", "Steam 库" },
        new[] { "tools.reminders", "快速提醒", "提醒", "闹钟", "reminder" },
        new[] { "tools.sound", "智能音频", "音量预设", "声音预设" },
        new[] { "privacy", "切换隐私模式", "隐私", "隐私模式", "会议模式" },
        new[] { "review", "Git 审阅", "空庭 Git 审阅", "git", "git ui", "审阅", "代码审查", "代码审核", "代码审阅", "仓库", "分支", "提交记录", "diff" },
        new[] { "notes", "备忘录", "便签", "待办", "笔记", "memo", "note", "todo", "bwl" },
        new[] { "clips", "剪贴板", "粘贴板", "复制历史", "clipboard", "jtb" },
        new[] { "snip", "区域截图", "截图", "截屏", "取色", "截图贴图", "screenshot" },
        new[] { "stick", "剪贴板贴图", "贴图", "图片置顶", "置顶贴图" },
        new[] { "activity", "Codex 工作状态", "Codex 状态", "Codex 工作状态中心", "工作状态", "工作状态中心", "工作中心", "待确认", "运行中" },
        new[] { "focus", "番茄钟", "专注", "计时器", "pomodoro", "timer", "fqz" },
        new[] { "clean", "纯壁纸", "壁纸", "隐藏组件", "wallpaper", "cbz" },
        new[] { "settings", "空庭桌面设置", "空庭设置", "桌面设置", "设置", "kutei", "ktsz" },
        new[] { "mute", "切换静音", "静音", "取消静音", "unmute", "jy" },
        new[] { "audio", "音量与输出设备", "音量", "扬声器", "耳机", "volume", "声音", "yl" },
        new[] { "mixer", "应用音量", "混音", "混音器", "音量合成器", "应用音量调节" },
        new[] { "controls", "控制中心", "快捷控制", "设备控制", "电池", "kzzx" },
        new[] { "bluetooth", "蓝牙设备", "蓝牙", "耳机电量", "蓝牙耳机", "蓝牙连接", "bt", "ly" },
        new[] { "brightness", "屏幕亮度", "亮度", "调亮度", "ld" },
        new[] { "mic", "麦克风", "话筒", "麦克风音量", "麦克风静音", "输入设备", "microphone", "mkf" },
        new[] { "wifi", "Wi-Fi 列表", "网络", "无线网络", "wifi", "wi-fi", "无线" },
        new[] { "shelf", "文件抽屉", "抽屉", "暂存", "文件暂存", "收纳", "shelf" },
        new[] { "scenes", "工作场景", "场景", "保存工作场景", "窗口布局", "workspace" },
        new[] { "develop", "开发模式", "开发", "恢复工作场景" },
        new[] { "immersive", "沉浸模式", "沉浸" },
        new[] { "game", "游戏模式", "手动节能" },
        new[] { "normal", "日常模式", "退出游戏模式", "退出沉浸模式", "恢复桌面" },
        new[] { "rest", "休闲模式", "休闲", "摸鱼模式" },
        new[] { "windows", "Windows 设置", "系统设置", "windows settings", "system settings" },
        new[] { "taskmgr", "任务管理器", "task manager", "taskmanager", "rwglq" },
        new[] { "network", "系统网络设置", "网络设置", "wlsz" },
        new[] { "display", "显示设置", "屏幕设置", "分辨率", "screen", "xssz" },
        new[] { "explorer", "文件资源管理器", "资源管理器", "file explorer", "zyglq" }
    };
    private readonly string[] places = {
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
    };

    public void LoadUsage(string filePath) { usage.Load(filePath); }
    public void TogglePin(string name) { usage.TogglePin(name); }
    public void RecordApp(string name) { usage.Record(name); }

    public List<Result> Find(string query, CancellationToken cancel)
    {
        var best = new List<Result>();
        string input = query.Trim();
        var shortcuts = Shortcuts;
        var web = WebSearch.MatchShortcut(input, shortcuts);
        if (web != null)
        {
            web.score = AliasScore;
            best.Add(web);
            return best;
        }
        var shortcut = shortcuts.FirstOrDefault(a => a.key.Equals(input, StringComparison.OrdinalIgnoreCase));
        if (shortcut != null)
            Add(best, AliasScore, shortcut.name, shortcut.path, shortcut.kind);
        Result special = SpecialQuery(input);
        if (special != null && shortcut == null) return new List<Result> { special };
        var match = new Match(input);
        var counts = usage.Counts;
        var pins = usage.Pins;
        var names = Apps.Names;
        if (match.Empty)
        {
            var frequent = names.Where(counts.ContainsKey).OrderByDescending(n => counts[n]).Take(5).ToArray();
            foreach (string name in names)
                Add(best, pins.Contains(name) ? 12000 : frequent.Contains(name) ? 200 + counts[name] : 1, name, "", "app");
            foreach (string path in places)
                if (Directory.Exists(path)) Add(best, 200, Path.GetFileName(path), Path.GetDirectoryName(path), "folder");
        }
        else if (input == "游戏" || input.Replace(" ", "").Equals("Steam游戏", StringComparison.OrdinalIgnoreCase))
        {
            AddCommands(best, input);
            foreach (var game in Games)
                best.Add(new Result { name = game.Name, path = game.Path, kind = "game", steamId = game.Id });
        }
        else if (input == "最近截图" || input == "最近下载" || input == "最近文件" || input == "今天修改的文件" || input == "今天修改")
        {
            var paths = input.StartsWith("今天") ? Files.ChangedToday(cancel)
                : FileShelf.ReadRecent(input == "最近截图" ? "screenshots" : input == "最近下载" ? "downloads" : null);
            foreach (var path in paths)
                Add(best, 100 - best.Count, Path.GetFileName(path), Path.GetDirectoryName(path), "file");
        }
        else
        {
            string result = Calculator.Evaluate(input);
            if (result != null) Add(best, 2000, result, input, "calc");
            AddCommands(best, input);
            AddGames(best, input, match);
            foreach (var project in ReviewProjects.Find(input, cancel, Development.ReviewEnabled))
            {
                if (project.kind == "source")
                    return new List<Result> { new Result { name = project.name, kind = project.kind, path = project.path } };
                if (shortcut == null || !shortcut.Is(project.kind, project.name, project.path))
                    Add(best, project.score, project.name, project.path, project.kind);
            }
            AddProjects(best, input, shortcut);
            var volume = System.Text.RegularExpressions.Regex.Match(input, @"^(?:音量|volume)\s*(\d{1,3})\s*%?$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            int percent;
            if (volume.Success && Int32.TryParse(volume.Groups[1].Value, out percent) && percent <= 100)
                Add(best, 2000, "将音量设为 " + percent + "%", percent.ToString(), "level");
            foreach (string name in names)
            {
                if (shortcut != null && shortcut.Is("app", name, "")) continue;
                int score = match.Score(name, "", true);
                int uses;
                // 常用加分只影响模糊匹配，低于同名文件、应用别名和精确匹配。
                if (score > 0 && score < 1450 && counts.TryGetValue(name, out uses))
                    score += Math.Min(90, uses * 15);
                Add(best, score, name, "", "app");
            }
            if ((best.Count == 0 || !best[0].exactShortcut) &&
                !DirectPath(best, input.Trim('"').Replace('/', '\\'), cancel))
                AddFiles(best, match, cancel);
        }
        Identify(best, pins, shortcuts);
        return best;
    }

    public List<Result> WithFiles(List<Result> initial, string query, CancellationToken cancel)
    {
        var best = new List<Result>(initial);
        AddFiles(best, new Match(query), cancel);
        Identify(best, usage.Pins, Shortcuts);
        return best;
    }

    private static void Identify(List<Result> best, ICollection<string> pins, Shortcut[] shortcuts)
    {
        for (int i = 0; i < best.Count; i++)
        {
            var item = best[i];
            item.id = i;
            if (item.kind == "app") item.pinned = pins.Contains(item.name);
            var link = Array.Find(shortcuts, a => a.Is(item.kind, item.name, item.path));
            item.alias = link == null ? null : link.key;
        }
    }

    private void AddGames(List<Result> best, string input, Match match)
    {
        if (input.Length < 2) return;
        var scoped = System.Text.RegularExpressions.Regex.Match(input, @"^(?:steam\s*游戏|steam|游戏)\s+(.+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (scoped.Success) match = new Match(scoped.Groups[1].Value);
        foreach (var game in Games)
        {
            int score = Math.Max(match.Score(game.Name, "", true), match.Score(game.OriginalName, "", true));
            if (score == 0)
                score = match.Score(game.Name.Replace("：", "").Replace("™", ""), "", true);
            if (score > 0) Add(best, score + 50, game.Name, game.Path, "game", game.Id);
        }
    }

    private void AddFiles(List<Result> best, Match match, CancellationToken cancel)
    {
        foreach (var entry in Files.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            int score = match.Score(entry.Name, entry.Folder, false, entry.Initials, entry.Letters);
            if (score == 0) continue;
            if (best.Count > 0 && best[0].score == AliasScore && (best[0].kind == "file" || best[0].kind == "folder")
                && entry.Name == best[0].name && Path.Combine(entry.Folder, entry.Name) == best[0].path) continue;
            Add(best, score, entry.Name, entry.Folder, entry.IsDirectory ? "folder" : "file");
        }
    }

    private void AddCommands(List<Result> best, string input)
    {
        input = input.Replace(" ", "").Replace("　", "");
        if (input.Length == 0) return;
        foreach (var command in Commands)
        {
            if (command[0] == "activity" && !Development.CodexEnabled) continue;
            if (command[0] == "review" && !Development.ReviewEnabled) continue;
            int score = 0;
            foreach (string label in command)
            {
                string key = label.Replace(" ", "");
                if (key.Equals(input, StringComparison.OrdinalIgnoreCase)) { score = 1530; break; }
                if ((input.Length > 1 || input[0] >= 128) && key.StartsWith(input, StringComparison.OrdinalIgnoreCase))
                    score = 1050;
            }
            if (score > 0) Add(best, score, command[1], command[0], "command");
        }
    }

    // 直接浏览路径也能找到尚未建索引的新文件和被默认略过的目录。
    private static bool DirectPath(List<Result> best, string input, CancellationToken cancel)
    {
        if (input.Length < 3 || input.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || input.IndexOf(':', 2) >= 0 || !Char.IsLetter(input[0]) || input[1] != ':' || input[2] != '\\') return false;
        var drive = new DriveInfo(input.Substring(0, 1));
        if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) return false;
        string folder = Path.GetDirectoryName(input);
        string term = Path.GetFileName(input);
        if (term.Length == 0) folder = input;
        if (!Directory.Exists(folder)) return false;
        var match = new Match(term);
        if (match.Empty) Add(best, 1600, folder, "", "folder");
        foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            cancel.ThrowIfCancellationRequested();
            int score = match.Empty ? 1 : match.Score(item.Name, "", false);
            Add(best, score, item.Name, folder, item is DirectoryInfo ? "folder" : "file");
        }
        return true;
    }

    private static void Add(List<Result> best, int score, string name, string folder, string kind, uint steamId = 0)
    {
        const int Limit = 40;
        if (score <= 0) return;
        int i = best.Count;
        while (i > 0 && (score > best[i-1].score || score == best[i-1].score && name.Length < best[i-1].name.Length)) i--;
        if (i >= Limit) return;
        best.Insert(i, new Result { score = score, name = name, kind = kind, steamId = steamId,
            path = score != AliasScore && (kind == "file" || kind == "folder") ? Path.Combine(folder, name) : folder });
        if (best.Count > Limit) best.RemoveAt(Limit);
    }
}
