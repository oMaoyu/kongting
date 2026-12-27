using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

internal static class Check
{
    [STAThread]
    private static void Main(string[] args)
    {
        string url;
        var win10 = new Version(10, 0, 19045);
        var win11 = new Version(10, 0, 22631);
        Expect(EnvironmentCheck.Check(win10, "AMD64", 528040, null, "116.0.0.0", out url) == null, "系统级运行时");
        Expect(EnvironmentCheck.Check(win11, "AMD64", 533320, "146.0.0.0", "0.0.0.0", out url) == null, "用户级运行时");
        Expect(EnvironmentCheck.Check(win10, "x86", 528040, null, "116.0", out url) != null && url == null, "32 位系统");
        Expect(EnvironmentCheck.Check(new Version(10, 0, 10240), "AMD64", 528040, null, "116.0", out url) != null, "旧版系统");
        Expect(EnvironmentCheck.Check(win10, "AMD64", 461808, null, null, out url) != null && url == EnvironmentCheck.FrameworkUrl, "旧框架");
        Expect(EnvironmentCheck.Check(win11, "AMD64", 533320, null, null, out url) != null && url == EnvironmentCheck.WebViewUrl, "缺少运行时");
        Expect(EnvironmentCheck.Check(win11, "AMD64", 533320, "", "110.0", out url) != null && url == EnvironmentCheck.WebViewUrl, "旧运行时");
        Console.WriteLine(EnvironmentCheck.Check(out url) ?? "本机环境检测通过");

        string temp = Path.Combine(args[0], "测试 安装");
        string menu = Directory.CreateDirectory(Path.Combine(temp, "Menu")).FullName;
        string startup = Directory.CreateDirectory(Path.Combine(temp, "Startup")).FullName;
        string key = @"Software\Kutei-Test-" + Guid.NewGuid().ToString("N");
        var app = new Installation(Path.Combine(temp, "App"), menu, startup, key);
        Setup.Install(app, temp);
        Expect(File.Exists(app.Program) && File.Exists(app.Uninstaller), "安装程序文件");
        Expect(File.Exists(app.Menu) && !File.Exists(app.Startup), "开始菜单与自启");
        using (var item = Registry.CurrentUser.OpenSubKey(key))
            Expect((string)item.GetValue("UninstallString") == "\"" + app.Uninstaller + "\"", "注册卸载入口");
        var uninstall = Assembly.Load(File.ReadAllBytes(app.Uninstaller));
        var files = Installation.ReadList(uninstall.GetManifestResourceStream("files"));
        var fanFiles = Installation.ReadList(uninstall.GetManifestResourceStream("fanfiles"));
        Expect(fanFiles.All(f => !File.Exists(Path.Combine(app.Folder, f))), "无 FanControl 时跳过可选依赖");
        if (files.Contains("FanControl.files.txt"))
        {
            Expect(fanFiles.Length > 0 && fanFiles.SequenceEqual(File.ReadAllLines(Path.Combine(app.Folder, "FanControl.files.txt"))),
                "卸载器与安装器使用相同的依赖清单");
            Expect(!fanFiles.Any(f => File.Exists(Path.Combine(args[0], "app", f))), "安装包不含本机 FanControl 库");
        }
        foreach (var file in files)
            Expect(File.ReadAllBytes(Path.Combine(args[0], "app", file))
                .SequenceEqual(File.ReadAllBytes(Path.Combine(app.Folder, file))), file);
        bool blocked = false;
        using (File.OpenRead(app.Program))
            try { app.CheckClosed(); } catch (IOException) { blocked = true; }
        Expect(blocked, "程序占用时阻止覆盖");

        string other = Path.Combine(app.Folder, "保留.txt");
        File.WriteAllText(other, "keep");
        File.Copy(app.Menu, app.Startup);
        app.CheckClosed();
        Setup.Install(app);
        Expect(File.Exists(app.Startup) && File.ReadAllText(other) == "keep", "覆盖更新");
        if (fanFiles.Length > 0 && fanFiles.All(f => File.Exists(Path.Combine(Setup.FanFolder, f))))
        {
            foreach (string file in fanFiles)
                Expect(File.ReadAllBytes(Path.Combine(Setup.FanFolder, file))
                    .SequenceEqual(File.ReadAllBytes(Path.Combine(app.Folder, file))), file);
            Console.WriteLine("已核对本机 FanControl 的 " + fanFiles.Length + " 个依赖文件。");
        }
        app.Remove(files);
        Expect(!File.Exists(app.Menu) && !File.Exists(app.Startup) && Registry.CurrentUser.OpenSubKey(key) == null,
            "清理快捷方式与卸载入口");
        Expect(Directory.EnumerateFileSystemEntries(app.Folder).Single() == other, "保留额外文件");
        if (fanFiles.Length > 1)
        {
            // 用独立测试目录模拟依赖不全，确保不会误删同名文件。
            string keep = Path.Combine(app.Folder, fanFiles[0]);
            File.WriteAllText(keep, "keep");
            Setup.Install(app, app.Folder);
            Expect(!File.Exists(Path.Combine(app.Folder, fanFiles[1])), "不复制不完整的依赖");
            app.Remove(files);
            Expect(File.ReadAllText(keep) == "keep", "保留未由安装器复制的同名文件");
            File.Delete(keep);
        }
        File.Delete(other);
        Directory.Delete(app.Folder);
        Directory.Delete(menu);
        Directory.Delete(startup);
        Directory.Delete(temp);
        Console.WriteLine("环境条件、安装、文件比对、更新及卸载测试通过。");
    }

    private static void Expect(bool passed, string name)
    {
        if (!passed) throw new InvalidOperationException("验证失败 · " + name);
    }
}
