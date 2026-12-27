using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

internal sealed class FileCatalog
{
    internal struct Entry
    {
        public readonly string Name, Folder, Initials;
        public readonly uint Letters;
        public readonly bool IsDirectory;

        public Entry(string name, string folder, bool directory)
        {
            Name = name;
            Folder = folder;
            Initials = Match.Initials(name);
            Letters = Match.Letters(name) | Match.Letters(Initials);
            IsDirectory = directory;
        }
    }

    static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "Windows.old", "Recovery",
        "Program Files", "Program Files (x86)", "ProgramData", "WindowsApps", "PerfLogs",
        "Users", "AppData", "Cache", "Caches", "Temp", "node_modules", "__pycache__", "venv"
    };

    // 每个目录的直接子项在快照中连续存放，子目录的内容单独判断是否变化。
    struct FolderSlice
    {
        public DateTime Modified;
        public int Start, End;
    }

    const FileAttributes Excluded = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;
    Dictionary<string, FolderSlice> folders = new Dictionary<string, FolderSlice>(StringComparer.OrdinalIgnoreCase);
    volatile Entry[] snapshot = new Entry[0];

    public int Count { get { return snapshot.Length; } }
    public Entry[] Entries { get { return snapshot; } }

    // 改写文件内容不会更新父目录的时间，只在用户明确查询时读取实时修改时间。
    public List<string> ChangedToday(CancellationToken cancel)
    {
        var today = DateTime.Today;
        var hits = new List<FileInfo>();
        string previous = null;
        foreach (var item in snapshot)
        {
            if (item.IsDirectory || item.Folder == previous) continue;
            cancel.ThrowIfCancellationRequested();
            previous = item.Folder;
            try
            {
                foreach (var file in new DirectoryInfo(item.Folder).EnumerateFiles())
                {
                    cancel.ThrowIfCancellationRequested();
                    if ((file.Attributes & Excluded) == 0 && !file.Name.StartsWith(".") && file.LastWriteTime.Date == today)
                        hits.Add(file);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        return hits.OrderByDescending(f => f.LastWriteTimeUtc).Take(40).Select(f => f.FullName).ToList();
    }

    public void Load()
    {
        Load(false);
    }

    public void Load(bool force)
    {
        var entries = new List<Entry>(snapshot.Length);
        var next = new Dictionary<string, FolderSlice>(folders.Count, StringComparer.OrdinalIgnoreCase);
        if (force) folders.Clear();
        string system = Path.GetPathRoot(Environment.SystemDirectory);
        var disks = DriveInfo.GetDrives()
            .Where(disk => disk.DriveType == DriveType.Fixed && disk.IsReady)
            .Select(disk => disk.Name)
            .OrderBy(path => path.Equals(system, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] priority = {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(home, "Downloads"),
            home
        };
        foreach (string path in priority)
            if (disks.Contains(Path.GetPathRoot(path), StringComparer.OrdinalIgnoreCase))
                Scan(new DirectoryInfo(path), entries, next);

        // 已交给搜索线程的数组不再修改。刷新期间继续使用上一份完整索引。
        if (snapshot.Length == 0) snapshot = entries.ToArray();
        foreach (string path in disks) Scan(new DirectoryInfo(path), entries, next);
        snapshot = entries.ToArray();
        folders = next;
    }

    void Scan(DirectoryInfo folder, List<Entry> entries, Dictionary<string, FolderSlice> next)
    {
        string path = folder.FullName;
        if (next.ContainsKey(path)) return;
        var children = new List<DirectoryInfo>();
        try
        {
            // NTFS 卷根目录本身也带有 Hidden 和 System。
            if (path.Length > 3 && (folder.Attributes & Excluded) != 0) return;
            int start = entries.Count;
            DateTime modified = folder.LastWriteTimeUtc;
            FolderSlice old;
            var previous = snapshot;
            // 仅改大小写也要更新搜索结果中可复制的完整路径。
            if (folders.TryGetValue(path, out old) && old.Modified == modified &&
                (old.Start == old.End || previous[old.Start].Folder == path))
            {
                for (int i = old.Start; i < old.End; i++)
                {
                    var entry = previous[i];
                    entries.Add(entry);
                    if (entry.IsDirectory) children.Add(new DirectoryInfo(Path.Combine(path, entry.Name)));
                }
            }
            else
            {
                foreach (FileSystemInfo item in folder.EnumerateFileSystemInfos())
                {
                    if ((item.Attributes & Excluded) != 0 || item.Name.StartsWith(".", StringComparison.Ordinal)) continue;
                    var child = item as DirectoryInfo;
                    if (child != null)
                    {
                        if (Skip.Contains(child.Name) || (folder.Name.Equals("go", StringComparison.OrdinalIgnoreCase)
                            && child.Name.Equals("pkg", StringComparison.OrdinalIgnoreCase))) continue;
                        children.Add(child);
                    }
                    entries.Add(new Entry(item.Name, path, child != null));
                }
            }
            string key = entries.Count == start ? path : entries[start].Folder;
            next.Add(key, new FolderSlice { Modified = modified, Start = start, End = entries.Count });
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        foreach (var child in children) Scan(child, entries, next);
    }
}
