using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

internal static class Verify
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        string folder = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("CODEX_HOME", folder);
        using (var host = new Kutei(folder))
        {
            var handle = host.Handle;
            host.BeginInvoke(new Action(async () => {
                try { await host.VerifyWorkbench(); }
                catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
                finally { Application.ExitThread(); }
            }));
            Application.Run();
        }
    }
}

internal sealed partial class FileShelf
{
    internal void VerifyFolderPage(string home, string sample, Action<bool,string> expect)
    {
        SetTheme("stage");
        LoadShelf();
        foreach (var screen in Screen.AllScreens)
        {
            LayoutShelf(screen.Bounds);
            ChangePage(ShelfPage.Recent);
            var tab = TabBox(ShelfPage.Folders);
            var point = PointToScreen(new Point((int)((tab.X+10)*scale), (int)((tab.Y+10)*scale)));
            var data = new DataObject(DataFormats.FileDrop, new[] { sample });
            var drop = new DragEventArgs(data, 0, point.X, point.Y, DragDropEffects.Copy, DragDropEffects.None);
            OnDragEnter(drop);
            OnDragDrop(drop);
            expect(foldersPage && Items.SequenceEqual(new[] { sample }) && held.Count == 0 && screen.Bounds.Contains(Bounds),
                "drop directory on pinned tab at scale " + scale);
            using (var image = new Bitmap(Width, Height))
            {
                DrawToBitmap(image, ClientRectangle);
                image.Save(Path.Combine(home, "shelf-" + (int)(scale * 100) + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            var click = new MouseEventArgs(MouseButtons.Left, 1, (int)((width-48)*scale), (int)((TopOfList+25)*scale), 0);
            OnMouseDown(click);
            OnMouseUp(click);
            expect(foldersPage && Items.Count == 0 && Directory.Exists(sample), "unpin via button at scale " + scale);
        }
    }
}

internal sealed partial class Kutei
{
    private Kutei() { }
    internal Kutei(string folder) { home = folder; }
    private int checks;
    private Search.Result invoked;
    private string gameAction;

    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern IntPtr WindowFromPoint(Point point);

    private void CheckIsland(Screen screen)
    {
        var center = new Point(island.Left + island.Width / 2, island.Top + island.Height / 2);
        Console.WriteLine("QQ island primary=" + screen.Primary + " visible=" + island.Visible +
            " opacity=" + island.Opacity + " bounds=" + island.Bounds);
        Expect(island.Visible && island.Opacity == 1 && screen.WorkingArea.Contains(island.Bounds)
            && WindowFromPoint(center) == island.Handle, "chat island visible on " + screen.DeviceName);
    }

    private void Expect(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("FAIL " + label);
        Console.WriteLine("PASS " + label);
        checks++;
    }

    private async Task WaitFor(string condition, Surface target = null)
    {
        var page = (target ?? panel).Core;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 8000)
        {
            if (await page.ExecuteScriptAsync("!!(" + condition + ")") == "true") return;
            await Task.Delay(40);
        }
        var state = await page.ExecuteScriptAsync("[document.title,document.querySelector('#error')?.textContent,window.faults,document.body.className]");
        throw new TimeoutException(condition + " " + state);
    }

    private Task<string> Js(string script)
    {
        return panel.Core.ExecuteScriptAsync("(()=>{" + script + "})()");
    }

    private async Task CapturePanel(string name)
    {
        await Task.Delay(250);
        using (var stream = File.Create(Path.Combine(home, name + ".png")))
            await panel.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
    }

    private void CheckMessage(string text)
    {
        var data = json.Deserialize<Dictionary<string,object>>(text);
        string op = (string)data["type"];
        if (op == "open") { invoked = results[(int)data["id"]]; return; }
        if (op == "utility" && (string)data["op"] == "page") { PanelMessage(text); return; }
        if (op == "utility") { gameAction = data["op"] + "/" + data["value"]; return; }
        if (op == "search" || op == "pinDock" || op == "scenes" || op.StartsWith("alias") ||
            op == "deskList" || op == "deskInfo" || op == "deskRemember") PanelMessage(text);
    }

    private async Task VerifyWallpaper(CoreWebView2Environment environment)
    {
        Expect(WallpaperEngine.IsRenderer(@"C:\app\wallpaper32.exe") && WallpaperEngine.IsRenderer("WALLPAPER64.EXE")
            && WallpaperEngine.IsRenderer("webwallpaper32.exe") && !WallpaperEngine.IsRenderer("ui32.exe"),
            "Wallpaper Engine renderer names exclude the picker");
        Expect(WallpaperEngine.IsResetEvent(4101, new object[0])
            && WallpaperEngine.IsResetEvent(153, new object[] { "Resetting TDR occurred on GPUID:100" })
            && !WallpaperEngine.IsResetEvent(153, new object[] { "Error occurred on GPUID: 100", new byte[0] }),
            "display reset signals ignore unrelated GPU events");
        var left = new Rectangle(-1920,0,1920,1080);
        var main = new Rectangle(0,0,2880,1800);
        Expect(WallpaperEngine.Covers(left, left) && !WallpaperEngine.Covers(left, main)
            && WallpaperEngine.Covers(Rectangle.Union(left,main),main)
            && !WallpaperEngine.Covers(new Rectangle(1430,890,20,20),main), "independent and spanning wallpapers");

        using (var sandbox = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(-10000,-10000,main.Width,main.Height) })
        using (desktop = new Surface(IntPtr.Zero))
        using (panel = new Surface(sandbox.Handle))
        {
            var view = new DesktopView { id = "test", surface = panel, bounds = sandbox.Bounds };
            displays.Add(view);
            await panel.LoadPage(environment,"index.html?display=test&primary=1&resume=1",text => DisplayMessage(view,text));
            view.ready = true;
            displayParent = sandbox.Handle;
            panel.ShowDesktop(view.bounds);
            await Js("window.faults=[];window.onerror=m=>faults.push(m);$('#atmosphere [data-mode=rain]').click();settingsOpen(true)");
            await WaitFor("$('#wallpaperMode [data-mode=auto]').ariaPressed==='true' && !document.hidden");
            await CapturePanel("wallpaper-settings");
            foreach (var state in new[] {
                new { playing = (bool?)true, icon = "pause", label = "暂停", title = "A" },
                new { playing = (bool?)false, icon = "play", label = "播放", title = "A" },
                new { playing = (bool?)true, icon = "pause", label = "暂停", title = "B" },
                new { playing = (bool?)null, icon = "playToggle", label = "播放或暂停", title = "B" }
            })
            {
                panel.Core.PostWebMessageAsJson(json.Serialize(new { type = "player", song = new { state.title, state.playing } }));
                await WaitFor("$('#playPause').ariaLabel==='" + state.label + "' && $('#pick strong').textContent==='" + state.title + "'");
                Expect(await Js("return $('#playPause use').getAttribute('href')") == json.Serialize("#" + state.icon),
                    "cloud music playback " + state.title + " " + state.icon);
            }
            panel.Core.PostWebMessageAsJson("{\"type\":\"player\",\"song\":null}");
            Expect(await Js("return !externalWallpaper && !$('#original').hidden && settings.scrollWidth<=settings.clientWidth") == "true",
                "no engine keeps theme and settings fit");
            var before = await Js("return [theme,layout,group.style.cssText,read('startupMode')]");
            var live = new List<WallpaperEngine.Area> { new WallpaperEngine.Area(view.bounds, 101) };
            var empty = new List<WallpaperEngine.Area>();
            ApplyWallpapers(sandbox.Handle,live);
            await WaitFor("externalWallpaper && getComputedStyle($('.wall')).opacity==='0'");
            Expect(await Js("return $('#air').hidden && $('#air').width===1 && $('#wallpaperSource').textContent==='Wallpaper Engine'" +
                " && !group.hidden && !group.inert && !$('#weather').hidden && $('#original').hidden") == "true", "live wallpaper leaves widgets, stops weather paint");
            await CapturePanel("wallpaper-live");
            using (var frame = new Bitmap(Path.Combine(home,"wallpaper-live.png")))
                Expect(frame.GetPixel(10,10).A == 0, "desktop surface truly transparent outside controls");
            await Js("$('#wallpaperMode [data-mode=theme]').click()");
            await Task.Delay(100);
            ApplyWallpapers(sandbox.Handle,live);
            await WaitFor("!externalWallpaper && getComputedStyle($('.wall')).opacity==='1'");
            Expect(view.wallpaperMode == "theme" && await Js("return [theme,layout,group.style.cssText,read('startupMode')]") == before,
                "manual override restores layout and weather preferences");
            await Js("$('#wallpaperMode [data-mode=system]').click()");
            await Task.Delay(100);
            ApplyWallpapers(sandbox.Handle,empty);
            await WaitFor("externalWallpaper && $('#wallpaperSource').textContent==='系统壁纸'");
            await Js("loadDisplay(true);toggleClean();$('.wall').click()");
            Expect(await Js("return read('wallpaperMode')==='system' && !group.inert && settings.hidden") == "true",
                "display preference and clean mode click");
            await Js("$('#wallpaperMode [data-mode=auto]').click();selectTheme('pokemon')");
            await WaitFor("document.body.dataset.theme==='pokemon'");
            ApplyWallpapers(sandbox.Handle,live);
            await WaitFor("externalWallpaper && $('#wallpaperSource').textContent==='Wallpaper Engine'");
            GraphicsReset();
            ApplyWallpapers(sandbox.Handle,live);
            await WaitFor("!externalWallpaper && getComputedStyle($('.wall')).opacity==='1'");
            Expect(view.wallpaperMode == "auto" && await Js("return read('wallpaperMode')==='auto' && theme==='pokemon' && $('#wallpaperMode [data-mode=auto]').textContent==='重试跟随'") == "true",
                "graphics reset restores theme without changing auto preference");
            ApplyWallpapers(sandbox.Handle,empty);
            ApplyWallpapers(sandbox.Handle,live);
            Expect(view.wallpaper == "fallback", "same engine cannot undo fallback by recreating its window");
            var restarted = new List<WallpaperEngine.Area> { new WallpaperEngine.Area(view.bounds, 102) };
            ApplyWallpapers(sandbox.Handle,restarted);
            await WaitFor("externalWallpaper && $('#wallpaperMode [data-mode=auto]').textContent==='自动跟随'");
            Expect(view.wallpaper == "engine", "replacement engine resumes automatic wallpaper");
            ApplyWallpapers(sandbox.Handle,empty);
            await WaitFor("!externalWallpaper && getComputedStyle($('.wall')).opacity==='1'");
            Expect(await Js("return read('theme')==='pokemon' && $('#pokemon').classList.contains('selected') && !faults.length") == "true",
                "renderer exit restores the last chosen theme without script errors");
            using (var second = new Surface(sandbox.Handle))
            {
                var other = new DesktopView { id = "other", surface = second, bounds = left };
                displays.Add(other);
                await second.LoadPage(environment, "index.html?display=other", text => DisplayMessage(other,text));
                other.ready = true;
                Expect(await second.Core.ExecuteScriptAsync("theme==='pokemon' && getComputedStyle(group).visibility==='hidden'") == "true",
                    "shared theme with one widget group");
                var both = new List<WallpaperEngine.Area> { live[0], new WallpaperEngine.Area(other.bounds, 101) };
                ApplyWallpapers(sandbox.Handle,both);
                GraphicsReset();
                GraphicsReset();
                ApplyWallpapers(sandbox.Handle,empty);
                ApplyWallpapers(sandbox.Handle,both);
                await WaitFor("!externalWallpaper && $('#wallpaperMode [data-mode=auto]').textContent==='重试跟随'");
                Expect(other.wallpaper == "fallback" && view.wallpaper == "fallback",
                    "reset during window loss protects both screens");
                await Js("$('#wallpaperMode [data-mode=auto]').click()");
                await Task.Delay(100);
                ApplyWallpapers(sandbox.Handle,both);
                await WaitFor("externalWallpaper && $('#wallpaperSource').textContent==='Wallpaper Engine'");
                Expect(other.wallpaper == "fallback", "manual retry only affects selected display");
                await second.Core.ExecuteScriptAsync("$('#wallpaperMode [data-mode=system]').click()");
                await Task.Delay(100);
                GraphicsReset();
                ApplyWallpapers(sandbox.Handle,both);
                Expect(other.wallpaper == "system" && view.wallpaper == "fallback", "manual system wallpaper survives reset");
                await Js("$('#wallpaperMode [data-mode=theme]').click()");
                await Task.Delay(100);
                GraphicsReset();
                ApplyWallpapers(sandbox.Handle,both);
                Expect(view.wallpaper == "theme" && other.wallpaper == "system", "fixed theme survives reset");
                await second.Core.ExecuteScriptAsync("selectTheme('stage')");
                // 可见的副屏会异步切换主题，等布局也切换后再拖动组件。
                await WaitFor("document.body.dataset.theme==='stage'", second);
                await WaitFor("document.body.dataset.theme==='stage'");
                Expect(await Js("return read('theme')==='stage'") == "true", "secondary theme reaches primary");
                MoveWidgets(new Point(-960, 540), 0, 0, true);
                await WaitFor("read('widgetDisplay')==='other' && getComputedStyle(group).visibility==='hidden'");
                Expect(await second.Core.ExecuteScriptAsync("getComputedStyle(group).visibility==='visible' && layout.position.join()==='0.5,0.5'") == "true",
                    "drag to left screen keeps one group and saves position");
                using (var reopened = new Surface(sandbox.Handle))
                {
                    await reopened.LoadPage(environment, "index.html?display=other&resume=1", _ => { });
                    reopened.Core.PostWebMessageAsJson(json.Serialize(new { type = "screens", ids = new[] { "test", "other" } }));
                    Expect(await reopened.Core.ExecuteScriptAsync("getComputedStyle(group).visibility==='visible' && theme==='stage' && layout.position.join()==='0.5,0.5'") == "true",
                        "reopening restores widget screen and position");
                }
                BroadcastDesktop(json.Serialize(new { type = "screens", ids = new[] { "test" } }));
                await WaitFor("getComputedStyle(group).visibility==='visible'");
                Expect(await second.Core.ExecuteScriptAsync("getComputedStyle(group).visibility==='hidden'") == "true",
                    "disconnected monitor returns widgets to primary");
                MoveWidgets(new Point(view.bounds.Left + 200, view.bounds.Top + 300), 0, 0, true);
                await WaitFor("read('widgetDisplay')==='test' && getComputedStyle(group).visibility==='visible'");
                Expect(await second.Core.ExecuteScriptAsync("getComputedStyle(group).visibility==='hidden'") == "true",
                    "drag back to primary");
            }
            displays.Clear();
        }
        desktop = panel = null;
        using (var bar = new Surface(IntPtr.Zero))
        {
            string command = null;
            await bar.LoadPage(environment, "dock.html", text => command = text);
            bar.Core.PostWebMessageAsJson("{\"type\":\"chatAlerts\",\"pids\":[42]}");
            bar.Core.PostWebMessageAsJson("{\"type\":\"tray\",\"left\":0,\"height\":126,\"items\":[{\"id\":\"a\",\"pid\":41,\"name\":\"QQ 1\"},{\"id\":\"b\",\"pid\":42,\"name\":\"QQ 2\"}]}");
            await WaitFor("document.querySelectorAll('#trayIcons button').length === 2", bar);
            Expect(await bar.Core.ExecuteScriptAsync("$('#trayButton').classList.contains('unread') && !$('#trayIcons button').classList.contains('unread') && $('#trayIcons button:last-child').classList.contains('unread')") == "true",
                "chat alert marks only the receiving QQ instance and tray arrow");
            await bar.Core.ExecuteScriptAsync("$('#trayIcons button').click()");
            await Task.Delay(100);
            var leftClick = json.Deserialize<Dictionary<string,string>>(command);
            Expect(leftClick["type"] == "trayAction" && leftClick["id"] == "a" && leftClick["button"] == "left", "tray left click uses first instance");
            await bar.Core.ExecuteScriptAsync("$('#trayIcons button:last-child').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}))");
            await Task.Delay(100);
            var rightClick = json.Deserialize<Dictionary<string,string>>(command);
            Expect(rightClick["type"] == "trayAction" && rightClick["id"] == "b" && rightClick["button"] == "right", "tray right click uses second instance");
            bar.Core.PostWebMessageAsJson("{\"type\":\"chatAlerts\",\"pids\":[]}");
            await Task.Delay(100);
            Expect(await bar.Core.ExecuteScriptAsync("!document.querySelector('.unread')") == "true", "chat alert clears when opened");
            bar.Core.PostWebMessageAsJson("{\"type\":\"popupClosed\"}");
            dock = bar;
            await UpdateTray();
            var chatEntries = backgroundApps.Read().Where(e => ChatName(e.path) != null && e.pid != 0).ToList();
            bar.Location = new Point(-10000,-10000);
            typeof(Surface).GetField("floating",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(bar, true);
            desktop = bar;
            bar.Show();
            prefs.island = false;
            Expect(StartChatAlerts(), "chat shell and window notifications registered");
            bool checkIsland = Environment.GetEnvironmentVariable("KUTEI_TEST_CHAT_ISLAND") == "1";
            foreach (var entry in chatEntries)
            {
                long handle;
                if (!Int64.TryParse(entry.id.Split(':').Last(), out handle)) continue;
                var source = new IntPtr(handle);
                prefs.island = checkIsland && ChatName(entry.path) == "QQ";
                var screen = Screen.FromPoint(Cursor.Position);
                ChatShellEvent(0x8006, source);
                if (prefs.island)
                {
                    checkIsland = false;
                    await Task.Delay(800);
                    CheckIsland(screen);
                    foreach (var target in Screen.AllScreens.Where(s => s.DeviceName != screen.DeviceName))
                    {
                        island.FollowChat(target.WorkingArea.Location);
                        await Task.Delay(250);
                        CheckIsland(target);
                    }
                    var secondary = Screen.AllScreens.FirstOrDefault(s => !s.Primary) ?? screen;
                    island.FollowChat(secondary.WorkingArea.Location);
                    await Task.Delay(7300);
                    CheckIsland(secondary);
                    await Task.Delay(3200);
                    Expect(!island.Visible && chatAlerts.ContainsKey(entry.pid), "chat dot remains after island fades");
                }
                Expect(chatAlerts.ContainsKey(entry.pid), "chat flash routed to " + ChatName(entry.path));
                ChatShellEvent(4, source);
                Expect(!chatAlerts.ContainsKey(entry.pid), "chat activation clears marker");
                prefs.privacy = true;
                ChatShellEvent(0x8006, source);
                Expect(!chatAlerts.ContainsKey(entry.pid), "chat disabled in privacy mode");
                prefs.privacy = false;
            }
            StopChatAlerts();
            prefs.island = true;
            bar.Hide();
            desktop = null;
            popup = "tray";
            var opening = Stopwatch.StartNew();
            RefreshPopup();
            Expect(popupList != null, "tray sends prepared icons without waiting for a new scan");
            Console.WriteLine("Tray dispatch ms: " + opening.ElapsedMilliseconds);
            ClosePopup();
            dock = null;
            await bar.Core.ExecuteScriptAsync("document.querySelector('[data-action=shelf]').click()");
            await Task.Delay(100);
            Expect(command != null && command.Contains("shelf"), "dock opens shelf");
            await bar.Core.ExecuteScriptAsync("document.querySelector('[data-action=games]').click()");
            await Task.Delay(100);
            Expect(command != null && command.Contains("games"), "dock opens Steam game center");
            await bar.Core.ExecuteScriptAsync("renderApps([{key:'steam',name:'Steam'}],[{key:'steam',name:'Steam',id:'1:2'}]);" +
                "document.querySelector('#apps button').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}))");
            await Task.Delay(100);
            Expect(command.Contains("pinMenu") && command.Contains("1:2") &&
                await bar.Core.ExecuteScriptAsync("document.querySelectorAll('#apps button').length") == "1",
                "running pinned app uses one button with context menu");
            await bar.Core.ExecuteScriptAsync("renderApps([],[{key:'editor',name:'Editor',id:'1:3'},{key:'editor',name:'Editor',id:'2:4'}]);" +
                "document.querySelector('#apps button').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}))");
            await Task.Delay(100);
            var groupMenu = json.Deserialize<Dictionary<string,string>>(command);
            Expect(groupMenu["type"] == "pinMenu" && groupMenu["ids"] == "1:3,2:4" && groupMenu["name"] == "Editor", "right click passes whole group");
            foreach (var screen in Screen.AllScreens.OrderByDescending(s => s.Primary).Concat(new[] { Screen.PrimaryScreen }))
            {
                bar.DockScreen = screen;
                bar.LayoutDock();
                await Task.Delay(350);
                var expected = await bar.Core.ExecuteScriptAsync("Math.round(document.body.getBoundingClientRect().height * devicePixelRatio)");
                using (var graphics = bar.CreateGraphics())
                    Expect(Math.Abs(bar.Region.GetBounds(graphics).Height - Int32.Parse(expected)) <= 1,
                        "dock clip fits rendered bar on " + screen.DeviceName);
            }
        }
    }

    private async Task VerifyShelf(CoreWebView2Environment environment)
    {
        string message = null;
        using (panel = new Surface(IntPtr.Zero))
        {
            panel.Bounds = new Rectangle(-10000, -10000, 680, 466);
            await panel.LoadPage(environment, "shelf-preview.html", text => message = json.Deserialize<string>(text));
            typeof(Surface).GetField("floating",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(panel, true);
            panel.Show();
            var note = Path.Combine(home, "说明.md");
            File.WriteAllText(note, "预览 <b>保留原文</b>");
            panel.Core.PostWebMessageAsJson(json.Serialize(new { name = "说明.md", path = note, previous = false, next = true,
                paper = "#311925", shade = "#511927", ink = "#ffe4bd", accent = "#ffdd69" }));
            panel.Core.PostWebMessageAsJson(json.Serialize(FileShelf.ReadPreview(note)));
            await WaitFor("document.querySelector('pre').textContent.includes('保留原文')");
            Expect(await Js("return !document.querySelector('pre b') && !document.querySelector('#next').disabled") == "true",
                "markdown is shown as plain text");
            await Js("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',ctrlKey:true,bubbles:true}))");
            await Task.Delay(100);
            Expect(message == "folder", "preview sends locate on Ctrl+Enter");
            var archive = Path.Combine(home, "资料.zip");
            using (var file = File.Create(archive))
            using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create))
                zip.CreateEntry("目录/说明.md");
            panel.Core.PostWebMessageAsJson(json.Serialize(FileShelf.ReadPreview(archive)));
            await WaitFor("document.querySelector('pre').textContent.includes('目录/说明.md')");
            Expect(!Directory.Exists(Path.Combine(home, "目录")), "ZIP listed without extraction");
            panel.Core.PostWebMessageAsJson(json.Serialize(FileShelf.ReadPreview(Path.Combine(home, "wallpaper-settings.png"))));
            await WaitFor("document.querySelector('img').naturalWidth>0");
            Expect(await Js("return !document.querySelector('img').hidden && document.querySelector('pre').hidden") == "true", "shelf image loaded");
            Expect(FileShelf.MediaKind("测试.MP4") == "video" && FileShelf.MediaKind("录音.mp3") == "audio", "media preview types");
            var mediaFolder = Environment.GetEnvironmentVariable("KUTEI_TEST_MEDIA");
            if (Directory.Exists(mediaFolder))
            {
                foreach (var file in Directory.GetFiles(mediaFolder))
                {
                    string kind = FileShelf.MediaKind(file);
                    if (kind == null) continue;
                    panel.Core.PostWebMessageAsJson(json.Serialize(new { path = file, name = Path.GetFileName(file) }));
                    FileShelf.SendMedia(panel.Core, file, kind);
                    await WaitFor("document.querySelector('" + kind + "').readyState>=1 || document.querySelector('pre').textContent.includes('无法播放')");
                    Expect(await Js("return document.querySelector('" + kind + "').duration>0") == "true", "local " + kind + " metadata");
                }
            }
        }
        panel = null;
    }

    private sealed class TransferWindow : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
    }

