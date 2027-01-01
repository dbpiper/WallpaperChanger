# AGENTS.md — WallpaperChanger 代理须知

给 AI 代理的须知（非 README）：只写改码前必须知道的事；代码为准，文档失真随改。

- 本地工作笔记，纳入 git。**最后核实**：2027-01-01（native AOT 3.0.6）；维护见 §8。
- 唯一工程 `native\WallpaperChanger`（旧根 2.x 已删，查旧实现用 tag `v2.1.2`）。规范：`DESIGN.md`、`PRODUCT.md`、`native\ARCHITECTURE.md`；内存报告 `docs\aot-OOP-REPORT.md`、`docs\measure-REPORT.md`。

## 1. 项目是什么

Windows 托盘壁纸轮换器：C# / .NET 8 **NativeAOT**，win-x64 单文件自包含（~7.7 MB），稳态工作集目标 ≤50 MB（**禁止人为 trim**）。不用 WinForms/WPF：`Shim\` 手写 Win32/GDI+/WIC/COM vtable；UI 全自绘，中/英/日三语，明暗双主题；托盘常驻（关窗只隐藏）、单实例；支持 jpg/jpeg/jfif/jpe/png/bmp/webp/gif/tif/tiff。四页：概览/来源/常规/显示器配置（单屏禁用），支持每屏独立壁纸与同时/依次更新；设置即时生效自动保存。测试见 §5。

## 2. 代码地图（`native\WallpaperChanger`）

| 文件 | 职责 |
|---|---|
| `UiKit.cs` | 自绘控件库：`Gfx`/`IconPainter`/`CardPanel`/`FlatButton`/`SegmentedControl`/`KitDropdown`/`ToggleSwitch`/`NavRail`/`StatusBar`/`TitleBar`/`PageStack`/`KitLabel`/`HistoryList`/`PreviewBox`/`SourceList`/`HoverTip`/`ResetButton`/`ResetMenuForm` |
| `MainForm.cs` / `MainForm.Reset.cs` | 主窗口、轮换/顺序、DPI、无边框消息、更新卡片；设置注册表、单项/全部重置与撤销、`ResetConfirmForm` |
| `Displays.cs` / `MainForm.Displays.cs` | 拓扑/身份、策略、每屏轨道；显示器页与拓扑刷新 |
| `WallpaperEngine.cs` | 壁纸 API（共用/单屏）与证据判定 |
| `Program.cs` | 入口、CLI、单实例、托盘、子进程、headless 诊断 |
| `ManualPickerForm.cs` / `PickerCanvas.cs` | 选择器窗口与网格绘制/命中 |
| `Loc.cs` / `Theme.cs` | 三语文案；调色板、字体缓存、尺寸常量、`IThemed` |
| `Updater.cs` / `UpdatePromptForm.cs` | 更新检查、下载校验、静默安装与弹窗 |
| `Config.cs` / `Helpers.cs` | ini 读写 + 设置字段 + `AppPaths`；自启、`Log`、`SelfHost` |
| `ThumbCache.cs` / `ImageScanner.cs` / `HotkeyManager.cs` / `Motion.cs` | 缩略图缓存与 `/thumb`；扫描；热键；动效 |
| `Shim\*.cs` | 手写 WinForms/Drawing 兼容层（`Control`/`Form`/`Application`/`NativeControls`/`Menus`/`Dialogs`/`Drawing`/`GdiPlus`/`Wic`/`Win32`/`TextRenderer`/`Misc`） |
| `TestMode\*.cs` | `--test-mode` 进程内测试宿主，协议见 `docs/test-mode.md` |
| `..\..\tests\*.py` | Python 黑盒回归；`tools\check_repo.py` 静态门禁 |

`UiKit.cs` / `MainForm.cs` / `Program.cs` 是巨型单文件：**用 grep 定位，别整体重排、重格式化或"顺手整理"**。

## 3. 铁律

