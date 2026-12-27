using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class Kutei
{
    private CancellationTokenSource projectQuery;
    private DeskProject selectedProject;
    private int selectedTicket;
    private Search.Result aliasTarget;

    private void StopProjectQuery()
    {
        if (projectQuery != null) projectQuery.Cancel();
        projectQuery = null;
        selectedProject = null;
    }

    private void ShowAliases()
    {
        if (privacyMode || book == null) { Report("当前无法访问搜索别名"); return; }
        Send(new { type = "aliasList", items = book.shortcuts, presets = WebPreset.All });
    }

    private void ShortcutMessage(string action, Dictionary<string,object> data)
    {
        if (action == "aliasList") { ShowAliases(); return; }
        if (action == "aliasPreset")
        {
            var preset = Array.Find(WebPreset.All, p => p.key == (string)data["preset"]);
            string key = ((string)data["key"]).Trim();
            var before = book.shortcuts;
            try
            {
                if (key.Length == 0) throw new ArgumentException("请输入别名");
                var target = new Search.Result { name = preset.name, kind = "web", path = preset.url };
                book.shortcuts = search.ChangeShortcut(before, target, key, !(bool)data["enabled"]);
                book.Write(BookFile);
            }
            catch (Exception e)
            {
                book.shortcuts = before;
                Send(new { type = "aliasPresetError", preset = preset.key, message = e is ArgumentException ? e.Message : "保存失败，请检查本地目录" });
                return;
            }
            UpdateCatalog();
            Send(new { type = "aliasPresetSaved", preset = preset.key, items = book.shortcuts });
            return;
        }
        if (action == "aliasSave")
        {
            if (aliasTarget == null) return;
            var before = book.shortcuts;
            try
            {
                string key = (string)data["key"];
                var target = aliasTarget;
                var links = before;
                if (target.kind == "web" && key.Length != 0)
                {
                    links = before.Where(a => !a.Is("web", "", target.path)).ToArray();
                    target = WebSearch.Site((string)data["template"]);
                    if (links.Any(a => !a.disabled && a.Is("web", "", target.path)))
                        throw new ArgumentException("此网站搜索已绑定，请直接修改原别名");
                }
                book.shortcuts = search.ChangeShortcut(links, target, key);
                book.Write(BookFile);
            }
            catch (Exception e)
            {
                book.shortcuts = before;
                Send(new { type = "aliasError", message = e is ArgumentException ? e.Message : "保存失败，请检查本地目录" });
                return;
            }
            aliasTarget = null;
            UpdateCatalog();
            Send(new { type = "aliasChanged" });
            return;
        }
        if (action == "aliasSite") aliasTarget = new Search.Result { kind = "web", name = "添加网站搜索", path = "" };
        else if (action == "aliasExisting")
        {
            var link = Array.Find(book.shortcuts, a => !a.disabled && a.key == (string)data["key"]);
            if (link == null) return;
            aliasTarget = new Search.Result { name = link.name, path = link.path, kind = link.kind };
        }
        else if (action == "aliasProject")
        {
            var p = Array.Find(search.Projects, a => a.path == (string)data["path"]);
            if (p == null) return;
            aliasTarget = new Search.Result { name = p.name, path = p.path, kind = "editor" };
        }
        else if (action == "aliasResult" && mode == "search") aliasTarget = results[(int)data["id"]];
        else return;
        var current = Array.Find(book.shortcuts, a => a.Is(aliasTarget.kind, aliasTarget.name, aliasTarget.path));
        Send(new { type = "aliasForm", name = aliasTarget.name, template = aliasTarget.kind == "web" ? aliasTarget.path : null, key = current == null ? "" : current.key });
    }

    private async Task DeskMessage(string action, Dictionary<string,object> data)
    {
        if (book == null) { Report("工作台记录不可用"); return; }
        if (action.StartsWith("alias", StringComparison.Ordinal)) { ShortcutMessage(action, data); return; }
        if (action == "deskResume") { ResumeProject(); return; }
        if (action == "deskList")
        {
            mode = "desk";
            if (pending != null) pending.Cancel();
            StopProjectQuery();
            if (Development.ReviewEnabled) await Task.Run(() => ReviewProjects.Refresh());
            if (mode != "desk" || privacyMode) return;
            UpdateCatalog();
            Send(new { type = "deskList", items = search.Projects, resume = LastProjectTitle, book.remember });
            return;
        }
        if (mode == "desk" && action == "deskRemember")
        {
            book.remember = (bool)data["enabled"];
            book.Write(BookFile);
            if (book.remember) SaveSession();
            Send(new { type = "deskRemember", book.remember, resume = LastProjectTitle });
            return;
        }
        if (mode != "desk" && mode != "search") return;
        var project = Array.Find(search.Projects, p => p.path == (string)data["path"]);
        if (project == null) return;
        if (action == "deskInfo") { await ProjectInfo(project, (int)data["request"]); return; }
        switch (action)
        {
            case "deskCode": OpenInEditor(project); break;
            case "deskFolder": Process.Start("explorer.exe", "\"" + (project.folder ?? Path.GetDirectoryName(project.path)) + "\""); break;
            case "deskDev": OpenProjectResult("workspace", project.path); return;
            case "deskReview":
                if (project.repo == null || !Development.ReviewEnabled) return;
                ReviewProjects.Open(project.repo);
                RecordOpen(project, null);
                break;
            case "deskSave":
                int count = Development.Save(ProjectLayout(project.path), project.path);
                if (count > 0)
                {
                    Development.Save(SessionLayout(project.path), project.path);
                    RecordOpen(project, null);
                }
                Send(new { type = "deskSaved", count, resume = LastProjectTitle });
                return;
            default: return;
        }
        HidePanel();
    }

    private IEnumerable<CodexActivity.Entry> ProjectThreads(DeskProject project)
    {
        if (!Development.CodexEnabled || project.folder == null || privacyMode) return Enumerable.Empty<CodexActivity.Entry>();
        return work.Where(w => ReviewProjects.InFolder(w.folder, project.folder));
    }

    internal static object LocalSummary(DeskProject project, CancellationToken token)
    {
        if (project.repo == null) return null;
        var git = new GitProcess(project.repo, token);
        var filter = new WorkspaceFilter(new Dictionary<string,object>(), WorkspaceFilter.ReadMaterials(RepoCatalog.Profile));
        bool ignored = false;
        if (project.folder != null && project.folder.Length > project.repo.Length)
        {
            string relative = project.folder.Substring(project.repo.Length).TrimStart('\\').Replace('\\','/');
            // check-ignore 接收文件名，不能使用 Git 审阅默认的 literal pathspec。
            ignored = git.Optional("--no-literal-pathspecs", "check-ignore", "--", relative + "/").Length > 0;
        }
        return new { status = GitReader.Summary(git, filter), ignored };
    }

    private async Task ProjectInfo(DeskProject project, int request)
    {
        StopProjectQuery();
        projectQuery = new CancellationTokenSource();
        var token = projectQuery.Token;
        var status = Task.Run(() => LocalSummary(project, token), token);
        bool available = true;
        if (Development.CodexEnabled)
        {
            try { await ReadWork(); }
            catch (Exception) { available = false; }
        }
        if (!token.IsCancellationRequested && !privacyMode && !IsDisposed)
        {
            selectedProject = project;
            selectedTicket = request;
            SendProjectWork(available);
        }
        object git = null;
        try { git = await status; }
        catch (OperationCanceledException) { return; }
        catch (Exception) { }
        if (!token.IsCancellationRequested && !privacyMode && !IsDisposed)
            Send(new { type = "deskGit", request, project.path, git });
    }

    private void SendProjectWork(bool available)
    {
        if (selectedProject == null || privacyMode || mode != "desk" && mode != "search") return;
        var threads = available ? ProjectThreads(selectedProject).ToArray() : new CodexActivity.Entry[0];
        Send(new { type = "deskWork", request = selectedTicket, selectedProject.path, available,
            waiting = threads.Count(w => w.state == "waiting"), running = threads.Count(w => w.state == "running"),
            threads = threads.OrderBy(w => w.state == "waiting" ? 0 : w.state == "running" ? 1 : 2)
                .ThenByDescending(w => w.updated).Take(4).Select(w => new { w.id, w.name, w.state, w.updated }).ToArray() });
    }
}
