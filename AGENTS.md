# AGENTS.md — WallpaperChanger 代理须知

给 AI 编码代理的工作说明，**不是** README：只写"改代码前必须知道什么、规矩是什么、哪里会踩坑"。

- 本地工作笔记，**纳入 git 跟踪**（2026-12-22 用户要求）。**最后核实**：2026-12-22（native AOT 3.0.3）；过期内容比没有更糟，维护见 §8。
- 动手前读 §3；跨文件前读 §6。**代码是唯一事实来源**，文档/注释冲突以代码为准并回改本文。
- 唯一工程 `native\WallpaperChanger`（旧根目录 2.x 工程已删；查旧实现用 git tag `v2.1.2`）。设计规范 `DESIGN.md`，产品 `PRODUCT.md`，架构 `native\ARCHITECTURE.md`，内存报告 `docs\aot-OOP-REPORT.md`、`docs\measure-REPORT.md`。

## 1. 项目是什么

Windows 托盘壁纸轮换器：C# / .NET 8 **NativeAOT**，win-x64 单文件自包含（约 7.7 MB，目标机无需 .NET 运行时），稳态工作集目标 ≤50 MB（**禁止人为 trim**）。不用 WinForms/WPF：`Shim\` 手写 Win32 / GDI+ / WIC / COM vtable 兼容层；UI 全部自绘，中 / 英 / 日三语，明暗双主题。常驻托盘（关窗只隐藏）、单实例；支持 jpg/jpeg/jfif/jpe/png/bmp/webp/gif/tif/tiff。三页：概览 / 来源 / 常规；设置即时生效并自动保存（页脚保存按钮只在写盘失败时作重试）；诊断开关是唯一测试手段，无测试工程。

## 2. 代码地图（`native\WallpaperChanger`）

| 文件 | 约行数 | 职责 |
|---|---:|---|
| `UiKit.cs` | 5200 | 自绘控件库：`Gfx` / `IconPainter` / `CardPanel` / `FlatButton` / `SegmentedControl` / `KitDropdown` / `ToggleSwitch` / `NavRail` / `StatusBar` / `TitleBar` / `PageStack` / `KitLabel` / `HistoryList` / `PreviewBox` / `SourceList` 等 |
| `MainForm.cs` | 4000 | 主窗口：外壳、三页、事件、轮换调度与顺序、DPI、无边框消息、更新卡片 |
| `Program.cs` | 3300 | 入口、CLI、单实例、托盘唤起、子进程入口、headless 断言测试 |
| `ManualPickerForm.cs` | 1140 | 选择器窗口（模态）：扫描、过滤、批量勾选、排序 |
| `Loc.cs` | 1050 | 三语文案（`BuildZh`/`BuildEn`/`BuildJa` 键一致） |
| `Theme.cs` | 990 | 明暗调色板、字体缓存、窗口尺寸常量、`IThemed`、主题应用 |
| `PickerCanvas.cs` | 930 | 选择器网格绘制与命中（列数按宽度自适应 `ColumnsFor`） |
| `Updater.cs` | 730 | 更新后端：清单解析、镜像切换、大小+SHA256 校验、静默安装 |
| `WallpaperEngine.cs` | 620 | 壁纸 API（SPI / IDesktopWallpaper）与回退 |
| `Config.cs` | 610 | ini 读写 + 设置字段 + `AppPaths` |
| `Helpers.cs` | 440 | 自启、`Log`、`SelfHost` |
| `ThumbCache.cs` | 430 | 缩略图缓存、`/thumb` 子进程入口 |
| `UpdatePromptForm.cs` | 410 | 自绘更新弹窗（立即更新 / 跳过此版本 / 稍后） |
| `Motion.cs` | 220 | 动效辅助 |
| `HotkeyManager.cs` | 210 | 全局热键注册与识别 |
| `ImageScanner.cs` | 170 | 图片扫描（白名单 + 魔数校验） |
| `Shim\*.cs` | — | `Control`/`Form`/`Application`/`NativeControls`/`Menus`/`Dialogs`/`Drawing`/`GdiPlus`/`Wic`/`Win32`/`TextRenderer`/`Misc`，模拟 WinForms/Drawing |

`UiKit.cs` / `MainForm.cs` / `Program.cs` 是巨型单文件：**用 grep 定位，不要整体重排、重格式化或"顺手整理"**——会产出无法审阅的 diff，也会和并发会话冲突。

