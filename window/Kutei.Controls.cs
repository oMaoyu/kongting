using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

internal sealed partial class Kutei
{
    private sealed class ControlCenter
    {
        public ScreenBrightness.Display[] screens = new ScreenBrightness.Display[0];
        public SystemStatus.AudioOutput[] inputs = new SystemStatus.AudioOutput[0];
        public object level;
        public BluetoothDevices bluetooth = new BluetoothDevices { state = "Loading" };
        public bool choosing, busy, loading = true;
        public string notice, pairName, code;
        internal TaskCompletionSource<bool> answer;
    }

    private ControlCenter center;
    private readonly Dictionary<ulong,IDisposable> bleSessions = new Dictionary<ulong,IDisposable>();
    private readonly Dictionary<string,int> brightnessChanges = new Dictionary<string,int>();
    private bool settingBrightness, pairing;

    private async Task ReadCenter(ControlCenter view)
    {
        if (view.busy) return;
        var screens = Task.Run(() => ScreenBrightness.Read());
        var devices = Task.Run(() => BluetoothDevices.Read(false, view.bluetooth.found));
        try { view.inputs = system.Inputs(); }
        catch (System.Runtime.InteropServices.COMException) { view.inputs = new SystemStatus.AudioOutput[0]; }
        try { view.screens = await screens; }
        catch (Exception) { view.screens = new ScreenBrightness.Display[0]; }
        view.loading = false;
        ShowCenter(view);
        try
        {
            var result = await devices;
            if (!view.busy) view.bluetooth = result;
        }
        catch (Exception) { view.bluetooth.state = "Error"; }
        ShowCenter(view);
    }

    private void ShowCenter(ControlCenter view)
    {
        if (view != center) return;
        view.level = system.InputLevel();
        foreach (var item in view.bluetooth.items) item.held = item.ble && bleSessions.ContainsKey(item.address);
        int rows = view.choosing ? view.inputs.Length : view.bluetooth.items.Length;
        int height = 166 + Math.Max(1, view.screens.Length) * 44;
        height += view.pairName == null ? 50 * Math.Max(1, Math.Min(3, rows)) : 130;
        if (view.pairName == null && !String.IsNullOrEmpty(view.notice)) height += 30;
        ShowPopup("controls", view, height, null);
    }

    private async Task CenterMessage(Dictionary<string,string> request)
    {
        var view = center;
        if (view == null) return;
        string action = request["command"];
        switch (action)
        {
            case "brightness":
                var display = Array.Find(view.screens, d => d.id == request["id"]);
                if (display == null) return;
                display.value = Int32.Parse(request["value"]);
                await ChangeBrightness(display.id, display.value);
                return;
            case "level": system.SetInputVolume(Int32.Parse(request["value"])); return;
            case "mute": system.ToggleInputMute(); ShowCenter(view); return;
            case "answer":
                if (view.answer != null) view.answer.TrySetResult(request["accept"] == "true");
                return;
        }
        if (view.busy) return;
        view.notice = null;
        if (action == "choose")
        {
            view.choosing = !view.choosing;
            ShowCenter(view);
            return;
        }
        if (action == "input")
        {
            if (!system.SelectInput(request["id"])) view.notice = "麦克风切换失败，请检查设备";
            view.inputs = system.Inputs();
            ShowCenter(view);
            return;
        }
        view.busy = true;
        nextPopupRefresh = DateTime.MaxValue;
        try
        {
            if (action == "scan")
            {
                view.notice = "正在查找附近的蓝牙设备…";
                ShowCenter(view);
                view.bluetooth = await Task.Run(() => BluetoothDevices.Read(true, null));
                view.notice = view.bluetooth.items.Any(d => !d.paired) ? null : "未找到新设备，请检查配对模式";
            }
            else if (action == "radio")
            {
                bool enabled = view.bluetooth.state == "Off";
                view.notice = enabled ? "正在开启蓝牙…" : "正在关闭蓝牙…";
                ShowCenter(view);
                if (!await BluetoothDevices.SetRadio(enabled)) view.notice = "未获得蓝牙开关权限";
                else
                {
                    if (!enabled) ReleaseLowEnergy();
                    await Task.Delay(600);
                    view.notice = null;
                    view.bluetooth = await Task.Run(() => BluetoothDevices.Read(false, null));
                }
            }
            else if (action == "device")
            {
                var target = view.bluetooth.items.FirstOrDefault(d => d.id == request["id"]);
                if (target != null) await ChangeBluetoothDevice(view, target);
            }
        }
        catch (Exception) { view.notice = "蓝牙操作未完成，请检查设备后重试"; }
        finally
        {
            view.busy = false;
            view.answer = null;
            view.pairName = view.code = null;
            if (view == center)
            {
                hideDock = DateTime.UtcNow.AddSeconds(3);
                nextPopupRefresh = DateTime.UtcNow.AddSeconds(3);
                refreshDock = DateTime.MinValue;
                ShowCenter(view);
            }
        }
    }

