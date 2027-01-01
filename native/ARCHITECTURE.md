# WallpaperChanger 架构

当前实现：`native\WallpaperChanger`，C# / .NET 8 NativeAOT，win-x64 单文件自包含，稳态工作集目标 ≤50 MB。本文件记录子系统之间的契约与源码陷阱；硬规则见 `AGENTS.md` §3，测试协议见 `docs\test-mode.md`。

## 分层

- **应用层**：`MainForm.cs`（主窗、原三页、轮换、更新卡片）、`Displays.cs` + `MainForm.Displays.cs`（显示器拓扑/策略/每屏轨道/显示器页）、`ManualPickerForm.cs` + `PickerCanvas.cs`（手动选择器）、`Loc.cs`、`Theme.cs`、`Config.cs`、`WallpaperEngine.cs`、`Updater.cs`、`UpdatePromptForm.cs`、`ThumbCache.cs`、`ImageScanner.cs`、`HotkeyManager.cs`、`Helpers.cs`、`Motion.cs`。
- **`UiKit.cs`**：自绘控件与 `Gfx`（DPI 缩放、文本、焦点环）、`IconPainter`、卡片、按钮、下拉、开关、导航栏、历史列表、预览框等。
- **`Shim\*.cs`**：手写 WinForms/Drawing 兼容层（`Control`/`Form`/`Application`/`NativeControls`/`Menus`/`Dialogs`/`Drawing`/`GdiPlus`/`Wic`/`Win32`/`TextRenderer`/`Misc`），让应用层继续用熟悉类型但不依赖 WinForms/WPF 运行时。
- **`TestMode\*.cs`**：显式 `--test-mode` 进程内测试宿主（回环 HTTP、令牌认证、dry-run、沙箱状态）。
- **`tests\*.py`**：Python 黑盒回归，启动 Debug exe；`tools\check_repo.py` 是静态门禁。

## 启动 / 单实例 / CLI（`Program.cs`）

