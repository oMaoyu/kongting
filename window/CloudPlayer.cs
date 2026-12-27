using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Text;
using UIAutomationClient;
using Element = UIAutomationClient.IUIAutomationElement;
using Property = UIAutomationClient.UIA_PropertyIds;
using Control = UIAutomationClient.UIA_ControlTypeIds;

internal sealed class QueueView
{
    public int total;
    public List<string> rows = new List<string>();
    public int current = -1;
}

internal sealed class CloudPlayer
{
    private const TreeScope Children = TreeScope.TreeScope_Children, Descendants = TreeScope.TreeScope_Descendants;
    private const string PlayId = "btn_pc_minibar_play";
    private readonly IUIAutomation ui = new CUIAutomation();
    private readonly IUIAutomationCacheRequest properties;
    private Element bar, document;
    private IntPtr window;
    public bool Connected { get { return bar != null; } }

    public CloudPlayer()
    {
        properties = ui.CreateCacheRequest();
        properties.AddProperty(Property.UIA_NamePropertyId);
        properties.AddProperty(Property.UIA_ControlTypePropertyId);
        properties.AddProperty(Property.UIA_AutomationIdPropertyId);
    }

    public MediaState Read()
    {
        if (bar == null && !Connect()) return null;
        if (bar == null) return WindowTrack();
        var items = Items(bar).ToList();
        var play = items.FirstOrDefault(e => e.CachedAutomationId == PlayId);
        if (play == null) { bar = null; return null; }
        var text = items.TakeWhile(e => e.CachedControlType != Control.UIA_ButtonControlTypeId)
            .Where(e => e.CachedControlType == Control.UIA_TextControlTypeId || e.CachedControlType == Control.UIA_HyperlinkControlTypeId)
            .Select(e => e.CachedName).ToArray();
        if (text.Length == 0) return null;
        return new MediaState { title = text[0], artist = String.Concat(text.Skip(1)), playing = play.CachedName == "pause" };
    }

    public bool Invoke(string action)
    {
        IUIAutomationCondition target;
        switch (action)
        {
            case "toggle": target = ui.CreatePropertyCondition(Property.UIA_AutomationIdPropertyId, PlayId); break;
            case "previous": target = Named("pre"); break;
            case "next": target = Named("next"); break;
            case "queue": target = Named("playlist"); break;
            default: return false;
        }
        var button = bar.FindFirst(Children, target);
        if (button == null) return false;
        // 最小化时 UIA Invoke 不可用，网易云的 MSAA 默认动作仍然有效。
        var legacy = button.GetCurrentPattern(UIA_PatternIds.UIA_LegacyIAccessiblePatternId) as IUIAutomationLegacyIAccessiblePattern;
        if (legacy == null) return false;
        legacy.GetIAccessible().accDoDefaultAction(0);
        return true;
    }

    public QueueView Queue(bool showInClient)
    {
        if (showInClient)
        {
            ShowWindowAsync(window, IsIconic(window) ? 9 : 5);
            SetForegroundWindow(window);
        }
        Element popup = FindQueue();
        if (popup == null && !Invoke("queue")) return null;
        if (showInClient) return null;
        Element table = null;
        for (int i = 0; i < 5 && table == null; i++)
        {
            if (popup == null) { Thread.Sleep(100); popup = FindQueue(); }
            if (popup != null) table = popup.FindFirst(Descendants,
                ui.CreatePropertyCondition(Property.UIA_ControlTypePropertyId, Control.UIA_TableControlTypeId));
            if (popup != null && table == null) Thread.Sleep(100);
        }
        if (table == null) return null;
        var view = new QueueView();
        Int32.TryParse(Items(popup).Skip(1).Select(x => x.CachedName).FirstOrDefault(), out view.total);
        // 客户端虚拟列表只渲染滚动位置附近的曲目。
        foreach (var row in Items(table))
        {
            string label = row.CachedName;
            if (String.IsNullOrWhiteSpace(label)) continue;
            if (label.StartsWith("pause ") || label.StartsWith("play ")) view.current = view.rows.Count;
            view.rows.Add(Regex.Replace(label, @"^(pause|play) | (Tag: VIP|jymaster|sq|hires)\b| \d+:\d\d$", "").Trim());
        }
        return view;
    }

    private Element FindQueue()
    {
        var dialogs = document.FindAll(Children, ui.CreatePropertyCondition(Property.UIA_ControlTypePropertyId, Control.UIA_CustomControlTypeId));
        for (int i = 0; i < dialogs.Length; i++)
        {
            var popup = dialogs.GetElement(i);
            if (popup.FindFirst(Children, Named("播放列表")) != null) return popup;
        }
        return null;
    }

    private bool Connect()
    {
        window = IntPtr.Zero;
        // 收到托盘后 MainWindowHandle 为零，播放栏仍在原窗口里。
        while ((window = FindWindowEx(IntPtr.Zero, window, "OrpheusBrowserHost", null)) != IntPtr.Zero)
        {
            int pid;
            GetWindowThreadProcessId(window, out pid);
            using (var process = Process.GetProcessById(pid))
                if (process.ProcessName != "cloudmusic") continue;
            if (IsIconic(window) || !IsWindowVisible(window)) return true;
            var root = ui.ElementFromHandle(window);
            var play = root.FindFirst(Descendants, ui.CreatePropertyCondition(Property.UIA_AutomationIdPropertyId, PlayId));
            if (play == null) continue;
            bar = ui.ControlViewWalker.GetParentElement(play);
            document = ui.ControlViewWalker.GetParentElement(bar);
            return true;
        }
        return false;
    }

    private MediaState WindowTrack()
    {
        var title = new StringBuilder(1024);
        GetWindowText(window, title, title.Capacity);
        string text = title.ToString();
        int separator = text.IndexOf(" - ", StringComparison.Ordinal);
        if (separator < 1) return null;
        return new MediaState { title = text.Substring(0, separator), artist = text.Substring(separator + 3) };
    }

    private IUIAutomationCondition Named(string name)
    {
        return ui.CreatePropertyCondition(Property.UIA_NamePropertyId, name);
    }

    private IEnumerable<Element> Items(Element parent)
    {
        var items = parent.FindAllBuildCache(Children, ui.CreateTrueCondition(), properties);
        for (int i = 0; i < items.Length; i++) yield return items.GetElement(i);
    }

    [DllImport("user32")] static extern IntPtr FindWindowEx(IntPtr root, IntPtr prev, string cls, string title);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr hwnd);
}
