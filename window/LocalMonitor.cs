using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

internal static class LocalMonitor
{
    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(IntPtr buffer, ref int bytes, bool sort, int family, int table, uint reserved);

    internal sealed class Listener
    {
        public int pid, port;
        public string host;
    }

    // TCP_TABLE_OWNER_PID_LISTENER 返回系统的本机监听表，读取时不向端口发送请求。
    internal static List<Listener> Listeners()
    {
        var rows = new List<Listener>();
        foreach (int family in new[] { 2, 23 })
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 3, 0);
            if (size < 4) continue;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buffer, ref size, false, family, 3, 0) != 0) continue;
                bool v4 = family == 2;
                int count = Marshal.ReadInt32(buffer);
                for (int i = 0; i < count; i++)
                {
                    var row = IntPtr.Add(buffer, 4 + i * (v4 ? 24 : 56));
                    int pid = Marshal.ReadInt32(row, v4 ? 20 : 52);
                    if (pid <= 4) continue;
                    int offset = v4 ? 8 : 20;
                    int port = Marshal.ReadByte(row, offset) * 256 + Marshal.ReadByte(row, offset + 1);
                    byte[] raw = new byte[v4 ? 4 : 16];
                    Marshal.Copy(IntPtr.Add(row,v4 ? 4 : 0), raw, 0, raw.Length);
                    var address = new IPAddress(raw);
                    string host = IPAddress.Any.Equals(address) || IPAddress.IPv6Any.Equals(address) ? "localhost"
                        : IPAddress.IsLoopback(address) ? v4 ? address.ToString() : "[::1]" : null;
                    if (!rows.Exists(r => r.port == port && r.pid == pid && r.host == host))
                        rows.Add(new Listener { pid = pid, port = port, host = host });
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return rows;
    }

    private class Sample
    {
        public int pid;
        public string name;
        public long memory;
        public double? cpu;
        internal TimeSpan initial;
    }

    private static List<Sample> Processes(HashSet<int> ids)
    {
        var rows = new List<Sample>();
        var elapsed = Stopwatch.StartNew();
        foreach (var p in Process.GetProcesses())
        using (p)
        {
            if (p.Id == 0 || (ids != null && !ids.Contains(p.Id))) continue;
            try
            {
                var row = new Sample { pid = p.Id, name = p.ProcessName, memory = p.WorkingSet64 };
                rows.Add(row);
                row.initial = p.TotalProcessorTime;
            }
            catch (System.ComponentModel.Win32Exception) {}
            catch (InvalidOperationException) {}
        }
        Thread.Sleep(480);
        double time = elapsed.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        foreach (var r in rows)
        {
            try
            {
                using (var p = Process.GetProcessById(r.pid))
                {
                    double usage = (p.TotalProcessorTime-r.initial).TotalMilliseconds*100/time;
                    r.cpu = Math.Round(Math.Max(0,Math.Min(100,usage)),1);
                }
            }
            catch (System.ComponentModel.Win32Exception) {}
            catch (InvalidOperationException) {}
            catch (ArgumentException) {}
        }
        return rows;
    }

    public static object Services()
    {
        var ports = Listeners();
        var processes = Processes(new HashSet<int>(ports.Select(r => r.pid)));
        return (from item in ports join p in processes on item.pid equals p.pid
            orderby item.host == null, item.port
            select new { item.host, item.port, p.pid, p.name, p.cpu, p.memory }).ToArray();
    }

    public static object Health()
    {
        var rows = Processes(null);
        var disks = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => new { d.Name, total = d.TotalSize, free = d.AvailableFreeSpace }).ToArray();
        double? watts = null;
        try
        {
            using (var search = new ManagementObjectSearcher(@"root\WMI", "SELECT Discharging, DischargeRate, Charging, ChargeRate FROM BatteryStatus"))
            using (var batteries = search.Get())
                foreach (ManagementObject battery in batteries)
                using (battery)
                {
                    double rate = Convert.ToBoolean(battery["Discharging"]) ? Convert.ToDouble(battery["DischargeRate"]) : 0;
                    if (Convert.ToBoolean(battery["Charging"])) rate = -Convert.ToDouble(battery["ChargeRate"]);
                    if (Math.Abs(rate) < 500000 && rate != 0) watts = Math.Round(rate / 1000,1);
                }
        }
        catch (ManagementException) {}
        catch (UnauthorizedAccessException) {}
        return new { disks, watts, rows = rows.OrderByDescending(r => r.memory).ToArray() };
    }
}
