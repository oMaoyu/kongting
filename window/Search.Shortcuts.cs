using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed partial class Search
{
    const int AliasScore = 5000;
    internal volatile Shortcut[] Shortcuts = new Shortcut[0];
    internal volatile DeskProject[] Projects = new DeskProject[0];

    internal sealed class Shortcut
    {
        public string key, name, path, kind;
        public bool disabled;

        public bool Is(string type, string label, string target)
        {
            return type == kind && String.Equals(type == "app" ? name : path,
                type == "app" ? label : target, StringComparison.OrdinalIgnoreCase);
        }
    }

    public Shortcut[] ChangeShortcut(Shortcut[] current, Result target, string text, bool disabled = false)
    {
        string key = text.Trim().ToLowerInvariant();
        var others = current.Where(a => !a.Is(target.kind, target.name, target.path)).ToList();
        if (key.Length == 0) return others.ToArray();
        if (!Regex.IsMatch(key, @"^\p{L}[\p{L}\d_-]{0,19}$"))
            throw new ArgumentException("以字母或汉字开头，最多 20 位，可用数字、- 和 _");
        if (key == "ss") throw new ArgumentException("ss 已用于默认浏览器搜索");
        var conflict = others.Find(a => !a.disabled && a.key == key);
        if (conflict != null) throw new ArgumentException("这个别名已用于「" + conflict.name + "」");
        var match = new Match(key);
        if (Commands.Any(command => command.Any(s => s.Replace(" ", "").Equals(key, StringComparison.OrdinalIgnoreCase)))
            || Apps.Names.Any(n => match.Score(n, "", true) >= 1500) || SpecialQuery(key) != null)
            throw new ArgumentException("已有同名命令或应用，请换一个别名");
        others.Add(new Shortcut { key = key, name = target.name, path = target.path, kind = target.kind, disabled = disabled });
        return others.OrderBy(a => a.key).ToArray();
    }

    private void AddProjects(List<Result> best, string input, Shortcut shortcut)
    {
        var parts = input.Split(new[] { ' ', '\t', '　' }, 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;
        bool desk = parts[0] == "项目" || parts[0] == "工作台";
        bool dev = parts[0] == "开发" || parts[0].Equals("dev", StringComparison.OrdinalIgnoreCase);
        string term = desk || dev ? (parts.Length == 1 ? "" : parts[1].Trim()) : input;
        if (!desk && !dev && term.Length < 2) return;
        var match = new Match(term);
        string kind = dev ? "workspace" : "deskProject";
        foreach (var p in Projects)
        {
            if (dev && p.path == p.repo || shortcut != null && shortcut.Is(kind, p.name, p.path)) continue;
            int score = match.Score(p.name, "", false);
            if (term.Length > 0 && score == 0) continue;
            if (desk || dev) score += term.Length == 0 ? 1300 : 1650;
            else if (score >= 1450) score = 1510;
            else score += 45;
            Add(best, score, p.name, p.path, kind);
        }
    }
}
