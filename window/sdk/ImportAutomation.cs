using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

// 使用系统自带的 UI Automation COM 类型库，避免托管 UIA 旧版桥接层遍历整个 Chromium 页面。
class ImportAutomation : ITypeLibImporterNotifySink
{
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void LoadTypeLibEx(string file, int mode, [MarshalAs(UnmanagedType.Interface)] out object library);

    static void Main(string[] args)
    {
        object library;
        LoadTypeLibEx(Path.Combine(Environment.SystemDirectory, "UIAutomationCore.dll"), 2, out library);
        var assembly = new TypeLibConverter().ConvertTypeLibToAssembly(library, args[0],
            TypeLibImporterFlags.None, new ImportAutomation(), null, null, "UIAutomationClient", null);
        assembly.Save(Path.GetFileName(args[0]));
    }

    public void ReportEvent(ImporterEventKind kind, int code, string message) { }
    public Assembly ResolveRef(object library) { return null; }
}
