using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class AppUsage
{
    string path;
    volatile Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    volatile HashSet<string> pins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Pins { get { return pins; } }

    public void TogglePin(string name)
    {
        var next = new HashSet<string>(pins, StringComparer.OrdinalIgnoreCase);
        if (!next.Remove(name)) next.Add(name);
        File.WriteAllLines(path + ".pins", next);
        pins = next;
    }

    public Dictionary<string, int> Counts { get { return counts; } }

    public void Load(string filePath)
    {
        path = filePath;
        var next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(path + ".pins")) pins = new HashSet<string>(File.ReadAllLines(path + ".pins"), StringComparer.OrdinalIgnoreCase);
            if (File.Exists(path))
                foreach (string line in File.ReadLines(path))
                {
                    int tab = line.IndexOf('\t'), n;
                    if (tab > 0 && tab < line.Length - 1 && Int32.TryParse(line.Substring(0, tab), out n) && n > 0)
                        next[line.Substring(tab + 1)] = Math.Min(n, 10000);
                }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        counts = next;
    }

    public void Record(string name)
    {
        // 搜索线程仍可使用上一份统计。
        var next = new Dictionary<string, int>(counts, StringComparer.OrdinalIgnoreCase);
        int n;
        next.TryGetValue(name, out n);
        next[name] = Math.Min(n + 1, 10000);
        counts = next;
        if (path == null) return;
        try
        {
            File.WriteAllLines(path, next.Select(pair => pair.Value + "\t" + pair.Key));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
