using System;
using System.Runtime.InteropServices;

internal sealed partial class SystemStatus
{
    private IAudioMeterInformation outputMeter;
    private DateTime checkOutput;
    private string meterDevice;
    private float[] channelLevels;
    private int[] outputLevels;

    public int[] OutputPeaks()
    {
        try
        {
            if (DateTime.UtcNow >= checkOutput)
            {
                string id = DefaultEndpointId(RenderFlow);
                if (id != meterDevice) OpenMeter(id);
                checkOutput = DateTime.UtcNow.AddSeconds(3);
            }
            if (outputMeter == null) return null;
            outputMeter.GetChannelsPeakValues((uint)channelLevels.Length, channelLevels);
            for (int i = 0; i < outputLevels.Length; i++)
                outputLevels[i] = (int)Math.Round(channelLevels[i] * 1000);
            return outputLevels;
        }
        catch (COMException)
        {
            StopMeter();
            checkOutput = DateTime.UtcNow.AddSeconds(3);
            return null;
        }
    }

    private void OpenMeter(string id)
    {
        StopMeter();
        if (id == null) return;
        var device = Audio.GetDevice(id);
        try
        {
            Guid iid = typeof(IAudioMeterInformation).GUID;
            outputMeter = (IAudioMeterInformation)device.Activate(ref iid, 23, IntPtr.Zero);
            channelLevels = new float[outputMeter.GetMeteringChannelCount()];
            outputLevels = new int[channelLevels.Length];
            meterDevice = id;
        }
        finally { Marshal.ReleaseComObject(device); }
    }

    public void StopMeter()
    {
        if (outputMeter != null) Marshal.ReleaseComObject(outputMeter);
        outputMeter = null;
        meterDevice = null;
        checkOutput = DateTime.MinValue;
    }

    // 只读默认播放设备的各声道峰值，不打开麦克风或音频回环。
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        float GetPeakValue();
        uint GetMeteringChannelCount();
        void GetChannelsPeakValues(uint count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] peaks);
    }
}
