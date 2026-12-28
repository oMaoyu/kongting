using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private readonly Timer sessionTimer = new Timer { Interval = 15000 };
    private ProjectBook book;
    private string BookFile { get { return Path.Combine(home, "workbench.dat"); } }
    private string LastProjectTitle
    {
        get { return book != null && !privacyMode && book.remember && book.recent.Count > 0 ? book.recent[0].name : null; }
    }

    private void LoadProjectBook()
    {
        try { book = ProjectBook.Read(BookFile); }
        catch (Exception) { Report("工作台记录无法读取，已暂停记录现场。"); return; }
        UpdateCatalog();
        sessionTimer.Tick += (s,e) => SaveSession();
        sessionTimer.Start();
    }

    private void UpdateCatalog()
    {
        search.Shortcuts = book == null || privacyMode ? new Search.Shortcut[0] : book.shortcuts.Where(link => !link.disabled &&
            (Development.ReviewEnabled || link.kind != "project" && !(link.kind == "command" && link.path == "review"))
            && (Development.CodexEnabled || link.kind != "command" || link.path != "activity")).ToArray();
        search.Projects = book == null || privacyMode ? new DeskProject[0] : book.Catalog(home, Development.ReviewEnabled);
    }

    private DeskProject FindProject(string path)
    {
        return Array.Find(search.Projects, p => String.Equals(p.path, path, StringComparison.OrdinalIgnoreCase))
            ?? DeskProject.Describe(path, null, Development.ReviewEnabled);
    }

    private void RecordOpen(DeskProject project, string thread)
    {
        if (book == null || privacyMode || !book.remember) return;
        book.Remember(project, thread);
        book.Write(BookFile);
        UpdateCatalog();
    }

    private void OpenInEditor(DeskProject project)
    {
        if (!Directory.Exists(project.path) && !File.Exists(project.path)) throw new DirectoryNotFoundException();
        DevLayout.OpenEditor(project.path, false);
        RecordOpen(project, null);
    }

    private string SessionLayout(string path)
    {
        return Path.ChangeExtension(ProjectLayout(path), ".session.json");
    }

    // 自动记录与用户手动保存的布局分开，避免临时拖动覆盖开发模式。
    private void SaveSession()
    {
        if (book == null || !book.remember || privacyMode || savingPower || snipping || windows.ShowingDesktop) return;
        try
        {
            var project = Development.ActiveEditor(search.Projects, book.recent.Count == 0 ? IntPtr.Zero : taskbar.Foreground);
            if (project == null && book.recent.Count > 0)
                project = Array.Find(search.Projects, p => p.path == book.recent[0].path);
            if (project == null || Development.Save(SessionLayout(project.path), project.path, true) == 0) return;
            if (book.recent.Count == 0 || book.recent[0].path != project.path) RecordOpen(project, null);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async void ResumeProject()
    {
        if (LastProjectTitle == null)
        {
            Report(privacyMode ? "隐私模式下不恢复项目" : "还没有可恢复的项目，请先在工作台打开一个项目");
            return;
        }
        try
        {
            var visit = book.recent[0];
            var project = FindProject(visit.path);
            if (!File.Exists(project.path) && !Directory.Exists(project.path)) { Report("上次的项目已移动或暂时不可用"); return; }
            HidePanel();
            string file = SessionLayout(project.path);
            if (!File.Exists(file)) file = ProjectLayout(project.path);
            string thread = null;
            if (Development.CodexEnabled && File.Exists(file))
            {
                try { await ReadWork(); }
                catch (Exception) { }
                var entry = ProjectThreads(project).OrderByDescending(w => w.id == visit.thread)
                    .ThenByDescending(w => w.updated).FirstOrDefault();
                if (entry != null) thread = entry.id;
            }
            string notice = await Development.Restore(file, search.Apps, project.path, thread, project.repo, true);
            if (notice != null) Report(notice);
            else RecordOpen(project, thread);
        }
        catch (Exception) { Report("现场恢复未完成，请检查项目目录或开发编辑器"); }
    }
}
