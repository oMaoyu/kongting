using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

internal static partial class WifiCatalog
{
    internal sealed class Entry
    {
        public string id, name, security;
        public uint quality;
        public bool connected, secure, saved;
        internal Guid adapter;
        internal string profile, hex;
    }

    public static void Scan()
    {
        WithInterfaces((client, id) => {
            uint error = WlanScan(client, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (error != 0x80342002) Check(error);
        });
    }

    public static Entry[] Read()
    {
        var networks = new List<Entry>();
        WithInterfaces((client, id) => {
            IntPtr available;
            uint error = WlanGetAvailableNetworkList(client, ref id, 0, IntPtr.Zero, out available);
            if (error == 0x80342002) return; // 无线开关已关闭
            Check(error);
            foreach (var item in ReadList<AvailableNetwork>(available))
            {
                string hex = BitConverter.ToString(item.ssid, 0, (int)item.length).Replace("-", "");
                networks.Add(new Entry {
                    id = hex + ":" + item.authentication + ":" + item.cipher,
                    adapter = id, hex = hex, profile = item.profile,
                    name = Decode(item.ssid, (int)item.length), security = Security(item),
                    quality = item.quality, connected = (item.flags & 1) != 0,
                    saved = (item.flags & 2) != 0 && !String.IsNullOrEmpty(item.profile), secure = item.secure != 0
                });
            }
        });
        return networks.GroupBy(n => n.id)
            .Select(g => g.OrderByDescending(n => n.connected).ThenByDescending(n => n.saved).ThenByDescending(n => n.quality).First())
            .OrderByDescending(n => n.connected).ThenByDescending(n => n.quality).ToArray();
    }

    private static string Security(AvailableNetwork network)
    {
        if (network.length == 0 || network.bssType != 1) return null;
        if (network.authentication == 1 && network.cipher == 0 && network.secure == 0) return "open";
        if (network.cipher != 4) return null; // DOT11_CIPHER_ALGO_CCMP
        switch (network.authentication)
        {
            case 4: return "WPAPSK";
            case 7: return "WPA2PSK";
            case 9: return "WPA3SAE";
            default: return null;
        }
    }

    private static void WithInterfaces(Action<IntPtr, Guid> visit)
    {
        IntPtr client;
        uint version;
        Check(WlanOpenHandle(2, IntPtr.Zero, out version, out client));
        try
        {
            IntPtr interfaces;
            Check(WlanEnumInterfaces(client, IntPtr.Zero, out interfaces));
            foreach (var adapter in ReadList<InterfaceInfo>(interfaces))
                visit(client, adapter.id);
        }
        finally { WlanCloseHandle(client, IntPtr.Zero); }
    }

    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static string Decode(byte[] bytes, int length)
    {
        if (length == 0) return "隐藏的网络";
        try { return Utf8.GetString(bytes, 0, length); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(936).GetString(bytes, 0, length); }
    }

    private static void Check(uint code)
    {
        if (code != 0) throw new Win32Exception((int)code);
    }

    // 两种原生列表都以条目数量和当前索引开头，后面紧接连续的结构体。
    private static IEnumerable<T> ReadList<T>(IntPtr list) where T : struct
    {
        try
        {
            int count = Marshal.ReadInt32(list), size = Marshal.SizeOf(typeof(T));
            for (int i = 0; i < count; i++)
                yield return (T)Marshal.PtrToStructure(IntPtr.Add(list, 8 + i * size), typeof(T));
        }
        finally { WlanFreeMemory(list); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct InterfaceInfo
    {
        public Guid id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string description;
        public uint state;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AvailableNetwork
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string profile;
        public uint length;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] ssid;
        public uint bssType, accessPoints, connectable, reason, phyCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public uint[] phyTypes;
        public uint morePhyTypes, quality, secure, authentication, cipher, flags, reserved;
    }

    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr client);
    [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr client, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern uint WlanScan(IntPtr client, ref Guid id, IntPtr ssid, IntPtr data, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanGetAvailableNetworkList(IntPtr client, ref Guid id, uint flags, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr client, IntPtr reserved);
}
