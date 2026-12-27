using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private ToolStripMenuItem DeveloperMenu(ToolStripItem workItem, ToolStripItem reviewItem)
    {
        Development.CodexEnabled = prefs.codex ?? (Directory.Exists(activity.Sessions)
            || search.Apps.Names.Contains("Codex", StringComparer.OrdinalIgnoreCase));
        Development.ReviewEnabled = prefs.git ?? RepoCatalog.GitInstalled;
        var menu = new ToolStripMenuItem("开发者功能");
        var codex = new ToolStripMenuItem("Codex 工作状态") { Checked = Development.CodexEnabled, CheckOnClick = true };
        var git = new ToolStripMenuItem("Git 审阅") { Checked = Development.ReviewEnabled, CheckOnClick = true };
        menu.DropDownItems.Add(codex);
        menu.DropDownItems.Add(git);
        workDelay.Tick += RefreshWork;
        ConfigureCodex(workItem);
        reviewItem.Available = git.Checked;
        codex.Click += (s,e) => {
            prefs.codex = Development.CodexEnabled = codex.Checked;
            ConfigureCodex(workItem);
            SaveDeveloperPreferences();
        };
        git.Click += (s,e) => {
            prefs.git = Development.ReviewEnabled = git.Checked;
            reviewItem.Available = git.Checked;
            if (!git.Checked && workToast != null && workToast.Tag == null) workToast.Close();
            SaveDeveloperPreferences();
        };
        return menu;
    }

    private void ConfigureCodex(ToolStripItem item)
    {
        string workKey = null;
        item.Available = Development.CodexEnabled;
        if (Development.CodexEnabled)
        {
            workKey = ToolShortcut(6, Keys.K);
            item.Text = "Codex 工作状态    " + workKey;
            StartWorkNotices();
        }
        else
        {
            UnregisterHotKey(Handle, 6);
            StopWorkNotices();
        }
        dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "codex", workKey }));
    }

    private void SaveDeveloperPreferences()
    {
        HidePanel();
        UpdateCatalog();
        if (Development.ReviewEnabled) RefreshIndex();
        try { WritePreferences(); }
        catch (Exception) { Report("开发者设置未能保存，本次运行仍生效。"); }
    }

    private string ProjectLayout(string folder)
    {
        using (var sha = SHA256.Create())
        {
            byte[] key = sha.ComputeHash(Encoding.UTF8.GetBytes(folder.TrimEnd('\\').ToUpperInvariant()));
            return Path.Combine(home, "development-" + BitConverter.ToString(key, 0, 12).Replace("-", "") + ".json");
        }
    }

    private static async Task<string> ProjectRepository(string folder)
    {
        var repo = ReviewProjects.Repository(folder);
        if (repo != null) return repo;
        await Task.Run(() => ReviewProjects.Refresh());
        return ReviewProjects.Repository(folder);
    }

    private void ProjectAction(string action, string id)
    {
        var entry = Array.Find(work, e => e.id == id);
        if (entry == null) { Report("会话已变更，请刷新。"); return; }
        if (action == "workReview") { ReviewWork(entry); return; }
        if (action == "workProject") { OpenProjectResult("workspace", entry.folder, entry.id); return; }
        string project = DevelopmentTarget(entry.folder);
        int count = Development.Save(ProjectLayout(project), project);
        if (count > 0) RecordOpen(FindProject(project), entry.id);
        Report(count == 0 ? "请先打开项目窗口" : "已记住该项目的 " + count + " 个窗口");
    }

    private string DevelopmentTarget(string path)
    {
        var item = search.Projects.Where(p => p.workspace && p.folder != null && ReviewProjects.InFolder(path, p.folder))
            .OrderByDescending(p => p.folder.Length).FirstOrDefault();
        return item == null ? path : item.path;
    }

    private async void OpenProjectResult(string kind, string path, string thread = null)
    {
        try
        {
            if (kind == "source")
            {
                DevLayout.OpenEditor(path, true);
                HidePanel();
                return;
            }
            if (thread != null) path = DevelopmentTarget(path);
            var project = FindProject(path);
            if (!(project.workspace ? File.Exists(path) : Directory.Exists(path))) { Report("找不到项目目录或工作区。"); return; }
            HidePanel();
            string repo = Development.ReviewEnabled && project.folder != null ? await ProjectRepository(project.folder) : null;
            if (Development.CodexEnabled && thread == null && !privacyMode)
            {
                try { await ReadWork(); }
                catch (Exception) { }
                var latest = ProjectThreads(project)
                    .OrderByDescending(w => w.updated).FirstOrDefault();
                if (latest != null) thread = latest.id;
            }
            string layout = ProjectLayout(path);
            string issue = await Development.Restore(File.Exists(layout) ? layout : DevLayoutFile,
                search.Apps, path, thread, repo);
            RecordOpen(project, thread);
            if (issue != null) Report(issue);
            else if (Development.ReviewEnabled && repo == null) Report("该目录不在 Git 审阅列表中，可拖入仓库后再试。");
        }
        catch (Exception) { Report("无法打开开发项目，请检查编辑器和目录。"); }
    }

    private async void ReviewWork(CodexActivity.Entry entry, bool duringTurn = true)
    {
        try
        {
            string repo = await ProjectRepository(entry.folder);
            if (repo == null) { Report("未找到对应仓库，请先将项目拖入 Git 审阅。"); return; }
            if (duringTurn) ReviewProjects.Open(repo, entry.started, entry.completed);
            else ReviewProjects.Open(repo);
            if (mode == "activity") HidePanel();
        }
        catch (Exception) { Report("无法打开 Git 审阅。"); }
    }
}
