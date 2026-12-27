using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed class GitProcess
{
    const string Options = "--no-pager --no-optional-locks --no-lazy-fetch --literal-pathspecs " +
        "-c color.ui=false -c core.quotePath=false -c core.fsmonitor=false -c log.showSignature=false " +
        "-c submodule.recurse=false -c diff.submodule=short -c filter.lfs.process= " +
        "-c filter.lfs.clean= -c filter.lfs.required=false ";
    readonly string root;
    readonly CancellationToken cancel;
    public string Alternates, ShallowFile;
    string fetchUrl;

    public GitProcess(string root, CancellationToken cancel)
    {
        this.root = root;
        this.cancel = cancel;
    }

    public string Read(params string[] args)
    {
        bool ignored;
        return Run(args, false, false, out ignored);
    }

    public string Optional(params string[] args)
    {
        bool ignored;
        return Run(args, true, false, out ignored);
    }

    public string Patch(string[] args, bool noIndex, out bool truncated)
    {
        return Run(args, noIndex, true, out truncated);
    }

    public void Fetch(string url, string remote, bool shallow)
    {
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            limit.CancelAfter(30000);
            var network = new GitProcess(root, limit.Token) { Alternates = Alternates, fetchUrl = url };
            var args = new System.Collections.Generic.List<string> {
                "-c", "credential.interactive=false", "-c", "core.hooksPath=NUL",
                "fetch", "--quiet", "--atomic", "--prune", "--no-tags", "--no-recurse-submodules",
                "--no-auto-maintenance", "--no-write-commit-graph", "--no-write-fetch-head"
            };
            if (shallow) args.Add("--depth=100");
            args.Add("origin");
            args.Add("+refs/heads/*:refs/remotes/" + remote + "/*");
            try { network.Read(args.ToArray()); }
            catch (OperationCanceledException)
            {
                cancel.ThrowIfCancellationRequested();
                throw new InvalidOperationException("远端连接超时");
            }
        }
    }

    static string SshCommand()
    {
        var folder = new FileInfo(RepoCatalog.GitExe).Directory.Parent;
        string ssh = "ssh";
        if (folder != null)
        {
            if (folder.Name.StartsWith("mingw", StringComparison.OrdinalIgnoreCase) && folder.Parent != null)
                folder = folder.Parent;
            string bundled = Path.Combine(folder.FullName, @"usr\bin\ssh.exe");
            if (File.Exists(bundled)) ssh = "'" + bundled.Replace('\\', '/').Replace("'", "'\\''") + "'";
        }
        return ssh + " -o BatchMode=yes -o ConnectTimeout=8 -o StrictHostKeyChecking=yes -o UpdateHostKeys=no";
    }

    string Run(string[] args, bool allowOne, bool patch, out bool truncated)
    {
        cancel.ThrowIfCancellationRequested();
        truncated = false;
        if (!RepoCatalog.GitInstalled)
            throw new InvalidOperationException("未找到 Git，请安装 Git for Windows 后重新打开审阅。");
        var start = new ProcessStartInfo(RepoCatalog.GitExe, Options + String.Join(" ", args.Select(Quote))) {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        var env = start.EnvironmentVariables;
        env["LC_ALL"] = "C";
        env["GIT_TERMINAL_PROMPT"] = "0";
        env["GIT_ALLOW_PROTOCOL"] = "";
        env.Remove("GIT_DIR");
        env.Remove("GIT_WORK_TREE");
        env.Remove("GIT_INDEX_FILE");
        env.Remove("GIT_COMMON_DIR");
        env.Remove("GIT_OBJECT_DIRECTORY");
        env.Remove("GIT_ALTERNATE_OBJECT_DIRECTORIES");
        env.Remove("GIT_SHALLOW_FILE");
        if (!String.IsNullOrEmpty(Alternates)) env["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = Alternates;
        if (ShallowFile != null) env["GIT_SHALLOW_FILE"] = ShallowFile;
        if (fetchUrl != null)
        {
            env["GIT_ALLOW_PROTOCOL"] = "http:https:ssh:git:file";
            env["GIT_ASKPASS"] = "";
            env["GCM_INTERACTIVE"] = "never";
            env["GCM_GUI_PROMPT"] = "false";
            env["SSH_ASKPASS_REQUIRE"] = "never";
            env["GIT_SSH_VARIANT"] = "ssh";
            env["GIT_SSH_COMMAND"] = SshCommand();
            // 地址可能含私有凭据，仅传给本次 Git 进程，不写入配置或命令行。
            env["GIT_CONFIG_COUNT"] = "1";
            env["GIT_CONFIG_KEY_0"] = "remote.origin.url";
            env["GIT_CONFIG_VALUE_0"] = fetchUrl;
        }
        using (var job = fetchUrl == null ? null : CreateJobObject(IntPtr.Zero, null))
        using (var p = Process.Start(start))
        using (var registration = Watch(p, job))
        {
            p.StandardInput.Close();
            var errors = p.StandardError.ReadToEndAsync();
            string text = patch ? ReadPatch(p, out truncated) : p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            cancel.ThrowIfCancellationRequested();
            if (!truncated && p.ExitCode != 0 && !(allowOne && p.ExitCode == 1))
            {
                string error = errors.GetAwaiter().GetResult();
                if (fetchUrl != null)
                {
                    if (error.Contains("Permission denied") || error.Contains("Authentication failed") || error.Contains("prompts disabled"))
                        throw new InvalidOperationException("远端认证未通过");
                    if (error.Contains("Host key verification failed")) throw new InvalidOperationException("SSH 主机尚未验证");
                    if (error.Contains("not allowed")) throw new InvalidOperationException("不支持此远端协议");
                    throw new InvalidOperationException("无法连接或读取远端");
                }
                if (error.Contains("dubious ownership")) throw new InvalidOperationException("Git 无法确认仓库归属。");
                if (error.Contains("not a git repository")) throw new InvalidOperationException("找不到 Git 仓库。");
                if (error.Contains("bad object") || error.Contains("bad revision"))
                    throw new InvalidOperationException("本地找不到该提交，请刷新后重试。");
                throw new InvalidOperationException("Git 无法读取该项目，请检查仓库状态。");
            }
            return text;
        }
    }

    // SSH 和 HTTP 传输会另起进程，取消时须一并结束，以免继续占用缓存或输出管道。
    CancellationTokenRegistration Watch(Process process, SafeFileHandle job)
    {
        if (job != null && !job.IsInvalid && AssignProcessToJobObject(job, process.Handle))
            return cancel.Register(() => TerminateJobObject(job, 1));
        return cancel.Register(() => Stop(process));
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32")]
    static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    [DllImport("kernel32")]
    static extern bool TerminateJobObject(SafeFileHandle job, uint code);

    static string ReadPatch(Process process, out bool truncated)
    {
        const int Limit = 1024 * 1024;
        var buffer = new char[8192];
        var result = new StringBuilder();
        int n;
        while ((n = process.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (result.Length + n > Limit)
            {
                result.Append(buffer, 0, Limit - result.Length);
                Stop(process);
                truncated = true;
                return result.ToString();
            }
            result.Append(buffer, 0, n);
        }
        truncated = false;
        return result.ToString();
    }

    static void Stop(Process p)
    {
        try { p.Kill(); }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
    }

    // Windows 的 argv 规则要求双写引号前和结尾的反斜杠。
    internal static string Quote(string value)
    {
        var b = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\0') throw new ArgumentException("参数中含有无效字符。");
            if (c == '\\') { slashes++; continue; }
            b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return b.Append('\\', slashes * 2).Append('"').ToString();
    }
}
