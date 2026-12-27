using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed partial class FileShelf
{
    private sealed class Reference
    {
        public string path, group;
        public bool favorite;
    }

    private readonly string store;
    private readonly HashSet<string> favorites = new HashSet<string>(SamePath);
    private readonly Dictionary<string, string> groups = new Dictionary<string, string>(SamePath);
    private readonly ContextMenuStrip options = new ContextMenuStrip { ShowImageMargin = false };
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private bool loaded;
    private string filter;
    private List<string> filtered = new List<string>();
    private ShelfEditor editor;

    private void LoadShelf()
    {
        loaded = true;
        folders = new ShelfFolders(store + ".folders");
        if (!File.Exists(store)) return;
        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(store), null, DataProtectionScope.CurrentUser);
            foreach (var item in json.Deserialize<Reference[]>(Encoding.UTF8.GetString(bytes)))
            {
                held.Add(item.path);
                if (item.favorite) favorites.Add(item.path);
                if (item.group.Length > 0) groups[item.path] = item.group;
            }
        }
        catch (Exception) { MessageBox.Show("无法读取上次暂存的文件列表。", Text); }
    }

    private void SaveShelf()
    {
        try
        {
            var items = held.Select(path => new Reference { path = path, group = GroupOf(path), favorite = favorites.Contains(path) });
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(items));
            Directory.CreateDirectory(Path.GetDirectoryName(store));
            File.WriteAllBytes(store, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        }
        catch (Exception) { MessageBox.Show(this, "当前更改仅在本次运行期间有效。", Text); }
    }

    private string FilterLabel { get { return filter == null ? "全部分组" : filter.Length == 0 ? "未分组" : filter; } }
    private string GroupOf(string path)
    {
        string group;
        return groups.TryGetValue(path, out group) ? group : "";
    }

    private string[] CheckedItems()
    {
        return filtered.Where(selected.Contains).ToArray();
    }

    private string HintAt(Point point, string path)
    {
        if (path != null)
        {
            switch (ActionAt(point))
            {
                case RowAction.Preview: return SamePath.Equals(path, previewPath) ? "收起预览" : "快速预览 (F3)";
                case RowAction.Unpin: return "取消固定，保留原文件夹";
                case RowAction.Locate: return "打开文件夹 (Ctrl + Enter)";
                case RowAction.Favorite: return favorites.Contains(path) ? "取消收藏" : "收藏";
                case RowAction.Hold: return held.Contains(path, SamePath) ? "移出暂存和收藏" : "暂存";
                default: return path;
            }
        }
        if (!basket) return "";
        if (FilterBox.Contains(point)) return FilterLabel;
        if (RenameBox.Contains(point)) return "批量改名预览";
        if (GroupBox.Contains(point)) return "给选中项分组";
        return "";
    }

    private void GroupMenu(bool assign)
    {
        if (assign && !filtered.Any(selected.Contains)) return;
        options.Items.Clear();
        if (assign) options.Items.Add("新建分组…", null, (s, e) => EditSelection(false));
        else options.Items.Add("全部分组", null, (s, e) => Filter(null));
        foreach (var name in new[] { "" }.Concat(groups.Values.Where(v => v.Length > 0).Distinct().OrderBy(v => v)))
            options.Items.Add(name.Length == 0 ? "未分组" : name.Replace("&", "&&"), null,
                (s, e) => { if (assign) AssignGroup(name); else Filter(name); });
        var button = assign ? GroupBox : FilterBox;
        options.Show(this, new Point((int)(button.X * scale), (int)(button.Top * scale)), ToolStripDropDownDirection.AboveRight);
    }

    private void Filter(string name)
    {
        filter = name;
        first = 0;
        RefreshList();
    }

    private void AssignGroup(string name)
    {
        foreach (var path in CheckedItems()) groups[path] = name;
        SaveShelf();
        Filter(name);
    }

    private void EditSelection(bool rename)
    {
        var paths = CheckedItems();
        if (paths.Length == 0) return;
        using (editor = new ShelfEditor(rename ? paths : null, scale, paper, shade, ink, accent))
        {
            if (editor.ShowDialog(this) == DialogResult.OK)
            {
                if (rename) Rename(editor.Preview);
                else AssignGroup(editor.GroupName);
            }
        }
        editor = null;
    }

    private void Rename(List<ShelfRename> preview)
    {
        int failed = 0;
        foreach (var change in preview.Where(c => c.Changes))
        {
            try { change.Apply(); }
            catch (IOException) { failed++; continue; }
            catch (UnauthorizedAccessException) { failed++; continue; }
            for (int i = 0; i < held.Count; i++)
            {
                string old = held[i], next = change.After(old);
                if (old == next) continue;
                held[i] = next;
                if (favorites.Remove(old)) favorites.Add(next);
                if (selected.Remove(old)) selected.Add(next);
                if (groups.ContainsKey(old)) { groups[next] = groups[old]; groups.Remove(old); }
            }
            for (int i = 0; i < recent.Count; i++) recent[i] = change.After(recent[i]);
            folders.Renamed(change);
        }
        SaveShelf();
        RefreshList();
        if (failed > 0) MessageBox.Show(this, failed + " 项未能改名，请检查权限、占用或文件名冲突。", Text);
    }
}
