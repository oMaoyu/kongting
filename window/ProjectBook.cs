using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class DeskProject
{
    public string name, path, folder, repo, alias;
    public long opened;
    public bool workspace;

    public static bool IsWorkspace(string path)
    {
        return path.EndsWith(".code-workspace", StringComparison.OrdinalIgnoreCase);
    }

    public static string Title(string path)
    {
        return IsWorkspace(path) ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path.TrimEnd('\\'));
    }

    internal static DeskProject Describe(string path, string label, bool git)
    {
        bool workspace = IsWorkspace(path);
        string folder = workspace ? WorkspaceFolder(path) : path;
        return new DeskProject { name = String.IsNullOrEmpty(label) ? Title(path) : label,
            path = path, folder = folder, workspace = workspace,
            repo = git && folder != null ? ReviewProjects.Repository(folder) : null };
    }

    // 多根工作区只关联所有根共享的目录。解析不了的工作区仍可交给 VS Code 打开。
    private static string WorkspaceFolder(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 1048576) return null;
            var config = new JavaScriptSerializer().Deserialize<Workspace>(File.ReadAllText(path, Encoding.UTF8));
            if (config == null || config.folders == null) return null;
            string root = null;
            foreach (var item in config.folders)
            {
                if (String.IsNullOrWhiteSpace(item.path)) return null;
                string directory = Path.GetFullPath(Path.Combine(file.DirectoryName, item.path)).TrimEnd('\\');
                if (root == null) root = directory;
                while (root != null && root.Length > 3 && !ReviewProjects.InFolder(directory, root))
                    root = Path.GetDirectoryName(root);
                if (root == null || root.Length <= 3) return null;
            }
            return root;
        }
        catch (Exception) { return null; }
    }

    private sealed class Workspace { public Root[] folders { get; set; } }
    private sealed class Root { public string path { get; set; } }
}

internal sealed class ProjectBook
{
    internal sealed class Visit
    {
        public string path, name, thread;
        public long opened;
    }

    public Search.Shortcut[] shortcuts = new Search.Shortcut[0];
    public List<Visit> recent = new List<Visit>();
    public bool remember = true;

    public static ProjectBook Read(string file)
    {
        if (!File.Exists(file)) return new ProjectBook();
        byte[] data = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
        return new JavaScriptSerializer().Deserialize<ProjectBook>(Encoding.UTF8.GetString(data));
    }

    public void Write(string file)
    {
        byte[] data = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
        string next = file + ".new";
        File.WriteAllBytes(next, ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
        if (File.Exists(file)) File.Replace(next, file, null);
        else File.Move(next, file);
    }

    public void Remember(DeskProject project, string thread)
    {
        var item = recent.Find(v => String.Equals(v.path, project.path, StringComparison.OrdinalIgnoreCase));
        if (item == null) item = new Visit { path = project.path, name = project.name };
        else recent.Remove(item);
        item.opened = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (thread != null) item.thread = thread;
        recent.Insert(0, item);
        if (recent.Count > 16) recent.RemoveAt(recent.Count - 1);
    }

    public DeskProject[] Catalog(string home, bool git)
    {
        var result = new Dictionary<string, DeskProject>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in recent)
        {
            var p = DeskProject.Describe(v.path, v.name, git);
            p.opened = v.opened;
            result[p.path] = p;
        }
        foreach (var a in shortcuts.Where(s => s.kind == "editor" || s.kind == "workspace" || s.kind == "deskProject"))
        {
            DeskProject p;
            if (!result.TryGetValue(a.path, out p)) result[a.path] = p = DeskProject.Describe(a.path, a.name, git);
            if (a.kind == "editor") { p.alias = a.key; p.name = a.name; }
        }
        string folder = Path.Combine(home, "Workspaces");
        if (Directory.Exists(folder))
            foreach (var path in Directory.EnumerateFiles(folder, "*.code-workspace"))
                if (!result.ContainsKey(path)) result[path] = DeskProject.Describe(path, null, git);
        if (git)
            foreach (var repo in ReviewProjects.All)
                if (!result.ContainsKey(repo)) result[repo] = DeskProject.Describe(repo, null, true);
        return result.Values.OrderByDescending(p => p.opened).ThenByDescending(p => p.workspace)
            .ThenByDescending(p => p.alias != null).ThenBy(p => p.path, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
