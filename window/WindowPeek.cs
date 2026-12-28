using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private WindowPeek peek;

    private void InitPeek()
    {
        dock.VisibleChanged += (s, e) => { if (!dock.Visible && peek != null) peek.Hide(); };
    }

    private bool TrackPeek(Point point)
    {
        return peek != null && peek.Visible && peek.Track(point);
    }

    private bool PeekMessage(string action, Dictionary<string,string> request)
    {
        if (action == "peek")
        {
            bool manual = request["manual"] == "true";
            if (privacyMode)
            {
                if (manual) windows.Activate(request["ids"].Split(',')[0], false);
                return true;
            }
            if (!dock.Visible || pinMenu.Visible || wifiTarget != null || (!manual && popup != null)) return true;
            ClosePopup();
            if (peek == null)
            {
                peek = new WindowPeek(dock, windows);
                peek.Changed += () => refreshDock = DateTime.UtcNow.AddMilliseconds(150);
            }
            peek.Present(request["ids"], Int32.Parse(request["center"]), ThemeAt(Cursor.Position));
            return true;
        }
        if (peek != null && peek.Visible) peek.Hide();
        if (action != "cycle") return false;
        windows.Activate(request["id"], false);
        refreshDock = DateTime.UtcNow.AddMilliseconds(150);
        return true;
    }
}

internal sealed class WindowPeek : Form
{
    private readonly DockWindows windows;
    private readonly List<IntPtr> thumbnails = new List<IntPtr>();
    private readonly ToolTip hints = new ToolTip { InitialDelay = 450 };
    private readonly Font uiFont = new Font("Microsoft YaHei UI", 9f);
    private Rectangle anchor;
    private DateTime leaveAt;
    private string[] ids;
    private string group;
    private int first, capacity;
    private double scale;
    private Color accent, hover, tile;
    public event Action Changed;
    protected override bool ShowWithoutActivation { get { return true; } }

    public WindowPeek(Form dock, DockWindows source)
    {
        windows = source;
        Owner = dock;
        FormBorderStyle = FormBorderStyle.None;
        Font = uiFont;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        KeyDown += (s,e) => { if (e.KeyCode == Keys.Escape) Hide(); };
        VisibleChanged += (s,e) => { if (!Visible) { ClearPage(); ids = null; group = null; } };
    }

    private int Px(int units) { return (int)Math.Round(units * scale); }

    public void Present(string keys, int center, string theme)
    {
        scale = GetDpiForWindow(Owner.Handle) / 96.0;
        int barTop = Owner.Bottom - Px(66);
        anchor = new Rectangle(Owner.Left + center - Px(24), barTop, Px(48), Px(66));
        leaveAt = DateTime.UtcNow.AddMilliseconds(500);
        if (Visible && group == keys) return;
        group = keys;
        ids = keys.Split(',').Where(id => windows.Resolve(id) != IntPtr.Zero).ToArray();
        if (ids.Length == 0) { Hide(); return; }
        var screen = Screen.FromControl(Owner).Bounds;
        capacity = Math.Max(1, Math.Min(4, (screen.Width - Px(86)) / Px(220)));
        int width = Math.Min(ids.Length, capacity) * Px(220) + Px(ids.Length > capacity ? 78 : 16);
        int left = Math.Max(screen.Left + Px(8), Math.Min(screen.Right - width - Px(8), Owner.Left + center - width / 2));
        Bounds = new Rectangle(left, barTop - Px(184), width, Px(175));
        int d = Px(32);
        using (var path = new GraphicsPath())
        {
            path.AddArc(0,0,d,d,180,90);
            path.AddArc(Width-d,0,d,d,270,90);
            path.AddArc(Width-d,Height-d,d,d,0,90);
            path.AddArc(0,Height-d,d,d,90,90);
            path.CloseFigure();
            Region = new Region(path);
        }
        bool ocean = theme == "pokemon", stage = theme == "stage";
        BackColor = ColorTranslator.FromHtml(ocean ? "#162d45" : stage ? "#271725" : "#1d211f");
        ForeColor = ColorTranslator.FromHtml(ocean ? "#f8fcff" : stage ? "#fff1d7" : "#ffe4bd");
        accent = ColorTranslator.FromHtml(ocean ? "#ffdd69" : stage ? "#ffda84" : "#ffb466");
        tile = ColorTranslator.FromHtml(ocean ? "#213f5e" : stage ? "#402030" : "#34302a");
        hover = ColorTranslator.FromHtml(ocean ? "#345674" : stage ? "#63263a" : "#4b3b2b");
        Page(0);
        Show();
    }

    public bool Track(Point point)
    {
        // 浮层与底栏间保留一小段穿越时间。
        if (Bounds.Contains(point) || anchor.Contains(point)) leaveAt = DateTime.UtcNow.AddMilliseconds(350);
        if (DateTime.UtcNow >= leaveAt) Hide();
        return Visible;
    }

