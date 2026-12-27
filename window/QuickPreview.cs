using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;

internal static class QuickPreview
{
    const string Pictures = "|.jpg|.jpeg|.png|.gif|.bmp|.ico|.tiff|.tif|";

    public static bool IsPicture(string path)
    {
        return Pictures.Contains("|" + Path.GetExtension(path).ToLowerInvariant() + "|");
    }
    internal const string TextFiles = "|.txt|.md|.csv|.json|.xml|.yaml|.yml|.ini|.log|.toml|.cs|.go|.js|.ts|.tsx|.jsx|.html|.css|.py|.rs|.c|.h|.cpp|.hpp|.java|.kt|.lua|.sql|.sh|.ps1|.bat|.vue|.shader|.gd|.dart|.swift|.proto|.cfg|.conf|.mod|";

    public static object Read(Search.Result item, bool thumbnail = false)
    {
        try
        {
            if (item.kind == "folder" || item.kind == "project")
            {
                var names = new DirectoryInfo(item.path).EnumerateFileSystemInfos()
                    .Where(f => (f.Attributes & (FileAttributes.System | FileAttributes.Hidden)) == 0)
                    .Take(81).Select(f => f.Name + (f is DirectoryInfo ? "\\" : "")).ToArray();
                return new { text = names.Length == 0 ? "空文件夹" : String.Join("\n", names.Take(80)) + (names.Length > 80 ? "\n…" : "") };
            }
            var file = new FileInfo(item.path);
            string ext = "|" + file.Extension.ToLowerInvariant() + "|";
            string detail = file.Length.ToString("N0") + " 字节   ·   " + file.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
            if (IsPicture(item.path) && file.Length <= 32 * 1024 * 1024)
            {
                using (var source = Image.FromFile(file.FullName))
                {
                    double scale = Math.Min(1, Math.Min((thumbnail ? 92.0 : 1280.0) / source.Width, (thumbnail ? 76.0 : 790.0) / source.Height));
                    using (var image = new Bitmap(source, Math.Max(1, (int)(scale * source.Width)), Math.Max(1, (int)(scale * source.Height))))
                    using (var bytes = new MemoryStream())
                    {
                        image.Save(bytes, ImageFormat.Png);
                        return new { detail = source.Width + " × " + source.Height + "   ·   " + detail,
                            image = "data:image/png;base64," + Convert.ToBase64String(bytes.ToArray()) };
                    }
                }
            }
            if (TextFiles.Contains(ext) || file.Name == "Dockerfile" || file.Name == "Makefile")
            {
                using (var stream = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    var buffer = new char[32768];
                    int read = reader.ReadBlock(buffer, 0, buffer.Length);
                    return new { detail, text = new string(buffer, 0, read) + (reader.EndOfStream ? "" : "\n…") };
                }
            }
            return new { detail, text = "此格式暂不支持快速预览" };
        }
        catch (Exception) { return new { text = "无法预览，请检查文件是否仍可访问" }; }
    }
}
