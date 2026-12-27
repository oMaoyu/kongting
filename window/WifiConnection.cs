using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Xml.Linq;

internal static partial class WifiCatalog
{
    internal sealed class JoinResult
    {
        public bool connected;
        public string message;
    }

    public static JoinResult Join(Entry network, bool useSaved, string password, bool remember)
    {
        try
        {
            if (network.connected || (useSaved && !network.saved))
                return new JoinResult { message = "请返回列表重新选择网络" };
            var request = new ConnectionParameters {
                mode = useSaved ? 0u : 1u, // 已有配置或仅在内存中传递的临时配置
                profile = useSaved ? network.profile : TemporaryProfile(network, password),
                bssType = 1
            };
            uint version;
            IntPtr client;
            Check(WlanOpenHandle(2, IntPtr.Zero, out version, out client));
            try
            {
                Guid adapter = network.adapter;
                Check(WlanConnect(client, ref adapter, ref request, IntPtr.Zero));
                // 接口返回成功只代表请求已受理，认证完成后才可保存本次连接。
                if (!WaitForConnection(client, adapter, network.hex))
                    return new JoinResult { message = "未能连接，请检查网络信号和密码" };
                if (remember && !useSaved)
                {
                    string name = network.saved ? network.profile : network.name;
                    const uint CurrentUser = 2;
                    uint error = WlanSaveTemporaryProfile(client, ref adapter, name, IntPtr.Zero,
                        CurrentUser, network.saved, IntPtr.Zero);
                    if (error != 0) return new JoinResult { connected = true, message = "已连接，但未能保存网络" };
                }
                return new JoinResult { connected = true, message = "已连接" };
            }
            finally { WlanCloseHandle(client, IntPtr.Zero); }
        }
        catch (ArgumentException error) { return new JoinResult { message = error.Message }; }
        catch (Win32Exception error)
        {
            return new JoinResult { message = error.NativeErrorCode == 5
                ? "系统未允许连接此网络" : "连接失败，请检查 Wi-Fi 和密码" };
        }
    }

    internal static string TemporaryProfile(Entry network, string password)
    {
        if (network.security == null) throw new ArgumentException("此网络需要预先配置");
        XNamespace ns = "http://www.microsoft.com/networking/WLAN/profile/v1";
        var security = new XElement(ns + "security",
            new XElement(ns + "authEncryption",
                new XElement(ns + "authentication", network.security),
                new XElement(ns + "encryption", network.secure ? "AES" : "none"),
                new XElement(ns + "useOneX", false)));
        if (network.secure)
        {
            bool hexKey = network.security != "WPA3SAE" && password.Length == 64 && password.All(Uri.IsHexDigit);
            if (!hexKey && (password.Length < 8 || password.Length > 63 || password.Any(c => c < 32 || c > 126)))
                throw new ArgumentException("请输入 8–63 位英文、数字或半角符号");
            security.Add(new XElement(ns + "sharedKey",
                new XElement(ns + "keyType", hexKey ? "networkKey" : "passPhrase"),
                new XElement(ns + "protected", false),
                new XElement(ns + "keyMaterial", password)));
        }
        return new XElement(ns + "WLANProfile",
            new XElement(ns + "name", "Kutei-" + network.hex),
            new XElement(ns + "SSIDConfig", new XElement(ns + "SSID", new XElement(ns + "hex", network.hex))),
            new XElement(ns + "connectionType", "ESS"),
            new XElement(ns + "connectionMode", "manual"),
            new XElement(ns + "MSM", security)).ToString(SaveOptions.DisableFormatting);
    }

    private static bool WaitForConnection(IntPtr client, Guid adapter, string hex)
    {
        const uint CurrentConnection = 7, NotConnected = 5023;
        for (int i = 0; i < 40; i++)
        {
            Thread.Sleep(400);
            IntPtr data;
            uint size;
            uint error = WlanQueryInterface(client, ref adapter, CurrentConnection, IntPtr.Zero, out size, out data, IntPtr.Zero);
            if (error == NotConnected) continue;
            Check(error);
            try
            {
                var active = (ConnectionInfo)Marshal.PtrToStructure(data, typeof(ConnectionInfo));
                if (active.state == 1 && BitConverter.ToString(active.ssid, 0, (int)active.length).Replace("-", "") == hex)
                    return true;
            }
            finally { WlanFreeMemory(data); }
        }
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ConnectionParameters
    {
        public uint mode;
        [MarshalAs(UnmanagedType.LPWStr)] public string profile;
        public IntPtr ssid, desiredBssids;
        public uint bssType, flags;
    }

    // WLAN_CONNECTION_ATTRIBUTES 到 wlanAssociationAttributes.dot11Ssid 为止。
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ConnectionInfo
    {
        public uint state, mode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string profile;
        public uint length;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] ssid;
    }

    [DllImport("wlanapi.dll")] private static extern uint WlanConnect(IntPtr client, ref Guid id,
        ref ConnectionParameters parameters, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanQueryInterface(IntPtr client, ref Guid id,
        uint opcode, IntPtr reserved, out uint size, out IntPtr data, IntPtr opcodeType);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint WlanSaveTemporaryProfile(IntPtr client, ref Guid id, string name,
        IntPtr permissions, uint flags, bool overwrite, IntPtr reserved);
}
