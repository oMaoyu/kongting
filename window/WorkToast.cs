using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class WorkToast : Form
{
    private enum Phase { Entering, Waiting, Leaving }
    private readonly string project, label;
    private readonly Action open, review;
    private readonly Color shade, accent;
    private readonly Timer timer = new Timer { Interval = 15 };
    private readonly Stopwatch elapsed = new Stopwatch();
    private Phase phase;
    private int remaining = 11000, right, width;
    private float scale;
    private bool over, overClose, overReview;
    private Rectangle CloseBox { get { return new Rectangle(width - 46, 21, 34, 34); } }
    private Rectangle ReviewBox { get { return new Rectangle(width / 2 + 3, 72, width / 2 - 18, 30); } }
    private int CardHeight { get { return review == null ? 76 : 115; } }

    public WorkToast(string theme, string project, string label, Action open, Action review = null)
    {
        this.project = project;
        this.label = label;
        this.open = open;
        this.review = review;
        Text = "空庭 · 工作提醒";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        SetStyle(ControlStyles.Selectable, false);
        DoubleBuffered = true;
        TopMost = true;
        Cursor = Cursors.Hand;
        Opacity = 0;
        bool stage = theme == "stage", blue = theme == "pokemon";
        BackColor = ColorTranslator.FromHtml(blue ? "#162d45" : stage ? "#271725" : "#1d211f");
        ForeColor = ColorTranslator.FromHtml(blue ? "#f8fcff" : stage ? "#fff1d7" : "#ffe4bd");
        shade = ColorTranslator.FromHtml(blue ? "#213f5e" : stage ? "#571626" : "#34302a");
        accent = ColorTranslator.FromHtml(blue ? "#ffdd69" : stage ? "#ffda84" : "#ffb466");
        timer.Tick += Advance;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return cp;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var screen = Screen.PrimaryScreen.Bounds;
        scale = GetDpiForWindow(Handle) / 96f;
        width = Math.Min(328, (int)(screen.Width / scale) - 32);
        right = screen.Right - (int)(16 * scale);
        int w = (int)(width * scale), h = (int)(CardHeight * scale);
        Bounds = new Rectangle(right - w + (int)(14 * scale), screen.Bottom - (int)(85 * scale) - h, w, h);
        using (var path = Rounded(0, 0, w, h, 18 * scale)) Region = new Region(path);
        elapsed.Start();
        timer.Start();
    }

    private void Advance(object sender, EventArgs e)
    {
        if (phase == Phase.Waiting)
        {
            phase = Phase.Leaving;
            elapsed.Restart();
            timer.Interval = 15;
        }
        bool entering = phase == Phase.Entering;
        double t = Math.Min(1, elapsed.Elapsed.TotalMilliseconds / (entering ? 210 : 165));
        double value = entering ? 1 - Math.Pow(1 - t, 3) : 1 - t * t;
        Opacity = value;
        Left = right - Width + (int)Math.Round(14 * scale * (1 - value));
        if (t < 1) return;
        timer.Stop();
        if (!entering) { Close(); return; }
        phase = Phase.Waiting;
        if (!over) ResumeTimeout();
    }

    private void ResumeTimeout()
    {
        // 静止期间只需一次到期回调。
        timer.Interval = remaining;
        elapsed.Restart();
        timer.Start();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        over = true;
        if (phase == Phase.Waiting)
        {
            timer.Stop();
            remaining = Math.Max(1, remaining - (int)elapsed.ElapsedMilliseconds);
        }
        Invalidate();
    }

    private bool OnCloseButton(Point p)
    {
        return CloseBox.Contains((int)(p.X / scale), (int)(p.Y / scale));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool close = OnCloseButton(e.Location);
        bool code = review != null && ReviewBox.Contains((int)(e.X / scale), (int)(e.Y / scale));
        if (close == overClose && code == overReview) return;
        overClose = close;
        overReview = code;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        over = overClose = overReview = false;
        if (phase == Phase.Waiting) ResumeTimeout();
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        bool activate = !OnCloseButton(e.Location);
        bool code = review != null && ReviewBox.Contains((int)(e.X / scale), (int)(e.Y / scale));
        Close();
        if (code) review();
        else if (activate) open();
    }

    private static GraphicsPath Rounded(float x, float y, float w, float h, float radius)
    {
        var path = new GraphicsPath();
        float d = 2 * radius;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using (var fill = new LinearGradientBrush(new Rectangle(0, 0, width, CardHeight), shade, BackColor, 15f))
        using (var frame = Rounded(.5f, .5f, width - 1, CardHeight - 1, 18))
        using (var tile = Rounded(16, 17, 42, 42, 12))
        using (var brush = new SolidBrush(Color.FromArgb(36, accent)))
        using (var pen = new Pen(Color.FromArgb(over ? 175 : 92, accent)))
        {
            g.FillRectangle(fill, 0, 0, width, CardHeight);
            g.DrawPath(pen, frame);
            g.FillPath(brush, tile);
            pen.Color = accent;
            pen.Width = 2;
            pen.StartCap = pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, new[] { new Point(28, 32), new Point(34, 38), new Point(28, 44) });
            g.DrawLine(pen, 37, 44, 46, 44);
            if (overClose) g.FillEllipse(brush, CloseBox);
            pen.Color = overClose ? accent : Color.FromArgb(190, ForeColor);
            pen.Width = 1.6f;
            int x = width - 29;
            g.DrawLine(pen, x - 5, 33, x + 5, 43);
            g.DrawLine(pen, x + 5, 33, x - 5, 43);
            using (var title = new Font("Microsoft YaHei UI", 15, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var detail = new Font("Microsoft YaHei UI", 13, GraphicsUnit.Pixel))
            using (var layout = new StringFormat { LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                brush.Color = ForeColor;
                g.DrawString(project, title, brush, new Rectangle(70, 13, width - 120, 25), layout);
                brush.Color = accent;
                g.DrawString(label, detail, brush, new Rectangle(70, 39, width - 120, 22), layout);
                if (review != null)
                {
                    layout.Alignment = StringAlignment.Center;
                    var button = ReviewBox;
                    using (var face = Rounded(button.X, button.Y, button.Width, button.Height, 10))
                    {
                        brush.Color = Color.FromArgb(overReview ? 68 : 35, accent);
                        g.FillPath(brush, face);
                    }
                    brush.Color = accent;
                    g.DrawString("审阅代码", detail, brush, button, layout);
                    brush.Color = ForeColor;
                    g.DrawString("查看会话", detail, brush, new Rectangle(15, 72, button.Width, button.Height), layout);
                }
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
}
