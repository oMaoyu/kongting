using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private bool snipping;
    private SnipOverlay overlay;
    private readonly List<PinnedShot> shots = new List<PinnedShot>();

    private void HideTools()
    {
        tray.ContextMenuStrip.Close();
        HidePanel();
        shelf.HideShelf();
        dock.Hide();
    }

    private async void StartSnip()
    {
        if (snipping) return;
        snipping = true;
        HideTools();
        // 等底栏和右键菜单从桌面合成画面中消失。
        await Task.Delay(140);
        if (IsDisposed) return;
        Bitmap frame = null;
        try
        {
            var bounds = SystemInformation.VirtualScreen;
            frame = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(frame))
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            overlay = new SnipOverlay(frame, bounds, ThemeAt(Cursor.Position), FinishSnip, privacyMode);
            overlay.FormClosed += (s, e) => { snipping = false; overlay = null; };
            overlay.Show();
        }
        catch (Exception)
        {
            if (overlay != null) overlay.Dispose();
            else if (frame != null) frame.Dispose();
            overlay = null;
            snipping = false;
            Report("无法截取当前屏幕。");
        }
    }

    private void FinishSnip(string action, Bitmap image, string color)
    {
        if (action == "pin") PinImage(image);
        else if (action == "ocr" || action == "table" || action == "qr") ReadShot(action, image);
        else if (action == "color")
        {
            try { Clipboard.SetText(color); }
            catch (Exception) { Report("无法复制色值，请重试。"); }
        }
        else ExportShot(action, image);
    }

    private async void ReadShot(string action, Bitmap image)
    {
        using (image)
        {
            if (privacyMode) return;
            string text;
            try { text = await Task.Run(() => ShotReader.Read(image, action)); }
            catch (NotSupportedException) { Report("当前系统没有可用的 OCR 语言包。"); return; }
            catch (Exception) { Report(action == "qr" ? "读取二维码失败。" : "文字识别失败。"); return; }
            if (IsDisposed || privacyMode) return;
            if (String.IsNullOrWhiteSpace(text)) Report(action == "qr" ? "选区内未识别到二维码。" : "选区内未识别到文字。");
            else OpenTextTools(text);
        }
    }

    private void PinClipboard()
    {
        if (privacyMode) return;
        HideTools();
        try
        {
            using (var image = Clipboard.GetImage())
            {
                if (image == null) { Report("剪贴板里没有图片。"); return; }
                PinImage(new Bitmap(image));
            }
        }
        catch (Exception) { Report("无法读取剪贴板图片。"); }
    }

    private void PinImage(Bitmap image)
    {
        if (privacyMode) { image.Dispose(); return; }
        var shot = new PinnedShot(image, ThemeAt(Cursor.Position), ExportShot);
        shots.Add(shot);
        shot.FormClosed += (s, e) => shots.Remove(shot);
        shot.Show();
    }

    private void ToggleShots()
    {
        if (privacyMode) return;
        bool show = !shots.Exists(f => f.Visible);
        foreach (var shot in shots) shot.Visible = show;
    }

    private void ExportShot(string action, Bitmap image)
    {
        using (image)
        try
        {
            if (action == "copy") { Clipboard.SetImage(image); return; }
            using (var dialog = new SaveFileDialog {
                Title = "保存截图", Filter = "PNG 图片|*.png", DefaultExt = "png",
                FileName = "空庭截图 " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + ".png",
                InitialDirectory = FileShelf.ScreenshotFolder, RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog() == DialogResult.OK) image.Save(dialog.FileName, ImageFormat.Png);
            }
        }
        catch (Exception) { Report(action == "copy" ? "无法复制图片，请重试。" : "无法保存图片，请检查保存位置。"); }
    }
}
