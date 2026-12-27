using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("空庭 Git 审阅")]
[assembly: AssemblyProduct("空庭")]
[assembly: AssemblyVersion("1.1.0.0")]

internal sealed class ReviewWindow : Form
{
    const string Origin = "https://review.kutei.local/";
    readonly WebView2 view = new WebView2();
    readonly string foldersFile;
    readonly string profile;
    readonly Dictionary<string, CancellationTokenSource> jobs = new Dictionary<string, CancellationTokenSource>();
    string[] repos = new string[0];
    string[] materialFolders;
    string requestedProject;
    bool listed;
    FileSystemWatcher changes;
    HashSet<string> watched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string project = args.Length == 2 && args[0] == "--project" ? args[1] : null;
        // 普通项目沿用路径消息，时间范围跟随同一次窗口跳转，避免写入仓库或共享临时文件。
        if (args.Length == 5 && args[0] == "--project" && args[2] == "--during")
            project = args[1] + "\n" + args[3] + "\n" + args[4];
        bool first;
        using (var mutex = new Mutex(true, @"Local\Kutei.GitReview", out first))
        {
            if (!first)
            {
                foreach (var p in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
                {
                    IntPtr handle = p.MainWindowHandle;
                    if (handle == IntPtr.Zero) continue;
                    if (IsIconic(handle)) ShowWindowAsync(handle, 9);
                    if (project != null) SendProject(handle, project);
                    SetForegroundWindow(handle);
                    break;
                }
                return;
            }
            Application.Run(new ReviewWindow(RepoCatalog.Profile, project));
        }
    }

    internal ReviewWindow(string userData, string project = null)
    {
        requestedProject = project;
        profile = userData;
        foldersFile = RepoCatalog.FoldersFile(profile);
        Text = "空庭 Git 审阅";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(16, 20, 25);
        var area = Screen.PrimaryScreen.WorkingArea;
        using (var graphics = CreateGraphics())
        {
            double scale = graphics.DpiX / 96;
            MinimumSize = new Size((int)(770 * scale), (int)(490 * scale));
            Size = new Size(Math.Min((int)(1510 * scale), (int)(area.Width * .96)),
                Math.Min((int)(975 * scale), (int)(area.Height * .93)));
        }
        // CreateGraphics 为获取当前 DPI 已创建了默认尺寸的窗口，按最终尺寸重新居中。
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        view.Dock = DockStyle.Fill;
        view.DefaultBackgroundColor = BackColor;
        view.AllowExternalDrop = true;
        Controls.Add(view);
    }

    const int CopyData = 0x4a;
    static readonly IntPtr ProjectKey = new IntPtr(0x4B475250);
    [StructLayout(LayoutKind.Sequential)]
    struct ProjectMessage { public IntPtr key; public int size; public IntPtr text; }

