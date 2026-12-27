using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class SnipOverlay : Form
{
    private readonly Bitmap image;
    private readonly Rectangle desktop;
    private readonly Action<string, Bitmap, string> result;
    private readonly Color paper, accent, ink;
    private readonly bool privacy;
    private readonly Font label;
    private readonly float scale;
    private readonly List<Mark> history = new List<Mark>();
    private readonly string[] tools = { "画笔", "方框", "马赛克", "撤销", "文字", "表格", "二维码", "取消", "保存", "贴图", "复制" };
    private enum Tool { Pen, Box, Mosaic, Undo, Ocr, Table, Qr, Cancel, Save, Pin, Copy }
    private Rectangle selection, original, bar;
    private Point pointer, start;
    private int tool = -1, pressed = -1;
    private Mark drawing;
    private Drag drag;

    [Flags]
    private enum Drag { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8, New = 16, Move = 32, Mark = 64 }

    private sealed class Mark
    {
        public Tool brush;
        public readonly List<Point> points = new List<Point>();
    }

    public SnipOverlay(Bitmap image, Rectangle virtualScreen, string theme, Action<string, Bitmap, string> result, bool privacy = false)
    {
        this.image = image;
        desktop = virtualScreen;
        this.result = result;
        this.privacy = privacy;
        bool ocean = theme == "pokemon", stage = theme == "stage";
        paper = ColorTranslator.FromHtml(ocean ? "#162d45" : stage ? "#301727" : "#23231e");
        accent = ColorTranslator.FromHtml(ocean ? "#ffdd69" : stage ? "#ffda84" : "#ffb466");
        ink = ColorTranslator.FromHtml(ocean ? "#f8fcff" : stage ? "#fff1d7" : "#ffe4bd");
        Text = "空庭 · 截图";
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        Bounds = desktop;
        scale = GetDpiForWindow(Handle) / 96f;
        label = new Font("Microsoft YaHei UI", Px(12), FontStyle.Regular, GraphicsUnit.Pixel);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = desktop;
        pointer = Limit(PointToClient(Cursor.Position));
        Activate();
        Focus();
        Invalidate();
    }

    private int Px(int n) { return (int)Math.Round(n * scale); }
    private static int Clamp(int value, int low, int high) { return Math.Max(low, Math.Min(value, high)); }
    private Point Limit(Point p) { return new Point(Clamp(p.X, 0, image.Width-1), Clamp(p.Y, 0, image.Height-1)); }

    private Rectangle MonitorBounds()
    {
        var screen = Screen.FromPoint(new Point(pointer.X + desktop.X, pointer.Y + desktop.Y)).Bounds;
        screen.Offset(-desktop.X, -desktop.Y);
        return Rectangle.Intersect(screen, ClientRectangle);
    }

    private static Rectangle Area(Point a, Point b)
    {
        return Rectangle.FromLTRB(Math.Min(a.X,b.X), Math.Min(a.Y,b.Y), Math.Max(a.X,b.X)+1, Math.Max(a.Y,b.Y)+1);
    }

    private Rectangle Magnifier()
    {
        var screen = MonitorBounds();
        int w = Px(172), h = Px(146), gap = Px(22);
        int x = pointer.X + gap + w <= screen.Right ? pointer.X + gap : pointer.X - gap - w;
        int y = pointer.Y + gap + h <= screen.Bottom ? pointer.Y + gap : pointer.Y - gap - h;
        return new Rectangle(Math.Max(screen.Left, x), Math.Max(screen.Top, y), w, h);
    }

    private void PlaceBar()
    {
        var screen = MonitorBounds();
        var visible = Rectangle.Intersect(screen, selection);
        int gap = Px(8), width = Math.Min(Px(615), screen.Width - 2*gap), height = Px(46);
        int x = Clamp(visible.Right - width, screen.Left + gap, screen.Right - gap - width);
        int y = visible.Bottom + gap;
        if (y + height > screen.Bottom - gap)
            y = visible.Top >= screen.Top + height + 2*gap ? visible.Top - height - gap : screen.Bottom - height - gap;
        bar = new Rectangle(x, y, width, height);
    }

    private int ToolAt(Point p)
    {
        if (!bar.Contains(p)) return -1;
        return Clamp((p.X - bar.Left - Px(5)) * tools.Length / (bar.Width - Px(10)), 0, tools.Length - 1);
    }

    private Drag Hit(Point p)
    {
        int edge = Px(5);
        if (selection.IsEmpty || !Rectangle.Inflate(selection,edge,edge).Contains(p)) return Drag.New;
        if (tool >= 0 && selection.Contains(p)) return Drag.Mark;
        Drag hit = Drag.None;
        if (p.X <= selection.Left + edge) hit |= Drag.Left;
        else if (p.X >= selection.Right - edge) hit |= Drag.Right;
        if (p.Y <= selection.Top + edge) hit |= Drag.Top;
        else if (p.Y >= selection.Bottom - edge) hit |= Drag.Bottom;
        return hit == Drag.None ? Drag.Move : hit;
    }

    private Cursor CursorAt(Point p)
    {
        if (bar.Contains(p)) return Cursors.Hand;
        switch (Hit(p))
        {
            case Drag.Move: return Cursors.SizeAll;
            case Drag.Left: case Drag.Right: return Cursors.SizeWE;
            case Drag.Top: case Drag.Bottom: return Cursors.SizeNS;
            case Drag.Top | Drag.Left: case Drag.Bottom | Drag.Right: return Cursors.SizeNWSE;
            case Drag.Top | Drag.Right: case Drag.Bottom | Drag.Left: return Cursors.SizeNESW;
            default: return Cursors.Cross;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right) { Close(); return; }
        if (e.Button != MouseButtons.Left) return;
        start = pointer = Limit(e.Location);
        pressed = ToolAt(start);
        if (pressed >= 0) return;
        original = selection;
        drag = Hit(start);
        bar = Rectangle.Empty;
        if (drag == Drag.New)
        {
            history.Clear();
            selection = Rectangle.Empty;
            tool = -1;
        }
        else if (drag == Drag.Mark)
        {
            drawing = new Mark { brush = (Tool)tool };
            drawing.points.Add(start);
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point p = Limit(e.Location);
        if (pointer == p) return;
        if (drag == Drag.None && selection.IsEmpty) Invalidate(Magnifier());
        pointer = p;
        if (drag != Drag.None)
        {
            Adjust();
            Invalidate();
            return;
        }
        Cursor = CursorAt(p);
        Invalidate(selection.IsEmpty ? Magnifier() : bar);
    }

    private void Adjust()
    {
        int dx = pointer.X - start.X, dy = pointer.Y - start.Y;
        switch (drag)
        {
            case Drag.New: selection = Area(start, pointer); break;
            case Drag.Move:
                selection.X = Clamp(original.X + dx, 0, image.Width - original.Width);
                selection.Y = Clamp(original.Y + dy, 0, image.Height - original.Height);
                break;
            case Drag.Mark:
                if (drawing.brush != Tool.Pen && drawing.points.Count == 2) drawing.points[1] = pointer;
                else if (drawing.points[drawing.points.Count-1] != pointer) drawing.points.Add(pointer);
                break;
            default:
                int l = original.Left, t = original.Top, r = original.Right, b = original.Bottom;
                if ((drag & Drag.Left) != 0) l = Clamp(l + dx, 0, r-1);
                if ((drag & Drag.Right) != 0) r = Clamp(r + dx, l+1, image.Width);
                if ((drag & Drag.Top) != 0) t = Clamp(t + dy, 0, b-1);
                if ((drag & Drag.Bottom) != 0) b = Clamp(b + dy, t+1, image.Height);
                selection = Rectangle.FromLTRB(l,t,r,b);
                break;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        pointer = Limit(e.Location);
        if (pressed >= 0)
        {
            int button = pressed;
            pressed = -1;
            if (ToolAt(pointer) == button) ClickTool(button);
            return;
        }
        if (drag == Drag.None) return;
        Adjust();
        if (drag == Drag.New && pointer == start) selection = Rectangle.Empty;
        if (drawing != null) { history.Add(drawing); drawing = null; }
        drag = Drag.None;
        if (!selection.IsEmpty) PlaceBar();
        Cursor = CursorAt(pointer);
        Invalidate();
    }

    private void ClickTool(int button)
    {
        if (Disabled((Tool)button)) return;
        switch ((Tool)button)
        {
            case Tool.Pen: case Tool.Box: case Tool.Mosaic: tool = tool == button ? -1 : button; break;
            case Tool.Undo: if (history.Count > 0) history.RemoveAt(history.Count-1); break;
            case Tool.Ocr: Finish("ocr"); return;
            case Tool.Table: Finish("table"); return;
            case Tool.Qr: Finish("qr"); return;
            case Tool.Cancel: Close(); return;
            case Tool.Save: Finish("save"); return;
            case Tool.Pin: Finish("pin"); return;
            case Tool.Copy: Finish("copy"); return;
        }
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        if (e.KeyCode == Keys.Escape) { Close(); return; }
        if (e.KeyData == Keys.C)
        {
            string hex = Hex(image.GetPixel(pointer.X, pointer.Y));
            Close();
            result("color", null, hex);
            return;
        }
        if (drag != Drag.None) return;
        if (e.KeyData == (Keys.Control | Keys.A))
        {
            selection = new Rectangle(Point.Empty, image.Size);
            PlaceBar();
            Invalidate();
        }
        if (selection.IsEmpty) return;
        switch (e.KeyData)
        {
            case Keys.Enter: case Keys.Control | Keys.C: Finish("copy"); break;
            case Keys.P: ClickTool((int)Tool.Pin); break;
            case Keys.Control | Keys.S: Finish("save"); break;
            case Keys.Control | Keys.Z: ClickTool((int)Tool.Undo); break;
            case Keys.M: ClickTool((int)Tool.Mosaic); break;
            case Keys.T: ClickTool((int)Tool.Ocr); break;
            case Keys.B: ClickTool((int)Tool.Table); break;
            case Keys.Q: ClickTool((int)Tool.Qr); break;
        }
    }

    private void Finish(string action)
    {
        var crop = image.Clone(selection, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(crop))
        {
            g.TranslateTransform(-selection.Left, -selection.Top);
            PaintMarks(g);
        }
        Close();
        result(action, crop, null);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        var clip = e.ClipRectangle;
        g.DrawImage(image, clip, clip, GraphicsUnit.Pixel);
        var state = g.Save();
        if (!selection.IsEmpty) g.ExcludeClip(selection);
        using (var shade = new SolidBrush(Color.FromArgb(115, 9, 12, 19))) g.FillRectangle(shade, clip);
        g.Restore(state);
        if (!selection.IsEmpty)
        {
            state = g.Save();
            g.SetClip(selection, CombineMode.Intersect);
            PaintMarks(g);
            g.Restore(state);
            DrawFrame(g);
        }
        if (selection.IsEmpty || (drag != Drag.None && drag != Drag.Move && drag != Drag.Mark)) DrawMagnifier(g);
        if (!bar.IsEmpty) DrawTools(g);
    }

    private void PaintMarks(Graphics g)
    {
        if (history.Count == 0 && drawing == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Color.FromArgb(255, 73, 75), Px(3)))
        {
            pen.StartCap = pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            foreach (var mark in history) PaintMark(g, pen, mark);
            if (drawing != null) PaintMark(g, pen, drawing);
        }
    }

    private void PaintMark(Graphics g, Pen pen, Mark mark)
    {
        var points = mark.points;
        if (mark.brush == Tool.Mosaic) Mosaic(g, Area(points[0], points[points.Count-1]));
        else if (mark.brush == Tool.Box) g.DrawRectangle(pen, Area(points[0], points[points.Count-1]));
        else if (points.Count > 1) g.DrawLines(pen, points.ToArray());
        else g.DrawLine(pen, points[0], new Point(points[0].X+1, points[0].Y));
    }

    private void Mosaic(Graphics g, Rectangle area)
    {
        int block = Px(12);
        using (var tiles = new Bitmap(Math.Max(1, area.Width / block), Math.Max(1, area.Height / block)))
        {
            using (var reduced = Graphics.FromImage(tiles))
            {
                reduced.InterpolationMode = InterpolationMode.HighQualityBilinear;
                reduced.DrawImage(image, new Rectangle(Point.Empty, tiles.Size), area, GraphicsUnit.Pixel);
            }
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(tiles, area, 0, 0, tiles.Width, tiles.Height, GraphicsUnit.Pixel);
            g.Restore(state);
        }
    }

    private void DrawFrame(Graphics g)
    {
        var r = selection;
        using (var border = new Pen(accent, Px(1))) g.DrawRectangle(border, r.X, r.Y, r.Width-1, r.Height-1);
        using (var brush = new SolidBrush(accent))
        {
            foreach (int x in new[] { r.Left, r.Left + r.Width/2, r.Right-1 })
            foreach (int y in new[] { r.Top, r.Top + r.Height/2, r.Bottom-1 })
            {
                if (x == r.Left+r.Width/2 && y == r.Top+r.Height/2) continue;
                g.FillRectangle(brush, x-Px(3), y-Px(3), Px(6), Px(6));
            }
        }
        var screen = MonitorBounds();
        int x0 = Clamp(r.Left, screen.Left + Px(4), screen.Right - Px(122));
        int y0 = Math.Max(screen.Top + Px(5), r.Top - Px(33));
        var badge = new Rectangle(x0, y0, Px(118), Px(26));
        if (bar.IntersectsWith(badge)) badge.Y = bar.Top - Px(29);
        Panel(g, badge, paper, 8);
        Caption(g, r.Width + " × " + r.Height, badge, ink);
    }

    private static string Hex(Color c) { return "#" + (c.ToArgb() & 0xffffff).ToString("X6"); }

    private void DrawMagnifier(Graphics g)
    {
        var panel = Magnifier();
        Panel(g, panel, paper, 13);
        int cell = Px(9);
        var view = new Rectangle(panel.Left + (panel.Width - 17*cell)/2, panel.Top + Px(8), 17*cell, 9*cell);
        var src = new Rectangle(pointer.X-8, pointer.Y-4, 17, 9);
        var cropped = Rectangle.Intersect(src, new Rectangle(Point.Empty, image.Size));
        var dest = new Rectangle(view.Left+(cropped.Left-src.Left)*cell, view.Top+(cropped.Top-src.Top)*cell, cropped.Width*cell, cropped.Height*cell);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(image, dest, cropped, GraphicsUnit.Pixel);
        g.Restore(state);
        using (var grid = new Pen(Color.FromArgb(48,0,0,0)))
        {
            for (int i=1;i<17;i++) g.DrawLine(grid, view.X+i*cell, view.Top, view.X+i*cell, view.Bottom);
            for (int i=1;i<9;i++) g.DrawLine(grid, view.Left, view.Y+i*cell, view.Right, view.Y+i*cell);
        }
        var px = new Rectangle(view.Left+8*cell, view.Top+4*cell, cell, cell);
        using (var edge = new Pen(paper,Px(3))) g.DrawRectangle(edge, px);
        using (var edge = new Pen(accent,Px(1))) g.DrawRectangle(edge, px);
        var c = image.GetPixel(pointer.X,pointer.Y);
        Panel(g, new Rectangle(panel.X+Px(10),panel.Y+Px(99),Px(34),Px(35)), c, 7);
        Caption(g, Hex(c), new Rectangle(panel.X+Px(45),panel.Y+Px(96),Px(76),Px(20)), ink);
        Caption(g, "C 复制", new Rectangle(panel.X+Px(117),panel.Y+Px(96),Px(49),Px(20)), accent);
        Caption(g, "RGB  " + c.R + ", " + c.G + ", " + c.B, new Rectangle(panel.X+Px(44),panel.Y+Px(116),Px(126),Px(20)), ink);
    }

    private bool Disabled(Tool button)
    {
        if (button == Tool.Undo) return history.Count == 0;
        return privacy && (button == Tool.Ocr || button == Tool.Table || button == Tool.Qr || button == Tool.Pin);
    }

    private void DrawTools(Graphics g)
    {
        Panel(g, bar, paper, 13);
        int w = bar.Width - Px(10);
        for (int i = 0; i < tools.Length; i++)
        {
            var rect = new Rectangle(bar.X + Px(5) + i*w/tools.Length, bar.Y + Px(6), w/tools.Length, bar.Height-Px(12));
            bool disabled = Disabled((Tool)i);
            bool selected = i == tool || i == (int)Tool.Copy;
            if (selected) Panel(g, rect, accent, 9);
            else if (!disabled && ToolAt(pointer) == i) Panel(g, rect, Color.FromArgb(38,accent), 9);
            Caption(g, tools[i], rect, selected ? paper : disabled ? Color.Gray : ink);
        }
    }

    private void Caption(Graphics g, string text, Rectangle r, Color color)
    {
        TextRenderer.DrawText(g, text, label, r, color, TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    private void Panel(Graphics g, Rectangle r, Color color, int radius)
    {
        int d = 2*Px(radius);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = new GraphicsPath())
        using (var fill = new SolidBrush(color))
        {
            path.AddArc(r.Left, r.Top, d,d,180,90);
            path.AddArc(r.Right-d, r.Top, d,d,270,90);
            path.AddArc(r.Right-d, r.Bottom-d, d,d,0,90);
            path.AddArc(r.Left, r.Bottom-d, d,d,90,90);
            path.CloseFigure();
            g.FillPath(fill, path);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) { image.Dispose(); label.Dispose(); }
        base.Dispose(disposing);
    }

    [DllImport("user32")] private static extern uint GetDpiForWindow(IntPtr window);
}
