using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

internal sealed partial class FileShelf : Form
{
    private const int TopOfList = 96, RowHeight = 52, Footer = 58;
    private static readonly StringComparer SamePath = StringComparer.OrdinalIgnoreCase;
    private readonly List<string> held = new List<string>();
    private readonly HashSet<string> selected = new HashSet<string>(SamePath);
    private readonly ToolTip hint = new ToolTip { ShowAlways = true };
    private List<string> recent = new List<string>();
    private enum ShelfPage { Recent, Held, Favorites, Folders }
    private ShelfPage page;
    private bool basket { get { return page == ShelfPage.Held || page == ShelfPage.Favorites; } }
    private bool favoritesOnly { get { return page == ShelfPage.Favorites; } }
    private bool foldersPage { get { return page == ShelfPage.Folders; } }
    private List<string> Items { get { return foldersPage ? folders.Items : basket ? filtered : recent; } }
    private bool dragging, reading, pinDrop;
    private DragDropEffects accepting;
    private float scale;
    private int first, slots, width, height, screenRight;
    private Point hover = new Point(-1, -1), pressed;
    private string dragFrom;
    private Color paper, shade, accent, ink;
    private int BottomOfList { get { return height - Footer; } }
    protected override bool ShowWithoutActivation { get { return true; } }

    public FileShelf() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Kutei", "file-shelf.dat")) { }

    internal FileShelf(string path)
    {
        store = path;
        Text = "空庭 · 文件抽屉";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        AllowDrop = true;
    }

    public async void ShowShelf(string theme, CoreWebView2Environment environment)
    {
        if (Visible) return;
        previewEnvironment = environment;
        SetTheme(theme);
        LayoutShelf(Screen.FromPoint(Cursor.Position).Bounds);
        if (!loaded) LoadShelf();
        first = 0;
        hover = new Point(-1, -1);
        RefreshList();
        Show();
        if (reading) return;
        reading = true;
        recent = await Task.Run(() => ReadRecent());
        reading = false;
        if (Visible) RefreshList();
    }

    private void LayoutShelf(Rectangle screen)
    {
        screenRight = screen.Right;
        scale = (float)Surface.ScaleAt(screen.Location, Handle);
        slots = Math.Max(1, Math.Min(6, ((int)(screen.Height / scale) - TopOfList - Footer - 36) / RowHeight));
        width = Math.Min(412, (int)(screen.Width / scale) - 16);
        height = TopOfList + slots * RowHeight + Footer;
        int w = (int)(width * scale), h = (int)(height * scale);
        Bounds = new Rectangle(screen.Right - w - (int)(10 * scale), screen.Top + (screen.Height - h) / 2, w, h);
        using (var shape = Rounded(new Rectangle(0, 0, w, h), (int)(20 * scale)))
            Region = new Region(shape);
    }

    public void HideShelf()
    {
        if (!Visible) return;
        accepting = DragDropEffects.None;
        dragFrom = null;
        options.Close();
        ClosePreview();
        if (editor != null) editor.Close();
        hint.Hide(this);
        Hide();
    }

