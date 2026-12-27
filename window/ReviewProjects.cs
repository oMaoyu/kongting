using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

internal static class ReviewProjects
{
    internal sealed class Project
    {
        public string name, path, kind;
        public int score;
    }

    static readonly string foldersFile = RepoCatalog.FoldersFile(RepoCatalog.Profile);
    static readonly object indexLock = new object();
    static volatile string[] projects;
    public static string[] All { get { return projects ?? new string[0]; } }
    static DateTime indexed, foldersChanged;

    public static void Refresh(bool force = false)
    {
        lock (indexLock)
        {
            var stamp = File.GetLastWriteTimeUtc(foldersFile);
            if (!force && projects != null && stamp == foldersChanged && DateTime.UtcNow - indexed < TimeSpan.FromMinutes(5)) return;
            var roots = RepoCatalog.ReadRoots(foldersFile);
            projects = RepoCatalog.Scan(roots, CancellationToken.None);
            foldersChanged = stamp;
            indexed = DateTime.UtcNow;
        }
    }

    public static IEnumerable<Project> Find(string input, CancellationToken cancel, bool reviewEnabled = true)
    {
        var location = SourceLocation(input, reviewEnabled);
        if (location != null) { yield return location; yield break; }
        if (!reviewEnabled) yield break;
        var parts = input.Split(new[] { ' ', '\t', '　' }, 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) yield break;
        bool develop = parts[0] == "开发" || parts[0].Equals("dev", StringComparison.OrdinalIgnoreCase);
        if (!develop && !(parts[0].Equals("git", StringComparison.OrdinalIgnoreCase) ||
            parts[0] == "审阅" || parts[0] == "仓库")) yield break;
        string term = parts.Length == 2 ? parts[1].Trim() : "";
        if (term.Equals("ui", StringComparison.OrdinalIgnoreCase)) yield break;

        // 单独输入 git 仍可立即启动审阅，首次建立项目索引时也不等待。
        if ((term.Length > 0 || develop) && (projects == null || File.GetLastWriteTimeUtc(foldersFile) != foldersChanged))
            Refresh();
        var match = new Match(term);
        string translated = term.Replace("客户端", "client").Replace("服务端", "server").Replace("服务器", "server");
        var alias = translated == term ? null : new Match(translated);
        foreach (string path in projects ?? new string[0])
        {
            cancel.ThrowIfCancellationRequested();
            string name = Path.GetFileName(path);
            int score = match.Score(name, path, false);
            if (alias != null) score = Math.Max(score, alias.Score(name, path, false));
            if (term.Length > 0 && score == 0) continue;
            yield return new Project { path = path, name = name, score = term.Length == 0 ? 1480 : 1600 + score,
                kind = develop ? "workspace" : "project" };
        }
    }

    // 只截取本地文件名与行列，日志中的命令、参数和后续报错不会传给编辑器。
    private const string Coordinates = @"(?:[""']?,? line |[:(])(?<line>\d+)(?:[:,]\s*(?<col>\d+))?";
    private static readonly Regex SourceLine = new Regex(
        @"(?<file>[a-zA-Z]:[\\/][^""<>|?*:\r\n]+?\.[\w-]+)" + Coordinates);
    private static readonly Regex RelativeLine = new Regex(
        @"(?:^|[\s(""'`])(?:\.[\\/])?(?<file>(?:[\w.-]+[\\/])*[\w.-]+\.[\w-]+)" + Coordinates);

    internal static Project SourceLocation(string input, bool reviewEnabled = true)
    {
        if (input.IndexOf('.') < 0 || input.IndexOfAny(new[] { ':', '(', ',' }) < 0) return null;
        var m = SourceLine.Match(input);
        bool relative = !m.Success;
        if (relative)
        {
            if (!reviewEnabled) return null;
            m = RelativeLine.Match(input);
            if (!m.Success) return null;
        }
        string file = m.Groups["file"].Value.Replace('/', '\\');
        if (relative)
        {
            if (file.Split('\\').Contains("..")) return null;
            var matches = (projects ?? new string[0]).Select(p => Path.Combine(p, file))
                .Where(File.Exists).Take(2).ToArray();
            if (matches.Length != 1) return null;
            file = matches[0];
        }
        else if (!File.Exists(file)) return null;
        int line, col;
        if (!Int32.TryParse(m.Groups["line"].Value, out line) || line < 1) return null;
        if (!Int32.TryParse(m.Groups["col"].Value, out col) || col < 1) col = 1;
        return new Project { kind = "source", path = file + ":" + line + ":" + col,
            name = Path.GetFileName(file) + " · 第 " + line + " 行，第 " + col + " 列", score = 2500 };
    }

    internal enum Scope { None, Workspace, Commits }

    internal static Scope ForTurn(string repo, string folder, long since, long until)
    {
        var git = new GitProcess(repo, CancellationToken.None);
        bool timed = since > 0 && until >= since;
        if (timed && git.Optional("rev-parse", "--verify", "--quiet", "HEAD").Length > 0)
        {
            var relative = folder.Substring(repo.Length).TrimStart('\\').Replace('\\', '/');
            var changed = git.Read("log", "--since=@" + since, "--until=@" + until, "--format=", "--name-only",
                "--diff-merges=first-parent", "--", relative.Length == 0 ? "." : relative);
            if (changed.Trim().Length > 0) return Scope.Commits;
        }
        var filter = new WorkspaceFilter(new Dictionary<string,object>(), WorkspaceFilter.ReadMaterials(RepoCatalog.Profile));
        string branch;
        foreach (string path in GitReader.WorkspacePaths(git, filter, out branch))
        {
            string file = Path.Combine(repo, path.Replace('/', '\\'));
            if (!InFolder(file, folder)) continue;
            if (!timed) return Scope.Workspace;
            // 删除后文件不再有时间戳，使用所在目录的变更时间。
            var modified = File.GetLastWriteTimeUtc(File.Exists(file) ? file : Path.GetDirectoryName(file));
            long stamp = new DateTimeOffset(modified).ToUnixTimeSeconds();
            if (stamp >= since && stamp <= until) return Scope.Workspace;
        }
        return Scope.None;
    }

    internal static string Repository(string folder)
    {
        return (projects ?? new string[0]).Where(p => InFolder(folder, p))
            .OrderByDescending(p => p.Length).FirstOrDefault();
    }

    internal static bool InFolder(string path, string root)
    {
        return String.Equals(path, root, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    public static void Open(string path, long since = 0, long until = 0)
    {
        string range = since > 0 && until >= since ? " --during " + since + " " + until : "";
        Process.Start(Path.Combine(Application.StartupPath, "空庭 Git 审阅.exe"), "--project \"" + path + "\"" + range);
    }
}