    private void Page(int start)
    {
        SuspendLayout();
        ClearPage();
        first = start;
        int left = Px(8);
        if (ids.Length > capacity)
        {
            var back = MakeButton(new Rectangle(Px(6),Px(52),Px(30),Px(70)), "‹", "上一页", () => Page(first - capacity));
            var next = MakeButton(new Rectangle(Width-Px(36),Px(52),Px(30),Px(70)), "›", "下一页", () => Page(first + capacity));
            back.Enabled = first > 0;
            next.Enabled = first + capacity < ids.Length;
            left = Px(39);
        }
        for (int i = first; i < Math.Min(first + capacity, ids.Length); i++)
            Card(ids[i], left + (i - first) * Px(220));
        ResumeLayout();
    }

    private Button MakeButton(Rectangle bounds, string text, string label, Action click)
    {
        var button = new Button {
            Bounds = bounds, Text = text, AccessibleName = label, FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand, ForeColor = ForeColor, BackColor = tile, UseMnemonic = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = hover;
        button.Click += (s,e) => click();
        hints.SetToolTip(button, label);
        Controls.Add(button);
        return button;
    }

    private void Card(string id, int x)
    {
        var window = windows.Resolve(id);
        if (window == IntPtr.Zero) return;
        var text = new StringBuilder(360);
        GetWindowText(window, text, text.Capacity);
        int pid;
        GetWindowThreadProcessId(window, out pid);
        string path = DockWindows.ImagePath(pid);
        string title = text.Length != 0 ? text.ToString() : path == null ? "应用窗口" : windows.NameFor(path);
        bool minimized = IsIconic(window);
        Action activate = () => Choose(id, "activate");
        var heading = MakeButton(new Rectangle(x+Px(3), Px(9), Px(152), Px(34)), "", title, activate);
        heading.Paint += (s,e) => TextRenderer.DrawText(e.Graphics, title, Font,
            Rectangle.Inflate(heading.ClientRectangle, -Px(6), 0), heading.ForeColor,
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        if (GetForegroundWindow() == window) heading.ForeColor = accent;
        if (minimized) MakeButton(new Rectangle(x+Px(155),Px(9),Px(31),Px(34)), "□", "还原", activate);
        else MakeButton(new Rectangle(x+Px(155),Px(9),Px(31),Px(34)), "−", "最小化", () => Choose(id,"minimize"));
        var close = MakeButton(new Rectangle(x+Px(186),Px(9),Px(31),Px(34)), "×", "关闭窗口", () => Choose(id,"close"));
        close.FlatAppearance.MouseOverBackColor = Color.FromArgb(161, 53, 63);
        var preview = MakeButton(new Rectangle(x+Px(3),Px(43),Px(214),Px(121)), "", title, activate);
        var area = Rectangle.Inflate(preview.Bounds,-Px(6),-Px(5));
        if (!minimized && Register(window, area)) return;
        preview.Text = minimized ? "已最小化" : "切换到此窗口";
        preview.ForeColor = accent;
        if (path == null) return;
        string uri = windows.IconFor(path);
        using (var stream = new MemoryStream(Convert.FromBase64String(uri.Substring(uri.IndexOf(',') + 1))))
        using (var icon = Image.FromStream(stream))
            preview.Image = new Bitmap(icon, Px(30), Px(30));
        preview.TextImageRelation = TextImageRelation.ImageAboveText;
    }

    private void Choose(string id, string action)
    {
        Hide();
        windows.WindowAction(id, action);
        if (Changed != null) Changed();
    }

    private bool Register(IntPtr window, Rectangle bounds)
    {
        IntPtr thumbnail;
        if (DwmRegisterThumbnail(Handle, window, out thumbnail) != 0) return false;
        thumbnails.Add(thumbnail);
        Size size;
        if (DwmQueryThumbnailSourceSize(thumbnail, out size) != 0 || size.Width <= 0 || size.Height <= 0) return false;
        double fit = Math.Min((double)bounds.Width / size.Width, (double)bounds.Height / size.Height);
        int width = (int)(size.Width * fit), height = (int)(size.Height * fit);
        int left = bounds.X + (bounds.Width - width) / 2, top = bounds.Y + (bounds.Height - height) / 2;
        var options = new ThumbnailProperties {
            flags = 1 | 8, target = new Rect { left = left, top = top, right = left + width, bottom = top + height },
            visible = 1
        };
        return DwmUpdateThumbnailProperties(thumbnail, ref options) == 0;
    }

    private void ClearPage()
    {
        foreach (var thumbnail in thumbnails) DwmUnregisterThumbnail(thumbnail);
        thumbnails.Clear();
        hints.RemoveAll();
        while (Controls.Count > 0)
        {
            var button = (Button)Controls[0];
            if (button.Image != null) button.Image.Dispose();
            button.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) { ClearPage(); hints.Dispose(); uiFont.Dispose(); }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ThumbnailProperties
    {
        public int flags;
        public Rect target, source;
        public byte opacity;
        public int visible, clientOnly;
    }
    [DllImport("user32")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("dwmapi")] private static extern int DwmRegisterThumbnail(IntPtr target, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out Size size);
    [DllImport("dwmapi")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties properties);
    [DllImport("dwmapi")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
}