    public bool UnderCursor(Point screenPoint)
    {
        return dragging || choosingFolder || editor != null || options.Visible ||
            (preview != null && (preview.ContainsFocus || preview.Bounds.Contains(screenPoint))) ||
            (screenPoint.X >= Left && screenPoint.X < screenRight &&
            screenPoint.Y >= Top && screenPoint.Y < Bottom);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideShelf(); }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { hint.Dispose(); options.Dispose(); }
        base.Dispose(disposing);
    }

    private const string Downloads = "374DE290-123F-4565-9164-39C4925E467B", Screenshots = "B7BEDE81-DF94-4682-A7D8-57A52620B86F";

    // 系统的下载和屏幕截图目录都可以被用户重定向。
    private static string KnownFolder(string id)
    {
        var key = new Guid(id);
        IntPtr path;
        int status = SHGetKnownFolderPath(ref key, 0, IntPtr.Zero, out path);
        try { return status == 0 ? Marshal.PtrToStringUni(path) : null; }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    internal static string ScreenshotFolder
    {
        get { return KnownFolder(Screenshots) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures); }
    }

    internal static List<string> ReadRecent(string kind = null)
    {
        var files = new List<FileInfo>();
        var temporary = new[] { ".tmp", ".part", ".crdownload" };
        var folders = kind == "screenshots" ? new[] { Screenshots } : kind == "downloads" ? new[] { Downloads } : new[] { Downloads, Screenshots };
        foreach (var id in folders)
        {
            string path = KnownFolder(id);
            if (path == null) continue;
            try
            {
                var folder = new DirectoryInfo(path);
                files.AddRange(folder.EnumerateFiles().Where(f =>
                    (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 &&
                    !temporary.Contains(f.Extension, SamePath)));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return files.OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).Distinct(SamePath).Take(40).ToList();
    }

    private void RefreshList()
    {
        filtered = held.Where(p => (!favoritesOnly || favorites.Contains(p)) && (filter == null || GroupOf(p) == filter)).ToList();
        if (previewPath != null && !Items.Contains(previewPath, SamePath)) ClosePreview();
        first = Math.Max(0, Math.Min(first, Items.Count - slots));
        Invalidate();
    }

    private void Keep(string[] paths)
    {
        var incoming = new HashSet<string>(SamePath);
        var fresh = paths.Where(incoming.Add).ToArray();
        held.RemoveAll(incoming.Contains);
        held.InsertRange(0, fresh);
        selected.UnionWith(fresh);
        if (basket && favoritesOnly) favorites.UnionWith(fresh);
        if (basket && filter != null) foreach (string path in fresh) groups[path] = filter;
        if (basket) first = 0;
        SaveShelf();
        RefreshList();
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        accepting = DragDropEffects.None;
        if (!dragging && e.Data.GetDataPresent(DataFormats.FileDrop))
            accepting = (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : (e.AllowedEffect & DragDropEffects.Link);
        OnDragOver(e);
        Invalidate();
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        var tab = TabAt(Local(PointToClient(new Point(e.X, e.Y))));
        bool target = tab.HasValue ? tab == ShelfPage.Folders : foldersPage;
        if (target != pinDrop) { pinDrop = target; Invalidate(); }
        e.Effect = accepting;
    }

    protected override void OnDragLeave(EventArgs e)
    {
        accepting = DragDropEffects.None;
        Invalidate();
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        e.Effect = accepting;
        if (accepting == DragDropEffects.None) return;
        accepting = DragDropEffects.None;
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (files == null || files.Length == 0) { e.Effect = DragDropEffects.None; Invalidate(); return; }
        if (pinDrop) { AddFolders(files); return; }
        if (!basket) page = ShelfPage.Held;
        Keep(files);
    }

    private string RowAt(Point p)
    {
        if (p.Y < TopOfList || p.Y >= BottomOfList || p.X < 12 || p.X >= width - 12) return null;
        var i = first + (p.Y - TopOfList) / RowHeight;
        return i < Items.Count ? Items[i] : null;
    }

    private Point Local(Point p) { return new Point((int)(p.X / scale), (int)(p.Y / scale)); }

    private const int ActionWidth = 34;
    private int ActionsLeft { get { return width - 14 - (foldersPage ? 108 : 4 * ActionWidth); } }
    private enum RowAction { Body, Preview, Locate, Favorite, Hold, Unpin }
    private RowAction ActionAt(Point p)
    {
        if (p.X < ActionsLeft) return RowAction.Body;
        if (foldersPage) return p.X < ActionsLeft + ActionWidth ? RowAction.Preview : RowAction.Unpin;
        return (RowAction)Math.Min(4, 1 + (p.X - ActionsLeft) / ActionWidth);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        pressed = Local(e.Location);
        dragFrom = ActionAt(pressed) == RowAction.Body ? RowAt(pressed) : null;
    }

    private DataObject DragFiles(string from)
    {
        var paths = basket && selected.Contains(from) ? CheckedItems() : new[] { from };
        return new DataObject(DataFormats.FileDrop, paths);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point p = Local(e.Location);
        if (dragFrom != null && e.Button == MouseButtons.Left &&
            (Math.Abs(p.X - pressed.X) > 4 || Math.Abs(p.Y - pressed.Y) > 4))
        {
            var files = DragFiles(dragFrom);
            dragFrom = null;
            dragging = true;
            hint.Hide(this);
            try { DoDragDrop(files, DragDropEffects.Copy); }
            finally { dragging = false; }
            return;
        }
        if (p == hover) return;
        string file = RowAt(p);
        bool changed = RowAt(hover) != file || CloseBox.Contains(hover) != CloseBox.Contains(p) ||
            (file != null && ActionAt(hover) != ActionAt(p)) ||
            DownloadsBox.Contains(hover) != DownloadsBox.Contains(p) || ScreenshotsBox.Contains(hover) != ScreenshotsBox.Contains(p) ||
            AddFolderBox.Contains(hover) != AddFolderBox.Contains(p);
        hover = p;
        string tip = HintAt(p, file);
        if (hint.GetToolTip(this) != tip) hint.SetToolTip(this, tip);
        Cursor = file != null || CloseBox.Contains(p) || TabAt(p).HasValue ||
            (basket ? p.Y >= BottomOfList : foldersPage ? AddFolderBox.Contains(p) : DownloadsBox.Contains(p) || ScreenshotsBox.Contains(p))
            ? Cursors.Hand : Cursors.Default;
        if (changed) Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hover = new Point(-1, -1);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        dragFrom = null;
        if (e.Button != MouseButtons.Left) return;
        Point p = Local(e.Location);
        if (Math.Abs(p.X - pressed.X) > 4 || Math.Abs(p.Y - pressed.Y) > 4) return;
        if (CloseBox.Contains(p)) { HideShelf(); return; }
        if (foldersPage && AddFolderBox.Contains(p)) { PickFolder(); return; }
        if (page == ShelfPage.Recent && DownloadsBox.Contains(p)) { Reveal(KnownFolder(Downloads)); return; }
        if (page == ShelfPage.Recent && ScreenshotsBox.Contains(p)) { Reveal(ScreenshotFolder); return; }
        var tab = TabAt(p);
        if (tab.HasValue) { ChangePage(tab.Value); return; }
        else if (basket && FilterBox.Contains(p)) { GroupMenu(false); return; }
        else if (basket && GroupBox.Contains(p)) { GroupMenu(true); return; }
        else if (basket && RenameBox.Contains(p)) { EditSelection(true); return; }
        else if (basket && held.Count > 0 && AllBox.Contains(p)) ToggleAll();
        else
        {
            string file = RowAt(p);
            if (file == null) return;
            var action = ActionAt(p);
            if (action != ActionAt(pressed)) return;
            if (action == RowAction.Preview) { TogglePreview(file); return; }
            if (foldersPage)
            {
                if (action == RowAction.Unpin) { folders.Remove(file); RefreshList(); }
                else Reveal(file);
                return;
            }
            if (action == RowAction.Locate) { Reveal(file); return; }
            if (action == RowAction.Favorite)
            {
                if (!favorites.Remove(file)) favorites.Add(file);
                if (!held.Contains(file, SamePath)) { Keep(new[] { file }); return; }
                SaveShelf();
                RefreshList();
                return;
            }
            if (!basket && !held.Contains(file, SamePath)) { Keep(new[] { file }); return; }
            if (!basket || action == RowAction.Hold)
            {
                held.RemoveAll(path => SamePath.Equals(file, path));
                selected.Remove(file);
                favorites.Remove(file);
                groups.Remove(file);
                SaveShelf();
            }
            else if (!selected.Remove(file)) selected.Add(file);
        }
        RefreshList();
    }

    private void ToggleAll()
    {
        if (filtered.All(selected.Contains)) selected.ExceptWith(filtered);
        else selected.UnionWith(filtered);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        first -= Math.Sign(e.Delta) * 2;
        RefreshList();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        switch (key)
        {
            case Keys.Escape:
                if (preview != null) ClosePreview(); else HideShelf();
                return true;
            case Keys.Enter:
                if (!foldersPage) return base.ProcessCmdKey(ref msg, key);
                if (Items.Count == 0) { PickFolder(); return true; }
                goto case Keys.Control | Keys.Enter;
            case Keys.F3: case Keys.Control | Keys.Enter:
                if (Items.Count == 0) return true;
                var path = RowAt(hover) ?? previewPath ?? Items[first];
                if (key == Keys.F3) TogglePreview(path); else Reveal(path);
                return true;
            case Keys.Control | Keys.A: if (basket) selected.UnionWith(filtered); break;
            case Keys.F2: if (basket) EditSelection(true); return true;
            case Keys.Left: case Keys.Right:
                int tab = (int)page + (key == Keys.Right ? 1 : -1);
                ChangePage((ShelfPage)Math.Max(0, Math.Min((int)ShelfPage.Folders, tab)));
                return true;
            case Keys.Up: case Keys.Down:
                int step = key == Keys.Up ? -1 : 1;
                if (preview != null) { StepPreview(step); return true; }
                first += step;
                break;
            default: return base.ProcessCmdKey(ref msg, key);
        }
        RefreshList();
        return true;
    }

    private Rectangle CloseBox { get { return new Rectangle(width - 48, 10, 34, 34); } }
    private Rectangle TabBox(ShelfPage tab)
    {
        int w = (width - 46) / 4;
        return new Rectangle(17 + (int)tab * (w + 4), 53, w, 33);
    }

    private ShelfPage? TabAt(Point point)
    {
        for (int i = 0; i <= (int)ShelfPage.Folders; i++)
            if (TabBox((ShelfPage)i).Contains(point)) return (ShelfPage)i;
        return null;
    }

    private void ChangePage(ShelfPage tab)
    {
        page = tab;
        filter = null;
        first = 0;
        RefreshList();
    }
    private Rectangle FilterBox { get { return new Rectangle(16, height - 46, width - 222, 34); } }
    private Rectangle GroupBox { get { return new Rectangle(width - 202, height - 46, 52, 34); } }
    private Rectangle RenameBox { get { return new Rectangle(width - 148, height - 46, 52, 34); } }
    private Rectangle AllBox { get { return new Rectangle(width - 95, height - 46, 82, 34); } }
    private Rectangle DownloadsBox { get { return new Rectangle(16, height - 46, width / 2 - 20, 34); } }
    private Rectangle ScreenshotsBox { get { return new Rectangle(width / 2 + 4, height - 46, width / 2 - 20, 34); } }

    private void SetTheme(string theme)
    {
        bool stage = theme == "stage", blue = theme == "pokemon";
        paper = ColorTranslator.FromHtml(blue ? "#162d45" : stage ? "#271725" : "#1d211f");
        shade = ColorTranslator.FromHtml(blue ? "#213f5e" : stage ? "#571626" : "#34302a");
        accent = ColorTranslator.FromHtml(blue ? "#ffdd69" : stage ? "#ffda84" : "#ffb466");
        ink = ColorTranslator.FromHtml(blue ? "#f8fcff" : stage ? "#fff1d7" : "#ffe4bd");
    }

    private static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int n = radius * 2;
        path.AddArc(rect.Left, rect.Top, n, n, 180, 90);
        path.AddArc(rect.Right - n, rect.Top, n, n, 270, 90);
        path.AddArc(rect.Right - n, rect.Bottom - n, n, n, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - n, n, n, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void Fill(Graphics g, Rectangle rect, int radius, Color color)
    {
        using (var shape = Rounded(rect, radius))
        using (var brush = new SolidBrush(color)) g.FillPath(brush, shape);
    }

    private static void Label(Graphics g, string text, Rectangle bounds, Font font, Color color, bool center = false)
    {
        using (var layout = new StringFormat { Alignment = center ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        using (var brush = new SolidBrush(color)) g.DrawString(text, font, brush, bounds, layout);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(scale, scale);
        var bounds = new Rectangle(0, 0, width - 1, height - 1);
        using (var background = new LinearGradientBrush(bounds, shade, paper, 60f))
        using (var shape = Rounded(bounds, 20))
        using (var border = new Pen(Color.FromArgb(95, accent), 1.5f))
        {
            g.FillRectangle(background, bounds);
            g.DrawPath(border, shape);
        }
        using (var title = new Font("Microsoft YaHei UI", 16, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var normal = new Font("Microsoft YaHei UI", 13, GraphicsUnit.Pixel))
        using (var small = new Font("Microsoft YaHei UI", 11, GraphicsUnit.Pixel))
        using (var symbol = new Font("Segoe MDL2 Assets", 17, GraphicsUnit.Pixel))
        {
            Label(g, "\uE7B8", new Rectangle(17, 10, 26, 34), symbol, accent, true);
            Label(g, "文件抽屉", new Rectangle(48, 10, width - 100, 34), title, ink);
            if (CloseBox.Contains(hover)) Fill(g, CloseBox, 11, Color.FromArgb(24, ink));
            Label(g, "×", CloseBox, title, ink, true);
            int count = filtered.Count(selected.Contains);
            if (basket && count > 0)
                Label(g, "已选 " + count + " 项", new Rectangle(width-144, 10, 98, 34), small, accent, true);
            Fill(g, TabBox(page), 10, Color.FromArgb(37, accent));
            Label(g, "最近文件", TabBox(ShelfPage.Recent), normal, page == ShelfPage.Recent ? accent : ink, true);
            Label(g, "已暂存  " + held.Count, TabBox(ShelfPage.Held), normal, page == ShelfPage.Held ? accent : ink, true);
            Label(g, "收藏  " + favorites.Count, TabBox(ShelfPage.Favorites), normal, favoritesOnly ? accent : ink, true);
            Label(g, "常用文件夹", TabBox(ShelfPage.Folders), normal, foldersPage ? accent : ink, true);
            if (Items.Count == 0)
            {
                Label(g, foldersPage ? "拖入文件夹即可固定" : basket ? "拖入文件或文件夹" : reading ? "正在读取…" : "暂无下载或截图",
                    new Rectangle(10, TopOfList, width - 20, BottomOfList - TopOfList), normal, ink, true);
            }
            for (int i = 0; i < slots && first + i < Items.Count; i++)
                DrawRow(g, Items[first + i], TopOfList + i * RowHeight, normal, small, symbol);
            if (Items.Count > slots)
            {
                int bar = Math.Max(16, slots * slots * RowHeight / Items.Count);
                int top = TopOfList + (slots * RowHeight - bar) * first / (Items.Count - slots);
                Fill(g, new Rectangle(width - 8, top, 3, bar), 1, Color.FromArgb(107, ink));
            }
            using (var line = new Pen(Color.FromArgb(50, ink)))
                g.DrawLine(line, 20, BottomOfList + 3, width - 20, BottomOfList + 3);
            if (basket)
            {
                Fill(g, FilterBox, 10, Color.FromArgb(18, ink));
                Label(g, FilterLabel, new Rectangle(FilterBox.X+6, FilterBox.Y, FilterBox.Width-30, 34), small, ink);
                Label(g, "\uE70D", new Rectangle(FilterBox.Right-24, FilterBox.Y, 20, 34), symbol, ink, true);
                var disabled = Color.FromArgb(104, ink);
                Label(g, "分组", GroupBox, normal, count > 0 ? accent : disabled, true);
                Label(g, "改名", RenameBox, normal, count > 0 ? accent : disabled, true);
                Label(g, count > 0 && count == filtered.Count ? "取消全选" : "全选", AllBox, normal, filtered.Count > 0 ? accent : disabled, true);
            }
            else if (foldersPage)
            {
                Fill(g, AddFolderBox, 10, Color.FromArgb(AddFolderBox.Contains(hover) ? 56 : 31, accent));
                Label(g, "＋  添加文件夹", AddFolderBox, normal, accent, true);
            }
            else
            {
                DrawFolderButton(g, DownloadsBox, "下载目录", "\uE896", normal, symbol);
                DrawFolderButton(g, ScreenshotsBox, "截图目录", "\uE91B", normal, symbol);
            }
            if (accepting != DragDropEffects.None)
            {
                var drop = new Rectangle(6, TopOfList, width - 12, height - TopOfList - 6);
                if (pinDrop && !foldersPage) Fill(g, TabBox(ShelfPage.Folders), 10, Color.FromArgb(45, accent));
                Fill(g, drop, 16, Color.FromArgb(243, paper));
                Label(g, pinDrop ? "松开以固定文件夹" : "松开即可暂存", drop, title, accent, true);
            }
        }
    }

    private void DrawFolderButton(Graphics g, Rectangle box, string label, string glyph, Font normal, Font symbol)
    {
        Fill(g, box, 10, Color.FromArgb(box.Contains(hover) ? 38 : 16, accent));
        int x = box.X + box.Width / 2;
        Label(g, glyph, new Rectangle(x - 41, box.Y, 23, box.Height), symbol, accent, true);
        Label(g, label, new Rectangle(x - 14, box.Y, 60, box.Height), normal, ink, true);
    }

    private void DrawRow(Graphics g, string path, int y, Font normal, Font small, Font symbol)
    {
        bool marked = basket ? selected.Contains(path) : held.Contains(path, SamePath);
        var row = new Rectangle(12, y, width - 24, RowHeight - 2);
        bool hot = row.Contains(hover);
        bool viewing = SamePath.Equals(path, previewPath);
        if (viewing) Fill(g, row, 12, Color.FromArgb(34, accent));
        else if (hot || (basket && marked)) Fill(g, row, 12, Color.FromArgb(hot ? 32 : 17, ink));
        var tile = new Rectangle(21, y + 9, 33, 33);
        string name = Path.GetFileName(path);
        if (foldersPage)
        {
            Fill(g, tile, 10, Color.FromArgb(31, accent));
            Label(g, "\uED25", tile, symbol, accent, true);
        }
        else if (basket)
        {
            using (var pen = new Pen(marked ? accent : Color.FromArgb(140, ink), 1.5f))
            {
                g.DrawEllipse(pen, 29, y + 17, 17, 17);
                if (marked) g.DrawLines(pen, new[] { new Point(33, y + 25), new Point(36, y + 28), new Point(42, y + 22) });
            }
        }
        else
        {
            Fill(g, tile, 10, Color.FromArgb(31, accent));
            string ext = Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
            if (ext.Length > 0 && ext.Length <= 4)
                Label(g, ext, new Rectangle(tile.X - 4, tile.Y, tile.Width + 8, tile.Height), small, accent, true);
            else Label(g, "文件", tile, small, accent, true);
        }
        string group = foldersPage ? "" : GroupOf(path);
        Label(g, String.IsNullOrEmpty(name) ? path : name, new Rectangle(61, y + 5, ActionsLeft - 63, 22), normal, ink);
        Label(g, (group.Length == 0 ? "" : group + " · ") + Path.GetDirectoryName(path),
            new Rectangle(61, y + 26, ActionsLeft - 63, 19), small, Color.FromArgb(170, ink));
        bool favorite = favorites.Contains(path);
        var over = hot ? ActionAt(hover) : RowAction.Body;
        DrawAction(g, y, symbol, RowAction.Preview, "\uE7B3", over, viewing);
        if (foldersPage)
        {
            var unpin = new Rectangle(ActionsLeft + ActionWidth, y + 8, 74, 34);
            if (over == RowAction.Unpin) Fill(g, unpin, 9, Color.FromArgb(32, accent));
            Label(g, "取消固定", unpin, small, over == RowAction.Unpin ? accent : Color.FromArgb(190, ink), true);
            return;
        }
        DrawAction(g, y, symbol, RowAction.Locate, "\uED25", over, false);
        DrawAction(g, y, symbol, RowAction.Favorite, favorite ? "\uE735" : "\uE734", over, favorite);
        DrawAction(g, y, symbol, RowAction.Hold, basket ? "\uE711" : marked ? "\uE73E" : "\uE710", over, !basket);
    }

    private void DrawAction(Graphics g, int y, Font symbol, RowAction action, string glyph, RowAction over, bool active)
    {
        var box = new Rectangle(ActionsLeft + ((int)action - 1) * ActionWidth, y + 8, ActionWidth, 34);
        if (over == action) Fill(g, box, 9, Color.FromArgb(32, accent));
        Label(g, glyph, box, symbol, active || over == action ? accent : Color.FromArgb(174, ink), true);
    }

    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
