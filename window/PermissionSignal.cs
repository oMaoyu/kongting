using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class PermissionSignal : IDisposable
{
    private static string PipeName
    {
        get
        {
            using (var user = WindowsIdentity.GetCurrent())
            using (var process = Process.GetCurrentProcess())
                return "Kutei.Codex." + user.User.Value + "." + process.SessionId;
        }
    }

    private sealed class Hook
    {
        public string hook_event_name { get; set; }
        public string session_id { get; set; }
        public string turn_id { get; set; }
    }

    // 异步钩子只转发两个编号，始终保持 stdout 为空，不参与权限决策。
    public static void Forward()
    {
        try
        {
            using (var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
            {
                var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
                var hook = json.Deserialize<Hook>(input.ReadToEnd());
                if (hook == null || hook.hook_event_name != "PermissionRequest") return;
                Guid session, turn;
                if (!Guid.TryParse(hook.session_id, out session) || !Guid.TryParse(hook.turn_id, out turn)) return;
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    pipe.Connect(400);
                    byte[] ids = Encoding.ASCII.GetBytes(session.ToString("D") + " " + turn.ToString("D") + "\n");
                    pipe.Write(ids, 0, ids.Length);
                }
            }
        }
        catch (Exception) { } // 空庭未启动时直接结束，不启动第二个桌面。
    }

    private NamedPipeServerStream listener;

    private bool disposed;

    public async Task Listen(Action<string, string> receive)
    {
        string name = PipeName;
        while (!disposed)
        {
            using (listener = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
            {
                string line;
                try { line = await ReadLine(listener); }
                catch (ObjectDisposedException) { return; }
                catch (IOException) { continue; }
                Guid session, turn;
                if (line != null && line.Length == 73 && line[36] == ' '
                    && Guid.TryParseExact(line.Substring(0, 36), "D", out session)
                    && Guid.TryParseExact(line.Substring(37), "D", out turn))
                    receive(session.ToString("D"), turn.ToString("D"));
            }
        }
    }

    private static async Task<string> ReadLine(NamedPipeServerStream pipe)
    {
        await pipe.WaitForConnectionAsync().ConfigureAwait(false);
        using (var reader = new StreamReader(pipe, Encoding.ASCII, false, 128, true))
            return await reader.ReadLineAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        disposed = true;
        if (listener != null) listener.Dispose();
    }
}
