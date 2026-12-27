using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private readonly ContextMenuStrip pinMenu = new ContextMenuStrip { ShowImageMargin = false };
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
        dockItems = null;
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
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
                pins.Add(new { key, name = Path.GetFileNameWithoutExtension(path), icon = windows.IconFor(target) });
            }
        }
        foreach (var pin in localPins.Where(p => File.Exists(p.path)))
        {
            shortcuts[pin.key] = pin.path;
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

    private void ShowPinMenu(string key, string id)
    {
        bool pinned = shortcuts.ContainsKey(key);
        string path = pinned ? null : windows.LaunchPath(id);
        if (!pinned && path == null) return;
        pinMenu.Items.Clear();
        pinMenu.Items.Add(pinned ? "从底栏取消固定" : "固定到底栏", null,
            (s,e) => SetDockPin(key, path, pinned ? null : windows.NameFor(path)));
        pinMenu.Show(Cursor.Position, ToolStripDropDownDirection.AboveRight);
    }
}
