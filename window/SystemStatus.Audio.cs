using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed partial class SystemStatus
{
    private const int RenderFlow = 0, CaptureFlow = 1;

    internal sealed class AudioOutput
    {
        public string id, name, kind;
        public bool current;
    }

    private IMMDeviceEnumerator Audio
    {
        get { return audio ?? (audio = (IMMDeviceEnumerator)new MMDeviceEnumerator()); }
    }

    internal string OutputLevel(out int volume, out bool silent)
    {
        float current = 0;
        bool muted = false;
        string id = DefaultEndpointId(RenderFlow);
        if (id != null) WithOutput(endpoint => {
            current = endpoint.GetMasterVolumeLevelScalar();
            muted = endpoint.GetMute();
        });
        volume = (int)Math.Round(current * 100);
        silent = muted;
        return id;
    }

    public void SetVolume(int percent) { SetEndpointVolume(RenderFlow, percent); }
    public void ToggleMute() { ToggleEndpointMute(RenderFlow); }
    public AudioOutput[] Outputs() { return Endpoints(RenderFlow); }
    public bool SelectOutput(string id) { return SelectEndpoint(RenderFlow, id); }

    private void SetEndpointVolume(int flow, int percent)
    {
        float level = Math.Max(0, Math.Min(100, percent)) / 100f;
        WithEndpoint(flow, endpoint => endpoint.SetMasterVolumeLevelScalar(level, IntPtr.Zero));
    }

    private void ToggleEndpointMute(int flow)
    {
        WithEndpoint(flow, endpoint => endpoint.SetMute(!endpoint.GetMute(), IntPtr.Zero));
    }

    private void WithOutput(Action<IAudioEndpointVolume> action)
    {
        WithEndpoint(RenderFlow, action);
    }

    private void WithEndpoint(int flow, Action<IAudioEndpointVolume> action)
    {
        IMMDevice device = null;
        IAudioEndpointVolume endpoint = null;
        try
        {
            device = Audio.GetDefaultAudioEndpoint(flow, 1); // eMultimedia
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            endpoint = (IAudioEndpointVolume)device.Activate(ref iid, 23, IntPtr.Zero);
            action(endpoint);
        }
        finally
        {
            if (endpoint != null) Marshal.ReleaseComObject(endpoint);
            if (device != null) Marshal.ReleaseComObject(device);
        }
    }

    private AudioOutput[] Endpoints(int flow)
    {
        string current = DefaultEndpointId(flow);
        var outputs = new List<AudioOutput>();
        var devices = Audio.EnumAudioEndpoints(flow, 1); // DEVICE_STATE_ACTIVE
        try
        {
            uint count = devices.GetCount();
            for (uint i = 0; i < count; i++)
            {
                var device = devices.Item(i);
                try { outputs.Add(DescribeEndpoint(device, current, flow)); }
                finally { Marshal.ReleaseComObject(device); }
            }
        }
        finally { Marshal.ReleaseComObject(devices); }
        return outputs.ToArray();
    }

    private string DefaultEndpointId(int flow, int role = 1)
    {
        IMMDevice device;
        try { device = Audio.GetDefaultAudioEndpoint(flow, role); }
        catch (COMException e)
        {
            if (e.ErrorCode == unchecked((int)0x80070490)) return null; // 没有默认设备
            throw;
        }
        try { return device.GetId(); }
        finally { Marshal.ReleaseComObject(device); }
    }

    private static AudioOutput DescribeEndpoint(IMMDevice device, string current, int flow)
    {
        string id = device.GetId();
        var output = new AudioOutput {
            id = id, current = id == current,
            name = flow == CaptureFlow ? "麦克风" : "音频输出",
            kind = flow == CaptureFlow ? "mic" : "volume"
        };
        var properties = device.OpenPropertyStore(0);
        try
        {
            PropertyValue value;
            properties.GetValue(ref friendlyName, out value);
            try
            {
                if (value.type == 31) output.name = Marshal.PtrToStringUni(value.text); // VT_LPWSTR
            }
            finally { PropVariantClear(ref value); }
            if (flow == CaptureFlow) return output;
            properties.GetValue(ref formFactor, out value);
            try
            {
                if (value.type == 19) // VT_UI4, EndpointFormFactor
                {
                    switch (value.number)
                    {
                        case 1: output.kind = "speaker"; break;
                        case 3: case 5: output.kind = "headphones"; break;
                        case 9: output.kind = "display"; break;
                    }
                }
            }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(properties); }
        return output;
    }

    private bool SelectEndpoint(int flow, string id)
    {
        var target = Array.Find(Endpoints(flow), item => item.id == id);
        if (target == null) return false;
        if (target.current && flow == RenderFlow) return true;
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            // 麦克风也切换通话角色，播放设备仍保留原来的通话输出。
            policy.SetDefaultEndpoint(target.id, 0);
            policy.SetDefaultEndpoint(target.id, 1);
            if (flow == CaptureFlow) policy.SetDefaultEndpoint(target.id, 2);
        }
        finally { Marshal.ReleaseComObject(policy); }
        return DefaultEndpointId(flow) == target.id && (flow == RenderFlow || DefaultEndpointId(flow, 2) == target.id);
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        IMMDeviceCollection EnumAudioEndpoints(int flow, uint stateMask);
        IMMDevice GetDefaultAudioEndpoint(int flow, int role);
        IMMDevice GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        uint GetCount();
        IMMDevice Item(uint index);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object Activate(ref Guid iid, int context, IntPtr parameters);
        IPropertyStore OpenPropertyStore(uint access);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetId();
        uint GetState();
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        // 未调用的 COM 方法仅占位，保持原生虚表顺序。
        void Register(); void Unregister(); void GetChannelCount();
        void SetMaster();
        void SetMasterVolumeLevelScalar(float level, IntPtr context);
        void GetMaster();
        float GetMasterVolumeLevelScalar();
        void SetChannel(); void SetChannelScalar(); void GetChannel(); void GetChannelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetMute();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid format; public uint id; }

    private static PropertyKey friendlyName = new PropertyKey { format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), id = 14 };
    private static PropertyKey formFactor = new PropertyKey { format = new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), id = 0 };

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] public ushort type;
        [FieldOffset(8)] public IntPtr text;
        [FieldOffset(8)] public uint number;
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(); void GetAt();
        void GetValue(ref PropertyKey key, out PropertyValue value);
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat();
        void GetProcessingPeriod(); void SetProcessingPeriod(); void GetShareMode(); void SetShareMode();
        void GetPropertyValue(); void SetPropertyValue();
        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
