using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal static class WebSearch
{
    public static Search.Result MatchShortcut(string input, Search.Shortcut[] links)
    {
        int end = 0;
        while (end < input.Length && !Char.IsWhiteSpace(input[end])) end++;
        string key = input.Substring(0, end).ToLowerInvariant();
        var link = Array.Find(links, a => a.key == key);
        if (key == "ss")
        {
            if (link != null && end == input.Length) return null;
            link = null;
        }
        else if (link == null || link.kind != "web") return null;
        return new Search.Result {
            kind = "web", alias = key, name = link == null ? "默认浏览器搜索" : link.name,
            template = link == null ? null : link.path, path = input.Substring(end).TrimStart()
        };
    }

    public static Search.Result Site(string template)
    {
        template = template.Trim();
        Uri url;
        if (!Uri.TryCreate(template, UriKind.Absolute, out url) ||
            (url.Scheme != "https" && url.Scheme != "http") || url.UserInfo.Length != 0 ||
            !url.GetComponents(UriComponents.PathAndQuery | UriComponents.Fragment, UriFormat.Unescaped).Contains("{q}") ||
            !template.Contains("{q}"))
            throw new ArgumentException("请输入 http 或 https 网址，用 {q} 表示关键词");
        return new Search.Result { kind = "web", name = url.Host, path = template };
    }

    public static ProcessStartInfo Launch(Search.Result item)
    {
        if (item.template != null)
            return new ProcessStartInfo(item.template.Replace("{q}", Uri.EscapeDataString(item.path))) { UseShellExecute = true };

        var browser = new StringBuilder(1024);
        int length = browser.Capacity;
        // ASSOCF_IS_PROTOCOL + ASSOCSTR_EXECUTABLE resolves the current user's HTTPS handler.
        if (AssocQueryString(0x1000, 2, "https", "open", browser, ref length) != 0) return null;
        return Browser(browser.ToString(), item.path);
    }

    internal static ProcessStartInfo Browser(string executable, string query)
    {
        string args;
        switch (Path.GetFileNameWithoutExtension(executable).ToLowerInvariant())
        {
            case "chrome": case "msedge": case "brave": case "vivaldi":
                // The leading "? " asks Chromium to search, even when the text looks like a URL.
                args = GitProcess.Quote("? " + query);
                break;
            case "firefox":
                args = "-search " + GitProcess.Quote(query);
                break;
            default: return null;
        }
        return new ProcessStartInfo(executable, args) { UseShellExecute = false };
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int AssocQueryString(uint flags, uint type, string association, string verb,
        StringBuilder result, ref int length);
}
