using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

internal static class BluetoothBattery
{
    private static readonly PropertyKey ContainerId = new PropertyKey("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C", 2);
    private static readonly PropertyKey BluetoothLevel = new PropertyKey("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
    private static readonly PropertyKey BatteryLife = new PropertyKey("49CD1F76-5626-4B17-A4E8-18B4AA1A2213", 10);
    private static readonly Regex Mac = new Regex(@"(?:\\DEV_|_DEV_|&BLUETOOTHDEVICE_|&0&)([0-9A-F]{12})(?:\\|_|&|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static Dictionary<ulong, int> Read()
    {
        Dictionary<Guid, ulong> addresses;
        return Read(out addresses);
    }

    internal static Dictionary<ulong, int> Read(out Dictionary<Guid, ulong> addresses)
    {
        addresses = new Dictionary<Guid, ulong>();
        var levels = new Dictionary<ulong, int>();
        var containers = new Dictionary<Guid, int>();
        foreach (string id in BluetoothNodes())
        {
            uint node;
            if (CM_Locate_DevNodeW(out node, id, 0) != 0) continue;
            Guid container = DeviceContainer(node);
            ulong address = Address(id);
            // 双模耳机的低功耗服务和经典音频服务可能共用一个容器。
            if (container != Guid.Empty && address != 0 &&
                (!addresses.ContainsKey(container) || id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase)))
                addresses[container] = address;

            int? level = Percent(node, BluetoothLevel) ?? Percent(node, BatteryLife);
            if (!level.HasValue) continue;
            if (address != 0) levels[address] = level.Value;
            if (container != Guid.Empty) containers[container] = level.Value;
        }
        // 有的驱动仅在服务子节点上报告电量，该节点的实例路径没有蓝牙地址。
        foreach (var entry in containers)
        {
            ulong address;
            if (addresses.TryGetValue(entry.Key, out address) && !levels.ContainsKey(address))
                levels[address] = entry.Value;
        }
        return levels;
    }

    private static IEnumerable<string> BluetoothNodes()
    {
        const uint Present = 0x100;
        uint size;
        if (CM_Get_Device_ID_List_SizeW(out size, null, Present) != 0) yield break;
        var ids = new char[size];
        if (CM_Get_Device_ID_ListW(null, ids, size, Present) != 0) yield break;
        foreach (var id in new string(ids).Split('\0'))
            if (id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) yield return id;
    }

    internal static ulong Address(string id)
    {
        var match = Mac.Match(id);
        return match.Success ? UInt64.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
    }

    private static Guid DeviceContainer(uint node)
    {
        var key = ContainerId;
        var bytes = new byte[16];
        uint size = 16, type;
        return CM_Get_DevNode_PropertyW(node, ref key, out type, bytes, ref size, 0) == 0 && type == 13
            ? new Guid(bytes) : Guid.Empty;
    }

    private static int? Percent(uint node, PropertyKey key)
    {
        var bytes = new byte[4];
        uint size = 4, type;
        if (CM_Get_DevNode_PropertyW(node, ref key, out type, bytes, ref size, 0) != 0) return null;
        if (type != 3 && type != 5 && type != 7) return null; // BYTE、UINT16、UINT32
        uint value = BitConverter.ToUInt32(bytes, 0);
        return value <= 100 ? (int?)value : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid format;
        public uint id;
        public PropertyKey(string guid, uint number) { format = new Guid(guid); id = number; }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, [Out] byte[] data, ref uint size, uint flags);
}