    // 外接显示器响应可能比滑杆慢，每块屏幕只保留尚未写入的最新值。
    private async Task ChangeBrightness(string id, int percent)
    {
        brightnessChanges[id] = percent;
        if (settingBrightness) return;
        settingBrightness = true;
        try
        {
            while (brightnessChanges.Count > 0)
            {
                var change = brightnessChanges.First();
                brightnessChanges.Remove(change.Key);
                await Task.Run(() => ScreenBrightness.Set(change.Key, change.Value));
            }
        }
        finally
        {
            settingBrightness = false;
            if (center != null && !center.busy) nextPopupRefresh = DateTime.UtcNow.AddMilliseconds(550);
        }
    }

    private async Task ChangeBluetoothDevice(ControlCenter view, BluetoothDevices.Item target)
    {
        bool connect = !target.connected;
        if (target.ble && !target.audio)
        {
            await ChangeLowEnergy(view, target);
            return;
        }
        if (!target.paired)
        {
            if (pairing) { view.notice = "上一次配对还未结束"; return; }
            pairing = true;
            view.notice = "正在请求配对…";
            ShowCenter(view);
            bool accepted;
            try
            {
                accepted = await Task.Run(() => BluetoothClassic.Pair(target.classic, code => ConfirmPair(view, target.name, code)));
            }
            finally { pairing = false; }
            if (view != center) return;
            view.pairName = view.code = null;
            if (!accepted) { view.notice = "未完成配对，请检查设备的配对模式"; return; }
            view.notice = "正在确认配对状态…";
            ShowCenter(view);
        }
        else
        {
            if (!target.audio) return;
            view.notice = connect ? "正在连接…" : "正在断开…";
            ShowCenter(view);
            if (!await Task.Run(() => SystemStatus.SetBluetoothAudio(target.container, connect)))
            {
                view.notice = "音频驱动未接受请求，请检查设备";
                return;
            }
        }
        // 蓝牙驱动受理操作后仍要等待实际的配对或音频通道状态。
        for (int i = 0; i < 12 && view == center; i++)
        {
            await Task.Delay(650);
            if (view != center) return;
            view.bluetooth = await Task.Run(() => BluetoothDevices.Read(false, view.bluetooth.found));
            var item = view.bluetooth.items.FirstOrDefault(d => d.id == target.id ||
                (target.container != Guid.Empty && d.container == target.container));
            if (item != null && (target.paired ? item.audio && item.connected == connect : item.paired))
            {
                if (target.audio && prefs.island && !savingPower && !privacyMode)
                    island.Flash(ThemeAt(System.Windows.Forms.Cursor.Position), item.connected ? "蓝牙已连接" : "蓝牙已断开", target.name);
                view.notice = !target.paired && !item.connected ? "已配对，等待设备就绪" : null;
                return;
            }
        }
        view.notice = "暂未确认设备状态，请稍后重试";
    }

    private async Task ChangeLowEnergy(ControlCenter view, BluetoothDevices.Item target)
    {
        // 只释放空庭自己持有的会话，其他应用或系统仍可能在使用同一外设。
        IDisposable active;
        if (bleSessions.TryGetValue(target.address, out active))
        {
            active.Dispose();
            bleSessions.Remove(target.address);
            view.notice = "已释放空庭连接，正在确认设备状态";
            ShowCenter(view);
            await Task.Delay(1500);
        }
        else
        {
            if (target.connected) return;
            view.notice = "正在连接低功耗设备…";
            ShowCenter(view);
            var session = await BluetoothDevices.ConnectLowEnergy(target);
            if (session == null) { view.notice = "设备未响应或不支持手动连接"; return; }
            if (view != center) { session.Dispose(); return; }
            bleSessions[target.address] = session;
        }
        view.bluetooth = await Task.Run(() => BluetoothDevices.Read(false, view.bluetooth.found));
        view.notice = null;
    }

    private void ReleaseLowEnergy()
    {
        foreach (var session in bleSessions.Values) session.Dispose();
        bleSessions.Clear();
    }

    private bool ConfirmPair(ControlCenter view, string name, string code)
    {
        var response = new TaskCompletionSource<bool>();
        BeginInvoke(new Action(() => {
            if (center != view) { response.TrySetResult(false); return; }
            view.answer = response;
            view.pairName = name;
            view.code = code;
            ShowCenter(view);
        }));
        return response.Task.Wait(TimeSpan.FromSeconds(25)) && response.Task.Result;
    }
}