## 3. 铁律

1. **禁止新增原生 WinForms 控件**；UI 一律 `UiKit` 自绘（native 的 `Shim` 原生兼容类型不要扩大使用）。刻意保留的原生控件只有托盘 `ContextMenuStrip`（配 `Theme.ApplyMenuStrip`）与文件选择对话框。
2. **DPI 单一口径**：设计像素经 `Gfx.S(control, v)`（= `v * DeviceDpi / 96`），字体走 `Theme.UiFont(...)`；自绘代码**不许 `new Font`**（600 权重需 `Segoe UI Variable Text Semibold`，缺字体回退）。主窗 `AutoScaleMode.None` 刻意，别改回 `Dpi`；`ManualPickerForm` 用 `AutoScaleMode.Dpi` + `AutoScaleDimensions = 96,96`（必须最后赋）。跨屏走 `SyncToCurrentDpi()`；末尾 `BeginInvoke(PageStack.RefreshLayout)` 别改同步；只重排可见页（隐藏页会被 `CardPanel` 压回设计高度），切页由 `ShowPage` 再排。
3. **自绘控件**：`SetStyle(UserPaint|AllPaintingInWmPaint|OptimizedDoubleBuffer|ResizeRedraw, true)`；`class X : Control, IThemed`；`ApplyTheme()` 只 `Invalidate()`；无统一基类，`OnPaint` 先 `g.Clear(Parent?.BackColor ?? Theme.X)` + `Gfx.*`，空 `OnPaintBackground`；文字用 `Gfx.Text`/TextRenderer，**不用 `Graphics.DrawString`**；状态齐全 hover/press/disabled（`DisabledText/Border`）/焦点（仅 `InputMode.Keyboard` 画 `Gfx.FocusRing`）/键盘（Space、Enter、方向键）；可点控件 `Cursor=Hand`、`TabStop=true`。
4. **主题**：颜色只从 `Theme` 取。自绘控件实现 `IThemed.ApplyTheme()`，系统控件设 `Tag=Theme.RoleXxx`；新增颜色同步改三处：声明区、`Set()` Dark 分支、Light 分支（`Theme` 无事件，`ApplyTo(root)` 递归刷）。
5. **文案**：进 `Loc` 且三份字典键一致（`BuildZh`/`BuildEn`/`BuildJa`）；`T()` 回退链 当前 → En → 原键。新文案挂 `MainForm.ApplyTexts()`；页头/卡片标题只在 `NewPage()`/`CardText()` 登记（`pageTextKeys`/`cardTextRefs`），别手写 `card.Title = Loc.T(...)`。`StyleNames()`/`IntervalNames()` 索引绑定枚举/分钟值顺序不可改；`LanguageDisplayNames` 唯一不译。改完跑 `/langtest`。
6. **ini 只增不改**：键名/枚举值不改名不重排，解析容错回退。`sort=` 0..5；`rotate_order=` 0..2（越界归 0）；`interval_minutes=` 上限 `Config.MaxIntervalMinutes = int.MaxValue/60000`（35791；`*60000` 进 int，别改回 525600）；`window_size=` 400x300..10000x10000。`manual_enabled` 废弃忽略。`random=` 只写不读，仅 `rotate_order=` 缺失时映射（1→随机，0→最新修改）；`Config.RandomOrder` 派生只读。`last_applied=` 运行态仅作重启续走。`check_updates=` 默认开（仅 `1`/`true` 开）。`skip_version=`（3.0.3+）只跳过完全同版本，空/非法回空且不写空键。`autostart_minimized=`（3.0.2+，默认开，仅 `0`/`false` 关）管开机自启的 `/tray`；`auto_start=0` 时置灰但键照存。`rotation_paused=`（3.0.2+，默认 0，仅 `1`/`true` 暂停）暂停期间重启不启计时器、不做启动首换，手动切换仍可用。
7. **保存**：主窗改设置走 `ApplyLive(restartTimer)`（`ApplyFromUi()`→`Config.Save()`；失败标 dirty 显示页脚重试；成功按需 `RestartTimer()`；间隔/来源传 `true`）。`SaveFromFooter()` = 失败重试 + 托盘退出路径，不是常规保存。语言/主题/热键/`TogglePause`/`last_applied=`/`skip_version=` 立即 `Config.Save()`。构造期 `loadingUi=true` 抑制回调，末尾只 `SaveFromUi()` 一次；改顺序易把 `hotkey=` 覆盖成 -1。
8. **线程**：耗时 `Task.Run`（扫描/缩略图/应用壁纸），回 UI 走 `SafeUi`（吞异常）。不绕过 `SafeUi` 碰控件；`busy`/`workList`/`lastApplied` 共享可变无锁。**壁纸写入绝不回 UI 线程**：`StartFreshPickTask` 调 `ApplyOnBackground`（后台 `Apply`，落地后 `SafeUi(FinishApply)`），别 `SafeUi(Apply…)`；一次 Apply 2-5 秒，放 UI 线程会卡死并闪退。
9. **应用顺序**：先 `SystemParametersInfoW(SPI_SETDESKWALLPAPER, ..., SPIF_UPDATEINIFILE|SPIF_SENDCHANGE)`，只有 Span 或失败才用 `IDesktopWallpaper`。`TrySetPosition` 失败只记录跳过，**绝不重放整张图**。高频路径别重复 `Apply`。
10. **手工布局非 Dock**：`LayoutChrome()` 按 `GetClientRect` 摆四块；卡片坐标是 `CardPanel.Body` 设计坐标，内容宽 **684px**；固定宽用 `AddRightChild`；`AddHeaderControl` 可重复（从右往左），放了就设 `HeaderReservedWidth`。别给现有控件加 AutoScroll/Dock/缩放；`PageStack` 只纵向滚动；`PreviewBox`/`HistoryList`/`SourceList`/卡片高度自算。
11. **零依赖/不越界**：不引第三方 NuGet；不加 XAML；`Nullable`/`ImplicitUsings` 关闭，显式 using/类型，沿用匿名方法、老式 out 声明；不顺手升级 TFM/C#/依赖；不重写自绘控件换框架；不给主窗恢复缩放/最大化；不写死绝对路径。
12. **更新安全**：唯一可信源固定 `https://github.com/tiny-andr/WallpaperChanger/releases/latest/download/latest.json`（不走 REST API）。`version`/`notes`/`assets["windows-x64"]`（`name`/`url`/精确 `size`/`sha256`）为唯一来源；**缺 SHA-256 或有效大小直接抛错拒绝下载**。先写 `.part`，大小精确等于 `size` 且 SHA-256 匹配才 `File.Move`；失败删掉换镜像。镜像只搬安装包，清单直连 GitHub。首字节 6 秒超时；`TaskCanceledException` 也是 `OperationCanceledException`，只有 `ct.IsCancellationRequested` 才是用户取消。安装只由用户点立即更新/卡片按钮触发；`check_updates=` 只管启动是否检查，无后台静默安装。
13. **git 门禁**：未经用户本轮明确同意，不 `git add/commit/push/tag`、不发 Release；没被要求就改完停下，改动留工作区并问一句。`AGENTS.md` 已纳入跟踪，改完可随正常改动提交；不提交 `design/`、`installer/*.exe`、`installer/latest.json`、`bin/`、`obj/`、`dist_standalone/`、`*.log`、`WallpaperChanger.ini`、`tmp/`、`.tmp-*`（别"修正" `.gitignore`）。

