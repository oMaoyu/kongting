using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

internal sealed class AppCatalog
{
    // Shell 项要在加载它们的 STA 线程调用，默认操作同时适用于快捷方式和商店应用。
    private Dictionary<string, dynamic> apps;
    private readonly Dictionary<string, string> executables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private volatile string[] names = new string[0];

    public IEnumerable<string> Names
    {
        get { return names; }
    }

    public async Task Load()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
        dynamic folder = shell.NameSpace("shell:AppsFolder");
        if (folder == null)
            throw new InvalidOperationException("无法读取 Windows 应用列表。");

        var next = new Dictionary<string, dynamic>(StringComparer.OrdinalIgnoreCase);
        var slice = Stopwatch.StartNew();
        foreach (dynamic item in folder.Items())
        {
            string name = item.Name;
            if (!String.IsNullOrWhiteSpace(name))
                next[name] = item;
            // 保持 Shell 对象在 STA 线程上，分批给输入和绘制消息让出时间。
            if (slice.ElapsedMilliseconds >= 24)
            {
                await Task.Delay(1);
                slice.Restart();
            }
        }
        apps = next;
        executables.Clear();
        names = next.Keys.ToArray();
    }

    public string Executable(string name)
    {
        string path;
        if (executables.TryGetValue(name, out path)) return path;
        dynamic item;
        if (apps == null || !apps.TryGetValue(name, out item)) return null;
        path = item.ExtendedProperty("System.Link.TargetParsingPath") as string;
        if (String.IsNullOrEmpty(path)) path = item.Path;
        if (String.IsNullOrEmpty(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathRooted(path)) path = null;
        executables[name] = path;
        return path;
    }

    public void Locate(string name)
    {
        dynamic item = apps[name];
        string path = item.ExtendedProperty("System.Link.TargetParsingPath") as string;
        if (!System.IO.File.Exists(path)) path = item.Path;
        if (System.IO.File.Exists(path))
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
        else System.Diagnostics.Process.Start("explorer.exe", "shell:AppsFolder");
    }

    public void Open(string name)
    {
        dynamic item;
        if (!apps.TryGetValue(name, out item))
            throw new ArgumentException("未找到此应用。", "name");

        item.InvokeVerb();
    }
}
