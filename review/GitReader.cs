using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

internal sealed class GitReader
{
    internal sealed class Change
    {
        public string path, oldPath = "", group, status;
        public string version = "", content = "";
        public int? added, removed;
        public bool hidden;
    }

    readonly string root;
    readonly string cacheHome;
    readonly string[] materialFolders;
    internal const string RefFormat = "--format=%(refname)%00%(objectname)%00%(symref)%00%(upstream)";

    public GitReader(string root) : this(root, null) { }

    public GitReader(string root, string cacheHome, string[] materialFolders = null)
    {
        this.root = root;
        this.cacheHome = cacheHome;
        this.materialFolders = materialFolders ?? new string[0];
    }

    public object Run(Dictionary<string, object> request, CancellationToken cancel)
    {
        var git = new GitProcess(root, cancel);
        try
        {
            string action = Text(request, "action");
            if (action == "summary") return Summary(git, new WorkspaceFilter(request, materialFolders));
            RemoteCache cache = null;
            bool work = (action == "files" || action == "patch") && Text(request, "scope") == "work";
            if (cacheHome != null && !work && (action == "sync" || Directory.Exists(cacheHome)))
                cache = new RemoteCache(root, cacheHome, git, cancel);
            if (action == "sync")
                return cache == null ? new { total = 0, updated = 0, failed = 0, error = "" } : cache.Sync();
            if (cache != null) cache.Attach();
            switch (action)
            {
                case "refs": return Refs(git, cache);
                case "history": return History(git, request);
                case "files": return Changes(git, request, false);
                case "patch": return Changes(git, request, true);
                default: throw new ArgumentException("未知的 Git 查看操作。");
            }
        }
        catch (Win32Exception) { throw new InvalidOperationException("无法启动 Git，请检查 Git 安装和仓库路径。"); }
        catch (IOException) { throw new InvalidOperationException("无法读取 Git 数据。"); }
    }

    internal static object Summary(GitProcess git, WorkspaceFilter filter)
    {
        string branch;
        var paths = WorkspacePaths(git, filter, out branch);
        return new { branch, changes = paths.Count };
    }