## 4. 关键机制

**启动 / 单实例 / CLI**（`Program.cs`）

- 顺序：视觉样式 + `SetHighDpiMode(PerMonitorV2)` → `Config.Load()` + `Loc.Init()` → CLI 分派 → 单实例互斥体 `Local\WallpaperChanger_SingleInstance`（`WaitOne(0)`，`AbandonedMutexException` 当成功）→ `MainForm` + `Application.Run`。
- 子进程入口必须在 `Config.Load()` **之前**分派：`/thumb <w> <h> <path>`、`/lnkcheck`、`/lnkset`。
- `/tray` `/minimized` 启动即隐藏；`/apply [file|folder]` 退出码契约 0 成功 / 1 失败 / 2 参数错 / 3 无图；`/current`；其余为诊断开关。
- 第二实例经命名事件 `Local\WallpaperChanger_ShowWindow`（后台 `WaitOne` → `BeginInvoke(ShowFromTray)`），事件不存在回退 `Process`+`ShowWindow`；`Local\` 每登录会话。
- 全局异常兜底在 `Program.Main` 开头、任何窗口前注册：`SetUnhandledExceptionMode(CatchException)` + `ThreadException` + `AppDomain.UnhandledException`，只 `Log.Write("unhandled …")` 后继续。
- 已知：`ListenForShowRequests` 读 `form.Handle` 提前建句柄；`Config.Load()` 实际执行两次。

**轮换顺序 / 暂停**（`MainForm.PickNext`）

- `Config.RotateOrder`：0 随机 / 1 最新修改优先 / 2 最旧修改优先（下拉 index 同编码）。池子 = 启用源扫描 ∩ `ManualPicked`。随机用 `workList/workIndex`，池子变才重洗；按时间每次按 `LastWriteTimeUtc` 重排（mtime 相同用 `NaturalCompare`），`NextInOrder` 从当前显示的下一张续走，不在池子则回第一张。**顺序模式别用 `workIndex`**；`SortByModTime`/`NextInOrder`/`InitialLastApplied` 供 `/ordertest`。
- **重启续走**：构造 `lastApplied = InitialLastApplied()`（← `Config.LastApplied` ← `last_applied=`）；写入点 `FinishApply` 与历史跳转成功分支 `RememberApplied()`，立即 `Config.Save()`；文件不在池子回第一张。
- **暂停跨重启**：唯一持久来源 `Config.RotationPaused`（`rotation_paused=`），`rotateTimer.Enabled` 只是运行态。`RestartTimer` 仅在 `!RotationPaused && IntervalMinutes>0 && HasValidFolders()` 启动；`TogglePause` 立即 `Config.Save()`。构造尾部「当前壁纸不在源就换」与 `SaveFromFooter`「首次有源就切」要加 `!RotationPaused` 守卫，`AutoRotate` 也检查。托盘 `miPause` 与 rail 状态由计时器派生，`SyncPauseMenuText()` 在 `RestartTimer`/`TogglePause`/语言切换后同步；`rotateTimer==null`（构造期）当运行中。暂停时无源点恢复显示 `status.novalidfolder`。概览 rail 页脚轮换卡整卡可点（绿 Rotating / 红 Paused）。回归 `/pausetest`。

**壁纸引擎**（`WallpaperEngine.cs`）

- `DesktopMatches` 只看 `%AppData%\Microsoft\Windows\Themes\TranscodedWallpaper` mtime 是否 8 秒内；缺失/异常宽松判成功。
- 多显示器逐台 `SetWallpaper` + `TrySetPosition`；`count==0` 或 Span 用空 monitorID 代表虚拟桌面。样式 `WallpaperStyle{Fill,Fit,Stretch,Tile,Center,Span}` → DWP + 注册表 `WallpaperStyle/TileWallpaper`（字符串）。最脆弱：Span/`count==0` read-back 不一致会静默重放且返回 true。
- COM 对象每次新建、不 `Marshal.ReleaseComObject`；`MeasureTrace` 静态可变（并发 `Apply` 互踩）。

**扫描 / 缩略图**

- `ImageScanner`：扩展名白名单 + Hidden/System 跳过 + 逐文件魔数校验；`Scan` 无缓存每次全量读盘；`StartSourceCounts` 用 `countGeneration` 丢过期结果，其余无取消。
- `ThumbCache`：键 `SHA256(path|len|mtimeUtc.Ticks|WxH)` 前 16 字节 + `.png`，**无版本号**（改算法需换目录或并入版本，否则旧图永久命中）。prune 最多每 7 天一次，总量 >400 MB 按 mtime 删到 75%，无访问 LRU。
- 防解压炸弹：`SourceSizeAllowed` 限 50 MP（`MaxSourcePixels`），先用 WIC 只读文件头（`TryGetSourceSize`），超限走 WIC 降采样；**别挪到 `Image.FromStream` 之后**。目录硬编码 `%LocalAppData%\WallpaperChanger\thumbs`，不跟便携模式。
- 缩略图尺寸：概览预览 374x210、历史条 264x148、picker 格尺寸。

**热键**（`HotkeyManager.cs`）

- `Set(next, prev)` 先 `Unregister()` 再注册；每个数字同时注册主键盘 `Ctrl+数字` 与小键盘 `Ctrl+NumPad`，任一成功即成功；id 布局 `[next|prev][main|pad]`。
- 注册时机：构造尾部 `ApplyHotkey()` + **每次 `OnHandleCreated`**（DPI 变化重建句柄）。失败 `SetStatus(problem)` 显示页脚 8 秒自清。
- 历史：`history`（≤300）与 `forward` 重做栈；`PrevWallpaper` 取 `history[Count-2]` 并把离开那张压 `forward`，`NextWallpaper` 命中 `forward` 就 redo；**自动轮换一定 `forward.Clear()`**。

**自动更新**（`Updater.cs` + 常规页「软件更新」卡片）

- 流程：固定 `latest.json` → 读 `version`/`notes`/`assets["windows-x64"]` → 比版本 → 新版本且未跳过则弹 `UpdatePromptForm`（立即更新/跳过此版本/稍后）→ 点立即更新才下载校验 → Inno 静默安装。缺版本/字段算错；缺 SHA-256/大小/URL 拒绝下载（清单字段兼容见 `Updater.ParseManifestJson`）。
- 镜像顺序：直连 → `ghfast.top` → `gh-proxy.com` → `ghproxy.net` → `ghproxy.site`；每个先 `Range: bytes=0-0` 6 秒探测，整包读超时 30 秒。存 `AppPaths.DataDir\updates\`：`.part` 双校验通过才改名，已有文件大小+SHA-256 对上才复用，清旧 Setup exe。安装命令 `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS`，应用退出后由 `.iss` `[Run]` 拉起（UAC 取消 1223 可重试）。**只有安装版**自动安装；便携版只给「打开下载页」；安装版缺 SHA-256/大小只提示打开下载页。
- 启动检查 `StartUpdateAutoCheck()` 延迟 4 秒，`Program.DiagnosticRun` 下不跑；失败只写日志/卡片。新版本且 `!= SkipVersion` 弹窗（托盘里也弹）；跳过版本静默，手动检查仍显示卡片不弹窗。弹窗按钮：立即更新 → 关窗、`ShowWindow()`、切常规页滚到底再 `StartDownload()`；跳过此版本 → 立即写 `skip_version=`；稍后 → 卡片保持 Available。状态机在 `MainForm.UpdateState` + `RenderUpdateCard()`；**`ApplyTexts()` 必须调 `RenderUpdateCard()`**（改状态文案后用 `/updatewindow` 三语各看一次）。

**路径 / 日志 / 自启**

- `AppPaths.DataDir`：**Program Files / Program Files (x86) / Windows 底下一律不用 exe 目录**（`InProtectedRoot`，提权也拒绝）；否则探测 exe 目录可写（`.wc_write_test`）→ 便携模式，再否则 `%LocalAppData%\WallpaperChanger`。ini 与日志都在此；`.iss` `[Run]` 带 `runasoriginaluser` 是第二道保险。
- `Log.Write` 追加写、`lock` 串行，异常全吞。
- 自启 = 启动文件夹 `WallpaperChanger.lnk`。判定走 `AutoStartHelper.AutoStartPointsHere()`（只认指向当前 exe、参数 `/tray` 或空），**别改回 `AutoStartExists()`**（只看存在会改指真实 Startup lnk）。`SetAutoStart(enable, minimizeToTray)` 经短命 helper `/lnkset <lnk> <exe> minimize|show` 写，参数没变不碰 lnk；测试用 `AutoStartHelper.lnkPathOverride` 重定向。General 首卡 `swAutoStart` 主开关 + `swStartTray` 依赖项，`SyncStartTrayEnabled()` 置灰保留勾选值。看启用态：`/dpiwindow <dpi> <png> 2 light - zh on`（`on`/`on-off` 仅预览，不跑 handler 不写盘）。

**NativeAOT / Shim 要点**

- **COM 一律手写 vtable**（`CoCreateInstance` + 函数指针；AOT 不支持 `Marshal.GetObjectForIUnknown` / `Activator.CreateInstance(Type.GetTypeFromCLSID(...))`）：DesktopWallpaper 用 `CLSCTX_LOCAL_SERVER=4`；`Shim\Dialogs.cs` `FolderBrowserDialog` 走 `CLSID_FileOpenDialog`/`IFileOpenDialog` `CLSCTX_INPROC_SERVER=1`（槽位见源码）；`AutoStartHelper` 用 `CLSID_ShellLink` + `IShellLinkW` + `IPersistFile`。别退回 RCW / `GetTypeFromProgID` / `InvokeMember`。
- **重型工作隔离子进程**：`Helpers.SelfHost.Create` 启动自身（JIT 下自动带 dll 参数）；`/lnkcheck`、`/lnkset` 与 `ThumbCache` 的 `/thumb <w> <h> <path>` 走短命子进程，把 WIC/JPEG 重缓冲和 WebP codec 栈留在子进程，主进程只读缓存 PNG。详见 `docs\aot-OOP-REPORT.md`。
- **升级退出（Restart Manager）**：`Shim\Control.cs` `WndProc` 处理 `WM_QUERYENDSESSION`（返回 1）和 `WM_ENDSESSION`（wParam 非 0 → `Application.Exit()`）；`.iss` 保留 `CloseApplications=force` / `RestartApplications=no` 兜底旧构建。
- **DllImport 坑**：`SetViewportOrgEx`、`IntersectClipRect` 在 **gdi32.dll**（不是 user32）；`Control.Dock=Fill` 依赖 `OnLayout` 重摆；`Form.OnHandleCreated` 必须调基类（否则 `MainForm.ApplyHotkey()` 拿不到句柄）。

## 5. 构建 / 发布 / 版本

- **环境**：SDK 8.0.428 在 PATH（便携 `C:\Users\Administrator\.dotnet8\dotnet.exe` 也有）；NuGet 还原走代理 `HTTP_PROXY=HTTPS_PROXY=http://127.0.0.1:7897`；publish 报 `vswhere.exe` 找不到就把 `C:\Program Files (x86)\Microsoft Visual Studio\Installer` 前置进 `PATH`。
- **Debug**：`dotnet build native\WallpaperChanger\WallpaperChanger.csproj -c Debug -p:PublishAot=false`（默认 `PublishAot=true`，必须显式关）。
- **发布**：`dotnet publish native\WallpaperChanger\WallpaperChanger.csproj -c Release -r win-x64 -o dist_standalone` → `& "C:\Users\Administrator\InnoSetup6\ISCC.exe" installer\WallpaperChanger.iss`。发版把 Setup 复制为 `WallpaperChanger-Setup-<version>.exe` 并生成 `installer\latest.json` 一起上传（3.0.3：exe 7,742,976 / 安装包 4,755,888 字节）。
- **版本号三处**：`native/WallpaperChanger/WallpaperChanger.csproj`（Version/FileVersion/AssemblyVersion）、`installer/WallpaperChanger.iss` 的 `MyAppVersion`、两份 README 版本行；界面读 `Application.ProductVersion`。`IncludeSourceRevisionInInformationalVersion=false` 不可删（否则带 `+gitsha`）。发版提交 `Release X.Y.Z`，tag 由 GitHub Release 创建（不自己 POST refs）；Release 必须同时上传 Setup exe + `latest.json`（固定地址只跟随 latest 正式版）。schema：`version`、`notes`、可选 `page_url`、`assets["windows-x64"]={name,url,size,sha256}`；`size` 精确字节，`sha256` 64 位小写 hex。
- **`.iss` 要点**：`AppId={{...}}` 双花括号是 Inno 转义，别改；唯一输入 `..\dist_standalone\WallpaperChanger.exe`；`SetupIconFile=..\icon.ico`（根 `icon.ico` 不可删）；无 `[UninstallDelete]`（卸载保留 `%LocalAppData%` 配置）。`[Run]` **不能加 `skipifsilent`**（静默更新装完靠它重启），要带 `runasoriginaluser`；`CloseApplications=force` / `RestartApplications=no`。
- **图标 / README**：`make_icon.py`（Pillow，7 尺寸 ico，写根 `icon.ico`）只在改图标时跑，之后重新 publish + 打安装包。中英 README 结构一致同步改；`docs/screenshot-overview.png` 共用，界面大改后重拍。`NuGet.config` 只留 `api.nuget.org`。
- **诊断开关**（无测试工程；退出码 0 全过）：无窗口 `/cfgtest` `/updatetest` `/langtest` `/ordertest` `/pickertest` `/startuptest` `/pausetest` `/foldertest` `/layout` `/probe`。弹真窗/截图：`/dpiwindow <dpi> <png> [page] [light|dark] [seed] [lang]`（不传 page 只拍概览；page 0/1/2 走 `ShowPage`）、`/pickerwindow <dpi> <png>`、`/updatewindow <png> [state] [lang] [dpi] [dark]`、`/ddtest`。`/flowtest <folder> [n]` 量化耗时并真的换壁纸；`/updatecheck`、`/updatedownload [dir] [--mirror] [--keep]` 真联网；`/current`。新增诊断别自己调 `SetAutoStart`；⚠️ 构造 `MainForm` 的诊断会读 exe 同目录 ini，用隔离副本并核对启动项/壁纸/ini 未变。JIT 与 AOT 的 `/dpiwindow`/`/pickerwindow` 截图曾逐字节一致。
- ⚠️ **真实窗口/托盘/对话框验证前必须先征得用户同意**，不可静默弹窗抢占焦点。暗色托盘菜单弹层 `DrawToBitmap` 抓不到，只能目视。`/dpiwindow` `/updatewindow` 等不覆盖 `UpdatePromptForm` 弹窗。内存测量场景见 `docs\measure-REPORT.md`（稳态 WS ≤50.0 MB，禁止人为 trim）。

