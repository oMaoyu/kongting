using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class CodexActivity
{
    internal sealed class Entry
    {
        public string id, project, folder, name, state;
        public long updated;
        public bool approval;
        internal string turn, rollout, question;
        internal long start, started, completed;
    }

    private readonly string root;
    private readonly Dictionary<string, Questions> active = new Dictionary<string, Questions>();

    public CodexActivity(string root) { this.root = root; }
    public string Sessions { get { return Path.Combine(root, "sessions"); } }

    public Entry[] Read()
    {
        var entries = Query();
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var live = new HashSet<string>();
        foreach (var item in entries.Where(e => e.state == "inProgress"))
        {
            live.Add(item.turn);
            Questions questions;
            if (!active.TryGetValue(item.turn, out questions))
                active[item.turn] = questions = new Questions(item.start);
            try
            {
                item.question = questions.Read(item.rollout);
                if (item.question != null) item.state = "waiting";
                else item.state = now - item.updated > 900 ? "unknown" : "running";
            }
            catch (IOException) { item.state = "unknown"; }
            catch (UnauthorizedAccessException) { item.state = "unknown"; }
        }
        foreach (var key in active.Keys.Where(k => !live.Contains(k)).ToArray()) active.Remove(key);
        return entries.OrderBy(e => e.state == "waiting" ? 0 : e.state == "running" ? 1 : e.state == "unknown" ? 2 : 3).ToArray();
    }

    // 同一会话可能有很早以前未正确结束的轮次。只取最后一轮，不把子代理当作独立项目。
    private const string Latest = @"
        SELECT t.id, t.cwd, substr(t.name,1,80), t.updated_at, h.status, h.turn_id,
               t.rollout_path, h.rollout_byte_offset, h.started_at, h.completed_at
        FROM threads t JOIN history.thread_turns h ON h.thread_id=t.id
        WHERE t.archived=0 AND t.source NOT LIKE '%""subagent""%'
          AND h.rollout_ordinal=(SELECT max(rollout_ordinal) FROM history.thread_turns WHERE thread_id=t.id)
        ORDER BY t.updated_at DESC";

    private List<Entry> Query()
    {
        string state = Path.Combine(root, "state_5.sqlite");
        string history = Path.Combine(root, "thread_history_1.sqlite");
        if (!File.Exists(state) || !File.Exists(history)) throw new FileNotFoundException();
        IntPtr db;
        const int readOnlyUri = 1 | 64;
        int opened = sqlite3_open_v2(Encoding.UTF8.GetBytes(state + "\0"), out db, readOnlyUri, IntPtr.Zero);
        try
        {
            if (opened != 0) throw new IOException();
            sqlite3_busy_timeout(db, 200);
            string uri = new Uri(history).AbsoluteUri.Replace("'", "''");
            Execute(db, "ATTACH DATABASE '" + uri + "?mode=ro' AS history", null);
            var rows = new List<Entry>();
            Execute(db, Latest, stmt => {
                string folder = LocalPath(Text(stmt, 1)).TrimEnd('\\');
                if (folder.EndsWith(":")) folder += "\\";
                var name = Path.GetFileName(folder);
                rows.Add(new Entry {
                    id = Text(stmt, 0), folder = folder, project = String.IsNullOrEmpty(name) ? folder : name,
                    name = Text(stmt, 2), updated = sqlite3_column_int64(stmt, 3), state = Text(stmt, 4),
                    turn = Text(stmt, 5), rollout = LocalPath(Text(stmt, 6)), start = sqlite3_column_int64(stmt, 7),
                    started = sqlite3_column_int64(stmt, 8), completed = sqlite3_column_int64(stmt, 9)
                });
            });
            return rows;
        }
        finally { if (db != IntPtr.Zero) sqlite3_close(db); }
    }

    private static string LocalPath(string value)
    {
        return value.StartsWith(@"\\?\", StringComparison.Ordinal) ? value.Substring(4) : value;
    }

    private static void Execute(IntPtr db, string sql, Action<IntPtr> row)
    {
        IntPtr stmt;
        if (sqlite3_prepare16_v2(db, sql, -1, out stmt, IntPtr.Zero) != 0) throw new IOException();
        try
        {
            int result;
            while ((result = sqlite3_step(stmt)) == 100) row(stmt);
            if (result != 101) throw new IOException();
        }
        finally { sqlite3_finalize(stmt); }
    }

    private static string Text(IntPtr stmt, int index)
    {
        return Marshal.PtrToStringUni(sqlite3_column_text16(stmt, index)) ?? "";
    }

    // 只增量扫描当前轮次的提问和正式回复。异步工具自己的返回值不代表用户已回答。
    private sealed class Questions
    {
        private readonly HashSet<string> pending = new HashSet<string>();
        private long offset;
        private const string Open = "<send_user_message_question_reply>";
        private const string Close = "</send_user_message_question_reply>";

        public Questions(long start) { offset = start; }

        public string Read(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                file.Position = offset;
                using (var reader = new StreamReader(file, Encoding.UTF8, false, 32768))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        var head = line.Substring(0, Math.Min(512, line.Length));
                        if (!head.Contains("\"type\":\"response_item\"")) continue;
                        // 部分版本在工具名称前写入较长的元数据，不能按固定偏移读取名称。
                        bool ask = head.Contains("\"type\":\"function_call\"")
                            && line.Contains("\"name\":\"request_user_input_async\"");
                        if (!ask && (!head.Contains("\"role\":\"user\"") || !head.Contains(Open))) continue;
                        Parse(line);
                    }
                    offset = file.Position;
                }
            }
            return pending.LastOrDefault();
        }

        private void Parse(string line)
        {
            var json = new JavaScriptSerializer();
            var outer = (Dictionary<string,object>)json.DeserializeObject(line);
            var item = (Dictionary<string,object>)outer["payload"];
            string kind = (string)item["type"];
            if (kind == "function_call" && (string)item["name"] == "request_user_input_async")
                pending.Add((string)item["call_id"]);
            if (kind != "message" || (string)item["role"] != "user") return;
            foreach (Dictionary<string,object> part in (object[])item["content"])
            {
                if ((string)part["type"] != "input_text") continue;
                string text = ((string)part["text"]).Trim();
                if (!text.StartsWith(Open, StringComparison.Ordinal) || !text.EndsWith(Close, StringComparison.Ordinal)) continue;
                var replies = json.Deserialize<Dictionary<string,object>[]>(text.Substring(Open.Length, text.Length - Open.Length - Close.Length));
                foreach (var reply in replies)
                {
                    object[] key = json.Deserialize<object[]>((string)reply["questionItemId"]);
                    if ((string)key[0] == "request_user_input_async") pending.Remove((string)key[1]);
                }
            }
        }
    }

    [DllImport("winsqlite3")] private static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3")] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3")] private static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport("winsqlite3", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int length, out IntPtr stmt, IntPtr tail);
    [DllImport("winsqlite3")] private static extern int sqlite3_step(IntPtr stmt);
    [DllImport("winsqlite3")] private static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport("winsqlite3")] private static extern IntPtr sqlite3_column_text16(IntPtr stmt, int index);
    [DllImport("winsqlite3")] private static extern long sqlite3_column_int64(IntPtr stmt, int index);
}
