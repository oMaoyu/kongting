using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed class ShelfRename
{
    internal string source, target, error;
    private bool directory;
    internal bool Changes { get { return error == null && !String.Equals(source, target, StringComparison.OrdinalIgnoreCase); } }

    internal static List<ShelfRename> Plan(string[] paths, string pattern)
    {
        var changes = new List<ShelfRename>();
        for (int i = 0; i < paths.Length; i++)
        {
            var change = new ShelfRename { source = paths[i], directory = Directory.Exists(paths[i]) };
            change.Prepare(pattern, i + 1);
            changes.Add(change);
        }
        foreach (var group in changes.Where(c => c.Changes).GroupBy(c => c.target, StringComparer.OrdinalIgnoreCase))
            if (group.Count() > 1) foreach (var c in group) c.error = "重名";
        foreach (var item in changes.Where(c => c.directory && c.Changes))
            if (paths.Any(p => p.StartsWith(item.source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                item.error = "请与子项分开改名";
        return changes;
    }

    private void Prepare(string pattern, int index)
    {
        string folder = Path.GetDirectoryName(source);
        if (String.IsNullOrEmpty(folder)) { error = "不支持根目录"; return; }
        if (!directory && !File.Exists(source)) { error = "找不到原文件"; return; }
        string extension = directory ? "" : Path.GetExtension(source);
        string original = directory ? Path.GetFileName(source) : Path.GetFileNameWithoutExtension(source);
        string name = pattern.Replace("{序号}", index.ToString("D3")).Replace("{原名}", original);
        if (String.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.EndsWith(".") || name.EndsWith(" ") || name.Length + extension.Length > 255 ||
            Regex.IsMatch(name, @"^(CON|NUL|AUX|PRN|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase))
        {
            error = "名称无效";
            return;
        }
        target = Path.Combine(folder, name + extension);
        if (Changes && (File.Exists(target) || Directory.Exists(target))) error = "目标已存在";
    }

    internal void Apply()
    {
        // 同目录改名，两个 Move 接口都不会替换已有目标。
        if (directory) Directory.Move(source, target);
        else File.Move(source, target);
    }

    internal string After(string path)
    {
        if (String.Equals(source, path, StringComparison.OrdinalIgnoreCase)) return target;
        if (directory && path.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return target + path.Substring(source.Length);
        return path;
    }
}
