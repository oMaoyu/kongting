using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private sealed class SoundPreset
    {
        public string name;
        public int volume;
        public Dictionary<string,int> apps = new Dictionary<string,int>();
    }

    private readonly Timer soundTimer = new Timer { Interval = 850 };
    private readonly HashSet<string> adjusted = new HashSet<string>();
    private string outputId, songName;
    private int lastVolume = -1;
    private bool lastMute;
    private int soundChecks;

    private void SyncSoundMonitor()
    {
        if (savingPower || privacyMode || !prefs.island && prefs.presets.Count == 0)
        {
            soundTimer.Stop();
            lastVolume = -1;
            songName = null;
            island.Hide();
        }
        else soundTimer.Start();
    }

    private void TrackSong(string message)
    {
        var player = json.Deserialize<Dictionary<string,object>>(message);
        object song;
        if (!player.TryGetValue("song",out song) || song == null) return;
        var item = (Dictionary<string,object>)song;
        var current = item["title"] + " · " + item["artist"];
        if (songName != null && songName != current && !snipping && !savingPower)
            island.Flash(ThemeAt(Cursor.Position),"正在播放",current);
        songName = current;
    }

    private void ObserveSound()
    {
        try
        {
            int volume;
            bool muted;
            string current = system.OutputLevel(out volume, out muted);
            if (current == null) { outputId = null; return; }
            bool changed = current != outputId;
            SoundPreset preset;
            if (changed) adjusted.Clear();
            if (prefs.presets.TryGetValue(current,out preset))
            {
                if (changed) system.SetVolume(volume = preset.volume);
                if (popup != "mixer" && (changed || ++soundChecks >= 4))
                {
                    soundChecks = 0;
                    ApplyAppVolumes(preset, changed);
                }
            }
            if (lastVolume >= 0 && prefs.island && !snipping)
            {
                if (changed)
                {
                    var device = system.Outputs().FirstOrDefault(o => o.current);
                    if (device != null) island.Flash(ThemeAt(Cursor.Position),"音频输出",device.name);
                }
                else if (volume != lastVolume || muted != lastMute)
                    island.Flash(ThemeAt(Cursor.Position),"系统音量",muted ? "静音" : volume + "%");
            }
            outputId = current;
            lastVolume = volume;
            lastMute = muted;
        }
        catch (COMException) {}
    }

    private void ApplyAppVolumes(SoundPreset preset, bool switched)
    {
        try
        {
            var apps = system.MixerApps(true);
            adjusted.IntersectWith(apps.SelectMany(a => a.active));
            foreach (var app in apps)
            {
                int target;
                if (!preset.apps.TryGetValue(app.path,out target)) continue;
                if (switched || app.active.Any(id => !adjusted.Contains(id))) system.SetAppVolume(app.id,target);
                adjusted.UnionWith(app.active);
            }
        }
        finally { system.CloseMixer(); }
    }

    private object SoundPage()
    {
        int volume;
        bool muted;
        string id = system.OutputLevel(out volume,out muted);
        var device = system.Outputs().FirstOrDefault(d=>d.id == id);
        try
        {
            return new {
                id, name = device == null ? "" : device.name, volume, muted,
                apps = id == null ? null : system.MixerApps().Select(a=> new { name = windows.NameFor(a.path), a.path, a.volume }).ToArray(),
                saved = prefs.presets.Select(p=>new { id=p.Key, p.Value.name, p.Value.volume, count=p.Value.apps.Count }).ToArray()
            };
        }
        finally { system.CloseMixer(); }
    }

    private void SoundAction(string op, Dictionary<string,object> data)
    {
        string id = (string)data["value"];
        if (op == "forgetSound") prefs.presets.Remove(id);
        else
        {
            var current = system.Outputs().FirstOrDefault(d=>d.current);
            if (current == null || id != current.id) { Report("输出设备已切换，请刷新"); return; }
            var preset = new SoundPreset { name = current.name, volume = Math.Min(100,Math.Max(0,(int)data["volume"])) };
            var apps = (Dictionary<string,object>)data["apps"];
            foreach (var pair in apps) preset.apps.Add(pair.Key,Math.Min(100,Math.Max(0,(int)pair.Value)));
            prefs.presets[id] = preset;
            outputId = null;
            ObserveSound();
        }
        WritePreferences();
        SyncSoundMonitor();
    }
}
