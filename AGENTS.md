# 空庭 1.3 开发交接

这里是源码根目录。先按任务阅读 `使用说明.md` 的对应章节。中文文件用 UTF-8 读取，保留脚本原有编码。以用户在本机的新需求为准。

## 产品习惯

- 空闲时桌面保持简洁。常用操作优先放在底边呼出的工具栏、控制中心或 Alt + 空格搜索里。系统操作尽量在空庭内完成。
- 当前保留 4 命运石之门、5 舞台少女、6 宝可梦。默认启动按顺序轮换，支持沿用和随机。保留各屏幕的主题、布局和 Wallpaper Engine 自动跟随行为。
- 开发场景偏好 VS Code。Git 审阅用于只读查看，远端记录取到独立缓存。默认不做桌面宠物。
- 保持剪贴板跨日清理未收藏记录、隐私模式、正常退出还原任务栏和异常退出守护恢复这些行为。

## 从哪里改

| 功能 | 入口 |
|---|---|
| 启动、热键、窗口和消息 | `window/Kutei.cs` 的 Main 和 Start、`window/Surface.cs` 的 LoadPage。Kutei.*.cs 按功能拆分同一个 partial 类 |
| 桌面和主题 | `index.html`、`desktop.js`、`desktop.css`、`themes.css`、`ambient.*`、`wallpapers/` |
| 多屏与动态壁纸 | `window/Kutei.Displays.cs`、`window/WallpaperEngine.cs` |
| 搜索、备忘录和剪贴板 | `quick.*`、`notes.js`、`window/Search*.cs`、`window/ClipStore.cs` |
| 底栏、设备和控制中心 | `dock.*`、`controls.js`、`window/Kutei.Dock.cs`、`window/Kutei.Controls.cs`、`window/SystemStatus*.cs` |
| Codex 状态和权限提醒 | `activity.js`、`window/CodexActivity.cs`、`window/Kutei.Work.cs`、`window/PermissionSignal.cs` |
| 独立 Git 审阅 | `review/ReviewWindow.cs`、`review/review.js`、`review/GitReader.cs`、`review/RemoteCache.cs`、`review/diff.js` |
| 退出恢复和安装 | `window/Taskbar.cs`、`window/guard/`、`window/setup/` |

界面是本地 HTML、CSS、JavaScript。WebView2 与 C# WinForms 主程序用 JSON 消息通信。修改交互时跟踪发送方、C# 处理函数和界面回传。原生功能需要运行 Windows 版验证。

## 构建和测试

在本目录用 PowerShell 7 执行。沿用现有脚本和系统 .NET Framework 的 `csc.exe`，不需要另建解决方案、安装 Node 或运行 npm。首次构建从 NuGet 下载 WebView2 和 ZXing.Net，并获取 Apache 许可证。构建缓存位于 `%LOCALAPPDATA%\Kutei\Build`。

```powershell
& .\window\tests\check.ps1
& .\window\setup.ps1 -Verify
```

第一条用独立测试目录检查真实界面和工作台逻辑。第二条在临时目录验证安装、更新和卸载，生成当前目录的 `空庭安装.exe`。构建时可保持桌面运行。需要便携版时用 `& .\window\build.ps1 -Output .\空庭`，先确认目标程序未被占用。

修改源文件后重新生成产物。根目录和 review 下的 HTML、JS、CSS 会进入安装包，新增壁纸需同步更新 `window/build.ps1` 的资源清单。原版安装器放在源码目录的上一级。机内运行数据和其他项目不随包分发。

向用户说明已验证的行为和仍需实机检查的部分。只需要制作安装包时，保留当前桌面运行状态。用户要求更新时，先正常退出空庭并关闭 Git 审阅。
