using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal static class SteamGames
{
    internal sealed class Game
    {
        public uint Id;
        public string Name, OriginalName, Path, Header;
        public long LastPlayed;
    }

    private static readonly Regex Field = new Regex(@"^\s*""(\w+)""\s+""((?:\\.|[^""\\])*)""");
    private static readonly string[] Art = {
        "library_header_schinese.jpg", "header_schinese.jpg", "library_header.jpg", "header.jpg",
        "library_hero_schinese.jpg", "library_hero.jpg", "library_600x900_schinese.jpg", "library_600x900.jpg",
        "library_capsule_schinese.jpg", "library_capsule.jpg"
    };

    public static Game[] Read(string root = null)
    {
        root = root ?? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
            ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (!Directory.Exists(root)) return new Game[0];
        root = Path.GetFullPath(root);

        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        foreach (var field in Fields(Path.Combine(root, "steamapps", "libraryfolders.vdf")))
            if (field.Key == "path" && Path.IsPathRooted(field.Value)) libraries.Add(field.Value.Replace('/', '\\'));

        var installed = new Dictionary<uint, Game>();
        foreach (string library in libraries)
        {
            var apps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(apps)) continue;
            string[] manifests;
            try { manifests = Directory.GetFiles(apps, "appmanifest_*.acf"); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (string manifest in manifests)
            {
                var game = ReadManifest(manifest, root);
                if (game != null) installed[game.Id] = game;
            }
        }
        return installed.Values.OrderByDescending(g => g.LastPlayed).ThenBy(g => g.Name).ToArray();
    }

    private static IEnumerable<KeyValuePair<string,string>> Fields(string file)
    {
        string[] lines;
        try { lines = File.ReadAllLines(file); }
        catch (IOException) { yield break; }
        catch (UnauthorizedAccessException) { yield break; }
        foreach (string line in lines)
        {
            var match = Field.Match(line);
            if (match.Success)
                yield return new KeyValuePair<string,string>(match.Groups[1].Value,
                    match.Groups[2].Value.Replace(@"\\", @"\").Replace("\\\"", "\""));
        }
    }

    private static Game ReadManifest(string manifest, string root)
    {
        uint id, flags = 0;
        long played = 0;
        string name = null, folder = null;
        if (!UInt32.TryParse(Path.GetFileNameWithoutExtension(manifest).Substring("appmanifest_".Length), out id))
            return null;
        // 公共运行库、壁纸引擎和基准测试也有与游戏相同的安装清单。
        if (id == 228980 || id == 431960 || id == 231350 || id == 223850 || id == 3132990) return null;
        bool valid = false;
        foreach (var field in Fields(manifest))
        {
            switch (field.Key.ToLowerInvariant())
            {
                case "appid": valid = field.Value == id.ToString(); break;
                case "name": name = field.Value; break;
                case "stateflags": UInt32.TryParse(field.Value, out flags); break;
                case "installdir": folder = field.Value; break;
                case "lastplayed": Int64.TryParse(field.Value, out played); break;
            }
        }
        // StateFlags 的安装位与待更新、正在下载等状态可以并存。
        if (!valid || (flags & 4) == 0 || String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(folder)
            || folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || folder == "." || folder == "..") return null;
        string path = Path.Combine(Path.GetDirectoryName(manifest), "common", folder);
        if (!Directory.Exists(path)) return null;

        string localized = Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + id, "DisplayName", null) as string;
        return new Game {
            Id = id, Path = path, Name = String.IsNullOrWhiteSpace(localized) ? name : localized.Trim(),
            OriginalName = name, LastPlayed = played, Header = Header(root, id)
        };
    }

    private static string Header(string root, uint id)
    {
        // 部分 Steam 版本把每张图片放在按内容散列命名的子目录中。
        string folder = Path.Combine(root, "appcache", "librarycache", id.ToString());
        if (!Directory.Exists(folder)) return null;
        try
        {
            var images = Directory.GetFiles(folder, "*.jpg", SearchOption.AllDirectories);
            foreach (string name in Art)
            {
                string image = Array.Find(images, path => Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (image != null) return image;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    public static string Cover(string path)
    {
        if (path == null) return null;
        try
        {
            using (var source = Image.FromFile(path))
            using (var thumb = new Bitmap(352, 164))
            using (var canvas = Graphics.FromImage(thumb))
            using (var data = new MemoryStream())
            {
                float scale = Math.Max(352f / source.Width, 164f / source.Height);
                float width = source.Width * scale, height = source.Height * scale;
                canvas.DrawImage(source, (352 - width) / 2, (164 - height) / 2, width, height);
                thumb.Save(data, ImageFormat.Jpeg);
                return "data:image/jpeg;base64," + Convert.ToBase64String(data.ToArray());
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (OutOfMemoryException) { } // GDI+ 对损坏的 JPEG 也抛出此异常。
        return null;
    }

    public static string LaunchUri(uint id) { return "steam://run/" + id; }

    public static void Launch(uint id)
    {
        Process.Start(new ProcessStartInfo(LaunchUri(id)) { UseShellExecute = true });
    }
}
