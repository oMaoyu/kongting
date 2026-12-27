using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UIAutomationClient;

internal static class TrayActions
{
    public static bool Invoke(TrayCatalog catalog, string id, bool context)
    {
        return Invoke(catalog.Read(), e => e.id == id, context);
    }

    internal static bool Invoke(List<TrayCatalog.Entry> entries, Func<TrayCatalog.Entry, bool> matches, bool context)
    {
        var selected = entries.FirstOrDefault(matches);
        if (selected == null) return false;
        var group = entries.Where(e => e.promoted == selected.promoted).ToList();
        var target = Find(group, selected);
        if (target == null) return false;

        if (context) ((IUIAutomationElement3)target).ShowContextMenu();
        else
        {
            var action = target.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId) as IUIAutomationInvokePattern;
            if (action == null) return false;
            action.Invoke();
        }
        return true;
    }

    // Windows 11 的折叠区共用同一个屏幕坐标。要从 XAML 子窗口找按钮，不能向该坐标发点击。
    internal static IUIAutomationElement Find(List<TrayCatalog.Entry> group, TrayCatalog.Entry selected)
    {
        string root = selected.promoted ? "Shell_TrayWnd" : "TopLevelWindowForOverflowXamlIsland";
        var hwnd = FindWindow(root, null);
        if (hwnd == IntPtr.Zero) return null;
        var bridge = FindWindowEx(hwnd, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
        if (bridge == IntPtr.Zero) return null;
        var ui = new CUIAutomation();
        var buttons = ui.ElementFromHandle(bridge).FindAll(TreeScope.TreeScope_Descendants,
            ui.CreatePropertyCondition(UIA_PropertyIds.UIA_AutomationIdPropertyId, "NotifyItemIcon"));
        if (selected.promoted && selected.number > 0)
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                var button = buttons.GetElement(i);
                var rect = button.CurrentBoundingRectangle;
                if (rect.left <= selected.centerX && selected.centerX < rect.right) return button;
            }
            return null;
        }
        var names = Enumerable.Range(0, buttons.Length).Select(i => buttons.GetElement(i).CurrentName ?? "").ToArray();
        int index = MatchButton(group, names, selected);
        return index < 0 ? null : buttons.GetElement(index);
    }

    internal static int MatchButton(List<TrayCatalog.Entry> group, string[] names, TrayCatalog.Entry selected)
    {
        var apps = group.Select(e => Path.GetFileNameWithoutExtension(e.path).Replace(" ", "")).ToArray();
        var matches = new int[group.Count];
        for (int i = 0; i < group.Count; i++)
        {
            var tip = group[i].tip;
            matches[i] = -1;
            if (tip.Length > 0 && group.Count(e => e.tip == tip) == 1 && names.Count(n => n == tip) == 1)
                matches[i] = Array.IndexOf(names, tip);
            else if (apps[i].Length >= 2 && apps.Count(a => String.Equals(a, apps[i], StringComparison.OrdinalIgnoreCase)) == 1)
            {
                var app = apps[i];
                Predicate<string> starts = n => StartsWithApp(n, app);
                int first = Array.FindIndex(names, starts);
                if (first >= 0 && first == Array.FindLastIndex(names, starts)) matches[i] = first;
            }
        }
        int index = group.IndexOf(selected);
        if (matches[index] >= 0) return matches.Count(m => m == matches[index]) == 1 ? matches[index] : -1;
        if (group.Any(e => !e.ordered)) return -1;

        // 系统可能多出没有图标快照的按钮。只在相邻已识别按钮之间数量一致时按顺序定位。
        int start = 0, firstButton = 0;
        for (int i = 0; i < matches.Length; i++)
        {
            if (matches[i] < 0) continue;
            if (matches[i] < firstButton) return -1;
            if (i > index) return matches[i] - firstButton == i - start ? firstButton + index - start : -1;
            firstButton = matches[i] + 1;
            start = i + 1;
        }
        return names.Length - firstButton == group.Count - start ? firstButton + index - start : -1;
    }

    private static bool StartsWithApp(string label, string app)
    {
        int pos = 0;
        foreach (char c in app)
        {
            while (pos < label.Length && Char.IsWhiteSpace(label[pos])) pos++;
            if (pos == label.Length || Char.ToUpperInvariant(label[pos++]) != Char.ToUpperInvariant(c)) return false;
        }
        return pos == label.Length || !Char.IsLetterOrDigit(label[pos]);
    }

    [DllImport("user32")] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32")] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr last, string cls, string title);
}
