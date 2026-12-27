using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

internal static class BluetoothClassic
{
    internal sealed class Device
    {
        public string name, kind;
        public ulong address;
        public bool connected, paired;
    }

    internal static Device[] Read(bool discover)
    {
        var search = new SearchParams {
            size = Marshal.SizeOf(typeof(SearchParams)),
            authenticated = true, connected = true, unknown = discover, inquiry = discover,
            timeout = 3 // 3 × 1.28 秒，只有用户主动发现设备时才发起查询。
        };
        var info = new DeviceInfo { size = Marshal.SizeOf(typeof(DeviceInfo)) };
        var items = new List<Device>();
        IntPtr find = BluetoothFindFirstDevice(ref search, ref info);
        if (find == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            if (error == 259 || error == 1168) return items.ToArray();
            throw new Win32Exception(error);
        }
        try
        {
            do
            {
                items.Add(new Device {
                    name = String.IsNullOrWhiteSpace(info.name) ? "蓝牙设备" : info.name.Trim(),
                    kind = Kind(info.deviceClass), address = info.address,
                    connected = info.connected, paired = info.authenticated
                });
            } while (BluetoothFindNextDevice(find, ref info));
        }
        finally { BluetoothFindDeviceClose(find); }
        return items.ToArray();
    }

    internal static bool Pair(Device device, Func<string, bool> confirm)
    {
        if (device.address == 0 || device.paired || device.connected) return false;
        var info = new DeviceInfo { size = Marshal.SizeOf(typeof(DeviceInfo)), address = device.address };
        var completed = new TaskCompletionSource<bool>();
        AuthenticationCallback callback = (IntPtr context, ref AuthenticationRequest request) => {
            if (request.device.address != device.address) return false;
            bool sent = false;
            try { sent = Respond(ref request, confirm); }
            finally { completed.TrySetResult(sent); }
            return sent;
        };

        // 注册指定地址的回调后，BluetoothAuthenticateDeviceEx 才不会调用系统配对向导。
        IntPtr registration;
        if (BluetoothRegisterForAuthenticationEx(ref info, out registration, callback, IntPtr.Zero) != 0) return false;
        try
        {
            const int SystemAuthenticationPolicy = 0xff;
            uint status = BluetoothAuthenticateDeviceEx(IntPtr.Zero, IntPtr.Zero, ref info, IntPtr.Zero, SystemAuthenticationPolicy);
            return status == 0 && completed.Task.Wait(TimeSpan.FromSeconds(60)) && completed.Task.Result;
        }
        finally
        {
            BluetoothUnregisterAuthentication(registration);
            GC.KeepAlive(callback);
        }
    }

    private static bool Respond(ref AuthenticationRequest request, Func<string, bool> confirm)
    {
        const int NumericComparison = 3, DisplayYesNo = 1;
        bool accepted = false;
        if (request.method == NumericComparison)
        {
            // Just Works 设备没有可核对的屏幕，仍要求本机用户明确确认。
            string number = request.io == DisplayYesNo ? request.number.ToString("D6", CultureInfo.InvariantCulture) : null;
            try { accepted = confirm(number); }
            catch (Exception) { accepted = false; }
        }
        var response = new AuthenticationResponse {
            address = request.device.address, method = request.method,
            number = accepted ? request.number : 0, negative = accepted ? (byte)0 : (byte)1
        };
        return BluetoothSendAuthenticationResponseEx(IntPtr.Zero, ref response) == 0 && accepted;
    }

    private static string Kind(uint deviceClass)
    {
        uint minor = (deviceClass >> 2) & 63;
        switch ((deviceClass >> 8) & 31)
        {
            case 2: return "phone";
            case 4:
                if (minor == 1 || minor == 2 || minor == 5) return "headphones";
                if (minor == 4 || minor == 6 || minor == 7 || minor == 9) return "speaker";
                break;
            case 5:
                if ((minor & 16) != 0) return "keyboard";
                if ((minor & 32) != 0) return "mouse";
                break;
        }
        return "bluetooth";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SearchParams
    {
        public int size;
        public bool authenticated, remembered, unknown, connected, inquiry;
        public byte timeout;
        public IntPtr radio;
    }

    [StructLayout(LayoutKind.Sequential, Size = 16)]
    private struct SystemTime { }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DeviceInfo
    {
        public int size;
        public ulong address;
        public uint deviceClass;
        public bool connected, remembered, authenticated;
        public SystemTime seen, used;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AuthenticationRequest
    {
        public DeviceInfo device;
        public int method, io, requirements;
        public uint number;
    }

    // BLUETOOTH_AUTHENTICATE_RESPONSE 的联合体按最大的 OOB 数据保留 32 字节。
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct AuthenticationResponse
    {
        [FieldOffset(0)] public ulong address;
        [FieldOffset(8)] public int method;
        [FieldOffset(12)] public uint number;
        [FieldOffset(44)] public byte negative;
    }

    private delegate bool AuthenticationCallback(IntPtr context, [In] ref AuthenticationRequest request);
    private const string Library = "bthprops.cpl";
    [DllImport(Library, SetLastError = true)] private static extern IntPtr BluetoothFindFirstDevice(ref SearchParams search, [In, Out] ref DeviceInfo info);
    [DllImport(Library)] private static extern bool BluetoothFindNextDevice(IntPtr find, [In, Out] ref DeviceInfo info);
    [DllImport(Library)] private static extern bool BluetoothFindDeviceClose(IntPtr find);
    [DllImport(Library)] private static extern uint BluetoothRegisterForAuthenticationEx(ref DeviceInfo info, out IntPtr registration, AuthenticationCallback callback, IntPtr context);
    [DllImport(Library)] private static extern uint BluetoothAuthenticateDeviceEx(IntPtr owner, IntPtr radio, [In, Out] ref DeviceInfo info, IntPtr oob, int policy);
    [DllImport(Library)] private static extern uint BluetoothSendAuthenticationResponseEx(IntPtr radio, ref AuthenticationResponse response);
    [DllImport(Library)] private static extern bool BluetoothUnregisterAuthentication(IntPtr registration);
}
