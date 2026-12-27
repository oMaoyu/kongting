using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private readonly int shellMessage = RegisterWindowMessage("SHELLHOOK");
    private readonly Dictionary<int, DateTime> chatAlerts = new Dictionary<int, DateTime>();
    private WindowShown shownCallback;
    private IntPtr shownHook;

    private bool StartChatAlerts()
    {
        bool registered = RegisterShellHookWindow(Handle);
        shownCallback = ChatPopupShown;
        const uint ObjectShow = 0x8002, SkipOwnProcess = 2;
        shownHook = SetWinEventHook(ObjectShow, ObjectShow, IntPtr.Zero, shownCallback, 0, 0, SkipOwnProcess);
        return registered && shownHook != IntPtr.Zero;
    }

    private void StopChatAlerts()
    {
        if (shownCallback == null) return;
        DeregisterShellHookWindow(Handle);
        if (shownHook != IntPtr.Zero) UnhookWinEvent(shownHook);
        shownCallback = null;
    }

    private void ChatShellEvent(int code, IntPtr window)
    {
        const int Flash = 0x8006, Activated = 4, RudeActivated = 0x8004;
        if (code == Flash) NotifyChat(window, false);
        else if (chatAlerts.Count > 0 && (code == Activated || code == RudeActivated))
        {
            int pid;
            GetWindowThreadProcessId(window, out pid);
            if (chatAlerts.Remove(pid)) PublishChatAlerts();
        }
    }

    // 部分客户端自绘右下角通知，不触发任务栏闪烁。只看置顶窗口的位置和进程，不读窗口文字。
    private void ChatPopupShown(IntPtr hook, uint evt, IntPtr window, int obj, int child, uint thread, uint tick)
    {
        if (obj != 0 || child != 0 || window == IntPtr.Zero || !arrange.IsTop(window)) return;
        ChatRect r;
        if (!GetWindowRect(window, out r)) return;
        var area = Screen.FromHandle(window).WorkingArea;
        if (IsChatBanner(Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom), area, GetDpiForWindow(window) / 96.0))
            NotifyChat(window, true);
    }

    internal static bool IsChatBanner(Rectangle box, Rectangle area, double scale)
    {
        return box.Width >= 220 * scale && box.Width <= 480 * scale &&
            box.Height >= 60 * scale && box.Height <= 240 * scale &&
            Math.Abs(area.Right - box.Right) <= 64 * scale && Math.Abs(area.Bottom - box.Bottom) <= 240 * scale;
    }

    internal static string ChatName(string path)
    {
        switch ((Path.GetFileName(path) ?? "").ToLowerInvariant())
        {
            case "qq.exe": return "QQ";
            case "wechat.exe": case "weixin.exe": return "微信";
            default: return null;
        }
    }

    private void NotifyChat(IntPtr window, bool banner)
    {
        if (shownCallback == null || !desktop.Visible || privacyMode || snipping) return;
        int pid;
        GetWindowThreadProcessId(window, out pid);
        string app = ChatName(DockWindows.ImagePath(pid));
        if (app == null) return;
        DateTime previous;
        var now = DateTime.UtcNow;
        if (chatAlerts.TryGetValue(pid, out previous) && (now - previous).TotalSeconds < 3) return;
        chatAlerts[pid] = now;
        PublishChatAlerts();
        if (prefs.island && !savingPower && scene != "game" && !FullScreen.Covers(taskbar.Foreground, Screen.FromPoint(Cursor.Position).Bounds))
            island.Flash(ThemeAt(Cursor.Position), app, "有新消息  ·  点击打开", () => OpenChat(pid, banner ? IntPtr.Zero : window), chat: true);
    }

    private void PublishChatAlerts()
    {
        dock.Core.PostWebMessageAsJson(json.Serialize(new { type = "chatAlerts", pids = chatAlerts.Keys.ToArray() }));
    }

    private async void OpenChat(int pid, IntPtr source)
    {
        try
        {
            int current;
            GetWindowThreadProcessId(source, out current);
            if (current == pid && DockWindows.IsAppWindow(source))
            {
                windows.Read();
                windows.Activate(pid + ":" + source.ToInt64(), false);
                return;
            }
            bool opened = await Task.Run(() => TrayActions.Invoke(backgroundApps.Read(),
                e => e.pid == pid && ChatName(e.path) != null, false));
            if (!opened) OpenDockPopup("tray");
        }
        catch (Exception) { OpenDockPopup("tray"); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ChatRect { public int left, top, right, bottom; }
    private delegate void WindowShown(IntPtr hook, uint evt, IntPtr window, int obj, int child, uint thread, uint tick);
    [DllImport("user32")] private static extern bool RegisterShellHookWindow(IntPtr window);
    [DllImport("user32")] private static extern bool DeregisterShellHookWindow(IntPtr window);
    [DllImport("user32")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WindowShown callback, uint pid, uint thread, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr window, out ChatRect rect);
}
