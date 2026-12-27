using System;
using Microsoft.Win32;

internal static class EnvironmentCheck
{
    internal const string FrameworkUrl = "https://dotnet.microsoft.com/download/dotnet-framework/net48";
    internal const string WebViewUrl = "https://developer.microsoft.com/microsoft-edge/webview2/#download";

    internal static string Check(out string download)
    {
        const string framework = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full";
        const string webview = @"\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        return Check(Environment.OSVersion.Version, Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"),
            Convert.ToInt32(Registry.GetValue(framework, "Release", 0)),
            Registry.GetValue(@"HKEY_CURRENT_USER\Software" + webview, "pv", null) as string,
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\Software\WOW6432Node" + webview, "pv", null) as string,
            out download);
    }

    internal static string Check(Version system, string cpu, int framework, string userView, string machineView,
        out string download)
    {
        download = null;
        if (cpu != "AMD64" || system < new Version(10, 0, 14393))
            return "需要 x64 版 Windows 10（1607 或更高版本）或 Windows 11。";
        if (framework < 528040)
        {
            download = FrameworkUrl;
            return "请先安装 .NET Framework 4.8 或更高版本。";
        }
        Version version;
        if ((Version.TryParse(userView, out version) && version.Major >= 116) ||
            (Version.TryParse(machineView, out version) && version.Major >= 116)) return null;
        download = WebViewUrl;
        return "请安装或更新 Microsoft Edge WebView2 运行时（116 或更高版本）。";
    }
}