    internal static HashSet<string> WorkspacePaths(GitProcess git, WorkspaceFilter filter, out string branch)
    {
        var records = git.Read("status", "--porcelain=v1", "-z", "-b", "--untracked-files=all").Split('\0');
        branch = records[0].Substring(3).Split(new[] { "..." }, StringSplitOptions.None)[0];
        if (branch.StartsWith("HEAD (", StringComparison.Ordinal)) branch = "";
        else if (branch.Contains(" ")) branch = branch.Substring(branch.LastIndexOf(' ') + 1);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        bool unstaged = false;
        for (int i = 1; i < records.Length - 1; i++)
        {
            string record = records[i];
            string xy = record.Substring(0, 2);
            string path = record.Substring(3);
            if (xy == "??")
            {
                if (!filter.Hidden(path, true)) paths.Add(path);
                continue;
            }
            if (xy[0] != ' ') paths.Add(path);
            if (xy[1] != ' ') unstaged = true;
            if (xy.Contains("R") || xy.Contains("C")) i++;
        }
        // status 可能把仅换行符不同的文件标为修改，按实际 diff 计数。
        if (unstaged)
        {
            var args = Diff("unstaged", "", "");
            args.AddRange(new[] { "--name-only", "-z", "--" });
            foreach (string path in git.Read(args.ToArray()).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                if (!filter.Hidden(path, false)) paths.Add(path);
        }
        return paths;
    }

    static object Refs(GitProcess git, RemoteCache cache)
    {
        string current = git.Optional("symbolic-ref", "--quiet", "HEAD").Trim();
        if (current.StartsWith("refs/heads/", StringComparison.Ordinal)) current = current.Substring(11);
        string head = git.Optional("rev-parse", "--verify", "--quiet", "HEAD").Trim();
        string data = git.Read("for-each-ref", "--sort=-committerdate", RefFormat,
            "refs/heads/", "refs/remotes/");
        var records = data.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (cache != null) cache.Overlay(records);
        var branches = new List<object>();
        var names = new List<string>();
        var tips = new Dictionary<string, string>(StringComparer.Ordinal);
        string origin = "", upstream = "";
        foreach (string line in records)
        {
            string[] fields = line.Split('\0');
            bool remote = fields[0].StartsWith("refs/remotes/", StringComparison.Ordinal);
            string name = fields[0].Substring(remote ? 13 : 11);
            if (fields[2].Length > 0)
            {
                if (name == "origin/HEAD" && fields[2].StartsWith("refs/remotes/", StringComparison.Ordinal))
                    origin = fields[2].Substring(13);
                continue;
            }
            if (remote) tips[name] = fields[1];
            else if (name == current && fields[3].StartsWith("refs/remotes/", StringComparison.Ordinal))
                upstream = fields[3].Substring(13);
            names.Add(name);
            branches.Add(new { name, hash = fields[1], remote });
        }
        var candidates = new[] { origin, "origin/main", "main", "origin/master", "master", "develop" };
        string defaultBase = candidates.FirstOrDefault(n => n != current && names.Contains(n))
            ?? names.FirstOrDefault(n => n != current) ?? current;
        if (current.Length > 0 && !tips.ContainsKey(upstream))
        {
            string[] same = tips.Keys.Where(n => n.Substring(n.IndexOf('/') + 1) == current).ToArray();
            upstream = tips.ContainsKey("origin/" + current) ? "origin/" + current : same.Length == 1 ? same[0] : "";
        }
        bool remoteAhead = false;
        string tip;
        if (head.Length > 0 && tips.TryGetValue(upstream, out tip) && head != tip)
        {
            try { remoteAhead = git.Optional("merge-base", head, tip).Trim() == head; }
            catch (InvalidOperationException) { }
        }
        return new { current, head, branches, defaultBase, upstream, remoteAhead };
    }

    static object History(GitProcess git, Dictionary<string, object> request)
    {
        const int Page = 50;
        string rev = Text(request, "rev");
        var commits = new List<object>();
        if (rev.Length == 0) return new { commits, more = false };
        int skip;
        if (!Int32.TryParse(Text(request, "skip"), out skip) || skip < 0) skip = 0;
        long since, until = 0;
        bool during = Int64.TryParse(Text(request, "since"), out since)
            && Int64.TryParse(Text(request, "until"), out until) && since > 0 && until >= since;
        var args = new List<string> { "log", "-z", "--no-decorate", "--encoding=UTF-8",
            "--format=%H%x00%s%x00%an%x00%" + (during ? "cI" : "aI") + "%x00%P",
            "--max-count=" + (Page + 1), "--skip=" + skip };
        if (during) args.AddRange(new[] { "--since=@" + since, "--until=@" + until });
        string query = Text(request, "query").Trim();
        if (query.Length >= 7 && query.Length <= 64 && query.All(Uri.IsHexDigit))
        {
            var exact = git.Optional("rev-parse", "--verify", "--quiet", query + "^{commit}").Trim();
            if (exact.Length > 0)
            {
                if (during)
                {
                    long stamp = Int64.Parse(git.Read("log", "-1", "--format=%ct", exact, "--").Trim());
                    if (stamp < since || stamp > until || git.Optional("merge-base", Hash(rev), exact).Trim() != exact)
                        return new { commits, more = false };
                }
                rev = exact;
                args.Add("--max-count=1");
            }
            else args.AddRange(new[] { "--fixed-strings", "-i", "--grep=" + query });
        }
        else if (query.Length > 0) args.AddRange(new[] { "--fixed-strings", "-i", "--grep=" + query });
        args.Add(Hash(rev));
        args.Add("--");
        string[] parts = git.Read(args.ToArray()).Split('\0');
        for (int i = 0; i + 4 < parts.Length && commits.Count < Page; i += 5)
            commits.Add(new { hash = parts[i], subject = parts[i + 1], author = parts[i + 2], date = parts[i + 3],
                parents = parts[i + 4].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries) });
        return new { commits, more = parts.Length > Page * 5 + 1 };
    }

    object Changes(GitProcess git, Dictionary<string, object> request, bool patch)
    {
        string scope = Text(request, "scope");
        string from = "", rev = "", body = "";
        switch (scope)
        {
            case "commit":
                rev = Hash(Text(request, "rev"));
                if (!patch)
                {
                    string[] info = git.Read("log", "-1", "--no-decorate", "--encoding=UTF-8", "--format=%P%x00%b", rev, "--").Split('\0');
                    from = info[0].Split(' ')[0];
                    body = info[1].TrimEnd();
                }
                break;
            case "compare":
                rev = Hash(Text(request, "rev"));
                from = Hash(Text(request, "base"));
                if (request.ContainsKey("merge") && (bool)request["merge"])
                {
                    from = git.Optional("merge-base", from, rev).Trim();
                    if (from.Length == 0) throw new InvalidOperationException("找不到共同祖先，可切换为直接对比。");
                }
                break;
            case "work": break;
            default: throw new ArgumentException("请选择要查看的改动范围。");
        }

        if (patch)
        {
            string group = scope == "work" ? Text(request, "group") : scope;
            return Patch(git, group, from, rev, Text(request, "path"), Text(request, "oldPath"));
        }
        if (scope == "work") return Workspace(git, request);
        var files = new List<Change>();
        ReadFiles(git, files, scope, from, rev);
        return new { files, from, body };
    }

