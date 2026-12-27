using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed partial class SystemStatus
{
    internal sealed class MixerApp
    {
        public string id, path;
        public int volume;
        public bool muted = true;
        internal readonly List<string> active = new List<string>();
        internal readonly List<ISimpleAudioVolume> sessions = new List<ISimpleAudioVolume>();
    }

    private readonly List<MixerApp> mixer = new List<MixerApp>();

    internal MixerApp[] MixerApps(bool trackActivity = false)
    {
        CloseMixer();
        IMMDevice device = null;
        IAudioSessionManager2 manager = null;
        IAudioSessionEnumerator sessions = null;
        try
        {
            device = Audio.GetDefaultAudioEndpoint(0, 1);
            var iid = typeof(IAudioSessionManager2).GUID;
            manager = (IAudioSessionManager2)device.Activate(ref iid, 23, IntPtr.Zero);
            sessions = manager.GetSessionEnumerator();
            int count = sessions.GetCount();
            for (int i = 0; i < count; i++)
            {
                try { AddSession(sessions.GetSession(i),trackActivity); }
                catch (COMException) { /* 已断开的会话不影响其他应用。 */ }
            }
        }
        finally
        {
            if (sessions != null) Marshal.ReleaseComObject(sessions);
            if (manager != null) Marshal.ReleaseComObject(manager);
            if (device != null) Marshal.ReleaseComObject(device);
        }
        return mixer.ToArray();
    }

    private void AddSession(object session, bool trackActivity)
    {
        try
        {
            var control = (IAudioSessionControl2)session;
            int state = control.GetState();
            if (state == 2 || control.IsSystemSoundsSession() == 0) return;
            int pid = control.GetProcessId();
            string path = DockWindows.ImagePath(pid);
            if (path == null) return;
            var sound = (ISimpleAudioVolume)session;
            int level = (int)Math.Round(sound.GetMasterVolume() * 100);
            bool muted = sound.GetMute();
            var app = mixer.Find(a => String.Equals(a.path, path, StringComparison.OrdinalIgnoreCase));
            if (app == null)
            {
                app = new MixerApp { id = pid.ToString(), path = path };
                mixer.Add(app);
            }
            app.volume = Math.Max(app.volume, level);
            app.muted &= muted;
            if (trackActivity && state == 1) app.active.Add(control.GetSessionInstanceIdentifier());
            app.sessions.Add(sound);
            // 两个接口属于同一个 COM 对象，保留给滑杆使用，收起或刷新时释放一次。
            session = null;
        }
        finally { if (session != null) Marshal.ReleaseComObject(session); }
    }

    internal void SetAppVolume(string id, int percent)
    {
        var app = mixer.Find(a => a.id == id);
        if (app == null) return;
        float level = Math.Max(0, Math.Min(100, percent)) / 100f;
        foreach (var session in app.sessions) session.SetMasterVolume(level, IntPtr.Zero);
    }

    internal void ToggleAppMute(string id)
    {
        var app = mixer.Find(a => a.id == id);
        if (app == null) return;
        bool mute = !app.sessions.TrueForAll(s => s.GetMute());
        foreach (var session in app.sessions) session.SetMute(mute, IntPtr.Zero);
    }

    internal void CloseMixer()
    {
        foreach (var app in mixer)
            foreach (var session in app.sessions) Marshal.ReleaseComObject(session);
        mixer.Clear();
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl(); void GetSimpleAudioVolume();
        IAudioSessionEnumerator GetSessionEnumerator();
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        int GetCount();
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetSession(int index);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        int GetState();
        void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath();
        void GetGroupingParam(); void SetGroupingParam(); void Register(); void Unregister();
        void GetSessionIdentifier();
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetSessionInstanceIdentifier();
        int GetProcessId();
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, IntPtr context);
        float GetMasterVolume();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetMute();
    }
}
