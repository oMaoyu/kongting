using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class Island : Form
{
    private readonly Timer fade = new Timer { Interval = 16 };
    private string tag, message;
    private Color accent;
    private Action click;
    private bool leaving, followChat;
    private Rectangle screenBounds;
    private int end;
    private float scale;

    public Island()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        TopMost = true;
        Opacity = 0;
        fade.Tick += (s,e) => {
            if (fade.Interval > 16) { leaving = true; fade.Interval = 16; }
            Opacity = Math.Min(1, Math.Max(0, Opacity + (leaving ? -.11 : .14)));
            Top = end - (int)((1 - Opacity)*scale*12);
            if (Opacity == 0) Hide();
            if (Opacity == 1) fade.Interval = click == null ? 1950 : 10000;
        };
        VisibleChanged += (s,e) => { if (!Visible) { fade.Stop(); click = null; } };
        MouseUp += (s,e) => { var action = click; Hide(); if (action != null) action(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000080; return cp; }
    }

    public void Flash(string theme, string label, string value, Action open = null, bool chat = false)
    {
        if (Visible && click != null && open == null) return;
        followChat = chat;
        tag = label;
        message = value;
        click = open;
        Cursor = open == null ? Cursors.Default : Cursors.Hand;
        BackColor = ColorTranslator.FromHtml(theme == "pokemon" ? "#162d45" : theme == "stage" ? "#311925" : "#1d211f");
        accent = ColorTranslator.FromHtml(theme == "steins" ? "#ffb466" : "#ffdd69");
        Place(Screen.FromPoint(Cursor.Position));
        leaving = false;
        if (!Visible) { Opacity = 0; Show(); }
        Invalidate();
        fade.Interval = 16;
        fade.Start();
    }

    internal void FollowChat(Point pointer)
    {
        if (!Visible || !followChat || screenBounds.Contains(pointer)) return;
        Place(Screen.FromPoint(pointer));
        Invalidate();
    }

    private void Place(Screen screen)
    {
        screenBounds = screen.Bounds;
        var area = screen.WorkingArea;
        scale = (float)Surface.ScaleAt(area.Location, Handle);
        int width = Math.Min(area.Width-20,(int)((click != null ? 404 : 310)*scale)), height = (int)(54*scale);
        end = area.Top + (int)(10*scale);
        Bounds = new Rectangle(area.Left + (area.Width-width)/2, end, width, height);
        using (var path = new GraphicsPath())
        {
            path.AddArc(0,0,height,height,90,180);
            path.AddArc(width-height,0,height,height,270,180);
            path.CloseFigure();
            Region = new Region(path);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var style = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        int margin = (int)(20*scale), labelWidth = (int)((click == null ? 78 : 118)*scale);
        using (var font = new Font("Microsoft YaHei UI", 13 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            TextRenderer.DrawText(e.Graphics,tag,font,new Rectangle(margin,0,labelWidth,Height),accent,style);
            TextRenderer.DrawText(e.Graphics,message,font,new Rectangle(margin+labelWidth,0,Width-2*margin-labelWidth,Height),Color.White,style);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) fade.Dispose();
        base.Dispose(disposing);
    }

}
