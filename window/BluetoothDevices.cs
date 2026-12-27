using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

internal sealed class BluetoothDevices
{
    internal sealed class Item
    {
        public string id, name, kind;
        public bool paired, connected, audio, ble, held;
        public int? battery;
        internal Guid container;
        internal ulong address;
        internal BluetoothClassic.Device classic;
        internal string deviceId;
    }

    public string state;
    public Item[] items = new Item[0];
    internal BluetoothClassic.Device[] found;

    public static async Task<BluetoothDevices> Read(bool discover, BluetoothClassic.Device[] previous)
    {
        var result = new BluetoothDevices();
        object radio = await Radio();
        result.state = radio == null ? "Unavailable" : RadioType.GetProperty("State").GetValue(radio).ToString();
        if (result.state != "On") return result;
        var visible = BluetoothClassic.Read(discover);
        result.found = discover ? visible.Where(v => !v.paired).ToArray() : previous;
        var devices = new List<Item>();
        foreach (var d in visible.Concat(result.found ?? new BluetoothClassic.Device[0]))
        {
            if (devices.Any(i => i.address == d.address)) continue;
            devices.Add(new Item { id = d.address.ToString(), name = d.name, kind = d.kind, address = d.address,
                paired = d.paired, connected = d.connected, classic = d });
        }
        try { await AddLowEnergy(devices); }
        catch (Exception) { /* 部分驱动没有低功耗枚举接口，仍可操作经典蓝牙。 */ }
        Dictionary<Guid, ulong> addresses;
        var levels = BluetoothBattery.Read(out addresses);
        foreach (var endpoint in SystemStatus.BluetoothAudio())
        {
            ulong address;
            if (!addresses.TryGetValue(endpoint.container, out address)) address = endpoint.address;
            var item = devices.Find(d => d.container == endpoint.container || (address != 0 && d.address == address));
            if (item == null)
            {
                item = new Item { id = endpoint.container.ToString(), name = endpoint.name, address = address };
                devices.Add(item);
            }
            item.container = endpoint.container;
            item.audio = item.paired = true;
            // 双模耳机的低功耗连接不能作为播放通道已就绪的依据。
            item.connected = endpoint.connected;
            if (item.kind != "speaker") item.kind = "headphones";
        }
        foreach (var item in devices)
        {
            int percent;
            if (item.connected && levels.TryGetValue(item.address, out percent)) item.battery = percent;
        }
        result.items = devices.OrderByDescending(i => i.connected).ThenByDescending(i => i.paired)
            .ThenByDescending(i => i.audio).ThenBy(i => i.name).ToArray();
        return result;
    }

    private static readonly Type RadioType = Type.GetType("Windows.Devices.Radios.Radio, Windows.Devices.Radios, ContentType=WindowsRuntime");
    private static readonly MethodInfo AsTask = Type.GetType(
        "System.WindowsRuntimeSystemExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")
        .GetMethods().First(m => m.Name == "AsTask" && m.IsGenericMethod && m.GetGenericArguments().Length == 1
            && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name.StartsWith("IAsyncOperation"));

    // .NET Framework 内置 WinRT 投影，沿用现有构建方式，不额外分发 Windows SDK。
    private static async Task<object> InvokeAsync(MethodInfo method, object instance, params object[] args)
    {
        var operation = method.Invoke(instance, args);
        var task = (Task)AsTask.MakeGenericMethod(method.ReturnType.GetGenericArguments()).Invoke(null, new[] { operation });
        await task;
        return task.GetType().GetProperty("Result").GetValue(task);
    }

    private static async Task<object> Radio()
    {
        var radios = (IEnumerable)await InvokeAsync(RadioType.GetMethod("GetRadiosAsync"), null);
        return radios.Cast<object>().FirstOrDefault(r => RadioType.GetProperty("Kind").GetValue(r).ToString() == "Bluetooth");
    }

    internal static async Task<bool> SetRadio(bool enabled)
    {
        var access = await InvokeAsync(RadioType.GetMethod("RequestAccessAsync"), null);
        if (access.ToString() != "Allowed") return false;
        var radio = await Radio();
        if (radio == null) return false;
        var state = Enum.Parse(RadioType.GetProperty("State").PropertyType, enabled ? "On" : "Off");
        return (await InvokeAsync(RadioType.GetMethod("SetStateAsync"), radio, state)).ToString() == "Allowed";
    }

    internal static async Task<IDisposable> ConnectLowEnergy(Item device)
    {
        var idType = Type.GetType("Windows.Devices.Bluetooth.BluetoothDeviceId, Windows.Devices.Bluetooth, ContentType=WindowsRuntime");
        var sessionType = Type.GetType("Windows.Devices.Bluetooth.GenericAttributeProfile.GattSession, Windows.Devices.Bluetooth, ContentType=WindowsRuntime");
        var id = idType.GetMethod("FromId").Invoke(null, new object[] { device.deviceId });
        var session = (IDisposable)await InvokeAsync(sessionType.GetMethod("FromDeviceIdAsync"), null, id);
        if (session == null) return null;
        try
        {
            if (!(bool)sessionType.GetProperty("CanMaintainConnection").GetValue(session)) return null;
            sessionType.GetMethod("put_MaintainConnection").Invoke(session, new object[] { true });
            for (int i = 0; i < 15; i++)
            {
                await Task.Delay(500);
                if (sessionType.GetProperty("SessionStatus").GetValue(session).ToString() != "Active") continue;
                var active = session;
                session = null;
                return active;
            }
            return null;
        }
        finally { if (session != null) session.Dispose(); }
    }

    private static async Task AddLowEnergy(List<Item> items)
    {
        var le = Type.GetType("Windows.Devices.Bluetooth.BluetoothLEDevice, Windows.Devices.Bluetooth, ContentType=WindowsRuntime");
        var info = Type.GetType("Windows.Devices.Enumeration.DeviceInformation, Windows.Devices.Enumeration, ContentType=WindowsRuntime");
        var selector = le.GetMethod("GetDeviceSelectorFromPairingState").Invoke(null, new object[] { true });
        var find = info.GetMethod("FindAllAsync", new[] { typeof(string), typeof(IEnumerable<string>) });
        const string mac = "System.Devices.Aep.DeviceAddress", connected = "System.Devices.Aep.IsConnected", group = "System.Devices.ContainerId";
        var rows = (IEnumerable)await InvokeAsync(find, null, selector, new[] { mac, connected, group });
        foreach (object entry in rows)
        {
            var properties = (IReadOnlyDictionary<string,object>)info.GetProperty("Properties").GetValue(entry);
            object value;
            ulong address;
            if (!properties.TryGetValue(mac, out value) || !UInt64.TryParse(Convert.ToString(value).Replace(":","").Replace("-",""),
                NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address)) continue;
            Guid container;
            if (!properties.TryGetValue(group, out value) || !Guid.TryParse(Convert.ToString(value), out container)) container = Guid.Empty;
            var item = items.Find(d => d.address == address);
            if (item == null)
            {
                item = new Item { id = address.ToString(), address = address, kind = "bluetooth",
                    name = (string)info.GetProperty("Name").GetValue(entry) };
                items.Add(item);
            }
            item.container = container;
            item.paired = true;
            item.ble = true;
            item.deviceId = (string)info.GetProperty("Id").GetValue(entry);
            item.connected |= properties.TryGetValue(connected, out value) && Convert.ToBoolean(value);
        }
    }
}
