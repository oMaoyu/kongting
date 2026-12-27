using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

internal static class RepoCatalog
{
    internal static readonly string Profile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kutei", "Review");

    internal static string FoldersFile(string profile) { return Path.Combine(profile, "review-roots.txt"); }

    internal static string[] ReadRoots(string foldersFile)
    {
        // 旧版只保存后来添加的入口。新版即使列表为空，也以已保存的列表为准。
        if (!File.Exists(foldersFile))
            foldersFile = Path.Combine(Path.GetDirectoryName(foldersFile), "review-folders.txt");
        if (!File.Exists(foldersFile)) return new string[0];
        return File.ReadLines(foldersFile).Where(path => !String.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static readonly string GitExe = FindGit();
    internal static bool GitInstalled { get { return GitExe != null; } }

    static string FindGit()
    {
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Select(dir => Environment.ExpandEnvironmentVariables(dir.Trim().Trim('"')) + @"\git.exe");
        var installs = new[] {
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\GitForWindows", "InstallPath", null) as string,
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\Software\GitForWindows", "InstallPath", null) as string,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Git"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git")
        };
        foreach (string exe in path.Concat(installs.Where(dir => dir != null).Select(dir => Path.Combine(dir, @"cmd\git.exe"))))
        {
            if (!File.Exists(exe) || !Path.IsPathRooted(exe)) continue;
            var folder = new FileInfo(exe).Directory;
            // Git for Windows 的 cmd\git.exe 会再启动一个进程，直接调用后者便于取消查询。
            if (folder.Parent != null && (folder.Name.Equals("cmd", StringComparison.OrdinalIgnoreCase)
                || folder.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)))
            {
                string direct = Path.Combine(folder.Parent.FullName, @"mingw64\bin\git.exe");
                if (File.Exists(direct)) return direct;
            }
            return exe;
        }
        return null;
    }

    private static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".pnpm-store", ".yarn", ".cache", ".gradle", ".next",
        ".nuxt", ".turbo", ".venv", "__pycache__", ".pytest_cache", ".mypy_cache",
        ".local", ".archify"
    };

    public static string[] Scan(string[] roots, CancellationToken cancel)
    {
        var repos = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<DirectoryInfo>();
        foreach (string root in roots)
            pending.Push(new DirectoryInfo(root.Length > 3 ? root.TrimEnd('\\', '/') : root));

        while (pending.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            string path = folder.FullName;
            if (!visited.Add(path)) continue;
            // 只跳过构建输出里的打包资源，项目自身的 assets 仍可能包含独立仓库。
            if (folder.Name.Equals("assets", StringComparison.OrdinalIgnoreCase)
                && path.IndexOf(@"\build\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            try
            {
                if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                foreach (var item in folder.EnumerateFileSystemInfos())
                {
                    cancel.ThrowIfCancellationRequested();
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    // 工作树和子模块的 .git 可以是文件，找到后仍需检查其他子目录。
                    if (item.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)) repos.Add(path);
                    else if (item is DirectoryInfo && !Skip.Contains(item.Name)) pending.Push((DirectoryInfo)item);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        repos.Sort(StringComparer.OrdinalIgnoreCase);
        return repos.ToArray();
    }
}
