# AGENTS.md — WallpaperChanger 代理须知

给 AI 代理的须知（非 README）：只写改码前必须知道的事；代码为准，文档失真随改。

- 本地工作笔记，纳入 git。**最后核实**：2027-01-01（native AOT 3.0.6）；维护见 §8。
- 唯一工程 `native\WallpaperChanger`（旧根 2.x 已删，查旧实现用 tag `v2.1.2`）。规范：`DESIGN.md`、`PRODUCT.md`、`native\ARCHITECTURE.md`；内存报告 `docs\aot-OOP-REPORT.md`、`docs\measure-REPORT.md`。

## 1. 项目是什么

Windows 托盘壁纸轮换器：C# / .NET 8 **NativeAOT**，win-x64 单文件自包含，稳态工作集 ≤50 MB（**禁止人为 trim**）。`Shim\` 手写 Win32/GDI+/WIC/COM 替代 WinForms/WPF；UI 全自绘，中/英/日三语，明暗双主题；托盘常驻（关窗只隐藏）、单实例；支持 jpg/jpeg/jfif/jpe/png/bmp/webp/gif/tif/tiff。五页固定顺序：概览/来源/显示器配置（单屏禁用）/场景/常规（永远位于最底）；每屏独立壁纸与同时/依次更新；桌面场景存配置快照，托盘或时间段/前台程序/电源自动切换；设置即时生效自动保存。测试见 §5。

## 2. 代码地图（`native\WallpaperChanger`）

| 文件 | 职责 |
|---|---|
| `UiKit.cs` | 自绘控件库：`Gfx`/`IconPainter`/`CardPanel`/`FlatButton`/`SegmentedControl`/`KitDropdown`/`ToggleSwitch`/`NavRail`/`StatusBar`/`TitleBar`/`PageStack`/`KitLabel`/`HistoryList`/`PreviewBox`/`SourceList`/`HoverTip`/`ResetButton`/`ResetMenuForm` |
| `MainForm.cs` / `MainForm.Reset.cs` | 主窗口、轮换/顺序、DPI、无边框消息、更新卡片；设置注册表、单项/全部重置与撤销、`ResetConfirmForm` |
| `SceneRules.cs` / `SceneStore.cs` | 场景模型、快照捕获/应用、DNF 冲突校验与摘要；`scenes.json` 原子读写容错 |
| `MainForm.Scenes.cs` / `SceneList.cs` / `SceneForm.cs` | 场景页/`ApplyScene`/默认快照/托盘顶部场景列表/5 秒评估器与状态机；自绘列表、三点菜单、场景弹窗/触发器/删除确认/嵌套按屏源选择 |
| `Displays.cs` / `MainForm.Displays.cs` | 拓扑/身份、策略、每屏轨道；显示器页与拓扑刷新 |
| `WallpaperEngine.cs` | 壁纸 API（共用/单屏）与证据判定 |
| `Program.cs` | 入口、CLI、单实例、托盘、子进程、headless 诊断 |
| `ManualPickerForm.cs` / `PickerCanvas.cs` | 选择器窗口与网格绘制/命中 |
| `Loc.cs` / `Theme.cs` | 三语文案；调色板、字体缓存、尺寸常量、`IThemed` |
| `Updater.cs` / `UpdatePromptForm.cs` | 更新检查、下载校验、静默安装与弹窗 |
| `Config.cs` / `Helpers.cs` | ini 读写+设置字段+`AppPaths`；自启、`Log`、`SelfHost` |
| `ThumbCache.cs` / `ImageScanner.cs` / `HotkeyManager.cs` / `Motion.cs` | 缩略图与 `/thumb`；扫描；热键；动效 |
| `Shim\*.cs` | 手写 WinForms/Drawing 兼容层（`Control`/`Form`/`Application`/`NativeControls`/`Menus`/`Dialogs`/`Drawing`/`GdiPlus`/`Wic`/`Win32`/`TextRenderer`/`Misc`） |
| `TestMode\*.cs` / `..\..\tests\*.py` | `--test-mode` 测试宿主（协议见 `docs/test-mode.md`）；Python 黑盒回归；`tools\check_repo.py` 门禁 |

`UiKit.cs`/`MainForm.cs`/`Program.cs` 是巨型单文件：**用 grep 定位，别整体重排或"顺手整理"**。

## 3. 铁律