    object Workspace(GitProcess git, Dictionary<string, object> request)
    {
        var filter = new WorkspaceFilter(request, materialFolders);
        bool includeHidden = request.ContainsKey("includeHidden") && (bool)request["includeHidden"];
        var files = new List<Change>();
        ReadFiles(git, files, "staged", "", "");
        ReadFiles(git, files, "unstaged", "", "");
        foreach (var entry in files)
            if (entry.group == "unstaged" && entry.status != "U")
                entry.hidden = filter.Hidden(entry.path, false);
        int hidden = files.Count(f => f.hidden);
        if (!includeHidden) files.RemoveAll(f => f.hidden);
        string untracked = git.Read("ls-files", "--others", "--exclude-standard", "-z");
        foreach (string path in untracked.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
        {
            bool hide = filter.Hidden(path, true);
            if (hide) hidden++;
            if (!hide || includeHidden)
                files.Add(new Change { path = path, status = "?", group = "untracked", hidden = hide });
        }
        // Git raw 为尚未入库的内容返回全零对象号。仅计算已阅文件的内容摘要，跳过其他文件。
        object saved;
        if (request.TryGetValue("reviewed", out saved))
        {
            var seen = new HashSet<string>(((System.Collections.IEnumerable)saved).OfType<string>(), StringComparer.Ordinal);
            foreach (var f in files)
                if (f.group != "staged" && seen.Contains(f.group + "/" + f.path))
                    f.content = Content(f.path);
        }
        int changes = files.Where(f => !f.hidden).Select(f => f.path).Distinct().Count();
        return new { files, hidden, changes };
    }

    static List<string> Diff(string group, string from, string rev)
    {
        var args = new List<string>();
        switch (group)
        {
            case "commit":
                args.AddRange(new[] { "diff-tree", "-r", "--root", "--no-commit-id", "--diff-merges=first-parent" });
                break;
            case "compare": case "unstaged": args.Add("diff"); break;
            case "staged": args.AddRange(new[] { "diff", "--cached" }); break;
            case "untracked": args.AddRange(new[] { "diff", "--no-index" }); break;
            default: throw new ArgumentException("无效的文件分组。");
        }
        args.AddRange(new[] { "--no-ext-diff", "--no-textconv", "--no-color", "-M" });
        if (group == "compare") args.Add(from);
        if (rev.Length > 0) args.Add(rev);
        return args;
    }

    static void ReadFiles(GitProcess git, List<Change> files, string group, string from, string rev)
    {
        var args = Diff(group, from, rev);
        args.AddRange(new[] { "--raw", "--no-abbrev", "--numstat", "-z", "--" });
        var parts = git.Read(args.ToArray()).Split('\0');
        var rows = new Dictionary<string, Change>(StringComparer.Ordinal);
        int i = 0;
        // Git 先给出所有 raw 记录，再给出 numstat。重命名在两种格式下都多占路径字段。
        while (i < parts.Length && parts[i].StartsWith(":", StringComparison.Ordinal))
        {
            string meta = parts[i++];
            string status = meta.Substring(meta.LastIndexOf(' ') + 1, 1);
            string path = parts[i++], oldPath = "";
            if (status == "R" || status == "C") { oldPath = path; path = parts[i++]; }
            if ((status == "U" && group == "staged") || rows.ContainsKey(path)) continue;
            var change = new Change { path = path, oldPath = oldPath, status = status, group = group, version = meta };
            rows.Add(path, change);
            files.Add(change);
        }
        while (i < parts.Length && parts[i].Length > 0)
        {
            var stat = parts[i++].Split(new[] { '\t' }, 3);
            string path = stat[2];
            if (path.Length == 0) { i++; path = parts[i++]; }
            Change change;
            if (stat[0] == "-" || !rows.TryGetValue(path, out change)) continue;
            change.added = Int32.Parse(stat[0]);
            change.removed = Int32.Parse(stat[1]);
        }
    }

    string Content(string path)
    {
        string file = Path.GetFullPath(Path.Combine(root, path));
        if (!file.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("文件不在当前项目内。");
        if (!File.Exists(file)) return "";
        try
        {
            using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(stream));
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    object Patch(GitProcess git, string group, string from, string rev, string path, string oldPath)
    {
        if (path.Length == 0) throw new ArgumentException("请选择一个文件。");
        var args = Diff(group, from, rev);
        args.AddRange(new[] { "-p", "--" });
        bool noIndex = group == "untracked";
        if (noIndex)
        {
            // --no-index 本身允许仓库以外的路径，只接受 Git 当前列出的未跟踪文件。
            if (path.EndsWith("/", StringComparison.Ordinal) ||
                git.Read("ls-files", "--others", "--exclude-standard", "-z", "--", path) != path + "\0")
                throw new InvalidOperationException("该未跟踪文件已变化，请刷新后重试。");
            args.Add("/dev/null");
        }
        else if (oldPath.Length > 0 && oldPath != path) args.Add(oldPath);
        args.Add(path);
        bool truncated;
        string patch = git.Patch(args.ToArray(), noIndex, out truncated);
        bool binary = patch.Contains("\nBinary files ") || patch.StartsWith("Binary files ", StringComparison.Ordinal);
        string content = (noIndex || group == "unstaged") ? Content(path) : "";
        return new { patch, binary, truncated, content };
    }

    static string Hash(string value)
    {
        if ((value.Length != 40 && value.Length != 64) || !value.All(Uri.IsHexDigit))
            throw new ArgumentException("无效的提交编号。");
        return value;
    }

    static string Text(Dictionary<string, object> request, string key)
    {
        object value;
        return request.TryGetValue(key, out value) ? Convert.ToString(value) : "";
    }
}
