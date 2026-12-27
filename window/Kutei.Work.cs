using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Kutei
{
    private PermissionSignal permissionSignal;
    private readonly Dictionary<string, string> approvals = new Dictionary<string, string>();
    private readonly HashSet<string> notified = new HashSet<string>();
    private readonly Queue<CodexActivity.Entry> finished = new Queue<CodexActivity.Entry>();
    private bool knownTurns;
    private readonly Timer workDelay = new Timer { Interval = 1100 };
    private FileSystemWatcher workWatcher;
    private WorkToast workToast;
    private Task workRead;
    private bool workNotices = true;
    private string WorkPreference { get { return Path.Combine(home, "work-notices.enabled"); } }

    private async void RefreshWork(object sender, EventArgs args)
    {
        workDelay.Stop();
        if (QuietWork) return;
        try { await ReadWork(); }
        catch (Exception) { } // 后台读取失败时不抢焦点，状态面板会显示读取错误。
    }

    private async void StartWorkNotices()
    {
        try
        {
            workNotices = !File.Exists(WorkPreference) || File.ReadAllText(WorkPreference) != "0";
            if (Directory.Exists(activity.Sessions))
            {
                workWatcher = new FileSystemWatcher(activity.Sessions, "*.jsonl") {
                    IncludeSubdirectories = true, SynchronizingObject = this,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                workWatcher.Changed += (s, e) => workDelay.Start();
                workWatcher.Created += (s, e) => workDelay.Start();
            }
            SyncWorkNotices();
            permissionSignal = new PermissionSignal();
            await permissionSignal.Listen(ReceivePermission);
        }
        catch (Exception) { if (!IsDisposed && Development.CodexEnabled) Report("Codex 提醒未能启动。"); }
    }

    private void StopWorkNotices()
    {
        if (workWatcher != null) workWatcher.Dispose();
        workWatcher = null;
        if (permissionSignal != null) permissionSignal.Dispose();
        permissionSignal = null;
        workDelay.Stop();
        knownTurns = false;
        finished.Clear();
        approvals.Clear();
        notified.Clear();
        work = new CodexActivity.Entry[0];
        if (workToast != null) workToast.Close();
    }

    private void SetWorkNotices(bool enabled)
    {
        File.WriteAllText(WorkPreference, enabled ? "1" : "0");
        workNotices = enabled;
        SyncWorkNotices();
        Send(new { type = "workNotices", enabled });
    }

    private bool QuietWork { get { return !Development.CodexEnabled || !workNotices || privacyMode || savingPower || scene == "game"; } }

    private void SyncWorkNotices()
    {
        bool quiet = QuietWork;
        if (workWatcher != null) workWatcher.EnableRaisingEvents = !quiet;
        if (quiet)
        {
            workDelay.Stop();
            knownTurns = false;
            finished.Clear();
            if (workToast != null) workToast.Close();
        }
        else workDelay.Start();
    }

    private void ReceivePermission(string session, string turn)
    {
        approvals[session] = turn;
        notified.Remove("permission:" + turn);
        if (!QuietWork) workDelay.Start();
    }

    private Task ReadWork()
    {
        if (workRead == null || workRead.IsCompleted) workRead = LoadWork();
        return workRead;
    }

    private async Task LoadWork()
    {
        var rows = await Task.Run(() => activity.Read());
        if (IsDisposed || !Development.CodexEnabled) return;
        foreach (var row in rows)
        {
            string turn;
            if (!approvals.TryGetValue(row.id, out turn)) continue;
            // PermissionRequest 只有发起事件。以未读申请展示，打开会话或本轮结束即撤下。
            if (row.turn != turn || (row.state != "running" && row.state != "waiting" && row.state != "unknown"))
            {
                approvals.Remove(row.id);
                continue;
            }
            row.approval = true;
            row.state = "waiting";
        }
        // 首次读取或离开静默模式时只建立基线，不补发过去的任务。
        if (knownTurns && !QuietWork)
        {
            var previous = work.ToDictionary(row => row.id);
            foreach (var row in rows.Where(e => e.state == "completed"))
            {
                CodexActivity.Entry old;
                if (previous.TryGetValue(row.id, out old) ? old.turn != row.turn || old.state != "completed"
                    : row.completed >= DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 30)
                    finished.Enqueue(row);
            }
        }
        knownTurns = !QuietWork;
        work = rows.OrderByDescending(row => row.approval).ToArray();
        SendProjectWork(true);
        if (!QuietWork) await ShowWorkNotice();
    }

    private static string NoticeKey(CodexActivity.Entry row)
    {
        return row.approval ? "permission:" + row.turn : row.turn + ":" + row.question;
    }

    private async Task ShowWorkNotice()
    {
        var waiting = work.Where(row => row.state == "waiting").ToArray();
        var keys = waiting.Select(NoticeKey).ToArray();
        notified.IntersectWith(keys);
        if (workToast != null && workToast.Tag != null && !keys.Contains((string)workToast.Tag)) workToast.Close();
        if (workToast != null) return;
        var next = waiting.FirstOrDefault(row => !notified.Contains(NoticeKey(row)));
        if (next == null && finished.Count == 0) return;
        if (snipping) { workDelay.Start(); return; }

        if (next != null)
        {
            var key = NoticeKey(next);
            notified.Add(key);
            string label = next.approval ? "Codex · 新权限申请" : "Codex · 有问题等你回答";
            workToast = new WorkToast(theme, next.project, label, () => OpenWorkThread(next.id)) { Tag = key };
        }
        else
        {
            var done = finished.Dequeue();
            Action review = null;
            if (Development.ReviewEnabled && !String.IsNullOrEmpty(done.folder))
            {
                var scope = ReviewProjects.Scope.None;
                try
                {
                    var repo = await ProjectRepository(done.folder);
                    if (repo != null)
                        scope = await Task.Run(() => ReviewProjects.ForTurn(repo, done.folder, done.started, done.completed));
                }
                catch (Exception) { /* Git 不可用时仍然显示会话提醒。 */ }
                if (IsDisposed || QuietWork) return;
                if (Development.ReviewEnabled && scope != ReviewProjects.Scope.None)
                    review = () => ReviewWork(done, scope == ReviewProjects.Scope.Commits);
            }
            workToast = new WorkToast(theme, done.project, "Codex · 本轮已完成",
                () => OpenWorkThread(done.id), review);
        }
        workToast.FormClosed += (s, e) => {
            workToast = null;
            if (!QuietWork) workDelay.Start();
        };
        workToast.Show();
    }

    private void OpenWorkThread(string id)
    {
        try
        {
            Process.Start("codex://threads/" + Guid.Parse(id).ToString("D"));
            approvals.Remove(id);
            if (workNotices) workDelay.Start();
        }
        catch (Exception) { Report("无法打开会话，请检查 Codex 是否已安装。"); }
    }
}