1. **禁止新增原生 WinForms 控件**；UI 一律 `UiKit` 自绘（不扩大 `Shim` 原生类型）。原生仅保留托盘 `ContextMenuStrip`（配 `Theme.ApplyMenuStrip`）与文件选择对话框。
2. **DPI 单一口径**：设计像素经 `Gfx.S(control,v)`，字体走 `Theme.UiFont(...)`；自绘不许 `new Font`（600 权重用 `Segoe UI Variable Text Semibold`，缺则回退）。跨屏 `SyncToCurrentDpi()`，`WM_DPICHANGED` 先 `SetDescendantDpi` 再 `OnDpiChanged`；末尾 `BeginInvoke(PageStack.RefreshLayout)` 别改同步；只重排可见页（隐藏页会被 `CardPanel` 压回设计高度），切页 `ShowPage` 再排；`/tray` 首显由 `OnVisibleChanged`/`ShowWindow` 补 `LayoutChrome()` + 当前页 `RefreshLayout()`。
3. **自绘控件**：`SetStyle(UserPaint|AllPaintingInWmPaint|OptimizedDoubleBuffer|ResizeRedraw,true)`；`class X:Control,IThemed`；`ApplyTheme()` 只 `Invalidate()`；`OnPaint` 先 `g.Clear(Parent?.BackColor??Theme.X)`+`Gfx.*`，空 `OnPaintBackground`；文字用 `Gfx.Text`/TextRenderer；状态齐全 hover/press/disabled（`DisabledText/Border`）/焦点（仅 `InputMode.Keyboard` 画 `Gfx.FocusRing`）/键盘（Space、Enter、方向键）；可点控件 `Cursor=Hand`、`TabStop=true`。
4. **主题**：颜色只从 `Theme` 取。自绘控件实现 `IThemed.ApplyTheme()`，系统控件设 `Tag=Theme.RoleXxx`；新增颜色同步改声明区、`Set()` Dark 分支、Light 分支（`ApplyTo(root)` 递归刷）。
5. **文案**：进 `Loc`，新文案挂 `MainForm.ApplyTexts()`；页头/卡片标题只在 `NewPage()`/`CardText()` 登记（`pageTextKeys`/`cardTextRefs`），别手写 `card.Title=Loc.T(...)`。`T()` 回退 当前→En→原键；`StyleNames()`/`IntervalNames()` 索引绑定枚举/分钟顺序不可改；`LanguageDisplayNames` 唯一不译。改完跑 `/langtest` 与 `tools\check_repo.py`。
6. **ini 只增不改**：键名/枚举不改不重排，解析容错。`sort=` 0..5；`rotate_order=` 0..2（越界 0）；`interval_minutes=` 上限 `Config.MaxIntervalMinutes`（`*60000` 进 int）；`window_size=` 400x300..10000x10000。`manual_enabled` 忽略；`random=` 只写不读，仅缺 `rotate_order=` 时映射（1 随机/0 最新）；`Config.RandomOrder` 只读派生。`last_applied=` 仅重启续走；`check_updates=` 默认开（仅 `1`/`true`）；`aspect_aware=` 默认关（仅 `1`/`true`），按屏幕方向预筛挑图池；`color_mode=` 默认关（仅 `1`/`true`）、`color_slide=` 默认关（仅 `1`/`true` 开）、`color_rhythm=` / `color_dim=` 默认开（仅 `0`/`false` 关），色彩作息总开关与三个子项同在一张卡片内（总开关关时子项整组隐藏，卡片回到单行）；`skip_version=` 只跳完全同版本，非法回空；`autostart_minimized=` 默认开（仅 `0`/`false` 关）管 `/tray`；`rotation_paused=` 默认 0（仅 `1`/`true`），暂停跨重启不启计时/首换，手动可用。`display_mode=` 0 共用/1 独立，`display_update=` 0 同时/1 依次（共用时强制 0）；`display_last=` 重复行，`<pct(monitorId)>|<pct(path)>`，成功才保存，`last_applied=` 镜像；`display_sources=` 重复行，`<pct(monitorId)>|<pct(source)>`，source 为本地文件夹或 `cloud:<云源 id>` token（每屏绑定的源；独立模式才生效，空=跟随全局，未知/停用源忽略，解析失败丢行）；`display_next=` 依次下一台。
7. **保存**：主窗改设置走 `ApplyLive(restartTimer)`（`ApplyFromUi()`→`Config.Save()`；失败标 dirty 显示页脚重试；成功按需 `RestartTimer()`）。`SaveFromFooter()`=失败重试+托盘退出，非常规保存。语言/主题/热键/`TogglePause`/`last_applied=`/`skip_version=` 立即 `Config.Save()`。构造期 `loadingUi=true` 抑制回调，末尾只 `SaveFromUi()` 一次；改顺序易把 `hotkey=` 覆盖成 -1。
8. **线程**：耗时 `Task.Run`（扫描/缩略图/应用壁纸），回 UI 走 `SafeUi`（吞异常）；不绕过 `SafeUi` 碰控件；`busy`/`workList`/`lastApplied` 共享可变无锁。**壁纸写入绝不回 UI 线程**：fresh pick、redo、上一张、时间线跳转成功路径全走 `ApplyOnWorkerThen`（工作线程 `Apply` → `SafeUi`；成功先 `CommitApplied` 持久化 `last_applied=`，再跑回调；失败不改游标、不消费 redo 栈）。别 `SafeUi(Apply…)`，也别在回调里手写 `lastApplied`/`RememberApplied`。
9. **应用与证据**：先 SPI，仅 Span 或失败才用 COM，再无证据 SPI fallback（细节 `native\ARCHITECTURE.md`）。`TrySetPosition` 失败只记录跳过，**绝不重放整张图**。成功只认 `EvidenceConfirms`，mtime/`S_OK`/单独 read-back 不算；高频路径别重复 `Apply`。
10. **手工布局非 Dock**：`LayoutChrome()` 按 `GetClientRect` 摆四块；卡片坐标是 `CardPanel.Body` 设计坐标，内容宽 **684px**；固定宽用 `AddRightChild`；`AddHeaderControl` 可重复（从右往左），放了就设 `HeaderReservedWidth`。别给现有控件加 AutoScroll/Dock/缩放；`PageStack` 只纵向滚动；`PreviewBox`/`HistoryList`/`SourceList`/卡片高度自算。
11. **不越界**：不加 XAML；不顺手升级 TFM/C#/依赖；不重写自绘控件换框架；不给主窗恢复缩放/最大化，高度随历史轨道数固定加高（独立模式每多一台显示器加一行）；不写死绝对路径。
12. **更新安全**：唯一可信源固定 `https://github.com/tiny-andr/WallpaperChanger/releases/latest/download/latest.json`（不走 REST API）。`version`/`notes`/`assets["windows-x64"]`（name/url/精确 size/sha256）为准；**缺 SHA-256 或有效大小直接抛错拒绝下载**。先写 `.part`，大小=size 且 SHA-256 匹配才 `File.Move`；失败删掉换镜像。镜像只搬安装包，清单直连 GitHub。首字节 6 秒超时；仅 `ct.IsCancellationRequested` 算取消。安装只由用户点更新/卡片触发；`check_updates=` 只管启动检查，无后台静默安装。
13. **git 门禁**：未经用户本轮明确同意，不 `git add/commit/push/tag`、不发 Release；没被要求就改完停下，改动留工作区并问一句。`AGENTS.md` 已跟踪；不提交被忽略产物（`bin/`、`obj/`、`dist/`、日志/ini/`tmp/`/`.tmp-*`），别放宽忽略清单。
14. **用户视角设计（硬要求）**：先替首次用户回答「这是什么、填/选什么、为什么、去哪拿」。能点选（主题/分类/预设）就不让手打；不知道去哪拿（如 API Key）旁必须有可点的官网/获取入口；同一需求只给一种心智模型，互斥方案（标签 vs 分类）用分段明确切换，不许同时摆出。必填/可选/默认/空状态写清，示例能照填，保存后列表一眼看到结果。交付前以首次用户身份实机点完整路径（打开→点选/填写→报错→返回→保存/取消→关窗后的焦点与位置），确认不溢出、不截断、不困惑；不得只凭单测或控件存在宣布完成。