    private async Task VerifyIdleDesktop()
    {
        using (var option = IdleDesktopOption())
        {
            Expect(!option.Checked, "idle desktop is opt-in");
            option.PerformClick();
            prefs = new Preferences();
            ReadPreferences();
            Expect(prefs.idleDesktop, "idle desktop selection survives restart");
            option.PerformClick();
            ReadPreferences();
            Expect(!prefs.idleDesktop, "idle desktop can be disabled");
        }
        using (var visible = new TransferWindow { Text = "空庭空闲测试", Opacity = 0 })
        using (var prior = new TransferWindow { Text = "空庭原已最小化", Opacity = 0 })
        {
            visible.Show();
            prior.Show();
            prior.WindowState = FormWindowState.Minimized;
            var original = visible.Bounds;
            var idle = new DockWindows();
            Func<IEnumerable<IntPtr>> apps = () => new[] { visible.Handle, prior.Handle };
            Expect(!idle.UpdateIdle(299999, apps) && visible.WindowState == FormWindowState.Normal,
                "idle desktop waits five minutes");
            Expect(idle.UpdateIdle(300000, apps), "idle desktop starts at five minutes");
            await Task.Delay(180);
            Expect(visible.WindowState == FormWindowState.Minimized, "idle desktop minimizes visible applications");
            idle.UpdateIdle(310000, apps);
            idle.UpdateIdle(0, apps);
            await Task.Delay(180);
            Expect(visible.WindowState == FormWindowState.Normal && visible.Bounds == original &&
                prior.WindowState == FormWindowState.Minimized, "activity restores only the windows minimized by idle desktop");
            visible.WindowState = FormWindowState.Maximized;
            idle.UpdateIdle(300000, apps);
            await Task.Delay(180);
            Expect(visible.WindowState == FormWindowState.Minimized, "maximized app can reveal the desktop");
            idle.RestoreDesktopWindows();
            await Task.Delay(180);
            Expect(visible.WindowState == FormWindowState.Maximized, "leaving idle mode restores maximized state");
        }
    }

