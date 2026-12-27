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
    private ShelfFolders folders;
    private bool choosingFolder;
    private Rectangle AddFolderBox { get { return new Rectangle(16, height - 46, width - 32, 34); } }

    private void PickFolder()
    {
        ClosePreview();
        choosingFolder = true;
        try
        {
            using (var dialog = new FolderBrowserDialog { Description = "选择要固定的文件夹", ShowNewFolderButton = false })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) AddFolders(new[] { dialog.SelectedPath });
            }
        }
        finally { choosingFolder = false; }
    }

    private void AddFolders(string[] paths)
    {
        if (!folders.Add(paths))
        {
            Invalidate();
            MessageBox.Show(this, "请选择可访问的文件夹。", Text);
            return;
        }
        ChangePage(ShelfPage.Folders);
    }
}

// 固定目录与暂存引用分开保存，同一路径可独立收藏、暂存和取消固定。
internal sealed class ShelfFolders
{
    private static readonly StringComparer SamePath = StringComparer.OrdinalIgnoreCase;
    private readonly string file;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    internal readonly List<string> Items = new List<string>();

    internal ShelfFolders(string path)
    {
        file = path;
        if (!File.Exists(file)) return;
        try
        {
            var data = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            Items.AddRange(json.Deserialize<string[]>(Encoding.UTF8.GetString(data)));
        }
        catch (Exception)
        {
            file = null;
            MessageBox.Show("无法读取常用文件夹，已保留原记录。本次修改仅在当前运行期间有效。", "空庭 · 文件抽屉");
        }
    }

    internal bool Add(IEnumerable<string> paths)
    {
        var incoming = paths.Where(Directory.Exists).Select(Normalize).Distinct(SamePath).ToList();
        if (incoming.Count == 0) return false;
        Items.RemoveAll(p => incoming.Contains(p, SamePath));
        Items.InsertRange(0, incoming);
        Save();
        return true;
    }

    private static string Normalize(string path)
    {
        string full = Path.GetFullPath(path);
        return full == Path.GetPathRoot(full) ? full : full.TrimEnd(Path.DirectorySeparatorChar);
    }

    internal void Remove(string path)
    {
        if (Items.RemoveAll(p => SamePath.Equals(p, path)) > 0) Save();
    }

    internal void Renamed(ShelfRename change)
    {
        var next = Items.Select(change.After).Distinct(SamePath).ToList();
        if (Items.SequenceEqual(next)) return;
        Items.Clear();
        Items.AddRange(next);
        Save();
    }

    private void Save()
    {
        if (file == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var data = Encoding.UTF8.GetBytes(json.Serialize(Items));
            string temp = file + ".new";
            File.WriteAllBytes(temp, ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
        catch (Exception) { MessageBox.Show("常用文件夹修改未能保存。", "空庭 · 文件抽屉"); }
    }
}