## 4. 关键机制

细节、时序与源码陷阱集中在 `native\ARCHITECTURE.md`，动对应子系统前先读；这里只留最容易踩死的几条：

- **启动**：子进程入口（`/thumb` `/lnkcheck` `/lnkset` `/pickfolder`）与 `--test-mode` 必须在 `Config.Load()` **之前**分派；slash 诊断由 `Main` 统一 `BeginDiagnosticSandbox()`（`/apply`、`/current` 除外，`/flowtest` 会真换壁纸）。新增诊断只在 Main 加分支，别写真实 ini/启动项/缓存。
- **轮换**：池子=启用源扫描∩`ManualPicked`；`rotate_order=` 0 随机/1 最新/2 最旧（顺序模式别用 `workIndex`）。续走与暂停都跨重启：`last_applied=` 只由 `CommitApplied()` 写；`rotation_paused=` 是暂停唯一持久来源，启动首换/`AutoRotate` 都要 `!RotationPaused` 守卫。
- **多显示器**：`UseIndependentMode`=`display_mode=1` 且可用屏≥2 且非 `Span`。共用/Span 走原 `Apply`；独立只走 `ApplyMonitor`（COM 按 `monitorId`，禁全局 SPI），同轮去重、失败只跳过该屏；依次更新每次（下/上一张/定时）只推进/回退一台，按 A→B→C 循环，失败不推进。`primaryTrack` 经原属性驱动主预览/共用逻辑；共用成功同步全部轨道。只过滤空 ID/无活动桌面/重复项，活动虚拟屏保留；身份用 shell monitorId。拓扑刷新在忙碌时延后。
- **壁纸写入**：成功只认 `EvidenceConfirms`（全屏 read-back 指向目标且 TranscodedWallpaper 哈希变化或 SPI 返回 TRUE）；单屏走 `ApplyMonitor`（目标 read-back 两次稳定并跨 120ms 值守；已显示目标按 no-op）。`SetPosition` vtable 只有一个位置参数。`EnsureAutoAccentDisabled` 在启动与 `Apply` 写 `HKCU\Control Panel\Desktop\AutoColorization=0`（安装器同写），否则 Windows 从背景取主题色致每次换壁纸卡顿+提示音；`TestMode`/`DiagnosticRun` 不写真实注册表。
- **资源**：COM 每次新建、不走 RCW；`MeasureTrace` 静态可变（并发互踩）；`ThumbCache` 键无版本号；50 MP 限制必须在 `Image.FromStream` 前；thumbs 目录固定 `%LocalAppData%`。
- **热键 / 更新**：`OnHandleCreated` 每次重新注册热键，主/小键盘同时注册；`forward` 重做栈自动轮换时清空。`ApplyTexts()` 必须调 `RenderUpdateCard()`。
- **AOT / Shim**：COM 手写 vtable；重型工作在 `/thumb` 等子进程；`SetViewportOrgEx`/`IntersectClipRect` 在 gdi32；`Form.OnHandleCreated` 必须调基类；`WM_QUERYENDSESSION`/`WM_ENDSESSION` 处理安装器退出。