    private void VerifyMove()
    {
        if (Screen.AllScreens.Length != 2) return;
        var primary = Screen.PrimaryScreen;
        var secondary = Screen.AllScreens.Single(s => !s.Primary);
        using (var form = new TransferWindow { Text = "空庭移屏测试", StartPosition = FormStartPosition.Manual,
            Opacity = 0, Bounds = new Rectangle(primary.Bounds.X+120, primary.Bounds.Y+160, 680, 420) })
        {
            form.Show();
            var original = form.Bounds;
            Expect(arrange.Apply(form.Handle, "transfer") && Screen.FromHandle(form.Handle).Equals(secondary),
                "send live window to secondary monitor");
            Expect(secondary.WorkingArea.Contains(form.Bounds) && arrange.Apply(form.Handle, "transfer") &&
                Screen.FromHandle(form.Handle).Primary, "move back from mixed DPI monitor");
            Expect(arrange.Apply(form.Handle, "restore") && form.Bounds == original, "restore original bounds after transfer");
            form.WindowState = FormWindowState.Maximized;
            Expect(arrange.Apply(form.Handle, "transfer") && Screen.FromHandle(form.Handle).Equals(secondary) &&
                form.WindowState == FormWindowState.Maximized, "transfer maximized window");
            Expect(arrange.Apply(form.Handle, "restore") && Screen.FromHandle(form.Handle).Primary &&
                form.WindowState == FormWindowState.Maximized, "restore maximized window to original screen");
        }
    }

