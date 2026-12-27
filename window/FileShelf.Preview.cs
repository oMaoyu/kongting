using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

internal sealed partial class FileShelf
{
    private CoreWebView2Environment previewEnvironment;
    private Surface preview;
    private Task previewLoading;
    private string previewPath;

    private void Reveal(string path)
    {
        bool folder = Directory.Exists(path);
        if (!folder && !File.Exists(path))
        {
            MessageBox.Show(this, "文件已被移动或无法访问。", Text);
            return;
        }
        try
        {
            Process.Start("explorer.exe", (folder ? "" : "/select,") + "\"" + path + "\"");
            HideShelf();
        }
        catch (System.ComponentModel.Win32Exception) { MessageBox.Show(this, "无法打开文件资源管理器。", Text); }
    }

    private void TogglePreview(string path)
    {
        if (SamePath.Equals(path, previewPath)) ClosePreview();
        else ShowPreview(path);
    }

    private void ClosePreview()
    {
        if (preview == null) return;
        var old = preview;
        preview = null;
        previewPath = null;
        previewLoading = null;
        old.Dispose();
        Invalidate();
    }

    private void StepPreview(int step)
    {
        int index = Items.IndexOf(previewPath) + step;
        if (index < 0 || index >= Items.Count) return;
        first = Math.Max(index - slots + 1, Math.Min(index, first));
        ShowPreview(Items[index]);
    }

    private void PreviewMessage(string message)
    {
        switch (json.Deserialize<string>(message))
        {
            case "close": BeginInvoke(new Action(ClosePreview)); break;
            case "folder": BeginInvoke(new Action(() => Reveal(previewPath))); break;
            case "previous": StepPreview(-1); break;
            case "next": StepPreview(1); break;
        }
    }

    private Surface CreatePreview()
    {
        var screen = Screen.FromControl(this).WorkingArea;
        int gap = (int)(10 * scale);
        int room = Left - screen.Left - 2 * gap;
        bool beside = room >= (int)(360 * scale);
        int w = Math.Min((int)(680 * scale), beside ? room : screen.Width - 2 * gap);
        int h = Math.Min(Height, screen.Height - 2 * gap);
        var window = new Surface(IntPtr.Zero) {
            TopMost = true, Text = "空庭 · 快速预览", BackColor = paper,
            Bounds = new Rectangle(beside ? Left - gap - w : screen.Left + (screen.Width - w) / 2,
                screen.Top + (screen.Height - h) / 2, w, h)
        };
        using (var shape = Rounded(new Rectangle(0, 0, w, h), (int)(18 * scale)))
            window.Region = new Region(shape);
        window.FormClosing += (s,e) => {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; BeginInvoke(new Action(ClosePreview)); }
        };
        window.Show(this);
        return window;
    }

    private async void ShowPreview(string path)
    {
        hint.Hide(this);
        previewPath = path;
        Invalidate();
        if (preview == null)
        {
            preview = CreatePreview();
            previewLoading = preview.LoadPage(previewEnvironment, "shelf-preview.html", PreviewMessage);
        }
        var window = preview;
        try
        {
            await previewLoading;
            if (window != preview || path != previewPath) return;
            int index = Items.IndexOf(path);
            window.Core.PostWebMessageAsJson(json.Serialize(new {
                name = Path.GetFileName(path), path, previous = index > 0, next = index + 1 < Items.Count,
                paper = ColorTranslator.ToHtml(paper), shade = ColorTranslator.ToHtml(shade),
                ink = ColorTranslator.ToHtml(ink), accent = ColorTranslator.ToHtml(accent)
            }));
            window.FocusInput();
            string media = MediaKind(path);
            if (media != null && File.Exists(path))
            {
                SendMedia(window.Core, path, media);
                return;
            }
            string data = await Task.Run(() => new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(ReadPreview(path)));
            if (window == preview && path == previewPath) window.Core.PostWebMessageAsJson(data);
        }
        catch (Exception)
        {
            if (window != preview || path != previewPath) return;
            ClosePreview();
            MessageBox.Show(this, "无法加载预览，请检查文件是否可访问。", Text);
        }
    }

    internal static void SendMedia(CoreWebView2 core, string path, string media)
    {
        var file = core.Environment.CreateWebFileSystemFileHandle(path, CoreWebView2FileSystemHandlePermission.ReadOnly);
        core.PostWebMessageAsJson(new JavaScriptSerializer().Serialize(new { media, path }), new List<object> { file });
    }

    internal static string MediaKind(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".mp4": case ".m4v": case ".webm": case ".mov": return "video";
            case ".mp3": case ".m4a": case ".wav": case ".ogg": case ".flac": return "audio";
            default: return null;
        }
    }

    internal static object ReadPreview(string path)
    {
        bool folder = Directory.Exists(path);
        if (folder || !SamePath.Equals(Path.GetExtension(path), ".zip"))
            return QuickPreview.Read(new Search.Result { path = path, kind = folder ? "folder" : "file" });
        try
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                int count = zip.Entries.Count;
                var names = zip.Entries.Take(100).Select(item => item.FullName);
                return new { detail = count + " 项", text = count == 0 ? "空压缩包" :
                    String.Join("\n", names) + (count > 100 ? "\n…" : "") };
            }
        }
        catch (InvalidDataException) { return new { text = "无法读取此 ZIP 文件的目录" }; }
        catch (IOException) { return new { text = "无法读取文件" }; }
        catch (UnauthorizedAccessException) { return new { text = "无法访问文件" }; }
    }
}
