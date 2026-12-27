using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class DevLayout
{
    internal bool CodexEnabled = true, ReviewEnabled = true;
    private const string Ide = "VS Code", Assistant = "Codex", Review = "空庭 Git 审阅";
    private static readonly string[] Programs = { Review, Assistant, Ide };
    private bool Enabled(string app)
    {
        return app == Ide || (app == Assistant ? CodexEnabled : ReviewEnabled);
    }
    private const int Normal = 1, Minimized = 2, Maximized = 3;
    private static readonly string EditorFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kutei", "editor.txt");
    public static string EditorPath { get { return File.Exists(EditorFile) ? File.ReadAllText(EditorFile).Trim() : ""; } }
    public static string EditorLabel
    {
        get
        {
            string name = Path.GetFileNameWithoutExtension(EditorPath);
            return name == "" || name.Equals("Code", StringComparison.OrdinalIgnoreCase) ? Ide : name;
        }
    }

    public static void SetEditor(string path)
    {
        if (!String.IsNullOrEmpty(path) && (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || !Path.IsPathRooted(path) || !File.Exists(path)))
            throw new ArgumentException("请选择有效的编辑器程序。");
        File.WriteAllText(EditorFile, path ?? "");
    }

    private static string Editor()
    {
        string selected = EditorPath;
        if (selected.Length > 0) return selected;
        var programs = new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        };
        var installed = programs.Select(p => Path.Combine(p, "Microsoft VS Code", "Code.exe"))
            .FirstOrDefault(File.Exists);
        if (installed != null) return installed;
        foreach (var key in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        using (var app = key.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\Code.exe"))
        {
            string exe = app == null ? null : (app.GetValue("") as string);
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    public static void OpenEditor(string target, bool location)
    {
        string exe = Editor();
        if (!File.Exists(exe)) throw new FileNotFoundException("找不到编辑器，请在空庭中指定 VS Code。");
        string name = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
        string argument = target, prefix = "";
        if (location)
        {
            if (name == "code" || name == "code - insiders" || name == "cursor" || name == "windsurf" || name == "vscodium")
                prefix = "--goto ";
            else
            {
                int end = target.LastIndexOf(':'), start = target.LastIndexOf(':', end - 1);
                if (name == "notepad++")
                    prefix = "-n" + target.Substring(start + 1, end - start - 1) + " -c" + target.Substring(end + 1) + " ";
                argument = target.Substring(0, start);
            }
        }
        // Windows 命令行中末尾的反斜杠会转义闭引号。
        if (argument.EndsWith("\\")) argument += "\\";
        Process.Start(new ProcessStartInfo(exe, prefix + "\"" + argument + "\"") { UseShellExecute = false });
    }

    public int Save(string path, string project = null, bool automatic = false)
    {
        var layout = new Dictionary<string, SavedWindow>();
        foreach (var entry in FrontWindows(project))
        {
            var p = new Placement { length = Marshal.SizeOf(typeof(Placement)) };
            if (!GetWindowPlacement(entry.Value, ref p)) continue;
            layout[entry.Key] = new SavedWindow {
                left = p.normal.left, top = p.normal.top, right = p.normal.right, bottom = p.normal.bottom,
                maximized = p.show == Maximized || (p.show == Minimized && (p.flags & 2) != 0)
            };
        }
        if (automatic && !layout.ContainsKey(Ide)) return 0;
        if (layout.Count > 0)
        {
            string text = new JavaScriptSerializer().Serialize(layout);
            if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text);
        }
        return layout.Count;
    }

    public async Task<string> Restore(string path, AppCatalog apps, string project = null, string thread = null, string repository = null, bool savedOnly = false)
    {
        Dictionary<string, SavedWindow> layout;
        try
        {
            layout = File.Exists(path)
                ? new JavaScriptSerializer().Deserialize<Dictionary<string, SavedWindow>>(File.ReadAllText(path))
                : new Dictionary<string, SavedWindow>();
            if (layout == null || layout.Values.Any(v => v == null || v.left >= v.right || v.top >= v.bottom))
                return "布局无效，请重新记住布局";
        }
        catch (Exception) { return "无法读取开发布局，请重新记住布局"; }

        var pending = new List<string>();
        var failed = new List<string>();
        var windows = FrontWindows(project);
        foreach (string app in Programs)
        {
            if (!Enabled(app)) continue;
            if (savedOnly && app != Ide && !layout.ContainsKey(app)) { windows.Remove(app); continue; }
            if (project != null && app == Review && repository == null) { windows.Remove(Review); continue; }
            // 同名目录可能属于不同仓库，必须把完整路径交给编辑器判断是否已打开。
            bool switchProject = project != null && (app != Assistant || thread != null);
            if (!switchProject && windows.ContainsKey(app)) continue;
            try
            {
                if (!Launch(app, apps, project, thread, repository)) failed.Add(app);
                else if (!windows.ContainsKey(app)) pending.Add(app);
            }
            catch (Exception) { failed.Add(app); }
        }
        RestoreWindows(windows, layout, failed);
        // IDE 启动时可能先显示启动画面。只等待这次启动的程序，已在使用的窗口不再重复移动。
        for (int i = 0; i < 30 && pending.Count > 0; i++)
        {
            await Task.Delay(600);
            var opened = FrontWindows(project).Where(w => pending.Remove(w.Key)).ToDictionary(w => w.Key, w => w.Value);
            RestoreWindows(opened, layout, failed);
        }
        if (failed.Count > 0 || pending.Count > 0)
            return "未能恢复 " + String.Join("、", failed.Concat(pending)) + "，可稍后重试";
        return null;
    }

    private static bool Launch(string app, AppCatalog apps, string project, string thread, string repository)
    {
        if (app == Review)
        {
            if (repository != null) ReviewProjects.Open(repository);
            else Process.Start(Path.Combine(Application.StartupPath, Review + ".exe"));
            return true;
        }
        if (app == Ide)
        {
            if (project != null) OpenEditor(project, false);
            else
            {
                string target = Editor();
                if (target != null) { Process.Start(target); return true; }
                string code = apps.Names.FirstOrDefault(n => n.Equals("Visual Studio Code", StringComparison.OrdinalIgnoreCase));
                if (code == null) return false;
                apps.Open(code);
            }
            return true;
        }
        if (thread != null)
        {
            Process.Start("codex://threads/" + Guid.Parse(thread).ToString("D"));
            return true;
        }
        string name = apps.Names.FirstOrDefault(n => n.Equals(Assistant, StringComparison.OrdinalIgnoreCase))
                ?? apps.Names.FirstOrDefault(n => n.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase));
        if (name == null) return false;
        apps.Open(name);
        return true;
    }

    internal static bool MatchesTitle(string title, string project)
    {
        string label = DeskProject.Title(project);
        foreach (string part in title.Split(new[] { " - ", " • ", " — " }, StringSplitOptions.None))
        {
            if (String.Equals(part, label, StringComparison.OrdinalIgnoreCase)) return true;
            if (DeskProject.IsWorkspace(project) && part.StartsWith(label + " (", StringComparison.OrdinalIgnoreCase)
                && part.EndsWith(")")) return true;
        }
        return false;
    }

    internal DeskProject ActiveEditor(DeskProject[] known, IntPtr window)
    {
        if (window == IntPtr.Zero && !FrontWindows(null).TryGetValue(Ide, out window)) return null;
        int pid;
        GetWindowThreadProcessId(window, out pid);
        if (!String.Equals(Path.GetFileNameWithoutExtension(DockWindows.ImagePath(pid)), "Code",
            StringComparison.OrdinalIgnoreCase)) return null;
        var title = new StringBuilder(512);
        GetWindowText(window, title, title.Capacity);
        var found = known.Where(p => MatchesTitle(title.ToString(), p.path)).Take(2).ToArray();
        return found.Length == 1 ? found[0] : null;
    }

    private Dictionary<string, IntPtr> FrontWindows(string project)
    {
        string selected = EditorPath;
        string editor = selected.Length == 0 ? "code" : Path.GetFileNameWithoutExtension(selected).ToLowerInvariant();
        var result = new Dictionary<string, IntPtr>();
        EnumWindows((window, unused) => {
            // 依照系统窗口叠放顺序选取每个程序最前面的主窗口，跳过缺少最小化按钮的启动页和对话框。
            if ((GetWindowLong(window, -16) & 0x20000) == 0 || !DockWindows.IsAppWindow(window)) return true;
            int pid;
            GetWindowThreadProcessId(window, out pid);
            var path = DockWindows.ImagePath(pid);
            if (path == null) return true;
            string key;
            string process = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (process == editor)
            {
                if (project != null && editor == "code")
                {
                    var title = new StringBuilder(512);
                    GetWindowText(window, title, title.Capacity);
                    if (!MatchesTitle(title.ToString(), project)) return true;
                }
                key = Ide;
            }
            else switch (process)
            {
                case "chatgpt": case "codex": key = Assistant; break;
                case "空庭 git 审阅": key = Review; break;
                default: return true;
            }
            if (Enabled(key) && !result.ContainsKey(key)) result.Add(key, window);
            return result.Count < Programs.Length;
        }, IntPtr.Zero);
        return result;
    }

    private static void RestoreWindows(Dictionary<string, IntPtr> windows,
        Dictionary<string, SavedWindow> layout, List<string> failed)
    {
        foreach (var app in Programs)
        {
            IntPtr window;
            if (!windows.TryGetValue(app, out window)) continue;
            SavedWindow saved;
            if (layout.TryGetValue(app, out saved))
            {
                var area = Rectangle.FromLTRB(saved.left, saved.top, saved.right, saved.bottom);
                if (!Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, area).Width >= 80 &&
                    area.Top >= s.WorkingArea.Top - 32 && area.Top < s.WorkingArea.Bottom - 32))
                {
                    var work = Screen.FromHandle(window).WorkingArea;
                    area = new Rectangle(work.Left, work.Top, Math.Min(area.Width, work.Width), Math.Min(area.Height, work.Height));
                }
                // Get/SetWindowPlacement 都使用工作区坐标，直接配对可避开任务栏造成的偏移。
                var p = new Placement {
                    length = Marshal.SizeOf(typeof(Placement)), flags = 4, show = saved.maximized ? Maximized : Normal,
                    min = new Point(-1,-1), max = new Point(-1,-1),
                    normal = new Rect { left = area.Left, top = area.Top, right = area.Right, bottom = area.Bottom }
                };
                if (!SetWindowPlacement(window, ref p)) failed.Add(app);
            }
            else if (IsIconic(window)) ShowWindowAsync(window, 9);
            SetForegroundWindow(window);
        }
    }

    private sealed class SavedWindow
    {
        public int left, top, right, bottom;
        public bool maximized;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int length, flags, show;
        public Point min, max;
        public Rect normal;
    }

    private delegate bool VisitWindow(IntPtr window, IntPtr data);
    [DllImport("user32")] private static extern bool EnumWindows(VisitWindow callback, IntPtr data);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder title, int length);
    [DllImport("user32")] private static extern bool GetWindowPlacement(IntPtr window, ref Placement placement);
    [DllImport("user32")] private static extern bool SetWindowPlacement(IntPtr window, ref Placement placement);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr window);
}