    private async Task VerifyTools()
    {
        await Js("show('tools');utilityPanel.open('games')");
        await WaitFor("$('.gameFilter') && !$('.gameFilter').disabled");
        Expect(await Js("return document.querySelectorAll('.gameCard').length") == search.Games.Length.ToString(),
            "Steam game grid matches installed library");
        if (search.Games.Length > 0)
        {
            await CapturePanel("games");
            await Js("$('.gameFilter').value='____no_games____';$('.gameFilter').dispatchEvent(new Event('input'))");
            Expect(await Js("return !$('.gameCard') && !!$('.toolEmpty')") == "true", "Steam filter no matches");
            await Js("$('.gameFilter').value='" + search.Games[0].Id + "';$('.gameFilter').dispatchEvent(new Event('input'))");
            Expect(await Js("return !!$('.gameFolder') && $('.toolBody').scrollWidth<=$('.toolBody').clientWidth") == "true",
                "Steam filters by app ID, with folder action and no overflow");
            await Js("$('.gameFolder').click()");
            await Task.Delay(100);
            Expect(gameAction == "gameFolder/" + search.Games[0].Id, "folder control sends correct Steam ID");
            await Js("$('.gameFilter').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
            await Task.Delay(100);
            Expect(gameAction == "launchGame/" + search.Games[0].Id, "Enter requests selected game without launching during tests");
        }
        await Js("utilityPanel.open('windows')");
        await WaitFor("$('.toolBody .utilityRow') || $('.toolBody .toolEmpty')?.textContent.length");
        Expect(await Js("return $('.toolBody').scrollWidth<=$('.toolBody').clientWidth && (!$('.utilityRow') || " +
            (Screen.AllScreens.Length > 1 ? "!!$('.moveScreen')" : "!$('.moveScreen')") + ")") == "true", "window management transfer control");
        await Js("utilityPanel.open('health')");
        await WaitFor("$('.sensorPanel')");
        Console.WriteLine("Sensors " + await Js("return $('.sensorPanel').innerText"));
        Expect(await Js("return $('.toolBody').scrollWidth<=$('.toolBody').clientWidth && $('.healthCards').innerText.includes('显存')") == "true",
            "health center GPU and cooling display");
        await CapturePanel("health");
    }

    internal async Task VerifyWorkbench()
    {
        await VerifyIdleDesktop();
        VerifyMove();
        if (RepoCatalog.GitInstalled)
        {
            var sample = Directory.CreateDirectory(Path.Combine(home, "notice-repo")).FullName;
            var git = new GitProcess(sample, CancellationToken.None);
            git.Read("init", "--quiet");
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Expect(ReviewProjects.ForTurn(sample, sample, now - 5, now + 60) == ReviewProjects.Scope.None, "no review for empty repository");
            var file = Path.Combine(sample, "example.cs");
            File.WriteAllText(file, "class Example {}");
            Expect(ReviewProjects.ForTurn(sample, sample, now - 5, now + 60) == ReviewProjects.Scope.Workspace, "review new file");
            Expect(ReviewProjects.ForTurn(sample, sample, now - 120, now - 60) == ReviewProjects.Scope.None, "skip unrelated change outside turn");
            git.Read("add", "example.cs");
            Expect(ReviewProjects.ForTurn(sample, sample, now - 5, now + 60) == ReviewProjects.Scope.Workspace, "review staged change");
            git.Read("-c","user.name=Kutei Test","-c","user.email=test@example.invalid","-c","core.hooksPath=NUL",
                "commit","--no-gpg-sign","-qm","sample");
            Expect(ReviewProjects.ForTurn(sample, sample, now - 5, now + 60) == ReviewProjects.Scope.Commits, "review committed changes in turn");
            Expect(ReviewProjects.ForTurn(sample, sample, now - 120, now - 60) == ReviewProjects.Scope.None, "no review for clean workspace outside commit period");
            File.AppendAllText(file, "\nclass Next {}");
            Expect(ReviewProjects.ForTurn(sample, sample, 0, 0) == ReviewProjects.Scope.Workspace, "review unstaged change without turn timestamps");
        }
        Expect(ChatName(@"C:\Apps\Weixin.exe") == "微信" && ChatName("WeChat.exe") == "微信" &&
            ChatName("QQ.exe") == "QQ" && ChatName("QQMusic.exe") == null, "chat applications only");
        var area = new Rectangle(-1920,0,1920,1080);
        Expect(IsChatBanner(new Rectangle(-495,870,480,192),area,1.5) &&
            !IsChatBanner(new Rectangle(-1500,200,480,192),area,1.5) &&
            !IsChatBanner(new Rectangle(-976,40,960,1024),area,1.5), "chat popup location and DPI");
        Expect(TrayActions.MatchesTaskbarApp(@"C:\Steam\steam.exe", "Appid: Valve.Steam.Client") &&
            TrayActions.MatchesTaskbarApp(@"D:\Apps\Player.exe", @"Appid: D:\Apps\player.exe") &&
            !TrayActions.MatchesTaskbarApp(@"D:\Apps\Player.exe", @"Appid: C:\Old\Player.exe") &&
            !TrayActions.MatchesTaskbarApp(@"C:\Steam\Steam.exe", "Appid: Valve.Steam.Client.Beta"),
            "native taskbar menu uses exact app identifiers");
        Expect(TrayMenu.ShouldCancel(false, true, false, false) && TrayMenu.ShouldCancel(false, false, false, true) &&
            !TrayMenu.ShouldCancel(false, true, true, false) && !TrayMenu.ShouldCancel(true, false, false, true) &&
            !TrayMenu.ShouldCancel(false, false, false, false), "inactive tray menus dismiss on outside click or Escape but keep submenus");
        var steamIcon = new TrayCatalog.Entry { path = @"C:\Steam\Steam.exe" };
        Expect(TrayActions.OpenTarget(steamIcon).FileName == "steam://open/main", "left opens Steam main window instead of menu");
        var bluetoothIcon = new TrayCatalog.Entry { path = "explorer.exe", guid = new Guid("6DA68F06-00F1-4E6E-8158-7F1FFD4F9DB9") };
        Expect(TrayActions.OpenTarget(bluetoothIcon).FileName == "ms-settings:bluetooth", "Bluetooth opens settings");
        var eject = new TrayCatalog.Entry { path = "explorer.exe", guid = new Guid("7820AE78-23E3-4229-82C1-E41CB67D5B9C") };
        Expect(TrayActions.OpenTarget(eject) == null, "removable devices keep Windows device selection");
        var weDir = Directory.CreateDirectory(Path.Combine(home,"wallpaper_engine")).FullName;
        var weIcon = new TrayCatalog.Entry { path = Path.Combine(weDir,"wallpaper32.exe") };
        Expect(TrayActions.OpenTarget(weIcon) == null, "no missing Wallpaper Engine launcher");
        var liveTray = new TrayCatalog().Read();
        var playerIcon = liveTray.FirstOrDefault(e => Path.GetFileName(e.path).Equals("wallpaper32.exe", StringComparison.OrdinalIgnoreCase));
        if (playerIcon != null)
        {
            string install = Path.GetDirectoryName(playerIcon.path);
            if (File.Exists(Path.Combine(install, "launcher.exe")))
            {
                var weOpen = TrayActions.OpenTarget(playerIcon);
                Expect(weOpen.WorkingDirectory == install && weOpen.FileName == Path.Combine(install,"launcher.exe"),
                    "Wallpaper Engine uses its own install directory");
            }
        }
        Expect(liveTray.Select(e => e.id).Distinct().Count() == liveTray.Count, "unique live tray action IDs");
        var promoted = liveTray.Where(e => e.promoted).ToList();
        foreach (var instances in promoted.Where(e => e.number > 0).GroupBy(e => e.path))
        {
            var buttons = instances.Select(e => TrayActions.Find(promoted, e)).ToList();
            Expect(buttons.All(b => b != null) && buttons.Select(b => b.CurrentBoundingRectangle.left).Distinct().Count() == instances.Count(),
                "each live instance maps to a different tray button");
        }
        Expect(TrayActions.IsOverflowButton("显示隐藏的图标") && TrayActions.IsOverflowButton("Show hidden icons")
            && TrayActions.IsOverflowButton("顯示隱藏的圖示") && !TrayActions.IsOverflowButton("显示桌面")
            && !TrayActions.IsOverflowButton("通知中心"), "only Windows hidden icons control initializes tray");
        var overflow = liveTray.Where(e => !e.promoted).ToList();
        if (overflow.Count > 0)
        {
            var first = await Task.Run(() => TrayActions.Find(overflow, overflow[0]));
            Expect(first != null && first.CurrentAutomationId == "NotifyItemIcon",
                "first hidden tray button can be located after Explorer starts");
        }
        var trayItems = new[] { "Lark", "Weixin", "QQ", "FanControl", "steam", "service" }
            .Select(name => new TrayCatalog.Entry { path = name + ".exe", tip = "", orderIndex = 0 }).ToList();
        var labels = new[] { "Lark", "微信", "QQ 消息", "", " Fan Control Temperature", "NVIDIA", "Steam", "" };
        Expect(TrayActions.MatchButton(trayItems, labels, trayItems[2]) == 2, "tray dynamic QQ tooltip");
        Expect(TrayActions.MatchButton(trayItems, labels, trayItems[1]) == 1, "tray localized name between anchors");
        Expect(TrayActions.MatchButton(trayItems, labels, trayItems[3]) == 4, "tray extra button before Fan Control");
        Expect(TrayActions.MatchButton(trayItems, labels, trayItems[5]) == 7, "tray unnamed item after extra buttons");
        Expect(TrayActions.MatchButton(trayItems, new[] { "Lark", "", "", "QQ" }, trayItems[1]) == -1,
            "tray ambiguous gap never clicks a neighbor");
        Expect(TrayActions.MatchButton(trayItems, new[] { "QQ", "QQ 音乐" }, trayItems[2]) == -1,
            "tray duplicate prefixes cannot select the wrong app");
        var samples = Path.Combine(home, "Workspaces");
        Directory.CreateDirectory(samples);
        var project = Path.Combine(samples, "AI 服务端.code-workspace");
        File.WriteAllText(project, @"{""folders"":[{""path"":""../server/game""},{""path"":""../server/shared""}]}");
        var description = DeskProject.Describe(project, null, false);
        var folderFile = Path.Combine(home, "folders.dat");
        var favorites = new ShelfFolders(folderFile);
        Expect(favorites.Items.Count == 0, "no preset folders");
        favorites.Add(new[] { samples, samples + Path.DirectorySeparatorChar, project });
        var reloaded = new ShelfFolders(folderFile);
        Expect(reloaded.Items.SequenceEqual(new[] { samples }), "pinned folders survive reload and exclude files and duplicates");
        reloaded.Remove(samples);
        Expect(new ShelfFolders(folderFile).Items.Count == 0 && Directory.Exists(samples) && File.Exists(project),
            "unpin keeps the folder and all its contents");
        using (var drawer = new FileShelf(Path.Combine(home, "shelf-test.dat"))) drawer.VerifyFolderPage(home, samples, Expect);
        Expect(description.folder == Path.Combine(home, "server"), "workspace common folder");
        Expect(DevLayout.MatchesTitle("engine.go - AI 服务端 (工作区) - Visual Studio Code", project)
            && !DevLayout.MatchesTitle("main.go - AI 客户端 (工作区) - Visual Studio Code", project), "VS Code title matching");
        var profile = new ProjectBook();
        profile.Remember(description, null);
        profile.Remember(description, null);
        profile.Write(BookFile);
        book = ProjectBook.Read(BookFile);
        Expect(book.recent.Count == 1 && LastProjectTitle == "AI 服务端", "session encrypted roundtrip");
        Development.CodexEnabled = Development.ReviewEnabled = false;
        UpdateCatalog();
        await search.Apps.Load();
        LoadPins();
        var steam = search.Apps.Executable("Steam");
        if (steam != null)
        {
            Expect(DockWindows.AppPath(Path.Combine(Path.GetDirectoryName(steam), @"bin\cef\cef.win64\steamwebhelper.exe"))
                .Equals(steam, StringComparison.OrdinalIgnoreCase), "Steam helper and launcher share one button");
        }
        var example = File.Exists(steam) ? steam : Application.ExecutablePath;
        var pinKey = Path.GetFileNameWithoutExtension(example).ToLowerInvariant();
        SetDockPin(pinKey, example, "Example");
        LoadPins();
        Expect(shortcuts[pinKey] == example && shortcuts.Count + 1 == pins.Count, "dock pin survives reload without duplicates");
        Expect(await BuildPinMenu(pinKey, "Example", "") && pinMenu.Items[0].Text == "打开 Example" &&
            pinMenu.Items.Cast<ToolStripItem>().Any(item => item.Text == "打开文件位置") &&
            pinMenu.Items.Cast<ToolStripItem>().Any(item => item.Text == "从底栏取消固定") &&
            !pinMenu.Items.Cast<ToolStripItem>().Any(item => item.Text.StartsWith("关闭")), "idle pinned app menu");
        Expect(await BuildPinMenu("explorer", "文件资源管理器", "") &&
            !pinMenu.Items.Cast<ToolStripItem>().Any(item => item.Text.Contains("固定")), "Explorer has a menu and keeps built-in pin");
        var activeApps = windows.Read().Select(a => json.Deserialize<Dictionary<string, object>>(json.Serialize(a)))
            .GroupBy(a => (string)a["key"]).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (activeApps != null)
        {
            string[] ids = activeApps.Select(a => (string)a["id"]).ToArray();
            Expect(await BuildPinMenu(activeApps.Key, "Example", ids[0]) && pinMenu.Items[pinMenu.Items.Count-1].Text == "关闭窗口",
                "single window menu offers normal close");
            if (ids.Length > 1)
            {
                prefs.privacy = true;
                Expect(await BuildPinMenu(activeApps.Key, "Example", String.Join(",", ids)) &&
                    ((ToolStripMenuItem)pinMenu.Items[0]).DropDownItems.Count == ids.Length &&
                    ((ToolStripMenuItem)pinMenu.Items[0]).DropDownItems[0].Text == "窗口 1" &&
                    pinMenu.Items[pinMenu.Items.Count-1].Text == "关闭所有窗口", "private grouped window menu with individual choices");
                prefs.privacy = false;
            }
        }
        SetDockPin(pinKey, null, null);
        LoadPins();
        Expect(!shortcuts.ContainsKey(pinKey), "unpin survives reload");
        var query = new Func<string, List<Search.Result>>(s => search.Find(s, CancellationToken.None));
        search.RefreshGames();
        Console.WriteLine("Installed Steam games: " + search.Games.Length + ", with artwork: " + search.Games.Count(g => g.Header != null));
        Expect(query("游戏中心")[0].path == "tools.games" && query("游戏模式")[0].path == "game", "game center and game mode are separate");
        Expect(query("游戏").Count(g => g.kind == "game") == search.Games.Length, "all Steam games searchable");
        Expect(SteamGames.LaunchUri(12345) == "steam://run/12345", "Steam launch URI without starting a game");
        Expect(query("跨屏")[0].path == "tools.windows" && query("显存")[0].path == "tools.health", "hardware and window commands");
        Expect(query("项目 服务端")[0].path == project, "project name lookup");
        Expect(query("恢复现场")[0].path == "resume", "resume command");
        Expect(query("wifi")[0].exactShortcut && query("wifi")[0].path == "wifi", "early command result");
        Expect(!query("git").Any(r => r.kind == "command" && r.path == "review"), "disabled review hidden");
        var allSites = new Search.Shortcut[0];
        foreach (var p in WebPreset.All)
            allSites = search.ChangeShortcut(allSites, WebSearch.Site(p.url), p.key);
        Expect(allSites.Length == WebPreset.All.Length && allSites.All(a => a.path.StartsWith("https://")),
            "all preset URLs and aliases valid and distinct");
        var web = query("  SS   空庭 C++ & #1  ");
        Expect(web.Count == 1 && web[0].kind == "web" && web[0].path == "空庭 C++ & #1" && web[0].exactShortcut, "default browser search");
        Expect(query("ss ")[0].path == "" && !query("gh demo").Any(r => r.kind == "web")
            && !query("ssh demo").Any(r => r.kind == "web"), "search requires a keyword and an enabled prefix");
        var start = WebSearch.Launch(web[0]);
        Console.WriteLine("HTTPS search handler: " + (start == null ? "unsupported" : Path.GetFileName(start.FileName)));
        Expect(WebSearch.Browser("chrome.exe", web[0].path).Arguments == "\"? 空庭 C++ & #1\""
            && WebSearch.Browser("firefox.exe", "two words").Arguments == "-search \"two words\""
            && WebSearch.Browser("other.exe", "test") == null, "browser search arguments");
        var random = new Random(78);
        string[] words = {"WiFi","git","demo","main.go","服务端","空庭","userInfo","game_test.go","yX","shared"};
        for (int i = 0; i < 5000; i++)
        {
            string name = words[random.Next(words.Length)] + "_" + words[random.Next(words.Length)];
            string word = words[random.Next(words.Length)];
            string term = word.Substring(0, random.Next(1, word.Length + 1));
            if (i % 3 == 0) term += " " + words[random.Next(words.Length)];
            var match = new Match(term);
            var entry = new FileCatalog.Entry(name, "D:\\游戏\\git", false);
            if (match.Score(name, entry.Folder, false) != match.Score(name, entry.Folder, false, entry.Initials, entry.Letters))
                throw new Exception("file search regression " + term);
        }
        Expect(true, "5000 optimized and unfiltered match comparisons");
        var environment = await CoreWebView2Environment.CreateAsync(null,Path.Combine(home,"WebView"));
        await VerifyWallpaper(environment);
        await VerifyShelf(environment);
        panel = new Surface(IntPtr.Zero);
        typeof(Surface).GetField("floating",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(panel, true);
        panel.Location = new Point(-10000,-10000);
        await panel.LoadPage(environment,"quick.html",CheckMessage);
        Expect(await Js("return document.hidden") == "true", "initial hidden controller");
        panel.Show();
        int dpi = Int32.Parse(await Js("return Math.round(devicePixelRatio*96)"));
        Console.WriteLine("Panel DPI " + dpi);
        panel.ClientSize = new Size(686 * dpi / 96, 512 * dpi / 96);
        await Js("window.faults=[];window.onerror=m=>faults.push(m);");
        mode = "desk";
        Send(new {type="show",mode,theme="steins",editor="VS Code",codex=false,git=false});
        await WaitFor("!$('#deskDetail').hidden && $('#deskList').childElementCount===1");
        await CapturePanel("desk");
        await Js("$('#deskAlias').click()");
        await WaitFor("$('#aliasDialog').open");
        await Js("$('#aliasKey').value='git';$('#aliasSave').click()");
        await WaitFor("$('#aliasError').textContent.length>0");
        Expect(book.shortcuts.Length == 0, "protected built-in command");
        await Js("$('#aliasKey').value='FW';$('#aliasSave').click()");
        await WaitFor("!$('#aliasDialog').open && $('#deskAlias span').textContent==='fw'");
        Expect(ProjectBook.Read(BookFile).shortcuts.Single().key == "fw", "F2 alias persistence");
        bool rejected = false;
        try { search.ChangeShortcut(book.shortcuts, query("wifi")[0], "FW"); }
        catch (ArgumentException) { rejected = true; }
        Expect(rejected, "duplicate aliases rejected");
        await Js("$('#deskTrack').click()");
        await WaitFor("$('#deskTrack').getAttribute('aria-pressed')==='false'");
        Expect(!ProjectBook.Read(BookFile).remember && LastProjectTitle == null, "pause session capture");
        await Js("$('#deskTrack').click()");
        await WaitFor("$('#deskTrack').getAttribute('aria-pressed')==='true'");
        Development.ReviewEnabled = true;
        mode = "search";
        Send(new {type="show",mode,theme="pokemon",editor="VS Code",codex=true,git=true});
        await WaitFor("mode==='search'");
        if (steam != null)
        {
            await Js("query.value='Steam';query.dispatchEvent(new Event('input'))");
            await WaitFor("list.firstElementChild?.querySelector('.dockPin[aria-pressed=false]')");
            await Js("list.firstElementChild.querySelector('.dockPin').click()");
            await WaitFor("list.firstElementChild?.querySelector('.dockPin[aria-pressed=true]')");
            Expect(shortcuts.ContainsKey("steam") && !results[0].pinned, "search binds Steam independently from search favorites");
            await CapturePanel("dock-pin");
            await Js("list.firstElementChild.querySelector('.dockPin').click()");
            await WaitFor("list.firstElementChild?.querySelector('.dockPin[aria-pressed=false]')");
            Expect(!shortcuts.ContainsKey("steam"), "search unpins Steam");
        }
        foreach (string word in new[]{"git","fw","wifi"})
        {
            invoked = null;
            await Js("query.value='" + word + "';query.dispatchEvent(new Event('input'));query.dispatchEvent(new Event('compositionend'));"+
                "query.dispatchEvent(new KeyboardEvent('keyup',{key:'Enter',code:'Enter',bubbles:true}))");
            await WaitFor("list.firstElementChild?.dataset.exact==='true'");
            await Task.Delay(150);
            Expect(invoked != null && (word == "fw" ? invoked.path == project && invoked.kind == "editor" :
                invoked.path == (word=="git"?"review":"wifi")), "IME Enter " + word);
        }
        await Js("query.value='fw';query.dispatchEvent(new Event('input'))");
        await WaitFor("list.firstElementChild?.dataset.kind==='editor'");
        await CapturePanel("search");
        Expect(await Js("return document.documentElement.scrollWidth<=innerWidth && document.documentElement.scrollHeight<=innerHeight") == "true","search fits screen");
        await Js("query.dispatchEvent(new KeyboardEvent('keydown',{key:'F2',bubbles:true}))");
        await WaitFor("$('#aliasDialog').open && $('#aliasKey').value==='fw'");
        await CapturePanel("alias");
        await Js("$('#aliasRemove').click()");
        await WaitFor("!$('#aliasDialog').open");
        Expect(ProjectBook.Read(BookFile).shortcuts.Length == 0, "alias removal");
        invoked = null;
        await Js("query.value='ss 空庭 C++';query.dispatchEvent(new Event('input'));query.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
        await WaitFor("list.firstElementChild?.dataset.kind==='web'");
        await Task.Delay(100);
        Expect(invoked != null && invoked.kind == "web" && invoked.path == "空庭 C++", "Enter submits only the web query");
        await Js("send('aliasList')");
        await WaitFor("$('#aliasDialog').open && !$('#aliasSite').hidden");
        await Js("$('#aliasSite').click()");
        await WaitFor("!$('#aliasUrl').hidden");
        await Js("$('#aliasKey').value='gh';$('#aliasUrl').value='file:///{q}';$('#aliasSave').click()");
        await WaitFor("$('#aliasError').textContent.includes('https')");
        await Js("$('#aliasKey').value='ss';$('#aliasUrl').value='https://github.com/search?q={q}';$('#aliasSave').click()");
        await WaitFor("$('#aliasError').textContent.includes('默认浏览器')");
        await Js("$('#aliasKey').value='gh';$('#aliasSave').click()");
        await WaitFor("$('#aliasEntries button') && !$('#aliasSite').hidden");
        Expect(ProjectBook.Read(BookFile).shortcuts.Single().key == "gh" &&
            WebSearch.Launch(query("gh 空庭 C++ & #1").Single()).FileName == "https://github.com/search?q=%E7%A9%BA%E5%BA%AD%20C%2B%2B%20%26%20%231", "website alias and URL encoding");
        await Js("$('#presetTab').click()");
        Expect(await Js("return $('#preset-gh').value==='gh' && $('#preset-gh + button').getAttribute('aria-checked')==='true'") == "true", "existing website binding recognized");
        await Js("$('#myTab').click();$('#aliasEntries button').click()");
        await WaitFor("!$('#aliasUrl').hidden && $('#aliasKey').value==='gh'");
        await Js("$('#aliasRemove').click()");
        await WaitFor("!$('#aliasEntries button') && !$('#aliasSite').hidden");
        await Js("$('#presetTab').click()");
        await WaitFor("$('#presetList [data-key=gh] button') && !$('#presetPanel').hidden");
        Expect(await Js("return !$('#presetList [aria-checked=true]')") == "true", "website presets off by default");
        await Js("$('#presetList [data-key=gh] button').click()");
        await WaitFor("$('#presetList [data-key=gh] button').getAttribute('aria-checked')==='true'");
        Expect(WebSearch.Launch(query("gh 空庭").Single()).FileName == "https://github.com/search?q=%E7%A9%BA%E5%BA%AD", "one click preset search");
        await CapturePanel("website-presets");
        Expect(await Js("return $('#aliasDialog').scrollHeight <= $('#aliasDialog').clientHeight && $('#presetList').scrollWidth <= $('#presetList').clientWidth") == "true", "preset panel fits");
        await Js("const i=$('#preset-gh');i.value='ss';i.dispatchEvent(new Event('change'))");
        await WaitFor("$('#presetError').textContent.includes('默认浏览器') && $('#preset-gh').value==='gh'");
        await Js("const i=$('#preset-gh');i.value='mygh';i.dispatchEvent(new Event('change'))");
        await WaitFor("$('#presetError').textContent==='' && $('#preset-gh').value==='mygh' && !$('#preset-gh').matches(':focus')");
        await Task.Delay(120);
        Expect(query("mygh demo").Single().kind == "web" && !query("gh demo").Any(r => r.kind == "web"), "rename updates search immediately");
        await Js("$('#presetList [data-key=gh] button').click()");
        await WaitFor("$('#presetList [data-key=gh] button').getAttribute('aria-checked')==='false'");
        var savedSite = ProjectBook.Read(BookFile).shortcuts.Single();
        Expect(savedSite.disabled && savedSite.key == "mygh" && !query("mygh demo").Any(r => r.kind == "web"), "disabled alias remembered without triggering");
        await Js("$('#presetFilter').value='bilibili';$('#presetFilter').dispatchEvent(new Event('input'))");
        Expect(await Js("return document.querySelectorAll('.presetRow').length===1 && !!$('#preset-b')") == "true","pinyin preset filter");
        await Js("$('#aliasClose').click()");
        Expect(!query("gh demo").Any(r => r.kind == "web"), "website alias removal");
        await Js("show('scenes')");
        await WaitFor("!$('#sceneResume').hidden");
        await CapturePanel("scene");
        await Js("show('search');query.value='git';query.dispatchEvent(new Event('input'));query.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
        await WaitFor("list.firstElementChild?.dataset.exact==='true'");
        Expect(invoked != null && invoked.path == "review", "Enter before results");
        await Js("show('search');query.value='wifi';query.dispatchEvent(new Event('input'));query.value='git';query.dispatchEvent(new Event('input'))");
        await WaitFor("list.firstElementChild?.querySelector('.name').textContent==='Git 审阅'");
        await Task.Delay(170);
        Expect(results.Count > 0 && results[0].path=="review","stale results cancelled");
        await VerifyTools();
        HidePanel();
        await Task.Delay(14500);
        Expect(panel.Core.IsSuspended, "hidden panel suspended");
        panel.Show();
        mode = "search";
        Send(new {type="show",mode,theme="stage",editor="VS Code",codex=true,git=true});
        await WaitFor("mode==='search' && list.firstElementChild");
        Expect(!panel.Core.IsSuspended && await Js("return faults.length") == "0", "wake and script health");
        prefs.privacy = true;
        UpdateCatalog();
        Expect(search.Shortcuts.Length == 0 && search.Projects.Length == 0 && LastProjectTitle == null,"privacy");
        Console.WriteLine("Assertions: " + checks);
    }
}
