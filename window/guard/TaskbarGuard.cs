using System;
using System.IO;

internal static class TaskbarGuard
{
    private static void Main()
    {
        int state;
        if (!Int32.TryParse(Console.ReadLine(), out state) || state < 0 || state > 3) return;
        Console.WriteLine("ready");
        // 新行记录空庭临时隐藏的图标窗口。正常退出发送 done，意外退出则管道直接关闭。
        long icons = 0;
        try
        {
            string line;
            while ((line = Console.ReadLine()) != null)
            {
                if (line == "done") return;
                long handle;
                if (Int64.TryParse(line, out handle)) icons = handle;
            }
        }
        catch (IOException) { }
        Taskbar.RestoreIcons(new IntPtr(icons));
        Taskbar.RestoreState(state);
    }
}
