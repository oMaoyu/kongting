using System;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

internal sealed partial class SystemStatus : IDisposable
{
    private IMMDeviceEnumerator audio;
    private long lastIdle, lastTotal;
    private volatile string connection = "unknown";

    public SystemStatus()
    {
        NetworkChange.NetworkAddressChanged += NetworkChanged;
        Task.Run(() => connection = ReadNetwork());
    }

    // 网卡枚举可能耗时数十毫秒，网络变更通知在线程池上处理。
    private void NetworkChanged(object sender, EventArgs e)
    {
        connection = ReadNetwork();
    }

    public object Read(bool opening = false)
    {
        if (opening)
        {
            lastTotal = 0;
            // 切换首选网络时地址可能不变。先展示缓存，再在后台复核连接类型。
            Task.Run(() => connection = ReadNetwork());
        }
        bool muted = false;
        int? volume = null;
        try
        {
            WithOutput(endpoint => {
                muted = endpoint.GetMute();
                volume = (int)Math.Round(endpoint.GetMasterVolumeLevelScalar() * 100);
            });
        }
        catch (COMException) { /* 没有可用的默认输出时仍显示其他状态。 */ }
        var ram = new MemoryStatus { size = Marshal.SizeOf(typeof(MemoryStatus)) };
        PowerStatus power;
        bool hasBattery = GetSystemPowerStatus(out power) && power.flags != 128 && power.percent <= 100;
        return new {
            network = connection,
            volume, muted,
            battery = hasBattery ? (int?)power.percent : null,
            powerState = hasBattery ? PowerState(power.ac, power.flags, power.percent) : null,
            cpu = ReadCpu(),
            memory = GlobalMemoryStatusEx(ref ram) ? (int?)ram.load : null
        };
    }

    private int? ReadCpu()
    {
        long idle, kernel, user;
        if (!GetSystemTimes(out idle, out kernel, out user)) return null;
        // Windows 返回的内核时间已包含空闲时间。
        long total = kernel + user;
        long elapsed = total - lastTotal;
        long busy = elapsed - (idle - lastIdle);
        bool sampled = lastTotal != 0 && elapsed > 0;
        lastTotal = total;
        lastIdle = idle;
        return sampled ? (int?)Math.Round(100.0 * busy / elapsed) : null;
    }

    internal static string PowerState(byte ac, byte flags, byte percent)
    {
        if (ac == 0) return "battery";
        // 接上电源后可能因电池保护而暂停充电，255 表示系统没提供电池标志。
        if (flags != 255 && (flags & 8) != 0) return "charging";
        if (ac == 1) return percent == 100 ? "full" : "plugged";
        return "unknown";
    }

    private static readonly MethodInfo GetProfile = Type.GetType(
        "Windows.Networking.Connectivity.NetworkInformation, Windows.Networking.Connectivity, ContentType=WindowsRuntime")
        .GetMethod("GetInternetConnectionProfile");

    private static string ReadNetwork()
    {
        try
        {
            object profile = GetProfile.Invoke(null, null);
            if (profile == null) return "offline";
            object adapter = profile.GetType().GetProperty("NetworkAdapter").GetValue(profile);
            if (adapter != null)
            {
                var type = (NetworkInterfaceType)Convert.ToInt32(adapter.GetType().GetProperty("IanaInterfaceType").GetValue(adapter));
                string kind = NetworkKind(type);
                if (kind != null) return kind;
            }
            // VPN 可能占用首选连接，改看已连接且配置了网关的底层网卡。
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.OperationalStatus != OperationalStatus.Up) continue;
                string kind = NetworkKind(card.NetworkInterfaceType);
                if (kind != null && card.GetIPProperties().GatewayAddresses.Count > 0) return kind;
            }
            return "other";
        }
        catch (TargetInvocationException) { return "unknown"; }
        catch (NetworkInformationException) { return "unknown"; }
    }

    internal static string NetworkKind(NetworkInterfaceType type)
    {
        switch (type)
        {
            case NetworkInterfaceType.Wireless80211: return "wifi";
            case NetworkInterfaceType.Ethernet:
            case NetworkInterfaceType.GigabitEthernet:
            case NetworkInterfaceType.FastEthernetFx:
            case NetworkInterfaceType.FastEthernetT: return "wired";
            default: return null;
        }
    }

    public void Dispose()
    {
        CloseMixer();
        NetworkChange.NetworkAddressChanged -= NetworkChanged;
        if (audio != null) Marshal.ReleaseComObject(audio);
        audio = null;
    }

    internal static bool OnBattery()
    {
        PowerStatus state;
        return GetSystemPowerStatus(out state) && state.ac == 0 && state.flags != 128;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte ac, flags, percent, saver;
        public int remaining, full;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public int size, load;
        public ulong total, available, pageTotal, pageAvailable, virtualTotal, virtualAvailable, extended;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