    static void SendProject(IntPtr window, string project)
    {
        var message = new ProjectMessage {
            key = ProjectKey, size = project.Length * 2, text = Marshal.StringToHGlobalUni(project)
        };
        try { SendMessage(window, CopyData, IntPtr.Zero, ref message); }
        finally { Marshal.FreeHGlobal(message.text); }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == CopyData)
        {
            var data = (ProjectMessage)Marshal.PtrToStructure(m.LParam, typeof(ProjectMessage));
            if (data.key == ProjectKey && data.size > 0)
            {
                string path = Marshal.PtrToStringUni(data.text, data.size / 2);
                if (listed)
                    view.CoreWebView2.PostWebMessageAsJson(new JavaScriptSerializer().Serialize(new { openProject = path }));
                else requestedProject = path;
                m.Result = new IntPtr(1);
                return;
            }
        }
        base.WndProc(ref m);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, profile);
            if (IsDisposed) return;
            await view.EnsureCoreWebView2Async(env);
            var core = view.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping("review.kutei.local",
                Path.Combine(Application.StartupPath, "review"), CoreWebView2HostResourceAccessKind.Deny);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.NavigationStarting += (s, args) => args.Cancel = args.Uri != Origin + "index.html";
            core.NewWindowRequested += (s, args) => args.Handled = true;
            core.WebMessageReceived += (s, args) => {
                if (args.Source == Origin + "index.html") Receive(args);
            };
            core.Navigate(Origin + "index.html");
        }
        catch (Exception error)
        {
            if (!IsDisposed) MessageBox.Show(this, error.Message, "无法打开 Git 审阅");
            Close();
        }
    }

    async void Receive(CoreWebView2WebMessageReceivedEventArgs message)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        var request = json.Deserialize<Dictionary<string, object>>(message.WebMessageAsJson);
        string action = (string)request["action"];
        if (action == "watch")
        {
            string repo = (string)request["repo"];
            if (repos.Contains(repo) || repo == "") WatchReadFiles(repo, ((System.Collections.IEnumerable)request["paths"]).Cast<string>().ToArray());
            return;
        }
        int id = (int)request["id"];
        CancellationTokenSource previous;
        if (jobs.TryGetValue(action, out previous)) previous.Cancel();
        using (var job = new CancellationTokenSource())
        {
            jobs[action] = job;
            try
            {
                object data;
                if (action == "scan") data = await Scan(request, message, job.Token);
                else
                {
                    string dir = (string)request["repo"];
                    if (!repos.Contains(dir)) throw new InvalidOperationException("请刷新仓库列表。");
                    if (action == "folder")
                    {
                        Process.Start("explorer.exe", "\"" + dir + "\"");
                        data = true;
                    }
                    else
                    {
                        data = await Task.Run(() => new GitReader(dir, Path.Combine(profile, "GitCache"), materialFolders).Run(request, job.Token));
                    }
                }
                var payload = await Task.Run(() => json.Serialize(new { id, data }), job.Token);
                if (!IsDisposed && !job.IsCancellationRequested) view.CoreWebView2.PostWebMessageAsJson(payload);
            }
            catch (Exception error)
            {
                if (!IsDisposed && !job.IsCancellationRequested)
                    view.CoreWebView2.PostWebMessageAsJson(json.Serialize(new { id, error = error.Message }));
            }
            finally
            {
                CancellationTokenSource active;
                if (jobs.TryGetValue(action, out active) && active == job) jobs.Remove(action);
            }
        }
    }

    async Task<object> Scan(Dictionary<string, object> request, CoreWebView2WebMessageReceivedEventArgs message, CancellationToken cancel)
    {
        var roots = RepoCatalog.ReadRoots(foldersFile).ToList();
        string[] added = new string[0];
        if (request.ContainsKey("remove"))
            roots.Remove((string)request["remove"]);
        if (request.ContainsKey("drop"))
        {
            added = message.AdditionalObjects.OfType<CoreWebView2File>().Select(file => file.Path)
                .Where(Directory.Exists).ToArray();
            if (added.Length == 0) throw new InvalidOperationException("请拖入文件夹，或点左上角的 + 选择目录。");
        }
        if (request.ContainsKey("pick"))
        {
            await Task.Yield();
            using (var dialog = new FolderBrowserDialog { Description = "添加顶级目录", ShowNewFolderButton = false })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return new { cancelled = true };
                added = new[] { dialog.SelectedPath };
            }
        }
        var paths = roots.Concat(added).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        materialFolders = WorkspaceFilter.ReadMaterials(profile);
        var found = await Task.Run(() => RepoCatalog.Scan(paths, cancel));
        cancel.ThrowIfCancellationRequested();
        if (added.Length > 0 || request.ContainsKey("remove"))
            File.WriteAllLines(foldersFile, paths);
        // 已在某个分组内的仓库也可作为独立的顶级入口。
        var parents = paths.OrderByDescending(path => path.Length).ToArray();
        repos = found;
        listed = true;
        string openProject = requestedProject;
        requestedProject = null;
        return new {
            roots = paths, added, openProject, gitInstalled = RepoCatalog.GitInstalled,
            missing = paths.Where(path => !Directory.Exists(path)).ToArray(),
            repos = found.Select(path => new {
                path, name = Path.GetFileName(path),
                root = parents.First(r => String.Equals(path, r, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            }).ToArray()
        };
    }

    // 只为正在看的工作区启用变更通知，不轮询仓库，也不对未审阅的文件做摘要。
    private void WatchReadFiles(string repo, string[] paths)
    {
        if (changes != null && (changes.Path != repo || paths.Length == 0))
        {
            changes.Dispose();
            changes = null;
        }
        if (paths.Length == 0 || !Directory.Exists(repo)) return;
        watched = new HashSet<string>(paths.Select(p => p.Replace('/', '\\')), StringComparer.OrdinalIgnoreCase);
        watched.Add(@".git\index");
        watched.Add(@".git\HEAD");
        if (changes != null) return;
        changes = new FileSystemWatcher(repo) { IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
        FileSystemEventHandler changed = (s, e) => {
            if (!watched.Contains(e.Name) && !(e is RenamedEventArgs && watched.Contains(((RenamedEventArgs)e).OldName))) return;
            BeginInvoke((Action)(() => {
                if (s == changes) view.CoreWebView2.PostWebMessageAsJson("{\"workspaceChanged\":true}");
            }));
        };
        changes.Changed += changed;
        changes.Created += changed;
        changes.Deleted += changed;
        changes.Renamed += (s, e) => changed(s, e);
        changes.EnableRaisingEvents = true;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (changes != null) changes.Dispose();
        foreach (var job in jobs.Values) job.Cancel();
        base.OnFormClosed(e);
    }

    [DllImport("user32")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr sender, ref ProjectMessage data);
}
