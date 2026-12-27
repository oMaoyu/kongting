using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed class ShelfEditor : Form
{
    private readonly string[] paths;
    private readonly float scale;
    private readonly Color accent;
    private readonly TextBox input = new TextBox { BorderStyle = BorderStyle.None };
    private readonly ListBox rows = new ListBox { DrawMode = DrawMode.OwnerDrawFixed,
        IntegralHeight = false, BorderStyle = BorderStyle.None };
    private readonly Label status = new Label();
    private readonly Button confirm;
    private readonly ToolTip tip = new ToolTip();
    internal List<ShelfRename> Preview { get; private set; }
    internal string GroupName { get { return input.Text.Trim(); } }

    internal ShelfEditor(string[] paths, float scale, Color paper, Color shade, Color ink, Color accent)
    {
        this.paths = paths;
        this.scale = scale;
        this.accent = accent;
        bool rename = paths != null;
        Text = rename ? "批量改名" : "新建分组";
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        BackColor = paper;
        ForeColor = ink;
        Font = new Font("Microsoft YaHei UI", Px(13), GraphicsUnit.Pixel);
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        int w = Math.Min(rename ? 590 : 360, (int)(screen.Width / scale) - 36);
        int h = Math.Min(rename ? 464 : 185, (int)(screen.Height / scale) - 36);
        Bounds = new Rectangle(screen.Left + (screen.Width-Px(w))/2, screen.Top + (screen.Height-Px(h))/2, Px(w), Px(h));
        Add(new Label { Text = Text, ForeColor = accent, Font = new Font(Font, FontStyle.Bold) }, 20, 16, w - 40, 25);
        var field = new Panel { BackColor = shade };
        Add(field, 20, 51, w-40, 40);
        input.ForeColor = ink;
        input.BackColor = shade;
        input.MaxLength = rename ? 180 : 24;
        input.SetBounds(Px(10), Px(10), Px(w-60), Px(25));
        field.Controls.Add(input);
        if (rename)
        {
            Add(new Label { Text = "{原名} 保留名称　{序号} 从 001 开始　文件保留扩展名" }, 20, 101, w-40, 26);
            rows.BackColor = paper;
            rows.ForeColor = ink;
            rows.ItemHeight = Px(55);
            rows.DrawItem += DrawRow;
            rows.MouseMove += (s, e) => {
                int index = rows.IndexFromPoint(e.Location);
                string name = index < 0 ? "" : Preview[index].source + Environment.NewLine + (Preview[index].target ?? Preview[index].error);
                if (tip.GetToolTip(rows) != name) tip.SetToolTip(rows, name);
            };
            Add(rows, 17, 130, w - 34, h - 198);
        }
        Add(status, 20, h - 46, w - 224, 32);
        var cancel = ActionButton("取消", shade, ink, DialogResult.Cancel);
        Add(cancel, w - 202, h - 56, 76, 36);
        CancelButton = cancel;
        confirm = ActionButton(rename ? "确认改名" : "确定", accent, paper, DialogResult.OK);
        Add(confirm, w - 116, h - 56, 96, 36);
        if (rename) input.Text = "{原名}_{序号}";
        input.TextChanged += (s, e) => ValidateInput();
        ValidateInput();
        Shown += (s, e) => { input.Focus(); input.SelectAll(); };
    }

    private int Px(int dip) { return (int)Math.Round(dip * scale); }

    private void Add(Control control, int x, int y, int w, int h)
    {
        control.SetBounds(Px(x), Px(y), Px(w), Px(h));
        Controls.Add(control);
    }

    private static Button ActionButton(string label, Color background, Color foreground, DialogResult result)
    {
        var button = new Button { Text = label, FlatStyle = FlatStyle.Flat, BackColor = background,
            ForeColor = foreground, DialogResult = result, Cursor = Cursors.Hand };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private void ValidateInput()
    {
        if (paths == null)
        {
            bool reserved = GroupName == "全部分组" || GroupName == "未分组";
            status.Text = reserved ? "请换一个组名" : "";
            confirm.Enabled = GroupName.Length > 0 && !reserved;
            return;
        }
        Preview = ShelfRename.Plan(paths, input.Text);
        int valid = Preview.Count(c => c.Changes), errors = Preview.Count(c => c.error != null);
        confirm.Enabled = errors == 0 && valid > 0;
        status.Text = errors > 0 ? errors + " 项有冲突或不可用" : "将改名 " + valid + " 项";
        rows.BeginUpdate();
        rows.Items.Clear();
        rows.Items.AddRange(Preview.ToArray());
        rows.EndUpdate();
    }

    private void DrawRow(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var change = Preview[e.Index];
        var rect = e.Bounds;
        using (var brush = new SolidBrush(e.Index % 2 == 0 ? Color.FromArgb(18, ForeColor) : BackColor))
            e.Graphics.FillRectangle(brush, rect);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        int mid = rect.Width / 2, y = rect.Top + Px(4), h = Px(23);
        TextRenderer.DrawText(e.Graphics, Path.GetFileName(change.source), Font, new Rectangle(Px(5), y, mid-Px(22), h), ForeColor, flags);
        TextRenderer.DrawText(e.Graphics, "→", Font, new Rectangle(mid-Px(15), y, Px(25), h), accent, flags);
        string after = change.target == null ? change.error : Path.GetFileName(change.target);
        TextRenderer.DrawText(e.Graphics, after, Font, new Rectangle(mid+Px(12), y, mid-Px(18), h), accent, flags);
        string info = change.error ?? (change.Changes ? Path.GetDirectoryName(change.source) : "名称不变");
        TextRenderer.DrawText(e.Graphics, info, Font, new Rectangle(Px(5), y+h, rect.Width-Px(10), h),
            change.error != null ? Color.LightSalmon : Color.Silver, flags);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var pen = new Pen(Color.FromArgb(132, accent), Px(1)))
            e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tip.Dispose();
        base.Dispose(disposing);
    }
}
