using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("安装空庭")]
[assembly: AssemblyProduct("空庭")]
[assembly: AssemblyVersion("1.3.8.0")]

internal sealed class Setup : Form
{
    private readonly Installation app = new Installation();
    private readonly Label heading = new Label { AutoSize = true, Location = new Point(88, 30) };
    private readonly Label details = new Label { Location = new Point(28, 92), UseMnemonic = false };
    private readonly Button action = new Button { Location = new Point(318, 177), Size = new Size(152, 39) };
    private readonly LinkLabel download = new LinkLabel { Location = new Point(28, 187), AutoSize = true, Text = "前往微软下载" };
    private string url;
    private bool ready, finished;

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Setup());
    }

    internal Setup()
    {
        SuspendLayout();
        Text = "空庭安装程序";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = MinimizeBox = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(500, 240);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(27, 43, 65);
        Font = new Font("Microsoft YaHei UI", 10);
        heading.Font = new Font(Font.FontFamily, 17, FontStyle.Bold);
        var logo = new PictureBox { Image = new Icon(Icon, 48, 48).ToBitmap(), Location = new Point(28, 23),
            Size = new Size(48, 48), SizeMode = PictureBoxSizeMode.Zoom };
        action.FlatStyle = FlatStyle.Flat;
        action.FlatAppearance.BorderSize = 0;
        action.BackColor = Color.FromArgb(13, 96, 136);
        action.ForeColor = Color.White;
        action.Click += Act;
        download.LinkClicked += (s, e) => Process.Start(url);
        AcceptButton = action;
        Controls.AddRange(new Control[] { logo, heading, details, download, action });
        ResumeLayout();
        details.Size = new Size(action.Right - details.Left, action.Top - details.Top);
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        string problem = EnvironmentCheck.Check(out url);
        ready = problem == null;
        bool updating = File.Exists(app.Program);
        heading.Text = ready ? (updating ? "更新空庭" : "安装空庭") : "检查运行环境";
        details.Text = problem ?? (updating ? "保留设置和本地数据，更新程序文件。" : "仅为当前用户安装，可从开始菜单打开。") +
            "\n" + app.Folder;
        action.Text = ready ? (updating ? "更新" : "安装") : (url != null ? "重新检测" : "关闭");
        download.Visible = url != null;
    }

    private void Act(object sender, EventArgs args)
    {
        try
        {
            if (finished) { Process.Start(app.Program); Close(); return; }
            if (!ready)
            {
                if (url == null) Close(); else RefreshStatus();
                return;
            }
            app.CheckClosed();
            UseWaitCursor = true;
            Install(app);
            finished = true;
            heading.Text = "空庭已安装";
            details.Text = "在底栏右侧的「…」菜单中可以开启自启、显示原桌面或退出空庭。";
            action.Text = "打开空庭";
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, finished ? "无法打开空庭" : "安装未完成",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { UseWaitCursor = false; }
    }

    internal static readonly string FanFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "FanControl");

    internal static void Install(Installation target, string fanFolder = null)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using (var zip = new ZipArchive(assembly.GetManifestResourceStream("package")))
        {
            foreach (var entry in zip.Entries)
            {
                string path = Path.Combine(target.Folder, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                entry.ExtractToFile(path, true);
            }
            long size = zip.Entries.Sum(f => f.Length);
            var list = zip.GetEntry("FanControl.files.txt");
            var names = list == null ? new string[0] : Installation.ReadList(list.Open());
            string source = fanFolder ?? FanFolder;
            bool available = names.Length > 0 && names.All(name => File.Exists(Path.Combine(source, name)));
            if (available)
            {
                foreach (string name in names)
                {
                    var file = new FileInfo(Path.Combine(source, name));
                    file.CopyTo(Path.Combine(target.Folder, name), true);
                    size += file.Length;
                }
            }
            target.Register(assembly.GetName().Version.ToString(3), (int)(size / 1024), available);
        }
    }
}
