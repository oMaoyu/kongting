using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private readonly ContextMenuStrip pinMenu = new ContextMenuStrip { ShowImageMargin = false };
    // 启动保留系统快捷方式的参数，打开文件位置则定位到实际程序。
    private readonly Dictionary<string, string> pinTargets = new Dictionary<string, string>();
    private string PinFile { get { return Path.Combine(home, "dock-pins.json"); } }
    private List<DockPin> localPins = new List<DockPin>();

    private sealed class DockPin
    {
        public string key, path, name;
    }

    private void LoadPins()
    {
        if (File.Exists(PinFile))
        {
            try { localPins = json.Deserialize<List<DockPin>>(File.ReadAllText(PinFile)) ?? new List<DockPin>(); }
            catch (Exception) { Report("未能读取底栏固定项，已保留原文件。"); }
        }
        pins.Clear();
        shortcuts.Clear();
        pinTargets.Clear();
        dockItems = null;
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        pinTargets["explorer"] = explorer;
        pins.Add(new { key = "explorer", name = "文件资源管理器", icon = windows.IconFor(explorer) });
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        // 仅记录空庭内的更改。空路径隐藏同名系统固定项，原快捷方式保持不变。
        var changed = new HashSet<string>(localPins.Select(p => p.key));
        if (Directory.Exists(folder))
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            foreach (string path in Directory.GetFiles(folder, "*.lnk"))
            {
                string target = shell.CreateShortcut(path).TargetPath;
                if (String.IsNullOrEmpty(target) || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                string key = Path.GetFileNameWithoutExtension(target).ToLowerInvariant();
                if (key == "explorer" || changed.Contains(key) || shortcuts.ContainsKey(key)) continue;
                shortcuts[key] = path;
                pinTargets[key] = target;
                pins.Add(new { key, name = Path.GetFileNameWithoutExtension(path), icon = windows.IconFor(target) });
            }
        }
        foreach (var pin in localPins.Where(p => File.Exists(p.path)))
        {
            shortcuts[pin.key] = pin.path;
            pinTargets[pin.key] = pin.path;
            pins.Add(new { pin.key, pin.name, icon = windows.IconFor(pin.path) });
        }
    }

    private void SetDockPin(string key, string path, string name)
    {
        if (path != null && !File.Exists(path)) { Report("应用已移动，请重新选择程序。"); return; }
        var next = localPins.Where(p => p.key != key).ToList();
        next.Add(new DockPin { key = key, path = path, name = path == null ? null : name });
        try
        {
            string temp = PinFile + ".new";
            File.WriteAllText(temp, json.Serialize(next));
            if (File.Exists(PinFile)) File.Replace(temp, PinFile, null);
            else File.Move(temp, PinFile);
        }
        catch (IOException) { Report("无法保存底栏固定项。"); return; }
        catch (UnauthorizedAccessException) { Report("没有权限保存底栏固定项。"); return; }
        LoadPins();
        if (dock != null && dock.Visible)
        {
            RefreshDock();
            hideDock = DateTime.UtcNow.AddMilliseconds(1200);
        }
    }

    private void PickDockApp()
    {
        dock.Hide();
        using (var picker = new OpenFileDialog { Title = "固定应用到底栏", Filter = "应用程序 (*.exe)|*.exe" })
        {
            if (picker.ShowDialog() != DialogResult.OK) return;
            var path = DockWindows.AppPath(picker.FileName);
            string key = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (key == "explorer" || shortcuts.ContainsKey(key)) { Report("应用已在底栏。"); return; }
            SetDockPin(key, path, windows.NameFor(path));
        }
    }

    private void LaunchDockApp(string key)
    {
        try
        {
            if (key == "explorer") RunCommand(key, true);
            else Process.Start(shortcuts[key]);
        }
        catch (Win32Exception) { Report("无法启动应用，请检查固定项。"); }
    }

    private async Task<bool> BuildPinMenu(string key, string name, string ids)
    {
        string path;
        bool pinned = pinTargets.TryGetValue(key, out path);
        var group = new List<string>();
        foreach (string id in ids.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string target = windows.LaunchPath(id);
            if (!String.Equals(Path.GetFileNameWithoutExtension(target), key, StringComparison.OrdinalIgnoreCase)) continue;
            if (group.Count == 0) path = target;
            group.Add(id);
        }
        if (path == null) return false;
        Action nativeMenu = null;
        if (!privacyMode)
        {
            // 系统外壳无响应时，仍及时显示空庭自己的窗口操作。
            var lookup = Task.Run(() => TrayActions.FindTaskbarMenu(path));
            if (await Task.WhenAny(lookup, Task.Delay(100)) == lookup) nativeMenu = await lookup;
        }
        var items = pinMenu.Items;
        while (items.Count > 0) items[0].Dispose();
        string label = name.Replace("&", "&&");
        if (group.Count == 0)
            items.Add("打开 " + label, null, (s,e) => LaunchDockApp(key));
        else if (group.Count == 1)
        {
            string id = group[0];
            bool minimized = IsIconic(windows.Resolve(id));
            items.Add((minimized ? "还原 " : "切换到 ") + label, null, (s,e) => windows.Activate(id, false));
            if (!minimized) items.Add("最小化", null, (s,e) => windows.WindowAction(id, "minimize"));
        }
        else
        {
            var switcher = new ToolStripMenuItem("切换窗口 · " + label + " (" + group.Count + ")");
            foreach (string id in group)
            {
                var title = new StringBuilder(60);
                if (!privacyMode) GetWindowText(windows.Resolve(id), title, title.Capacity);
                string caption = title.Length == 0 ? "窗口 " + (switcher.DropDownItems.Count + 1) : title.ToString().Replace("&", "&&");
                switcher.DropDownItems.Add(caption, null, (s,e) => windows.Activate(id, false));
            }
            items.Add(switcher);
            items.Add("全部最小化", null, (s,e) => {
                foreach (string id in group) windows.WindowAction(id, "minimize");
            });
        }
        items.Add(new ToolStripSeparator());
        if (nativeMenu != null && !privacyMode)
            items.Add("Windows 任务栏菜单", null, async (s,e) => {
                try { await Task.Run(nativeMenu); }
                catch (COMException) { Report("系统任务栏已变化，请重新右键打开。"); }
            });
        items.Add("打开文件位置", null, (s,e) => {
            if (!File.Exists(path)) { Report("应用已移动，请检查文件位置。"); return; }
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Win32Exception) { Report("无法打开文件位置。"); }
        });
        if (key != "explorer")
            items.Add(pinned ? "从底栏取消固定" : "固定到底栏", null,
                (s,e) => SetDockPin(key, pinned ? null : path, name));
        if (group.Count > 0)
        {
            items.Add(new ToolStripSeparator());
            items.Add(group.Count == 1 ? "关闭窗口" : "关闭所有窗口", null, (s,e) => {
                foreach (string id in group) windows.WindowAction(id, "close");
            });
        }
        return true;
    }

    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
}