1. **禁止新增原生 WinForms 控件**；UI 一律 `UiKit` 自绘（不扩大 `Shim` 原生类型）。原生仅保留托盘 `ContextMenuStrip`（配 `Theme.ApplyMenuStrip`）与文件选择对话框。
2. **DPI 单一口径**：设计像素经 `Gfx.S(control,v)`，字体走 `Theme.UiFont(...)`，自绘不许 `new Font`（600 权重用 `Segoe UI Variable Text Semibold`，缺则回退）。跨屏 `SyncToCurrentDpi()`；`WM_DPICHANGED` 先 `SetDescendantDpi` 再 `OnDpiChanged`，末尾 `BeginInvoke(PageStack.RefreshLayout)` 保持异步；只重排可见页，切页 `ShowPage` 再排；`/tray` 首显由 `OnVisibleChanged`/`ShowWindow` 补 `LayoutChrome()`+当前页 `RefreshLayout()`。
3. **自绘控件**：`SetStyle(UserPaint|AllPaintingInWmPaint|OptimizedDoubleBuffer|ResizeRedraw,true)`；`class X:Control,IThemed`；`ApplyTheme()` 只 `Invalidate()`；`OnPaint` 先 `g.Clear(Parent?.BackColor??Theme.X)`+`Gfx.*`，空 `OnPaintBackground`；文字用 `Gfx.Text`/TextRenderer；状态齐全 hover/press/disabled/焦点（仅键盘模式画 `Gfx.FocusRing`）/键盘（Space、Enter、方向键）；可点控件 `Cursor=Hand`、`TabStop=true`。专注窗是应用内模态：不设 `TopMost`/`HWND_TOPMOST`、不抢其他程序前台，关闭时仅本程序仍在前台才把焦点还给主窗；无边框专注窗标题区必须挂 `FocusWindowDrag` 才能拖窗；原生文本输入走 `Shim.TextBox`（已含 Ctrl+A/C/X/V/Z、右键菜单、EDIT 专属 IME、MaxLength 含粘贴与 Text setter）；模态期间主窗仍可拖（遮罩接住顶部 `Form.ModalDragBandDesign` 拖动带，owner 保持 `Enabled=false`）；基础交互缺能力先补共享层，别在单个表单手搓。
4. **主题**：颜色只从 `Theme` 取；自绘控件实现 `IThemed.ApplyTheme()`，系统控件设 `Tag=Theme.RoleXxx`；新增颜色同步改声明区、`Set()` Dark/Light 分支。
5. **文案**：进 `Loc`，新文案挂 `MainForm.ApplyTexts()`；页头/卡片标题只在 `NewPage()`/`CardText()` 登记，别手写 `card.Title=Loc.T(...)`。`T()` 回退 当前→En→原键；`StyleNames()`/`IntervalNames()` 索引绑定枚举/分钟顺序不可改；`LanguageDisplayNames` 唯一不译。改完跑 `/langtest` 与 `tools\check_repo.py`。
6. **ini 只增不改**：键名/枚举不改不重排，解析容错，默认值来自 `ConfigDefaults`。`sort=` 0..5；`rotate_order=` 0..2；`interval_minutes=` ≤`Config.MaxIntervalMinutes`；`window_size=` 400x300..10000x10000；`manual_enabled` 忽略；`random=` 只写不读；`last_applied=` 仅重启续走；`aspect_aware=`/`color_mode=`/`color_slide=` 默认关，`color_rhythm=`/`color_dim=` 默认开（仅 `1`/`true` 或 `0`/`false` 显式值）；`rotation_paused=` 暂停跨重启不启计时/首换；`display_mode=` 0 共用/1 独立，`display_update=` 0 同时/1 依次（共用强制 0）；`display_last=`/`display_sources=` 重复行成功才存；`display_next=` 依次下一台。场景存 `%DataDir%\scenes.json`（UTF-8 无 BOM，临时文件+`File.Replace` 保 `.bak`），不进 ini；快照不含 `ManualPicked`/`sort=`。
7. **保存**：主窗改设置走 `ApplyLive(restartTimer)`（`ApplyFromUi()`→`Config.Save()`，失败标 dirty 显示页脚重试，成功按需 `RestartTimer()`）；`SaveFromFooter()`=失败重试+托盘退出；语言/主题/热键/`TogglePause`/`last_applied=`/`skip_version=` 立即 `Config.Save()`。构造期 `loadingUi=true` 抑制回调，末尾只 `SaveFromUi()` 一次，改顺序易把 `hotkey=` 覆盖成 -1。
8. **线程**：耗时 `Task.Run`，回 UI 走 `SafeUi`；不绕过 `SafeUi` 碰控件；`busy`/`workList`/`lastApplied` 共享可变无锁。**壁纸写入绝不回 UI 线程**：fresh/redo/上一张/跳转成功路径全走 `ApplyOnWorkerThen`（工作线程 `Apply`→`SafeUi`；成功先 `CommitApplied` 写 `last_applied=` 再回调；失败不改游标、不消费 redo 栈）；别 `SafeUi(Apply…)`，别在回调里手写 `lastApplied`/`RememberApplied`。
9. **应用与证据**：先 SPI，仅 Span 或失败才用 COM，再无证据 SPI fallback；`TrySetPosition` 失败只记录跳过，**绝不重放整张图**；成功只认 `EvidenceConfirms`，mtime/`S_OK`/单独 read-back 不算；高频路径别重复 `Apply`。
10. **手工布局非 Dock**：`LayoutChrome()` 按 `GetClientRect` 摆四块；卡片坐标是 `CardPanel.Body` 设计坐标，内容宽 **684px**；固定宽用 `AddRightChild`；`AddHeaderControl` 可重复（从右往左），放了就设 `HeaderReservedWidth`。别加 AutoScroll/Dock/缩放；`PageStack` 只纵向滚动；`PreviewBox`/`HistoryList`/`SourceList`/卡片高度自算。
11. **场景**：切换统一走 `MainForm.ApplyScene(id, source)`，只写快照字段并复用界面同步路径；真正切换场景（active 变化）成功后经 `SwitchWallpaperForSceneChange` 触发一次新的壁纸切换（清空 redo、忽略暂停、走现有 worker 管线，独立依次只推进一台），编辑当前场景/重复激活同一场景不切图（当前场景可再次激活以重新应用快照、覆盖实时修改并清除漂移提示），**不调用 `NextWallpaper`**；默认场景不可删/改名/设触发器，删除菜单项置灰不可点；校验与冲突检测都在 `SceneRules.Validate`（`all`/`any` 转 DNF，任意可同时成立的分支即冲突，排除自身）；`SceneRules` 不碰 Win32/UI；`DisplaySourceForm` 走 `DisplaySourceContext` 草稿上下文（场景弹窗只改草案，不写 `Config`），显示器页行为不变；评估器 5 秒，`busy`/模态/诊断中延后且不推进边沿，手动点击在自动场景满足时置 `manualHold`；漏源/停用/少屏/新屏按显示器页既有策略兜底。
12. **不越界**：不加 XAML；不顺手升级 TFM/C#/依赖；不重写自绘控件换框架；不给主窗恢复缩放/最大化，高度随历史轨道数固定加高（独立模式每多一台显示器加一行）；不写死绝对路径。
13. **更新安全**：唯一可信源 `https://github.com/tiny-andr/WallpaperChanger/releases/latest/download/latest.json`；`version`/`notes`/`assets["windows-x64"]`（name/url/精确 size/sha256）为准，**缺 SHA-256 或有效大小直接拒绝下载**。先写 `.part`，大小与 SHA-256 校验通过才改名；失败删除换镜像（镜像只搬安装包，清单直连 GitHub）。首字节 6 秒超时；仅 `ct.IsCancellationRequested` 算取消。安装只由用户点更新/卡片触发，无后台静默安装。
14. **git 门禁**：未经用户本轮明确同意，不 `git add/commit/push/tag`、不发 Release；改完停下，改动留工作区并问一句。不提交被忽略产物（`bin/`、`obj/`、`dist/`、日志/ini/`tmp/`/`.tmp-*`），别放宽忽略清单。
15. **导航顺序**：侧栏页面顺序固定为概览 / 壁纸源 / 显示器配置 / 场景（及以后新增的功能页）/ 常规。**常规永远排在所有功能页之后、位于最底部**；以后新增功能页只能插在常规之前，不能把常规再往上调。
16. **用户视角设计**：首次用户要明白「这是什么、填/选什么、为什么、去哪拿」；能点选就不让手打，缺入口旁给可点链接；同一需求只一种心智模型，互斥方案用分段切换；写清必填/可选/默认/空状态，保存后列表一眼看到结果。交付前以首次用户实机走完整路径（打开→点选/填写→报错→返回→保存/取消→关窗焦点与位置），不溢出/截断/困惑；不得只凭单测宣布完成。

