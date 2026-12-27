using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

internal sealed class MediaState
{
    public string title, artist;
    public bool? playing;
}

internal sealed class NetEaseMedia
{
    private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    private CloudPlayer client;

    private static string PlayerPath()
    {
        const string app = @"Software\Microsoft\Windows\CurrentVersion\App Paths\cloudmusic.exe";
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        using (var key = root.OpenSubKey(app))
        {
            string path = key == null ? null : (key.GetValue("") as string);
            if (File.Exists(path)) return path;
        }
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.LocalApplicationData })
        {
            string path = Path.Combine(Environment.GetFolderPath(folder), "NetEase", "CloudMusic", "cloudmusic.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public async Task<object> Run(string action)
    {
        await gate.WaitAsync();
        try
        {
            return await Task.Run(() => Dispatch(action));
        }
        catch (Exception)
        {
            client = null;
            if (action == "read") return new { type = "player", song = (MediaState)null };
            return new { type = "musicError", message = "未能连接播放栏，请打开网易云音乐后重试" };
        }
        finally { gate.Release(); }
    }

    private object sessionManager;

    private async Task<MediaState> ReadTrack()
    {
        var song = client.Read();
        if (song == null || song.playing.HasValue) return song;

        // 收进托盘后可能只剩窗口标题。只读网易云的会话，避免跟随其他正在播放的应用。
        const string prefix = "Windows.Media.Control.GlobalSystemMediaTransportControlsSession";
        const string assembly = ", Windows.Media.Control, ContentType=WindowsRuntime";
        try
        {
            var manager = Type.GetType(prefix + "Manager" + assembly);
            if (manager == null) return song;
            if (sessionManager == null)
                sessionManager = await WinRT.InvokeAsync(manager.GetMethod("RequestAsync"), null);
            var sessions = (System.Collections.IEnumerable)manager.GetMethod("GetSessions").Invoke(sessionManager, null);
            var session = Type.GetType(prefix + assembly);
            foreach (var item in sessions)
            {
                var id = (string)session.GetProperty("SourceAppUserModelId").GetValue(item);
                if (!String.Equals(Path.GetFileName(id), "cloudmusic.exe", StringComparison.OrdinalIgnoreCase)) continue;
                var getInfo = session.GetMethod("GetPlaybackInfo");
                var info = getInfo.Invoke(item, null);
                var state = getInfo.ReturnType.GetProperty("PlaybackStatus").GetValue(info).ToString();
                if (state == "Playing") song.playing = true;
                if (state == "Paused" || state == "Stopped") song.playing = false;
                break;
            }
        }
        catch (Exception) { sessionManager = null; }
        return song;
    }

    private async Task<object> Dispatch(string action)
    {
        if (action != "open")
        {
            if (client == null) client = new CloudPlayer();
            if (action == "read") return new { type = "player", song = await ReadTrack() };
            if (!client.Connected) client.Read();
        }
        if (action == "open" || !client.Connected)
        {
            string path = PlayerPath();
            if (path == null)
                return new { type = "musicError", message = "找不到网易云音乐，请先打开客户端，或在桌面设置中选择本地音乐" };
            Process.Start(path);
            if (action == "open") return new { type = "opened" };
            // 已最小化的客户端可能还没有可供辅助功能使用的播放栏。
            for (int i = 0; i < 8 && !client.Connected; i++)
            {
                Thread.Sleep(180);
                client.Read();
            }
        }
        if (!client.Connected) throw new InvalidOperationException();
        if (action == "queue") return new { type = "queue", data = client.Queue(false) };
        if (action == "full")
        {
            client.Queue(true);
            return new { type = "opened" };
        }
        if (!client.Invoke(action)) throw new InvalidOperationException();
        Thread.Sleep(350);
        return new { type = "player", song = await ReadTrack() };
    }
}
