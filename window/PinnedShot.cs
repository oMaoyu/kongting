using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class PinnedShot : Form
{
    private readonly Bitmap image;
    private readonly Action<string, Bitmap> onAction;
    private readonly Color accent, hover;
    private readonly ToolTip tips = new ToolTip { InitialDelay = 350 };
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly string[] labels = { "复制", "另存为", "关闭" };
    private double zoom;
    private int unit = 32, hot = -1, pressed = -1;
    private Point origin;
    private bool dragging, over;

    protected override bool ShowWithoutActivation { get { return true; } }

    public PinnedShot(Bitmap image, string theme, Action<string, Bitmap> onAction)
    {
        this.image = image;
        this.onAction = onAction;
        Text = "空庭 · 贴图";
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        ResizeRedraw = true;
        bool stage = theme == "stage", blue = theme == "pokemon";
        BackColor = ColorTranslator.FromHtml(blue ? "#162d45" : stage ? "#271725" : "#1d211f");
        accent = ColorTranslator.FromHtml(blue ? "#ffdd69" : stage ? "#ffda84" : "#ffb466");
        hover = ColorTranslator.FromHtml(blue ? "#304d66" : stage ? "#5a2836" : "#483a2e");
        BuildMenu();
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        zoom = Math.Min(1, Fit(screen) * .75);
        var size = ImageSize();
        Bounds = new Rectangle(screen.X + (screen.Width - size.Width) / 2,
            screen.Y + (screen.Height - size.Height) / 2, size.Width, size.Height);
    }

    private void BuildMenu()
    {
        menu.Renderer = new MenuRenderer(this);
        menu.Items.Add(new ToolStripMenuItem("复制", null, (s, e) => Run(0)) { ShortcutKeyDisplayString = "Ctrl+C" });
        menu.Items.Add(new ToolStripMenuItem("另存为…", null, (s, e) => Run(1)) { ShortcutKeyDisplayString = "Ctrl+S" });
        var restore = new ToolStripMenuItem("还原大小", null, (s, e) => Restore()) { ShortcutKeyDisplayString = "双击" };
        menu.Items.Add(restore);
        var opacity = new ToolStripMenuItem("不透明度");
        foreach (int percent in new[] { 100, 85, 70, 50, 30 })
        {
            var item = new ToolStripMenuItem(percent + "%") { Checked = percent == 100 };
            item.Click += (s, e) => {
                Opacity = percent / 100.0;
                foreach (ToolStripMenuItem choice in opacity.DropDownItems) choice.Checked = choice == item;
            };
            opacity.DropDownItems.Add(item);
        }
        menu.Items.Add(opacity);
        var pin = new ToolStripMenuItem("始终置顶") { Checked = true, CheckOnClick = true };
        pin.CheckedChanged += (s, e) => TopMost = pin.Checked;
        menu.Items.Add(pin);
        menu.Items.Add(new ToolStripMenuItem("关闭", null, (s, e) => Close()) { ShortcutKeyDisplayString = "Esc" });
        menu.Opening += (s, e) => {
            restore.Text = "还原大小  ·  " + Math.Round(zoom * 100) + "%";
            over = false;
            Invalidate();
        };
        ContextMenuStrip = menu;
    }

    private void Run(int index)
    {
        if (index == 2) Close();
        else onAction(index == 0 ? "copy" : "save", (Bitmap)image.Clone());
    }

    private double Fit(Rectangle screen)
    {
        return Math.Min((screen.Width - 2.0) / image.Width, (screen.Height - 2.0) / image.Height);
    }

    private Size ImageSize()
    {
        return new Size(Math.Max(1, (int)Math.Round(image.Width * zoom)) + 2,
            Math.Max(1, (int)Math.Round(image.Height * zoom)) + 2);
    }

    private void Restore()
    {
        var screen = Screen.FromControl(this).WorkingArea;
        ResizeAt(1, new Point(Width / 2, Height / 2), screen);
    }

    private void ResizeAt(double next, Point anchor, Rectangle screen)
    {
        double min = Math.Min(1, 56.0 / Math.Max(image.Width, image.Height));
        zoom = Math.Min(Math.Min(8, Fit(screen)), Math.Max(min, next));
        var size = ImageSize();
        // 放大时保持指针下的像素不动，直到窗口边缘触及工作区。
        int x = Left + anchor.X - (int)Math.Round((double)anchor.X * size.Width / Width);
        int y = Top + anchor.Y - (int)Math.Round((double)anchor.Y * size.Height / Height);
        Bounds = new Rectangle(Math.Max(screen.Left, Math.Min(screen.Right - size.Width, x)),
            Math.Max(screen.Top, Math.Min(screen.Bottom - size.Height, y)), size.Width, size.Height);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ResizeAt(zoom * Math.Pow(1.15, e.Delta / 120.0), e.Location, Screen.FromPoint(PointToScreen(e.Location)).WorkingArea);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == (Keys.Control | Keys.C)) { Run(0); return true; }
        if (key == (Keys.Control | Keys.S)) { Run(1); return true; }
        if (key == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, key);
    }

    private Rectangle Toolbar
    {
        get { return new Rectangle(Width - unit * 3 - unit / 4, unit / 4, unit * 3, unit); }
    }

    private bool HasToolbar { get { return Width >= unit * 4 && Height >= unit * 2; } }

    private int ButtonAt(Point point)
    {
        return HasToolbar && Toolbar.Contains(point) ? (point.X - Toolbar.X) / unit : -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        origin = e.Location;
        pressed = ButtonAt(origin);
        dragging = pressed < 0;
        if (dragging && e.Clicks == 2) { dragging = false; Restore(); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging && e.Button == MouseButtons.Left)
        {
            Location = new Point(Left + e.X - origin.X, Top + e.Y - origin.Y);
            return;
        }
        int next = ButtonAt(e.Location);
        if (over && next == hot) return;
        over = true;
        hot = next;
        Cursor = hot < 0 ? Cursors.SizeAll : Cursors.Hand;
        tips.SetToolTip(this, hot < 0 ? "" : labels[hot]);
        Invalidate(Toolbar);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        over = false;
        hot = -1;
        Invalidate(Toolbar);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        dragging = false;
        int hit = pressed;
        pressed = -1;
        if (hit >= 0 && hit == ButtonAt(e.Location)) Run(hit);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        unit = (int)Math.Round(GetDpiForWindow(Handle) / 3.0);
        g.InterpolationMode = zoom > 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        if (zoom == 1) g.DrawImageUnscaled(image, 1, 1);
        else g.DrawImage(image, new Rectangle(1, 1, Width - 2, Height - 2));
        g.PixelOffsetMode = PixelOffsetMode.Default;
        using (var frame = new Pen(accent)) g.DrawRectangle(frame, 0, 0, Width - 1, Height - 1);
        if (!over || !HasToolbar) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(Toolbar.X, Toolbar.Y);
        g.ScaleTransform(unit / 32f, unit / 32f);
        using (var shape = new GraphicsPath())
        using (var brush = new SolidBrush(BackColor))
        using (var line = new Pen(accent, 1.6f) { LineJoin = LineJoin.Round })
        {
            shape.AddArc(0, 0, 32, 32, 90, 180);
            shape.AddArc(64, 0, 32, 32, 270, 180);
            shape.CloseFigure();
            g.FillPath(brush, shape);
            if (hot >= 0)
            {
                brush.Color = hover;
                g.FillEllipse(brush, hot * 32 + 2, 2, 28, 28);
            }
            g.DrawRectangle(line, 13, 13, 10, 10);
            g.DrawLines(line, new[] { new Point(10, 19), new Point(9, 19), new Point(9, 9), new Point(19, 9), new Point(19, 10) });
            g.DrawLine(line, 48, 8, 48, 18);
            g.DrawLines(line, new[] { new Point(43, 13), new Point(48, 18), new Point(53, 13) });
            g.DrawLines(line, new[] { new Point(41, 18), new Point(41, 23), new Point(55, 23), new Point(55, 18) });
            g.DrawLine(line, 74, 10, 86, 22);
            g.DrawLine(line, 86, 10, 74, 22);
        }
    }

    private sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly PinnedShot shot;
        public MenuRenderer(PinnedShot shot) { this.shot = shot; RoundedEdges = false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(shot.BackColor); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected) using (var brush = new SolidBrush(shot.hover))
                e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = shot.accent;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = shot.accent;
            base.OnRenderArrow(e);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tips.Dispose();
            menu.Dispose();
            image.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
}
