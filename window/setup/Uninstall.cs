using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("卸载空庭")]

internal static class Uninstall
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        var app = new Installation();
        try
        {
            if (String.Equals(Application.ExecutablePath, app.Uninstaller, StringComparison.OrdinalIgnoreCase))
            {
                // 卸载程序在目标目录外运行，才能同时移除自己。
                string helper = Path.Combine(Path.GetTempPath(), "Kutei-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(app.Uninstaller, helper);
                Process.Start(new ProcessStartInfo(helper) { WorkingDirectory = Path.GetTempPath() });
                return;
            }
            if (MessageBox.Show("卸载空庭？\n\n保留当前账户的设置、便签和历史记录。", "卸载空庭",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            app.CheckClosed();
            app.Remove(Installation.ReadList(Assembly.GetExecutingAssembly().GetManifestResourceStream("files")));
            MessageBox.Show("已卸载空庭。", "空庭");
        }
        catch (Exception error) { MessageBox.Show(error.Message, "未能卸载空庭", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