## 4. 关键机制

细节与源码陷阱见 `native\ARCHITECTURE.md`，动对应子系统前先读；这里只留最易踩死的几条：

- **启动**：子进程入口（`/thumb` `/lnkcheck` `/lnkset` `/pickfolder`）与 `--test-mode` 在 `Config.Load()` **之前**分派；slash 诊断由 `Main` 统一 `BeginDiagnosticSandbox()`（`/apply`、`/current` 除外）；新增诊断只在 Main 加分支，别写真实 ini/启动项/缓存。
- **轮换**：池子=启用源扫描∩`ManualPicked`；`rotate_order=` 0 随机/1 最新/2 最旧（顺序模式别用 `workIndex`）。`last_applied=` 只由 `CommitApplied()` 写；`rotation_paused=` 是暂停唯一持久来源，启动首换/`AutoRotate` 都要 `!RotationPaused`。
- **多显示器**：`UseIndependentMode`=`display_mode=1` 且可用屏≥2 且非 `Span`。共用/Span 走 `Apply`；独立只走 `ApplyMonitor`（COM 按 `monitorId`，禁全局 SPI），同轮去重、失败只跳过该屏；依次更新每次只推进/回退一台，按 A→B→C 循环，失败不推进。`primaryTrack` 驱动主预览/共用逻辑，共用成功同步全部轨道。只过滤空 ID/无桌面/重复项；身份用 shell monitorId；拓扑刷新忙碌时延后。
- **壁纸写入**：成功只认 `EvidenceConfirms`（全屏 read-back 指向目标且 TranscodedWallpaper 哈希变化或 SPI 返回 TRUE）；单屏走 `ApplyMonitor`（目标 read-back 两次稳定并跨 120ms 值守；已显示目标 no-op）。`SetPosition` vtable 只有一个位置参数。`EnsureAutoAccentDisabled` 在启动与 `Apply` 写 `AutoColorization=0`（安装器同写），否则换壁纸卡顿+提示音；`TestMode`/`DiagnosticRun` 不写真实注册表。
- **资源**：COM 每次新建、不走 RCW；`MeasureTrace` 静态可变；`ThumbCache` 键无版本号；50 MP 限制在 `Image.FromStream` 前；thumbs 固定 `%LocalAppData%`。
- **热键/更新**：`OnHandleCreated` 每次重注册热键（主/小键盘）；`forward` 自动轮换清空；`ApplyTexts()` 必须调 `RenderUpdateCard()`。
- **AOT / Shim**：COM 手写 vtable；重型工作在 `/thumb` 等子进程；`SetViewportOrgEx`/`IntersectClipRect` 在 gdi32；`Form.OnHandleCreated` 必须调基类；`WM_QUERYENDSESSION`/`WM_ENDSESSION` 处理安装器退出。