## 5. 构建 / 发布 / 版本

- **环境**：SDK 8.0.428 在 PATH（便携 `C:\Users\Administrator\.dotnet8\dotnet.exe`）；NuGet 还原代理 `HTTP_PROXY=HTTPS_PROXY=http://127.0.0.1:7897`；publish 报缺 `vswhere.exe` 时把 VS Installer 目录前置 `PATH`。
- **Debug**：`dotnet build native\WallpaperChanger\WallpaperChanger.csproj -c Debug -p:PublishAot=false`（默认 `PublishAot=true`，必须显式关）。
- **发布**：构建前若旧 exe 被占用直接结束该进程。`python tools\build_dist.py --notes-file <日志>`。**成品只在 `dist\`**：`WallpaperChanger-v<version>-win-x64.exe` + `latest.json`；publish 在 `native\WallpaperChanger\bin\Release\net8.0-windows\win-x64\publish\`（**不传 `-o`**）。
- **版本号单一来源**：根 `version.txt`（`X.Y.Z`）。改版本只动 `version.txt`、两份 README 版本行和本文「最后核实」，跑 `tools\check_repo.py`；别把字面版本抄回 csproj/.iss。发版提交 `Release X.Y.Z`，tag 由 GitHub Release 创建（不自己 POST refs）；Release 传 `dist\` 的安装包 + `latest.json`（schema 见 README）。
- **图标 / README**：`make_icon.py`（Pillow，7 尺寸 ico，写根 `icon.ico`）只在改图标时跑，随后 `build_dist.py`。中英 README 同步改；`docs/screenshot-overview.png` 共用，界面大改后重拍。
- **测试**：`--test-mode --test-ready-file <绝对路径>` 起隐藏真实 `MainForm`，回环 HTTP+令牌+dry-run，不碰真实配置/桌面/启动项/热键；协议/动作/隔离见 `docs/test-mode.md`。回归：Debug build，`WC_EXE` 指向其 `bin\Debug\...\WallpaperChanger.exe`，跑 `python -m unittest discover -s tests -t . -v`；静态门禁 `python tools\check_repo.py`；CI 同命令。不改断言迎合实现；失败注入也验状态/INI。
- **旧诊断**（退出 0；Main 统一沙箱）：无窗口 `/cfgtest` `/updatetest` `/wallverifytest` `/langtest` `/ordertest` `/pickertest` `/startuptest` `/pausetest` `/foldertest` `/pickersort <0..5>` `/probe`；截图 `/layout`、`/dpiwindow <dpi> <png> [page] [light|dark] [seed] [lang] [startup] [independent]`、`/pickerwindow <dpi> <png>`、`/updatewindow <png> [state] [lang] [dpi] [dark]`、`/cloudformwindow <png> [lang] [dpi] [dark]`、`/ddtest`。`/dpiwindow` 另受两个环境变量影响：`WC_DIAG_COLOR_MODE=1` 截屏前打开色彩作息总开关（拍子项展开态），`WC_DIAG_SCROLL_PX=<px>` 先把常规页滚到该位置（拍折叠线以下的卡片），`WC_DIAG_TIP=aspect|rhythm|night|bottom` 走产品自身的悬浮提示路径把提示显示出来，另存 `<png>.tip.png`（主窗口的 PrintWindow 不含其他顶层窗口，提示框只能单独截）并把锚点矩形/提示 bounds/工作区写进 `<png>.txt`；`bottom` 用屏幕底边附近的假锚点验翻转。诊断跑在交互会话，没有控制台日志，`.txt` 就是取证方式。`/dpiwindow` 要有该 DPI 的显示器，SSH 会话里的桌面是虚拟的（PrintWindow 全白），要在交互会话里跑（如 schtasks `/it`）。`/flowtest` 耗时且真换壁纸；`/updatecheck`、`/updatedownload` 真联网；`/current` 只读。
- ⚠️ **真实窗口/托盘/对话框验证前须用户同意**，不可静默弹窗抢焦点。暗色托盘菜单弹层 `DrawToBitmap` 抓不到，只能目视。`/dpiwindow` `/updatewindow` 不含 `UpdatePromptForm`。内存测量见 `docs\measure-REPORT.md`（稳态 WS ≤50.0 MB，禁止人为 trim）。

## 6. 多会话协作（同一工作区可能有别的会话在改代码）

DSH 无通知/文件锁，只共享磁盘，后写覆盖先写。开工前 `git status --porcelain=v1`、`git log --oneline -5`、`git fetch --tags`；未提交可能是在途，别抢先问；落后且干净就 `git merge --ff-only origin/main`。exe 版本看 `VersionInfo.ProductVersion`。兄弟会话情报在 `%USERPROFILE%\.dsh\sessions\--<编码路径>--\<id>\session.v4.jsonl.zstd` 与 `storages\workspace.json`；仅是情报。

## 7. 已知债务 / 别照抄的地方

- `PickerCanvas.cs` 未实现 `IThemed`、零 `Gfx.S`（9F/勾选框 18px 硬编码），切主题不重绘；别照抄。列数按 `Relayout`；滚动条占客户区要减 `VerticalScrollBarWidth`；瓦片 `258×sf`，缩放不重解缩略图。
- `ManualPickerForm.sf` 仅 `OnLoad` 取 `DeviceDpi/96`、无 `OnDpiChanged`；`Theme.ApplyTo(this)` 仅构造时。`sort=` 只影响 picker 显示，与轮换无关；`ManualPicked` ini 行序=保存时网格序。
- 幽灵勾选：`Save()` 保留本次扫描看不到的旧勾选；占满空池报 `status.manual.emptypool`。「彻底关闭」走 `ClearAndSave()` 直接清+`Config.Save()`，**不能走 `Save()`**；`/pickertest` 有断言。
- 便携版无自动安装（`Updater.IsInstalledCopy()` 查 HKLM/Program Files）；`AppPaths.DataDirOverride` 仅测试钩子；DPI 迁移改 `Size` 不写 `WindowWidth/Height`（仅退出时写）。
- `ApplyMonitor` 已实机双屏验收：单屏写入不更新全局 transcode，靠目标 read-back 稳定；不发 `WM_SETTINGCHANGE`（广播每窗口累计卡 0.7-1.4s/次）。友好名未接 EDID，活动虚拟屏未标「虚拟」。

## 8. 维护约定

**谁维护**：改代码者；文档失真随改，冲突以代码为准并清过期。**必须维护**：发版（§1/§5）、ini 键/枚举/CLI/退出码/配置位置（§3.6、§4）、新跨文件约定（§3）、环境（SDK/代理/Inno）、合并同类项。**不写**一次性调试/短期状态/复述代码。**预算**：注入上限 65,536 字节，本文目标 **≤16 KB**，只压缩不追加。
