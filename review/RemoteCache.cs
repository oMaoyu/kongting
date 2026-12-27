using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

internal sealed class RemoteCache
{
    sealed class Remote
    {
        public string name, url, folder;
        public string Mark { get { return Path.Combine(folder, "synced"); } }
        public bool Ready { get { return File.Exists(Mark); } }
    }

    static readonly SemaphoreSlim Writer = new SemaphoreSlim(1);
    readonly List<Remote> remotes = new List<Remote>();
    readonly string project;
    readonly GitProcess local;
    readonly CancellationToken cancel;
    string objects, shallow, format;

    public RemoteCache(string root, string home, GitProcess local, CancellationToken cancel)
    {
        this.local = local;
        this.cancel = cancel;
        project = Path.Combine(home, Key(Path.GetFullPath(root).ToUpperInvariant()));
        foreach (string line in Lines(local.Read("remote", "-v")))
        {
            int tab = line.IndexOf('\t'), end = line.LastIndexOf(" (fetch)", StringComparison.Ordinal);
            if (tab < 1 || end <= tab + 1 || line.EndsWith(" (push)", StringComparison.Ordinal)) continue;
            string name = line.Substring(0, tab);
            string url = line.Substring(tab + 1, end - tab - 1);
            if (!url.Contains(":") && !Path.IsPathRooted(url)) url = Path.GetFullPath(Path.Combine(root, url));
            remotes.Add(new Remote { name = name, url = url, folder = Path.Combine(project, Key(name + "\0" + url)) });
        }
    }

    public object Sync()
    {
        Writer.Wait(cancel);
        try
        {
            ReadLayout();
            int updated = 0;
            string error = "";
            foreach (Remote remote in remotes)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    Directory.CreateDirectory(remote.folder);
                    var cache = new GitProcess(remote.folder, cancel);
                    if (!File.Exists(Path.Combine(remote.folder, "HEAD")))
                        cache.Read("init", "--bare", "--template=", "--object-format=" + format, ".");
                    if (shallow == null) cache.Alternates = objects;
                    cache.Fetch(remote.url, remote.name, shallow != null);
                    if (!remote.Ready) File.WriteAllText(remote.Mark, "");
                    updated++;
                }
                catch (InvalidOperationException e) { error = e.Message; }
                catch (IOException) { error = "无法写入审阅缓存"; }
                catch (UnauthorizedAccessException) { error = "无法访问审阅缓存"; }
                catch (Win32Exception) { error = "无法启动 Git"; }
            }
            if (updated > 0 && shallow != null) MergeBoundaries();
            return new { total = remotes.Count, updated, failed = remotes.Count - updated, error };
        }
        finally { Writer.Release(); }
    }

    public void Attach()
    {
        local.Alternates = String.Join(";", remotes.Where(r => r.Ready).Select(r => ObjectPath(Path.Combine(r.folder, "objects"))));
        string boundary = Path.Combine(project, "shallow");
        if (File.Exists(boundary)) local.ShallowFile = boundary;
    }

    public void Overlay(List<string> refs)
    {
        if (!remotes.Any(r => r.Ready)) return;
        ReadLayout();
        foreach (Remote remote in remotes.Where(r => r.Ready))
        {
            var cache = new GitProcess(remote.folder, cancel) { Alternates = objects };
            string prefix = "refs/remotes/" + remote.name + "/";
            string[] fresh = Lines(cache.Read("for-each-ref", "--sort=-committerdate", GitReader.RefFormat, prefix));
            refs.RemoveAll(line => line.StartsWith(prefix, StringComparison.Ordinal)
                && !line.StartsWith(prefix + "HEAD\0", StringComparison.Ordinal));
            refs.AddRange(fresh);
        }
    }

    void ReadLayout()
    {
        var info = Lines(local.Read("rev-parse", "--path-format=absolute", "--git-path", "objects", "--git-path", "shallow", "--show-object-format"));
        objects = ObjectPath(info[0]);
        shallow = File.Exists(info[1]) ? info[1] : null;
        format = info[2];
    }

    // alternate 只提供对象，Git 不会读取 alternate 自己的浅仓边界。
    void MergeBoundaries()
    {
        var boundaries = new HashSet<string>(File.ReadAllLines(shallow));
        foreach (Remote remote in remotes.Where(r => r.Ready))
        {
            var cache = new GitProcess(remote.folder, cancel);
            boundaries.ExceptWith(Lines(cache.Read("rev-list", "--all")));
            string path = Path.Combine(remote.folder, "shallow");
            if (File.Exists(path)) boundaries.UnionWith(File.ReadLines(path));
        }
        File.WriteAllLines(Path.Combine(project, "shallow"), boundaries, Encoding.ASCII);
    }

    static string ObjectPath(string path)
    {
        path = path.Replace('\\', '/');
        return path.Contains(";") ? "\"" + path + "\"" : path;
    }

    static string Key(string text)
    {
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").Substring(0, 32);
    }

    static string[] Lines(string text)
    {
        return text.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
    }
}
