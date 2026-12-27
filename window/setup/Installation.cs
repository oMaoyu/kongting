using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

internal sealed class Installation
{
    internal readonly string Folder, Menu, Startup, RegistryPath;
    internal string Program { get { return Path.Combine(Folder, "空庭.exe"); } }
    internal string Uninstaller { get { return Path.Combine(Folder, "卸载空庭.exe"); } }

    internal Installation() : this(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Kutei"),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Kutei") { }

    internal Installation(string folder, string menu, string startup, string registryPath)
    {
        Folder = folder;
        Menu = Path.Combine(menu, "空庭.lnk");
        Startup = Path.Combine(startup, "空庭.lnk");
        RegistryPath = registryPath;
    }

    internal void CheckClosed()
    {
        foreach (var name in new[] { Program, Path.Combine(Folder, "空庭 Git 审阅.exe"), Path.Combine(Folder, "Kutei.Restore.exe") })
        {
            if (!File.Exists(name)) continue;
            try { using (File.Open(name, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
            catch (IOException) { throw new IOException("请先从底栏菜单退出空庭，并关闭 Git 审阅窗口。"); }
        }
    }

    internal static string[] ReadList(Stream source)
    {
        if (source == null) return new string[0];
        using (var reader = new StreamReader(source))
            return reader.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
    }

    internal void Register(string version, int size, bool copiedFanControl)
    {
        dynamic link = Shortcut(Menu);
        link.TargetPath = Program;
        link.WorkingDirectory = Folder;
        link.Save();
        using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
        {
            key.SetValue("DisplayName", "空庭");
            key.SetValue("DisplayVersion", version);
            key.SetValue("DisplayIcon", Program);
            key.SetValue("InstallLocation", Folder);
            key.SetValue("UninstallString", "\"" + Uninstaller + "\"");
            key.SetValue("EstimatedSize", size);
            if (copiedFanControl) key.SetValue("FanControl", 1);
            key.SetValue("NoModify", 1);
            key.SetValue("NoRepair", 1);
        }
    }

    internal void Remove(string[] files)
    {
        foreach (string link in new[] { Menu, Startup })
            if (File.Exists(link) && String.Equals((string)Shortcut(link).TargetPath, Program, StringComparison.OrdinalIgnoreCase))
                File.Delete(link);

        // 只清理实际安装过的依赖，名称取自卸载器内置清单。
        using (var key = Registry.CurrentUser.OpenSubKey(RegistryPath))
            if (key != null && Object.Equals(key.GetValue("FanControl"), 1))
                files = files.Concat(ReadList(Assembly.GetExecutingAssembly().GetManifestResourceStream("fanfiles"))).ToArray();
        foreach (string file in files) File.Delete(Path.Combine(Folder, file));
        File.Delete(Uninstaller);
        foreach (var directory in files.Select(f => Path.GetDirectoryName(Path.Combine(Folder, f)))
            .Distinct().OrderByDescending(path => path.Length))
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                Directory.Delete(directory);
        Registry.CurrentUser.DeleteSubKey(RegistryPath, false);
    }

    private static dynamic Shortcut(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        return shell.CreateShortcut(path);
    }
}
