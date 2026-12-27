using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed partial class SystemStatus
{
    internal sealed class BluetoothEndpoint
    {
        public Guid container;
        public string name;
        public bool connected;
        public ulong address;
        internal readonly HashSet<string> filters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private static PropertyKey containerId = new PropertyKey {
        format = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), id = 2
    };

    internal static BluetoothEndpoint[] BluetoothAudio()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try { return BluetoothEndpoints(enumerator).ToArray(); }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    internal static bool SetBluetoothAudio(Guid container, bool connect)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            var target = BluetoothEndpoints(enumerator).Find(d => d.container == container);
            if (target == null) return false;
            bool requested = false;
            // 耳机的立体声和通话可能使用两个 KS 筛选器，成功仅表示驱动已接受请求。
            foreach (string filter in target.filters)
            {
                try { requested |= RequestBluetoothAudio(enumerator, filter, connect); }
                catch (COMException) { /* 继续尝试同一设备的其他音频配置。 */ }
            }
            return requested;
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    private static List<BluetoothEndpoint> BluetoothEndpoints(IMMDeviceEnumerator enumerator)
    {
        var result = new List<BluetoothEndpoint>();
        var devices = enumerator.EnumAudioEndpoints(2, 15); // eAll，包含断开连接的端点
        try
        {
            uint count = devices.GetCount();
            for (uint i = 0; i < count; i++)
            {
                IMMDevice endpoint = null;
                try
                {
                    endpoint = devices.Item(i);
                    string filter = AudioFilterId(endpoint);
                    if (filter == null || !(filter.StartsWith(@"{2}.\\?\bth", StringComparison.OrdinalIgnoreCase)
                        || filter.StartsWith(@"{2}.\\?\apxenum", StringComparison.OrdinalIgnoreCase))) continue;
                    var device = ReadBluetoothEndpoint(endpoint);
                    if (device.container == Guid.Empty) continue;
                    var group = result.Find(d => d.container == device.container);
                    if (group == null) { group = device; result.Add(group); }
                    group.connected |= device.connected;
                    group.filters.Add(filter);
                    if (group.address == 0) group.address = BluetoothBattery.Address(filter.Replace('#', '\\'));
                }
                catch (COMException) { /* 已卸载驱动的旧端点仍可能出现在枚举中。 */ }
                finally { if (endpoint != null) Marshal.ReleaseComObject(endpoint); }
            }
        }
        finally { Marshal.ReleaseComObject(devices); }
        return result;
    }

    private static BluetoothEndpoint ReadBluetoothEndpoint(IMMDevice endpoint)
    {
        var item = new BluetoothEndpoint { connected = endpoint.GetState() == 1, name = "蓝牙音频" };
        var props = endpoint.OpenPropertyStore(0);
        try
        {
            PropertyValue value;
            props.GetValue(ref containerId, out value);
            try
            {
                if (value.type == 72) item.container = (Guid)Marshal.PtrToStructure(value.text, typeof(Guid)); // VT_CLSID
            }
            finally { PropVariantClear(ref value); }
            props.GetValue(ref friendlyName, out value);
            try { if (value.type == 31) item.name = Marshal.PtrToStringUni(value.text); }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(props); }
        return item;
    }

    private static string AudioFilterId(IMMDevice endpoint)
    {
        Guid iid = typeof(IDeviceTopology).GUID;
        var topology = (IDeviceTopology)endpoint.Activate(ref iid, 23, IntPtr.Zero);
        IConnector connector = null, peer = null;
        IDeviceTopology adapter = null;
        try
        {
            if (topology.GetConnectorCount() == 0) return null;
            connector = topology.GetConnector(0);
            // 未配置的端点没有对端，GetConnectedTo 会返回 ERROR_FILE_NOT_FOUND。
            if (connector.GetConnectedTo(out peer) < 0) return null;
            adapter = ((IPart)peer).GetTopologyObject();
            return adapter.GetDeviceId();
        }
        finally
        {
            if (adapter != null) Marshal.ReleaseComObject(adapter);
            if (peer != null) Marshal.ReleaseComObject(peer);
            if (connector != null) Marshal.ReleaseComObject(connector);
            Marshal.ReleaseComObject(topology);
        }
    }

    private static bool RequestBluetoothAudio(IMMDeviceEnumerator enumerator, string filter, bool connect)
    {
        var adapter = enumerator.GetDevice(filter);
        object controller = null;
        try
        {
            Guid iid = typeof(IKsControl).GUID;
            controller = adapter.Activate(ref iid, 23, IntPtr.Zero);
            // 两个 ONESHOT 属性都用 KSPROPERTY_TYPE_GET，不传属性值。
            var request = new KsProperty {
                set = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"), id = connect ? 0u : 1u, flags = 1
            };
            uint returned;
            return ((IKsControl)controller).KsProperty(ref request, (uint)Marshal.SizeOf(request),
                IntPtr.Zero, 0, out returned) >= 0;
        }
        finally
        {
            if (controller != null) Marshal.ReleaseComObject(controller);
            Marshal.ReleaseComObject(adapter);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KsProperty { public Guid set; public uint id, flags; }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceTopology
    {
        uint GetConnectorCount();
        IConnector GetConnector(uint index);
        void GetSubunitCount(); void GetSubunit(); void GetPartById();
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetDeviceId();
    }

    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IConnector
    {
        void GetConnectorType(); void GetDataFlow(); void ConnectTo(); void Disconnect(); void IsConnected();
        [PreserveSig] int GetConnectedTo(out IConnector peer);
    }

    [ComImport, Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPart
    {
        void GetName(); void GetLocalId(); void GetGlobalId(); void GetPartType(); void GetSubType();
        void GetControlInterfaceCount(); void GetControlInterface(); void EnumPartsIncoming(); void EnumPartsOutgoing();
        IDeviceTopology GetTopologyObject();
    }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IKsControl
    {
        [PreserveSig] int KsProperty(ref KsProperty property, uint length, IntPtr data, uint size, out uint returned);
    }
}