- 顺序：视觉样式 + `SetHighDpiMode(PerMonitorV2)` → 子进程入口 → `--test-mode` → `DiagnosticRun = IsDiagnosticRun(args)`，为真则在 `Config.Load()` **之前**统一 `BeginDiagnosticSandbox()` → `Config.Load()` + `Loc.Init()` → CLI → 单实例互斥体 `Local\WallpaperChanger_SingleInstance`（`WaitOne(0)`，`AbandonedMutexException` 当成功）→ `MainForm` + `Application.Run`。
- 子进程入口必须在 `Config.Load()` **之前**分派：`/thumb <w> <h> <path>`、`/lnkcheck`、`/lnkset`、`/pickfolder`。
- `/tray` `/minimized` 启动即隐藏；`/apply [file|folder]` 不是诊断，必须用真实配置/桌面（退出码 0 成功 / 1 失败 / 2 参数错 / 3 无图）；`/current` 只读；其余 slash 开关都是诊断。**诊断隔离只在 Main 分派口做一次**：临时 `DataDirOverride`、清空源/勾选、禁自启/更新，退出清理；别在开关里依赖自己记得调用 `BeginDiagnosticSandbox`，也别让诊断写真实 ini/启动项/缓存。`/flowtest` 按设计会真的换壁纸。
- 隐藏期布局：`/tray` 时 `Control.Visible` 因父窗体不可见对每张卡片返回 false，`PageStack.Relayout` 会跳过全部卡片，`SyncToCurrentDpi` 的延迟重排也在隐藏期被跳过；首次从托盘显示时 content 尺寸没变，Dock 布局不触发 `PageStack.OnSizeChanged`。所以 `MainForm.OnVisibleChanged`（可见时）和 `ShowWindow()` 必须 `LayoutChrome()` + 当前页 `RefreshLayout()`，不能只靠 `OnResize`/延迟重排。
- 第二实例经命名事件 `Local\WallpaperChanger_ShowWindow`（后台 `WaitOne` → `BeginInvoke(ShowFromTray)`），事件不存在回退 `Process` + `ShowWindow`；`Local\` 每登录会话。
- 全局异常兜底在 `Program.Main` 开头、任何窗口前注册：`SetUnhandledExceptionMode(CatchException)` + `ThreadException` + `AppDomain.UnhandledException`，只 `Log.Write("unhandled …")` 后继续。
- 已知：`ListenForShowRequests` 读 `form.Handle` 提前建句柄；`Config.Load()` 实际执行两次。

## 轮换顺序 / 暂停（`MainForm.PickNext`）

- `Config.RotateOrder`：0 随机 / 1 最新优先 / 2 最旧优先（下拉 index 同编码）。池子 = 启用源扫描 ∩ `ManualPicked`。随机用 `workList/workIndex`，池子变才重洗；按时间每次按 `LastWriteTimeUtc` 重排（相同用 `NaturalCompare`），`NextInOrder` 从当前显示下一张续走，不在池子回第一张。**顺序模式别用 `workIndex`**；`SortByModTime` / `NextInOrder` / `InitialLastApplied` 供 `/ordertest`。
- **重启续走**：构造 `lastApplied = InitialLastApplied()`（← `Config.LastApplied` ← `last_applied=`）；唯一提交点 `CommitApplied()`（由 `ApplyOnWorkerThen` 成功时调用，立即 `RememberApplied()` → `Config.Save()`），fresh / redo / prev / jump 全覆盖；文件不在池子回第一张。回归 `test_test_mode_apply` 断言 redo 后 ini、失败不弹栈。
- **暂停跨重启**：唯一持久来源 `Config.RotationPaused`（`rotation_paused=`），`rotateTimer.Enabled` 只是运行态。`RestartTimer` 仅 `!RotationPaused && IntervalMinutes>0 && HasValidFolders()` 启动；`TogglePause` 立即 `Config.Save()`。启动首换、`SaveFromFooter` 首次有源切换、`AutoRotate` 都要 `!RotationPaused` 守卫。托盘 `miPause` 与 rail 由计时器派生，`SyncPauseMenuText()` 在 `RestartTimer` / `TogglePause` / 语言切换后同步；`rotateTimer==null`（构造期）当运行中。暂停时无源点恢复报 `status.novalidfolder`。概览 rail 轮换卡整卡可点（绿 Rotating / 红 Paused）。回归 `/pausetest`。

## 壁纸引擎（`WallpaperEngine.cs`）

- 生效证据：唯一谓词 `EvidenceConfirms` ＝ 全显示器 read-back 指向目标且（`TranscodedWallpaper` SHA-256 较写前变化，或未变但 SPI 返回 TRUE）。空设备路径的幽灵监视器用全局 `GetWallpaper("")` 读回验证（`ReadbackShowsTarget`，`/wallverifytest` 断言）。约 40ms 轮询，两次 `Present/Length/mtime/hash` 相同才稳定；mtime、`S_OK`、单独 read-back 不算成功。超时 SPI/COM 1500/2500ms，失败 500ms。
- 路径/样式：非 Span 先 SPI，无证据才 COM（异步约 250ms），再无证据 SPI fallback；Span 直接 COM。逐台 `SetWallpaper` + `TrySetPosition`；`count==0`/Span 用空 monitorID；`WallpaperStyle{Fill,Fit,Stretch,Tile,Center,Span}` → DWP + 注册表 `WallpaperStyle/TileWallpaper`（字符串）。
- COM 每次新建、不 `Marshal.ReleaseComObject`；`MeasureTrace` 静态可变（并发 `Apply` 互踩）。
- 自动主题色：`EnsureAutoAccentDisabled()` 写 `HKCU\Control Panel\Desktop\AutoColorization=0`（安装器同步写、卸载删值；正常启动与 `Apply` 均检查），避免每次换壁纸时 Windows 重算主题色造成整机卡顿与提示音。`TestMode`/`DiagnosticRun` 不碰真实注册表。

## 多显示器 / 显示器配置（`Displays.cs`、`MainForm.Displays.cs`）

- **枚举与过滤**：`DisplayTopology.Discover()` 用 `IDesktopWallpaper.GetMonitorDevicePathAt/GetMonitorRECT`（`GetMonitorRECT` 是槽 7）取 shell 显示器，再与 `EnumDisplayMonitors` 的活动矩形匹配；空 ID、非零外矩形、重复项和没有活动 GDI 桌面的幽灵项过滤掉，活动虚拟/远程显示器保留。身份键是 shell 设备路径，不用 `\\.\DISPLAYn` 或序号；主屏按 GDI primary 标记，变更时 `primaryTrack` 跟随。
- **策略不变量**：`display_mode=0 共用 / 1 独立`，`display_update=0 同时 / 1 依次`。`DisplayPolicy.Normalize` 保证共用只能是同时；`UseIndependentMode` 另要求活动显示器 ≥2 且样式不是 `Span`。单屏期间保留已存设置，导航第 4 项与显示器页控件禁用；页面编号追加为 3，旧 0/1/2 不变。
- **写入**：共用/Span 仍走原 `WallpaperEngine.Apply`。独立模式只走 `ApplyMonitor(monitorId, path, style)`：不调用全局 SPI，`SetPosition` 在 vtable 里只有一个 `DESKTOP_WALLPAPER_POSITION` 参数（旧实现多传 monitorId 是错的，已修正）；已显示目标图按 no-op 成功。单屏写入不更新全局 `TranscodedWallpaper`（实测哈希不变），成功证据是目标 monitor 的 `GetWallpaper` read-back 两次稳定指向目标并跨 120ms 值守窗口；失败不改该显示器游标，失败原因写日志。`ApplyMonitor` 不调用 `NotifySettingChange`：`SendMessageTimeout(HWND_BROADCAST)` 按顶层窗口累计耗时（实测 0.7-1.4s/次，独立模式两次/屏），而 `IDesktopWallpaper.SetWallpaper` 自己会重绘目标屏。
- **轮换与历史**：`DisplayTrack` 存每台自己的 `History/Forward/LastApplied/WorkList/HistHi`。主显示器轨道通过 `primaryTrack` 暴露为原 `history/forward/lastApplied` 属性，旧共用逻辑直接操作它；共用成功时 `MirrorSharedTracks` 把时间线同步到所有活动轨道。独立模式同时更新时一次扫描快照，每台选新图前 `AddCurrentWallpapersToExcluded` 把本屏当前图、其余屏当前图与同轮已选图加入排除集（路径经 `NormPath` 统一，扫描返回的 8.3 短路径与轨道里的 `Path.GetFullPath` 全路径才能对上），再写入全部显示器；某台失败只跳过该台。切到独立模式时 `InitializeIndependentTracks` 只给空轨道回填该屏当前壁纸，并清掉从共用镜像继承的 `WorkList/WorkIndex`，**不复制主轨状态**——复制会让两屏共用同一副牌和游标，A 永远拿到 B 上一张壁纸。依次更新时每次下一张/上一张/定时只操作一台（`sequentialCursor` 按 A→B→C 循环，`display_next=` 持久化下一台 monitorId 使重启续走，失败不推进游标，上一张回退最近更新的一台），其余显示器不动。启动时 `SeedStartupDisplayWallpapers` 从壳的 `GetWallpaper` 为每个活动显示器回填当前壁纸到其轨道（测试/诊断跳过），避免第二台历史与预览为空。概览独立模式在第一条主轨道下每条额外显示器加一个 `HistoryList`（最多 5 格，底层仍 300 条）；点某条轨道只切该显示器。显示器页顶部是单行横排的紧凑预览卡（每张约 224×126，随显示器数量收窄），策略卡在下。
- **拓扑刷新**：`WM_DISPLAYCHANGE` 防抖 300ms，忙碌时延后到本轮结束；`ScheduleTopologyRefresh` 重建卡片/轨道但不删离线轨道的游标。`TestMode` 用 `TestHooks.MonitorOverride`/`MonitorApplyOverride` + `simulate.monitors` 提供假拓扑。
- **每屏分池**：`display_sources=` 的每项是本地文件夹路径或 `cloud:<云源 id>` token；`DisplaySourceForm` 按来源页顺序列出已启用本地文件夹与已启用云订阅，勾选即写配置并保存。`PoolForMonitor` 对本地绑定跑 `ScanMany` + `BuildRotationPool(..., includeCloud:false)`，对云绑定额外用 `CloudService.FreshRotationPaths(ids)` / `ConsumedFallbackPaths(ids)` 取该屏订阅的缓存图（`ManualPicked` 非空时云图仍不参与）；未绑定任何已启用源（含全部绑定源已停用）时跟随全局池。绑定计数 `EnabledBoundSourceCount` 同时统计已启用的本地与云绑定，停用/未知源只保留配置不计数。
- **窗口尺寸**：主窗无 `WS_THICKFRAME`、无缩放抓手，用户不可调整大小；宽度固定 `Theme.WindowW`（948），高度 = `Theme.WindowH`（668）+ 额外历史轨道数 × `TrackRowStep`（118）：独立模式下每多一台活动显示器加一行，全部轨道无需滚动可见（`DesignWindowSize`/`ExtraTrackCount`）。`DesiredWindowSize` 按 DPI 缩放并用 `Screen.FromControl(this).WorkingArea` 封顶，超高时退回 `PageStack` 滚动；`SyncHistoryTracks` 末尾调 `SyncWindowHeightToTracks`，模式/拓扑切换时保持顶边向下伸缩。`CaptureWindowSize` 按 `DesignWindowSize` 校验后写 `window_size=`，该键不参与启动尺寸（启动走 `ApplyDesignWindowSize`）。

## 云壁纸源（Cloud*.cs、MainForm.Cloud.cs）

- **模型**：`CloudModels.cs` 定义 `CloudSourceConfig`（ini `cloud_source=`，字段 URI 编码、`|` 分隔；末尾追加第 7 字段 `Tags`，旧 6 字段行仍可解码）、`CloudTopics`（界面共享的 8 个 curated 标签 `popular/nature/animals/astronomy/architecture/city/ocean/flowers`：`Normalize` 去重排序、`BuildQuery(kind,tags)` 映射各源搜索语法——Commons 用 `CommonsQueries(tags)` 每标签一条 CirrusSearch 表达式（nature/animals/astronomy/city/ocean/flowers 用 `deepcat:"Quality images of <主题>"` 主题分类池，architecture 用 `incategory:"Quality_images" architecture`；CirrusSearch 不能 OR 两个 deepcat，故多标签由适配器逐条搜索后交错合并），popular 单独时用 Featured pictures 空查询、与其他标签同选时忽略；Wallhaven 用 `a | b` 且 `CategoriesFor` 恒 `100`（general only，永不混入 anime/people）、含 popular 时改为月热门 toplist 排序、否则 `sorting=random` 让每次补货拿到新切片；`InferLegacy` 把旧自由 query 回填成标签）、`CloudKind`（Commons/Wallhaven 两种；旧 `cloud_source=` 里的 nasa 行解码失败自动丢弃，`CloudService` 启动时清理孤立源缓存）、`CloudCandidate`、固定规则（横图≥1920×1080、每源新鲜目标 4 / 低于 3 补到 4、单张 ≤10 MB 优先、10–15 MB 仅最小合格副本、>15 MB 跳过、1 GiB 缓存）。`CloudSecret.cs` 负责旧版 Wallhaven Key 的 DPAPI 兼容与 HTTPS/主机白名单/重定向/流式大小限制下载；Wallhaven SFW 已不需要 Key，新界面不再写入 Key。
- **适配器**：`CloudAdapters.cs` 仅两家官方 HTTPS 端点，固定 User-Agent；Commons 读 `extmetadata` 必须明确自由许可并剥 HTML；标签查询 `gsrlimit=50` 并带 `filew:><max(1920,targetWidth)-1` 服务端宽度过滤（本地仍校验原图宽 ≥ `max(1920, targetWidth)`）；CirrusSearch 以 HTTP 200 返回 `cirrussearch-too-busy-error`/timeout/backend-fail 时在适配器内最多 5 次退避重试，仍失败抛 429 `search_busy`；Wallhaven 始终 `purity=100`、`atleast=<max(1920,targetWidth)>x1080`、`ratios=landscape`、第一页，并过滤 `w < needW`，`Tags` 含 popular 时 `sorting=toplist&topRange=1M&order=desc`，否则 `sorting=random`（避免反复拿到同页同系列重配色）；Key 只放 `X-API-Key` 请求头（界面不再采集）。修改端点/字段只动适配器，不散入主流程。
- **缓存/隐藏**：`CloudStore.cs` 的 `CloudCache` 管 `AppPaths.DataDir/cloud-cache/`（`index.tsv`、`skipped.tsv`、每源子目录、可读文件名、`.part` 原子改名）；`CloudHiddenStore` 独立存 `hidden.tsv`（配置保存/清缓存/取消订阅/卸载都不得删）。淘汰顺序：retired → 非近期已看过 → 近期已看过 → 新鲜；当前显示与 10 分钟 pin 永不动，淘汰触发 `EntryEvicted` 由 `MainForm.Cloud.cs` 在 UI 线程同步清历史/重做引用。清缓存保留当前与 pin；取消订阅把当前/保留文件标 `retired`，下次成功切换回收。
- **调度**：`CloudService.cs` 单后台循环串行下载、只保留一个连接、空闲不发请求；失败静默退避 30s/1m/5m/15m/30m（测试可覆盖），401 停到编辑/启用，429 守 `Retry-After`，空结果停到编辑/启用；**云路径禁止调用 `NotifyBalloon` / `ShowBalloonTip` / `MessageBox`**。`UpdateSource` 比较 `Kind/Query/Categories/Tags`：criteria 变化时取消该源在途下载并 `CloudCache.PurgeSourceEntries`（删除该源全部非 current/non-pinned 缓存文件、含 fresh 与 consumed；current/pinned 标 `retired`；保留 `skipped` 记忆——与 `RemoveSource` 不同），随后立即按新条件补货；`FetchForSource` 在搜索返回后与每次下载前用 `SourceStillCurrent` 校验配置快照，丢弃改标签前发起搜索的旧候选。下载校验通过后算 `ThumbCache.PerceptualHash`（64-bit 9×8 亮度 dHash，纯色/失败为 0），若与缓存中任一已存 `CloudCacheEntry.VisualHash` 的汉明距离 ≤ `CloudRules.SimilarVisualDistance`(10) 则删 `.part` 并 `MarkSkipped(...,"similar")`，用来越过 Wallhaven 同图不同配色的重传；索引末尾追加第 22 字段 VisualHash，旧条目缺省 0。`OnApplied` 在壁纸真正落地后标 `consumed`、更新当前保护集合并唤醒补货；失败不消费。TestHooks 可注入假适配器/预算/时钟，生产为 null。
- **选图接入**：`MainForm.BuildRotationPool` 把启用云源的 `fresh` 本地缓存文件并入本地池；`ManualPicked` 非空时云源不参与；本地+新鲜为空时才用已看过云缓存兜底。云端排序用作品发布时间（缺省下载时间），成功仍只走 `ApplyOnWorkerThen → CommitApplied` / 独立模式 `CommitIndependentSuccess`。`/cloudprobe [kind] [tag,tag...] [targetWidth]` 是沙箱内真实图源探针：用与界面相同的 `CloudTopics` 标签映射构造查询并打印 `count/minWidth/首条`（无参数保持旧默认）。
- **界面**：`MainForm.cs` 壁纸源页页头两个按钮（次 `添加文件夹`、主 `订阅壁纸源`），`SourceList` 在本地下方追加同高云行（开关、仅源名称 `DisplayName()` 不显示标签、常规字体状态、靠右就绪数字；无编辑/垃圾桶按钮，整行点击即开关），`PageStack` 跳过隐藏卡片；云壁纸缓存卡片（`ProgressBar` 只读容量/已用/就绪/清理按钮）放在常规页「配置与日志」与「软件更新」之间，仅在存在订阅时显示（`RefreshCloudUi` 切换可见后调 `generalPage.RefreshLayout()`）。`CloudSourceForm.cs` 是单页自绘无边框模态：上半区「启用的标签」8 个多选 `CloudChip`（热门/自然风景/动物/天文/建筑/城市/海洋/花卉，`LayoutChips` 按本地化标签宽度自动换行，弹窗高度随换行后的底部动态撑开），下半区「启用的壁纸源」2 个复选 `CloudPickRow`（Wikimedia Commons / Wallhaven；NASA 源已移除；行内标题仍是带下划线+外链图标的官网链接，测试模式只记 `TestHooks.LastOpenedCloudUrl`），底部仅 `取消` 与 `保存订阅配置`；无图源选择页/分段/文本框等二次配置。首次打开（无订阅）默认 8 个标签全勾且 2 个源全勾；已有订阅时按启用源回填标签与勾选。提交校验「至少一个源 + 至少一个标签」；`MainForm.ApplyCloudFormResult` 按源对齐：每个勾选源复用/新建唯一订阅并写 `Tags/Query/Categories`、取消勾选的源仅 `SetEnabled(false)` 暂停并保留缓存、同源重复行合并取消，随后 `Config.Save`（失败沿用 dirty/页脚重试）并刷新行/缓存卡片/计时器。`CloudConfirmForm` 同样自绘确认清缓存。`CloudService.StateChanged → SafeUi → RefreshCloudUi` 保持行状态与缓存卡片实时。模态专注模式：`Shim.Form.ShowDialog` 把 owner 与对话框临时置顶，给 owner 挂半透明黑色遮罩子窗（`WallpaperChangerModalScrim`，随 owner 移动/缩放、隐藏）并把对话框压在遮罩正上方，其他程序窗口无法插到两者之间；关闭后销毁遮罩、恢复 owner 置顶状态、启用 owner 并通过 `Win32.ForceForeground` 把前台焦点还给主窗，×/取消/Esc/提交都走同一路径。专注窗口 = `ShowDialog(owner)` 打开的模态窗体（更新提示、云订阅、清缓存确认、每屏壁纸源、手动选择器）：无边框弹窗经 `WallpaperChangerFocusWindow` 窗口类（`CS_DROPSHADOW`）获得阴影，主窗由遮罩变暗；非模态下拉/悬浮提示保持无阴影。`DisplaySourceForm` 也走 `ShowDialog(this)`（别用 `Show()`），在 `OnLoad` 按 `Owner` 居中。

## 扫描 / 缩略图

- `ImageScanner`：扩展名白名单 + Hidden/System 跳过 + 逐文件魔数校验；`Scan` 无缓存每次全量读盘；`StartSourceCounts` 用 `countGeneration` 丢过期结果，其余无取消。
- `ThumbCache`：键 `SHA256(path|len|mtimeUtc.Ticks|WxH)` 前 16 字节 + `.png`，**无版本号**（改算法需换目录或并入版本）；prune 最多每 7 天一次，>400 MB 按 mtime 删到 75%，无访问 LRU。
- 防解压炸弹：`SourceSizeAllowed` 限 50 MP（`MaxSourcePixels`），先用 WIC 只读文件头（`TryGetSourceSize`），超限走 WIC 降采样；**别挪到 `Image.FromStream` 之后**。目录硬编码 `%LocalAppData%\WallpaperChanger\thumbs`，不跟便携模式。

## 热键 / 历史（`HotkeyManager.cs`、`MainForm.cs`）

- `Set(next, prev)` 先 `Unregister()` 再注册；每个数字同时注册主/小键盘 `Ctrl+数字`，任一成功即成功；id 布局 `[next|prev][main|pad]`。
- 注册时机：构造尾部 `ApplyHotkey()` + **每次 `OnHandleCreated`**（DPI 变化重建句柄）。失败 `SetStatus(problem)` 显示页脚 8 秒自清。
- 历史：`history`（≤300）与 `forward` 重做栈；`PrevWallpaper` 取 `history[Count-2]` 并把离开那张压 `forward`，`NextWallpaper` 命中 `forward` 就 redo；**自动轮换一定 `forward.Clear()`**。
- 切换动效：历史 filmstrip 的 5 格窗口跟随当前项（`MainForm.HistoryWindowHi`），窗口内只滑 safelight 环，连按 prev/next 越过窗口才滚一格（旧图在左、当前在右，下一张从右边缘挤入、上一张从左边缘挤入，离开瓦片从对侧滑出并释放图片；`HistoryList.SetRows` 按文件名匹配、从当前 slot 重定向，连点不跳）。预览 `PreviewBox` 用羽化渐变带（`ImageAttributes` alpha 分片）沿 `sweepDir` 揭示新图，连点从当前进度续走；`Motion.Reduced` 或不可见时全部直接落位，不跑定时器。

## 自动更新（`Updater.cs` + 常规页「软件更新」卡片）

- 镜像只搬安装包：直连 → `ghfast.top` → `gh-proxy.com` → `ghproxy.net` → `ghproxy.site`，每个 `Range` 6 秒探测、整包读 30 秒；`.part` 双校验才改名，已校验复用，清旧 Setup。仅安装版静默安装（`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS`，退出后 `.iss [Run]` 拉起）；便携或缺摘要/大小只给下载页。
- `StartUpdateAutoCheck()` 延迟 4 秒，`DiagnosticRun` 不跑；新版且 `!=SkipVersion` 弹 `UpdatePromptForm`（托盘也弹）；跳过写 `skip_version=`，稍后保持 Available；手动检查只显卡片。**`ApplyTexts()` 必须调 `RenderUpdateCard()`**（`/updatewindow` 三语看）。

## 路径 / 日志 / 自启

- `AppPaths.DataDir`：**Program Files / Program Files (x86) / Windows 底下一律不用 exe 目录**（`InProtectedRoot`，提权也拒绝）；否则探测 exe 目录可写（`.wc_write_test`）→ 便携模式，再否则 `%LocalAppData%\WallpaperChanger`。ini 与日志都在此；`.iss` `[Run]` 带 `runasoriginaluser` 是第二道保险。
- `Log.Write` 追加写、`lock` 串行，异常全吞。
- 自启 = 启动文件夹 `WallpaperChanger.lnk`。判定走 `AutoStartHelper.AutoStartPointsHere()`（只认指向当前 exe、参数 `/tray` 或空），**别改回 `AutoStartExists()`**（只看存在会改指真实 Startup lnk）。`SetAutoStart(enable,minimizeToTray)` 经短命 helper `/lnkset <lnk> <exe> minimize|show` 写，参数没变不碰 lnk；测试用 `AutoStartHelper.lnkPathOverride`。General 首卡 `swAutoStart` + 依赖 `swStartTray`，`SyncStartTrayEnabled()` 置灰保留勾选。启用态预览 `/dpiwindow <dpi> <png> 2 light - zh on`（`on`/`on-off` 只预览）。

## NativeAOT / Shim 要点

- **COM 一律手写 vtable**（`CoCreateInstance` + 函数指针；AOT 不支持 `Marshal.GetObjectForIUnknown` / `Activator.CreateInstance(Type.GetTypeFromCLSID(...))`）：DesktopWallpaper 用 `CLSCTX_LOCAL_SERVER=4`；`Shim\Dialogs.cs` `FolderBrowserDialog` 走 `CLSID_FileOpenDialog`/`IFileOpenDialog` `CLSCTX_INPROC_SERVER=1`；`AutoStartHelper` 用 `CLSID_ShellLink` + `IShellLinkW` + `IPersistFile`。别退回 RCW / `GetTypeFromProgID` / `InvokeMember`。
- **重型工作隔离子进程**：`Helpers.SelfHost.Create` 启自身（JIT 自动带 dll 参数）；`/lnkcheck`、`/lnkset`、`/thumb <w> <h> <path>` 走短命子进程，把 WIC/JPEG 重缓冲和 WebP codec 栈留在子进程，主进程只读缓存 PNG。详见 `docs\aot-OOP-REPORT.md`。
- **安装器退出**：`Shim\Control.cs` `WndProc` 处理 `WM_QUERYENDSESSION`（返回 1）、`WM_ENDSESSION`（wParam≠0 → `Application.Exit()`）；`.iss` `CloseApplications=force` / `RestartApplications=no` 只管升级；卸载 `[Code]` 强杀 `{app}` 进程等 signaled，失败中止。
- **DllImport 坑**：`SetViewportOrgEx`、`IntersectClipRect` 在 **gdi32.dll**（不是 user32）；`Control.Dock=Fill` 依赖 `OnLayout` 重摆；`Form.OnHandleCreated` 必须调基类（否则 `MainForm.ApplyHotkey()` 拿不到句柄）。
- **跨屏 DPI**：`WM_DPICHANGED` 先把新 DPI 写到整棵子树（`SetDescendantDpi`）再 `OnDpiChanged → SyncToCurrentDpi → LayoutChrome`，否则同步布局用旧 `DeviceDpi` 算出的缓存矩形（`NavRail` 行/暂停卡、`TitleBar` 窗口按钮、`StatusBar` 保存按钮）会和换过字体的绘制错位；`NavRail`/`TitleBar`/`StatusBar` 另在 `OnDpiChangedAfterParent` 重跑 `LayoutChildren()` + `Invalidate()`。只在 `OnSizeChanged` 重算缩放的控件在纯 DPI 变化（窗口尺寸恰好不变时）会保持旧比例。

## 悬浮提示 / 默认值与重置

- `UiKit.cs` `HoverTip`：分层点击穿透、`WS_EX_NOACTIVATE` 的提示窗口；8×4 内边距、圆角 8、`MenuBack` 卡片 + 轻阴影、12 号字；锚点为控件/行矩形（下方 8px，放不下翻上方并夹进工作区），>48 字符或超 360px 折行；静止达到 `SPI_GETMOUSEHOVERTIME` 才显示，移动超 `SM_CXDRAG/SM_CYDRAG` 重新计时。`Application` 消息泵收到点击/滚轮/按键先 `HoverTip.HideAll()`；`Form.ShowDialog`、`KitDropdown.Open`、`ShowPage`、宿主移动/失活/关闭也会隐藏；`HideHint` 的淡出有 30ms 看门狗兜底，保证不会永久停留。`WC_DIAG_TIP` 下跳过延迟便于诊断截图。
- 默认值唯一来源 `Config.ConfigDefaults`（字段初值、`Load` 回退、设置注册表共用）。`MainForm.Reset.cs` 的 `SettingRow` 注册表含 Get/Set/Default/Words/Scope/Card/PlateRow/FocusAfter；`RefreshResetUi()` 刷左侧 3px 强调条（`CardPanel.RowModified` / `GroupPlate.ApplyResetState`）、`ResetButton` 可用性与 hover 显示、计数与撤销行。`ResetButton` 平时透明但在 Tab/UIA 中，未修改行 `Visible=false`；tooltip 与右键/Shift+F10 菜单文案在 `Loc` 的 `gen.reset.*`。`ResetSetting` / `ResetAllSettings` / `UndoResetAll` 改内存后统一走 `SyncUiFromConfig()`（`loadingUi` 守卫 → 同步语言/主题/控件 → `RestartTimer` → 单次 `Config.Save()`）。重置全部只动 `Preference` 行，保留用户数据与 Windows 集成；确认框 `ResetConfirmForm` 经 `ShowDialog(this)` 自动获得专注窗口阴影与遮罩，`Config.ExportBackup` 把 ini 复制到 Downloads。

## 测试接缝

`--test-mode --test-ready-file <绝对路径>` 起隐藏的真实 `MainForm`，回环 HTTP + 令牌 + dry-run，不碰真实配置/桌面/启动项/热键；启动默认注入单台假显示器，`simulate.monitors` 可切成 1..4 台。协议、动作、隔离与扩展步骤见 `docs\test-mode.md`。旧 slash 诊断（`/cfgtest` 等）仍可用，均由 Main 统一沙箱；`/dpiwindow` 的 page 0..3 可用第 9 个参数 `independent` 预览多历史轨道。
