using System;
using System.Runtime.InteropServices;

internal sealed partial class SystemStatus
{
    internal AudioOutput[] Inputs() { return Endpoints(CaptureFlow); }
    internal bool SelectInput(string id) { return SelectEndpoint(CaptureFlow, id); }
    internal void SetInputVolume(int percent) { SetEndpointVolume(CaptureFlow, percent); }
    internal void ToggleInputMute() { ToggleEndpointMute(CaptureFlow); }

    internal object InputLevel()
    {
        int? volume = null;
        bool muted = false;
        try
        {
            WithEndpoint(CaptureFlow, endpoint => {
                volume = (int)Math.Round(endpoint.GetMasterVolumeLevelScalar() * 100);
                muted = endpoint.GetMute();
            });
        }
        catch (COMException) { /* 没有可用的默认麦克风时禁用音量控件。 */ }
        return new { volume, muted };
    }
}
