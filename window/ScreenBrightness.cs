using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class ScreenBrightness
{
    internal sealed class Display
    {
        public string id, name;
        public int value;
        internal Action<int> apply;
    }

    private static Display[] available = new Display[0];

    internal static Display[] Read()
    {
        var displays = new List<Display>();
        try { ReadPanels(displays); }
        catch (ManagementException) { }
        catch (UnauthorizedAccessException) { }
        catch (COMException) { }

        var screens = Screen.AllScreens;
        if (displays.Count == 0 || screens.Length > 1)
        {
            int number = 0;
            foreach (var screen in screens)
            {
                var monitor = MonitorFromPoint(screen.Bounds.Location, 0);
                VisitPhysical(monitor, (handle, index) => {
                    uint caps, temperatures, low, current, high;
                    const uint Brightness = 2;
                    if (!GetMonitorCapabilities(handle, out caps, out temperatures) || (caps & Brightness) == 0) return;
                    if (!GetMonitorBrightness(handle, out low, out current, out high) ||
                        high <= low || current < low || current > high) return;
                    displays.Add(new Display {
                        id = "ddc:" + monitor.ToInt64() + ":" + index,
                        name = "外接显示器 " + (++number),
                        value = (int)Math.Round(100.0 * (current - low) / (high - low)),
                        apply = percent => SetExternal(monitor, index, low + (uint)Math.Round((high - low) * (percent / 100.0)))
                    });
                });
            }
        }
        available = displays.ToArray();
        return available;
    }

    internal static void Set(string id, int percent)
    {
        var display = Array.Find(available, d => d.id == id);
        if (display == null) throw new InvalidOperationException("屏幕已断开，请重新打开亮度面板");
        display.apply(Math.Max(0, Math.Min(100, percent)));
    }

    private static void ReadPanels(List<Display> displays)
    {
        var methods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var query = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE"))
        using (var result = query.Get())
            foreach (ManagementObject item in result)
            using (item)
                methods[(string)item["InstanceName"]] = item.Path.Path;

        if (methods.Count == 0) return;
        using (var query = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightness WHERE Active = TRUE"))
        using (var result = query.Get())
        {
            foreach (ManagementObject item in result)
            using (item)
            {
                string instance = (string)item["InstanceName"], path;
                if (!methods.TryGetValue(instance, out path)) continue;
                var levels = (byte[])item["Level"];
                if (levels == null || levels.Length < 2) continue;
                displays.Add(new Display {
                    id = "panel:" + instance.GetHashCode().ToString("X8"),
                    name = methods.Count == 1 ? "内置屏幕" : "内置屏幕 " + (displays.Count + 1),
                    value = (byte)item["CurrentBrightness"],
                    apply = percent => {
                        // 有些背光控制器只接受设备列出的离散档位。
                        byte level = levels.OrderBy(v => Math.Abs(v - percent)).First();
                        using (var panel = new ManagementObject(path))
                        {
                            var status = panel.InvokeMethod("WmiSetBrightness", new object[] { 0u, level });
                            if (Convert.ToUInt32(status) != 0) throw new InvalidOperationException("无法调节内置屏幕亮度");
                        }
                    }
                });
            }
        }
    }

    private static void SetExternal(IntPtr monitor, int index, uint value)
    {
        bool updated = false;
        VisitPhysical(monitor, (handle, i) => {
            if (i == index) updated = SetMonitorBrightness(handle, value);
        });
        if (!updated) throw new InvalidOperationException("请检查显示器连接及 DDC/CI 设置");
    }

    // 物理显示器句柄只在本次操作中使用，面板收起后不占用设备资源。
    private static void VisitPhysical(IntPtr monitor, Action<IntPtr, int> visit)
    {
        uint count;
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out count) || count == 0) return;
        var monitors = new PhysicalMonitor[count];
        if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, monitors)) return;
        try
        {
            for (int i = 0; i < monitors.Length; i++) visit(monitors[i].handle, i);
        }
        finally { DestroyPhysicalMonitors(count, monitors); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string description;
    }

    [DllImport("user32")] private static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("dxva2")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
    [DllImport("dxva2")] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PhysicalMonitor[] monitors);
    [DllImport("dxva2")] private static extern bool DestroyPhysicalMonitors(uint count, PhysicalMonitor[] monitors);
    [DllImport("dxva2")] private static extern bool GetMonitorCapabilities(IntPtr handle, out uint capabilities, out uint temperatures);
    [DllImport("dxva2")] private static extern bool GetMonitorBrightness(IntPtr handle, out uint min, out uint current, out uint max);
    [DllImport("dxva2")] private static extern bool SetMonitorBrightness(IntPtr handle, uint value);
}