## 6. 多会话协作（同一工作区可能有别的会话在改代码）

DSH 会话间无通知/文件锁，唯一共享面是磁盘，冲突后写覆盖先写。开工前 `git status --porcelain=v1`、`git log --oneline -5`、`git fetch --tags`；有未提交改动是别人的在途工作，别抢先问。落后远端就 `git merge --ff-only origin/main`（工作树干净时）。运行中 exe 版本看 `VersionInfo.ProductVersion` 不是 csproj。兄弟会话情报在 `%USERPROFILE%\.dsh\sessions\--<编码路径>--\<session-id>\session.v4.jsonl.zstd`（追加式 zstd 帧，Node 24.x 需逐帧 `zstdDecompressSync`；末条可能不完整），登记表 `%USERPROFILE%\.dsh\storages\workspace.json`；只是情报，不是权威。

## 7. 已知债务 / 别照抄的地方

- `PickerCanvas.cs` 未实现 `IThemed`、零 `Gfx.S`（字体硬编码 9F、勾选框 18px），切主题不重绘；别照抄。网格列数按窗口宽度自适应（`Relayout`/`ColumnsFor`）；`ScrollableControl` 滚动条是真实子控件占客户区，可用宽要减 `VerticalScrollBarWidth`；瓦片固定 `258×sf`，缩放不重解缩略图。
- `ManualPickerForm.sf` 只在 `OnLoad` 取一次 `DeviceDpi/96`、无 `OnDpiChanged` 重算，拖到 150% 屏仍按旧比例画；`Theme.ApplyTo(this)` 仅构造时（模态窗口同因可接受）。
- `sort=` 只决定 picker 网格显示，与轮换顺序无关（只看 `rotate_order=`）。`ManualPicked` 的 ini 行序 = 保存时网格顺序，不记勾选先后。
- 幽灵勾选：`Save()` 刻意保留本次扫描看不到的勾选；若占满 `ManualPicked` 则池子空、页脚报 `status.manual.emptypool`。「彻底关闭手动选择壁纸」走 `ClearAndSave()` 直接清空 + `Config.Save()`，**不能走 `Save()`**；`/pickertest` 有断言；平时不自动清理。
- 便携版无自动安装（`Updater.IsInstalledCopy()` 看 HKLM `InstallLocation` + Program Files 兜底），只给「打开下载页」。`AppPaths.DataDirOverride` 仅测试用 internal 钩子。DPI 迁移改 `Size` 不写 `Config.WindowWidth/Height`（仅退出 `CaptureWindowSize` 写），保持。

## 8. 维护约定

**谁维护**：改代码的人；谁让文档失真就在同一次改动改回来。宿主插件只读，本文靠手工维护。文档与代码冲突以代码为准并当期清掉过期条目。

**必须维护**：发版（§1/§5）；增改 ini 键/枚举/CLI/退出码/配置位置（§3.6、§4）；新跨文件约定（§3）；环境变化（SDK/代理/Inno）；每轮收尾合并同类项。**不要写**：一次性调试细节、短期状态、纯复述代码。**预算**：注入上限 65,536 字节，超限先丢宽泛文件再截断具体文件——本文目标 **≤24 KB**，只压缩不追加。注入：首次请求基线，之后每次成功文件操作刷新；不监视外部编辑；resume 对账。
