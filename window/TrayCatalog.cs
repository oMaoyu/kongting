using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal sealed class TrayCatalog
{
    internal sealed class Entry
    {
        public string id, icon, tip, path;
        public Guid guid;
        public int pid, centerX, number, orderIndex = Int32.MaxValue;
        public bool promoted;
        public bool ordered { get { return orderIndex != Int32.MaxValue; } }
    }

    public List<Entry> Read()
    {
        var entries = new List<Entry>();
        using (var settings = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
        {
            if (settings == null) return entries;
            var order = new Dictionary<string, int>();
            var ids = settings.GetValue("UIOrderList") as byte[];
            if (ids != null)
                for (int i = 0; i + 8 <= ids.Length; i += 8)
                    order[BitConverter.ToUInt64(ids, i).ToString()] = i;

            var owners = WindowsByProcess().ToLookup(p => DockWindows.ImagePath(p.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var id in settings.GetSubKeyNames())
            using (var key = settings.OpenSubKey(id))
            {
                if (key == null) continue;
                string path = ExpandPath(key.GetValue("ExecutablePath") as string);
                if (path == null) continue;
                var live = FindOwners(key, owners[path]).OrderBy(e => e.centerX).ToList();
                if (live.Count == 0) continue;
                var png = key.GetValue("IconSnapshot") as byte[];
                if (png == null || png.Length < 8 || BitConverter.ToUInt32(png, 0) != 0x474E5089) continue;
                foreach (var entry in live)
                {
                    entry.id = id + ":" + entry.id;
                    entry.path = path;
                    if (order.ContainsKey(id)) entry.orderIndex = order[id];
                    entry.icon = "data:image/png;base64," + Convert.ToBase64String(png);
                    entry.tip = key.GetValue("InitialTooltip") as string ?? "";
                    entry.promoted = Object.Equals(key.GetValue("IsPromoted"), 1);
                    if (live.Count > 1) entry.number = live.IndexOf(entry) + 1;
                    entries.Add(entry);
                }
            }
            return entries.OrderByDescending(e => e.promoted)
                .ThenBy(e => e.orderIndex).ToList();
        }
    }

    internal static string ExpandPath(string path)
    {
        if (String.IsNullOrEmpty(path)) return null;
        if (path[0] != '{') return Path.IsPathRooted(path) ? path : null;
        int end = path.IndexOf('}');
        Guid folder;
        if (end < 0 || !Guid.TryParse(path.Substring(0, end + 1), out folder)) return null;
        IntPtr root;
        if (SHGetKnownFolderPath(ref folder, 0x4000, IntPtr.Zero, out root) != 0) return null;
        try { return Marshal.PtrToStringUni(root) + path.Substring(end + 1); }
        finally { Marshal.FreeCoTaskMem(root); }
    }

    private static Dictionary<int, List<IntPtr>> WindowsByProcess()
    {
        var result = new Dictionary<int, List<IntPtr>>();
        Visit collect = (window, unused) => {
            int pid;
            GetWindowThreadProcessId(window, out pid);
            List<IntPtr> windows;
            if (!result.TryGetValue(pid, out windows)) result.Add(pid, windows = new List<IntPtr>());
            windows.Add(window);
            return true;
        };
        EnumWindows(collect, IntPtr.Zero);
        // 有些托盘应用只注册了消息窗口，EnumWindows 不包含这类窗口。
        IntPtr h = IntPtr.Zero;
        while ((h = FindWindowEx(new IntPtr(-3), h, null, null)) != IntPtr.Zero)
            collect(h, IntPtr.Zero);
        return result;
    }

    private static IEnumerable<Entry> FindOwners(RegistryKey key, IEnumerable<KeyValuePair<int, List<IntPtr>>> candidates)
    {
        var icon = new Identifier { Size = (uint)Marshal.SizeOf(typeof(Identifier)) };
        Rect r;
        if (Guid.TryParse(key.GetValue("IconGuid") as string, out icon.Guid) && icon.Guid != Guid.Empty)
        {
            // 按 GUID 查询时 Shell 忽略 HWND。多个候选进程时不猜测 PID。
            if (IsLive(ref icon, out r))
                yield return new Entry { id = "guid", guid = icon.Guid, pid = candidates.Count() == 1 ? candidates.First().Key : 0,
                    centerX = (r.Left + r.Right) / 2 };
            yield break;
        }
        var uid = key.GetValue("UID");
        if (!(uid is int)) yield break;
        icon.Id = unchecked((uint)(int)uid);
        foreach (var process in candidates)
        foreach (var h in process.Value)
        {
            icon.Window = h;
            // 多个 QQ 实例可共用同一个 UID，每个窗口各有一个托盘按钮。
            if (IsLive(ref icon, out r))
                yield return new Entry { id = h.ToInt64().ToString(), pid = process.Key, centerX = (r.Left + r.Right) / 2 };
        }
    }

    private static bool IsLive(ref Identifier icon, out Rect r)
    {
        return Shell_NotifyIconGetRect(ref icon, out r) == 0 && r.Right > r.Left && r.Bottom > r.Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Identifier { public uint Size; public IntPtr Window; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool Visit(IntPtr window, IntPtr data);
    [DllImport("user32")] private static extern bool EnumWindows(Visit callback, IntPtr data);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string cls, string title);
    [DllImport("shell32")] private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, IntPtr token, out IntPtr path);
    [DllImport("shell32")] private static extern int Shell_NotifyIconGetRect(ref Identifier icon, out Rect rect);
}