## 5. 构建 / 发布 / 版本

- **环境**：SDK 8.0.428（便携 `C:\Users\Administrator\.dotnet8\dotnet.exe`）；NuGet 代理 `HTTP_PROXY=HTTPS_PROXY=http://127.0.0.1:7897`；publish 缺 `vswhere.exe` 时前置 VS Installer 目录。
- **Debug**：`dotnet build native\WallpaperChanger\WallpaperChanger.csproj -c Debug -p:PublishAot=false`（默认 `PublishAot=true`，必须显式关）。
- **改完必须构建 Release（用户运行的 exe）**：`dotnet build native\WallpaperChanger\WallpaperChanger.csproj -c Release -p:PublishAot=false` → `native\WallpaperChanger\bin\Release\net8.0-windows\win-x64\WallpaperChanger.exe`，交付前列路径与构建时间并用最新二进制实测；用户常驻旧实例会顶替新 exe 并锁住 Release 目录，先用 `Get-Process WallpaperChanger` 核对 Path/StartTime，必要时结束旧实例。
- **发布**：`python tools\build_dist.py --notes-file <日志>`。**成品只在 `dist\`**（`WallpaperChanger-v<version>-win-x64.exe` + `latest.json`）；publish 在 `native\WallpaperChanger\bin\Release\net8.0-windows\win-x64\publish\`（**不传 `-o`**）。
- **版本号单一来源**：根 `version.txt`（`X.Y.Z`）。改版本只动 `version.txt`、两份 README 版本行和本文「最后核实」，跑 `tools\check_repo.py`；别把字面版本抄回 csproj/.iss。发版提交 `Release X.Y.Z`，tag 由 GitHub Release 创建；Release 传 `dist\` 的安装包 + `latest.json`。
- **图标 / README**：`make_icon.py`（Pillow，7 尺寸 ico）只在改图标时跑，随后 `build_dist.py`；中英 README 同步改；`docs/screenshot-{overview,general,scenes,displays}.png` 四张 2×2 共用，界面大改后重拍。
- **测试**：`--test-mode --test-ready-file <绝对路径>` 起隐藏真实 `MainForm`，回环 HTTP+令牌+dry-run，不碰真实配置/桌面/启动项/热键；协议/动作/隔离见 `docs/test-mode.md`。回归：Debug build，`WC_EXE` 指向其 `bin\Debug\...\WallpaperChanger.exe`，跑 `python -m unittest discover -s tests -t . -v`；门禁 `python tools\check_repo.py`。不改断言迎合实现；失败注入也验状态/INI。
- **旧诊断**（退出 0；Main 统一沙箱）：`/cfgtest` `/updatetest` `/wallverifytest` `/langtest` `/ordertest` `/pickertest` `/startuptest` `/pausetest` `/foldertest` `/pickersort <0..5>` `/probe`；截图 `/layout`、`/dpiwindow <dpi> <png> [page] [light|dark] [seed] [lang] [startup] [independent]`、`/pickerwindow`、`/updatewindow`、`/cloudformwindow`、`/scenewindow <png> [lang] [dpi] [dark] [new|conds|bottom|default] [scroll]`、`/ddtest`。`/dpiwindow` 环境变量：`WC_DIAG_COLOR_MODE=1`（展开色彩作息）、`WC_DIAG_SCROLL_PX`（滚常规页）、`WC_DIAG_TIP=aspect|rhythm|night|bottom`（走真实悬浮提示并另存 `<png>.tip.png` + `<png>.txt` 记录锚点/bounds/工作区）、`WC_DIAG_HOLD_MS`（`/scenewindow` 截图前保持窗口毫秒数，供脚本驱动输入）。无控制台日志，`.txt` 是取证方式；需目标 DPI 显示器与交互会话。`/flowtest` 真换壁纸；`/updatecheck` `/updatedownload` 真联网；`/current` 只读。
- ⚠️ **真实窗口/托盘/对话框验证前须用户同意**，不可静默弹窗抢焦点；暗色托盘弹层只能目视；`/dpiwindow` `/updatewindow` 不含 `UpdatePromptForm`；内存见 `docs\measure-REPORT.md`。

## 6. 多会话协作（同一工作区可能有别的会话在改代码）

DSH 无通知/文件锁，后写覆盖先写。开工前 `git status --porcelain=v1`、`git log --oneline -5`、`git fetch --tags`；未提交可能是在途，别抢先问；落后且干净就 `git merge --ff-only origin/main`。兄弟会话情报在 `%USERPROFILE%\.dsh\sessions\`。

## 7. 已知债务 / 别照抄的地方

- `PickerCanvas.cs` 未实现 `IThemed`、零 `Gfx.S`（硬编码像素），切主题不重绘；别照抄。列数按 `Relayout`；瓦片 `258×sf`。
- `ManualPickerForm.sf` 仅 `OnLoad` 取 DPI、无 `OnDpiChanged`；`sort=` 只影响 picker 显示，与轮换无关；`ManualPicked` 行序=保存时网格序。
- 幽灵勾选：`Save()` 保留看不到的旧勾选；占满空池报 `status.manual.emptypool`；「彻底关闭」走 `ClearAndSave()`（**不能走 `Save()`**），`/pickertest` 有断言。
- 便携版无自动安装（`Updater.IsInstalledCopy()` 查 HKLM/Program Files）；`DataDirOverride` 仅测试钩子；DPI 迁移改 `Size` 不写 `WindowWidth/Height`。
- `ApplyMonitor` 已实机双屏验收：单屏写入不更新全局 transcode，靠目标 read-back 稳定，不发 `WM_SETTINGCHANGE`；友好名未接 EDID，活动虚拟屏未标「虚拟」。

## 8. 维护约定

**谁维护**：改代码者；文档失真随改，冲突以代码为准并清过期。**必须维护**：发版（§1/§5）、ini 键/枚举/CLI/退出码/配置位置（§3.6、§4）、新跨文件约定（§3）、环境、合并同类项。**不写**一次性调试/短期状态/复述代码。**预算**：注入上限 65,536 字节，目标 ≤16 KB，只压缩不追加。
