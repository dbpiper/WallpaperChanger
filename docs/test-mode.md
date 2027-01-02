# WallpaperChanger 测试模式（开发）

测试模式是**默认关闭、仅显式开启、仅回环、令牌认证、沙箱化**的进程内测试宿主：以真实隐藏的 `MainForm` 运行完整业务路径，通过本地 HTTP JSON 接收语义动作并返回状态快照，壁纸应用走 dry-run，不触碰真实配置、桌面壁纸、注册表、缩略图缓存、开机启动项或全局热键。

本文档是协议 v1 的人类可读基线；`native/WallpaperChanger/TestMode/TestOptions.cs` 中的协议版本、限制和退出码常量与本文一致（`tests/test_production_gate.py` 校验）。

## 启动参数

```text
WallpaperChanger.exe --test-mode --test-ready-file <绝对路径>
  [--test-sandbox-root <绝对目录>] [--test-seed-ini <绝对文件>]
  [--test-seed-scenes <绝对文件>] [--test-fixtures-dir <绝对目录>]
  [--test-port <0..65535>]
  [--test-max-runtime-ms <1000..3600000>]
```

| 参数 | 必填 | 默认 | 约束 |
|---|---|---|---|
| `--test-mode` | 是 | — | 必须是 `args[0]`（忽略大小写）；否则走正常生产入口 |
| `--test-ready-file` | 是 | — | 绝对路径；父目录存在且可写；目标不得已存在；干净退出时由宿主删除 |
| `--test-sandbox-root` | 否 | 系统临时目录 | 必须存在且为目录；宿主在其下新建唯一子目录 `wc-test-<pid>-<8hex>` |
| `--test-seed-ini` | 否 | 无（写入确定性基线 ini） | 常规文件、≤1 MiB；复制到沙箱 `WallpaperChanger.ini` 后加载；原文件不改；其中所有 `folder=`/`picked=`/`disabled=`/`last_applied=` 路径必须在允许根内 |
| `--test-seed-scenes` | 否 | 无 | 常规文件、≤1 MiB；复制到沙箱 `scenes.json` 后加载，用于验证跨进程重启后的场景状态（原文件不改） |
| `--test-fixtures-dir` | 否 | 无 | 必须存在且为目录；只读源图根，宿主不删除它，并加入允许路径根 |
| `--test-port` | 否 | `0`（临时端口） | `0..65535`；只绑定 `127.0.0.1` |
| `--test-max-runtime-ms` | 否 | `120000` | `1000..3600000`；到期触发受控关闭并退出 6 |

- 未知参数、重复参数、缺值、相对路径、非数字/越界数字 → 退出码 2。
- 测试模式不读取任何环境变量开关或令牌。
- 未传 `--test-seed-ini` 时的基线 ini：`language=zh`、`theme=light`、`interval_minutes=10`、`style=Fill`、`rotate_order=0`、`rotation_paused=0`、`auto_start=0`、`autostart_minimized=1`、`check_updates=0`、`recursive=1`、`sort=0`、`hotkey=-1`、`hotkey_prev=-1`。
- 沙箱目录写有归属标记 `.wc-test-sandbox`（`wc-test-v1:<pid>:<8hex>`）；清理前校验标记与目录名前缀，不匹配拒绝删除。

## 退出码

| 退出码 | 含义 |
|---|---|
| `0` | 收到 `POST /v1/shutdown`（或受控结束）并完成清理 |
| `2` | CLI 用法错误：缺 `--test-mode`/`--test-ready-file`、未知/重复参数、非绝对路径、数字非法或越界 |
| `3` | 前置条件失败：ready 文件已存在、父目录不可写、沙箱根/seed/fixtures 不合法、seed 超过 1 MiB、seed 中路径越界或不合法 |
| `4` | 监听绑定失败或 ready 文件写入失败 |
| `5` | 宿主未预期致命异常（含清理失败） |
| `6` | `--test-max-runtime-ms` 到期，受控关闭并清理 |

## ready 文件

监听已绑定、`MainForm` 已构造且句柄已创建后，宿主以「临时文件 + `File.Move`」原子写入 ready 文件（UTF-8 无 BOM）：

```json
{"protocol":1,"pid":23456,"port":51873,"token":"<64位小写hex>","dataDir":"C:\\Users\\me\\AppData\\Local\\Temp\\wc-test-23456-ab12cd34","fixturesDir":null,"version":"3.0.3","startedAt":"2026-12-22T08:00:00.000Z"}
```

- `protocol` 固定为 `1`（与 URL 主版本 `/v1` 同时匹配）。
- `token` 是启动时随机生成的 32 字节令牌（64 位小写十六进制），只写入 ready 文件；不要记录或分享它。
- `dataDir` 是本次沙箱目录，配置、日志和缩略图都在其中；`fixturesDir` 为 `--test-fixtures-dir` 或 `null`。

## HTTP 约定

- 服务端用 `TcpListener(IPAddress.Loopback, port)` 监听 `127.0.0.1`，不绑 `0.0.0.0` 或 IPv6；HTTP/1.1，每连接一个请求，响应带 `Connection: close`。
- 限额：请求行 ≤ `8 KiB`，请求头 ≤ `16 KiB`，请求 body ≤ `64 KiB`；读/写/总超时 `5 秒`；并发连接上限 `8`，超限返回 `503 server_busy`（先短暂排空请求再关闭，避免 RST 吞掉响应）。
- 认证：除 `/v1/health` 等所有路由都要求 `Authorization: Bearer <token>`（`Bearer` 大小写不敏感，令牌常量时间精确比较）。缺失、错误或在 URL 查询参数中携带令牌一律 `401 unauthorized`。**认证先于路由和 body 解析**。
- POST 必须带 `Content-Type: application/json`（允许 `application/json; charset=utf-8` 等参数，否则 `415 unsupported_media_type`），必须带 `Content-Length`（`Transfer-Encoding` 或缺少长度 → `400 bad_request`），body 超 64 KiB → `413 payload_too_large`，非合法 JSON → `400 bad_json`。
- 响应头固定包含 `Content-Type: application/json; charset=utf-8`、`Cache-Control: no-store`、`X-Content-Type-Options: nosniff`；**不发送任何 CORS 头**，不支持浏览器跨域访问。
- 错误统一格式：

```json
{"ok":false,"error":{"code":"invalid_argument","message":"unknown control id","field":"target"}}
```

`error` 可能额外带 `field` 或 `activeActionId`。客户端应以 HTTP 状态码和 `error.code` 断言，不要依赖 `message` 文案。

### 错误码

| HTTP | `error.code` | 触发 |
|---|---|---|
| 400 | `bad_request` | 请求行/头/查询非法、请求体缺 `Content-Length`、带 `Transfer-Encoding` |
| 400 | `bad_json` | POST body 不是合法 JSON |
| 401 | `unauthorized` | 缺令牌、错令牌、`?token=` 查询参数带令牌 |
| 404 | `not_found` | 未知路由；`scene.*` / `scene.formOpen` 指定的场景 id 不存在 |
| 404 | `unknown_action` | 动作名不存在 |
| 404 | `unknown_action_id` | `/v1/actions/{id}` 不存在或已被淘汰（只保留最近 64 条） |
| 405 | `method_not_allowed` | 方法不匹配（响应带 `Allow` 头） |
| 409 | `busy` | 已有异步 job 运行或 `MainForm` 正忙（`error.activeActionId` 指向当前 job） |
| 409 | `control_disabled` | 控件处于禁用状态（如 `general.startMinimized`） |
| 409 | `not_on_visible_page` | `ui.*` 目标不在当前页 |
| 409 | `duplicate_source` | `sources.add` 添加已在列表中的源 |
| 409 | `default_protected` | `scene.delete` 删除默认场景（或未知保护操作） |
| 409 | `form_open` / `no_form` | `scene.formOpen` 时已有场景弹窗 / 未打开场景弹窗却操作 `scene.form*` |
| 413 | `payload_too_large` | POST body 超过 64 KiB |
| 415 | `unsupported_media_type` | POST 的 `Content-Type` 不是 JSON |
| 422 | `invalid_argument` | 参数缺失/类型错误/越界、未知控件、非法索引/模式等 |
| 422 | `source_not_found` | `sources.remove` / `sources.setEnabled` 找不到源 |
| 422 | `path_not_allowed` | 路径越界、经过重解析点、带 ADS、结尾空格/点等 |
| 422 | `hotkey_rejected` | 热键冲突或校验拒绝（配置已回滚） |
| 422 | `validation_failed` | `scene.create/update/formSave` 校验失败：名称非法/重名、无可用源、触发器自身矛盾或与既有场景冲突（`message` 为具体错误/冲突文案） |
| 422 | `default_protected` | `scene.update` 试图给默认场景改名或加触发器 |
| 422 | `not_in_options` | `scene.formBind` 传入的 token 不在弹窗草稿启用的源里 |
| 500 | `save_failed` | `manual.set` 保存配置失败 |
| 500 | `internal_error` | 宿主内部异常（message 固定文案，细节只写脱敏日志） |
| 503 | `server_busy` | 并发连接超过 8 |

异步 job 自身失败不是 HTTP 错误：`POST /v1/actions` 返回 200，`action.status` 为 `failed`，`action.error.code` 为 `apply_failed` 或 `no_pictures`。

## 端点

| 方法与路径 | 语义 |
|---|---|
| `GET /v1/health` | `200 {"ok":true,"protocol":1,"pid":...,"version":"...","uiAttached":true}` |
| `GET /v1/state?sinceRevision=N&waitMs=M` | 返回状态快照。`waitMs` 默认 0、范围 0..30000；给出 `sinceRevision` 且 `waitMs>0` 时，长轮询到 `revision > sinceRevision` 或超时后返回 `200` 当前快照（不返回 304） |
| `POST /v1/actions?waitMs=M` | body 为 `{"name":"...","args":{...}}`；`waitMs` 默认 5000、范围 0..30000。同步动作在 UI 线程执行完返回 `200`（若该动作真正切换了场景并启动了壁纸切换，会等这次切换结束后再返回最终状态）；job 动作在期限内完成返回 `200`（`completed`/`failed`），超时返回 `202`（`running`） |
| `GET /v1/actions/{id}` | 返回动作记录（`id` 形如 `act-000001`）；状态 `running` / `completed` / `failed`；只保留最近 64 条 |
| `POST /v1/shutdown` | 先回 `200 {"ok":true,"shuttingDown":true}`，再在 UI 线程停止消息循环并清理；幂等；进入关闭后拒绝新请求（直接关闭连接） |

动作成功响应示例：

```json
{"ok":true,"action":{"id":"act-000001","name":"ui.select","status":"completed","error":null,"result":{"target":"overview.interval","index":2}},"state":{"protocol":1,"revision":2,"...":"..."}}
```

job 超时响应示例：

```json
{"ok":true,"actionId":"act-000002","action":{"id":"act-000002","name":"ui.click","status":"running","error":null,"result":{"target":"overview.next"}},"state":{"protocol":1,"revision":2,"rotation":{"busy":true,"...":"..."},"...":"..."}}
```

job 完成后 `GET /v1/actions/act-000002` 示例：

```json
{"ok":true,"action":{"id":"act-000002","name":"ui.click","status":"completed","error":null,"result":{"target":"overview.next","applied":true,"path":"<fixture>\\a.png","style":"Fill"}},"state":{"...":"..."}}
```

- `page.show` 是唯一页面切换入口（调用 `MainForm.ShowPage(index)`，同步），页面 0=概览、1=壁纸源、2=显示器配置、3=场景、4=常规（常规固定最底）。只有一台活动显示器时页面 2 会被拒绝并留在页面 0（`state.ui.page` 以实际页面为准）。
- job 动作只有 `ui.click` 的 `overview.next` / `overview.prev`。同一时刻只允许一个 job；运行期间再发 job（或 `MainForm` 自身 busy）返回 `409 busy` 并带 `activeActionId`。
- 无 SSE/WebSocket 推送：异步任务用 `waitMs` 长轮询 + `GET /v1/actions/{id}` + `GET /v1/state?sinceRevision&waitMs`。
- 长轮询只保证返回「截止时最新状态」，允许合并中间瞬态；`revision` 从 1 起，每次状态指纹（不含 `revision` 自身）变化才自增。

## 状态快照

`GET /v1/state` 与动作响应里的 `state` 结构如下（字段只增不改；客户端应忽略未知字段）：

```json
{
  "ok": true, "protocol": 1, "revision": 5, "pid": 23456, "version": "3.0.3", "mode": "test",
  "dataDir": "C:\\...\\wc-test-23456-ab12cd34",
  "capabilities": {"tray": false, "globalHotkeys": false, "updateNetwork": false, "nativeDialogs": false},
  "ui": {
    "visible": false, "page": 0,
    "pageTitles": ["", "壁纸源", "显示器配置", "场景", "常规"],
    "labels": {"manualBadge": "关闭", "pauseMenu": "暂停轮换", "colorSlideVisible": false, "colorRhythmVisible": false, "colorDimVisible": false},
    "preview": {"hasImage": false, "caption": ""},
    "status": {"main": "...", "sub": "...", "notice": "", "isError": false}
  },
  "config": {
    "folders": [], "disabledFolders": [], "manualPicked": [],
    "style": "Fill", "intervalMinutes": 10, "rotateOrder": 0, "rotationPaused": false,
    "autoStart": false, "autoStartMinimized": true, "checkUpdates": false, "aspectAware": false,
    "colorMode": false, "colorSlide": false, "colorRhythm": true, "colorDim": true,
    "language": "zh", "theme": "light", "sortPicker": 0,
    "hotkey": -1, "hotkeyPrev": -1, "recursive": true, "lastApplied": ""
  },
  "rotation": {"timerEnabled": false, "railRotating": false, "busy": false, "nextSwitchAt": null},
  "sources": [{"path": "C:\\...\\fixture", "enabled": true, "count": 3, "pending": false}],
  "manual": {"enabled": false, "count": 0},
  "history": {"current": null, "entries": [], "forward": []},
  "apply": {"mode": "dry-run", "behavior": {"mode": "success", "delayMs": 0}, "attempts": 0, "last": null}
}
```

- `capabilities` 恒为全 `false`：测试模式禁用真实托盘、全局热键、更新网络与原生对话框。
- `ui.visible` 恒为 `false`（窗口隐藏）；`page` 为 0..4；`pageTitles` 五页，`pageTitles[0]` 为空字符串。
- `ui.preview` 是概览页当前壁纸预览框的真实状态：`hasImage` 仅在预览持有已解码位图时为 `true`；`caption` 为当前历史条目的文件名，无历史时为空字符串。预览位图或标题变化时推进 `revision`。
- `sources[].count` / `pending` 来自真实源列表的后台计数；计数未完成时 `pending=true`，完成后 `false`。
- `rotation.nextSwitchAt` 仅在计时器启用时返回带本地偏移的 ISO8601 时间，否则为 `null`。
- `apply.mode` 恒为 `dry-run`；`behavior` 为 `simulate.apply` 设置的故障注入参数；`attempts` 包含失败尝试；`last` 为 `null` 或 `{"path":"...","style":"Fill","ok":true,"at":"<ISO8601 UTC>"}`。
- `history.current` 为当前主显示器历史壁纸路径或 `null`；`entries` / `forward` 为主显示器轨道的历史/重做栈。
- `config.displayMode` / `displayUpdate` 为 0 共用/独立、0 同时/依次；`config.displayNext` 是依次更新的下一台显示器 id；`config.monitorLastApplied` 是 `monitorId -> path` 的续走游标。
- `displays` 为活动显示器快照：`count/available/navEnabled/cards/historyTracks` 和 `items`（`id/primary/width/height/current/lastApplied/history/forward`，以及 `sources`（该屏绑定的源目录）/ `bindText`（壁纸源按钮文案）/ `bindEnabled`（按钮是否可用，共用模式下为 `false`））。测试宿主默认注入 1 台假显示器，`simulate.monitors` 可切换 1..4 台；`historyTracks` 在共用模式为 1，独立模式等于显示器数。
- `apply.calls` 依次记录每次 dry-run 写入（`monitor`、`path`、`ok`）；`last.monitor` 在逐显示器写入时出现。
- `cloud` 为云壁纸核心快照：`sources[]`（`id/kind/query/categories/tags/enabled/status/freshCount/readyCount/failureCount/lastError/nextRetryAt`，`status` 为 `disabled/fetching/ready/retry/rate_limited/invalid_key/empty/cache_full`）、`cache`（`usedBytes/reservedBytes/maxBytes/freshCount/consumedCount/entryCount`）、`entries[]`（来源/作品/标题/作者/许可/页面/尺寸/字节/SHA-256/相对与绝对路径/`state=fresh|consumed`/`retired`/`pinned`/时间戳）与 `hidden[]`（`hash/kind/workId/displayName/sourceName/localPath`）。无云订阅时为空列表、字节为 0，不创建云缓存目录。
- `cloud.ui` 为订阅界面快照：`subscribeText`、`lastOpenedUrl`（最近一次请求打开官网的 URL；测试模式只记录不外跳）、`cacheCardVisible`（有订阅时为 `true`，独立于隐藏测试窗口的 `Visible`）、`cacheUsedText`、`cacheReadyText`、`clearEnabled`、`cacheProgress`（0..1000）、`rows[]`（`id/name/status/count/enabled/warn`，与真实 `SourceList` 云行同源；`name` 只有源名称）、`formOpen`；单页订阅表单打开时 `form` 含 `submitText/selectedTags/tags[]/sources[]/errors`（`tags[]` 为 `token/label/selected`，顺序 `popular/nature/animals/astronomy/architecture/city/ocean/flowers`；`sources[]` 为 `kind/label/checked`；`errors` 含 `tags/sources`）。Wallhaven 使用公开 SFW 接口，界面与状态均无 API Key 字段。
- `scenes` 为桌面场景快照：`activeSceneId`（当前场景 id，默认场景恒为 `default`）、`lastSatisfied`（上次自动命中的场景 id，空=无）、`manualHold`（自动场景满足期间被手动切走）、`autoBase`（进入自动场景前的基线场景 id）、`timerEnabled`（5 秒自动评估器是否运行；测试模式恒为 `false`，用 `scene.tick` 驱动）、`env`（`scene.simulate` 注入的 `now/exe/power`，`null`=读真实来源）、`list[]`（按默认场景第一行 + 文件顺序：`id/name/isDefault/current/drift/warn/canDelete/menuActivateEnabled/menuActivateTooltip/menuDeleteEnabled/menuDeleteTooltip/triggerSummary/badges[]/warnings[]/details[]/snapshot/triggers`，其中 `snapshot` 含 `style/intervalMinutes/rotateOrder/aspectAware/colorMode/colorSlide/colorRhythm/colorDim/displayMode/displayUpdate/sources[{key,on}]/displaySources[{monitorId,sources[]}]`，`triggers` 含 `combine/conditions[{type,days,start,end,exe,state}]`，`details[]` 为 `label/text/warn` 的只读详情行）、`tray[]`（托盘一级菜单顶部平铺的场景项 `text/checked/toolTip`）、`traySeparatorIndex`（场景列表与原有托盘功能之间分隔线在托盘菜单 `Items` 中的索引；有场景时等于 `tray` 长度）、`form`（未打开场景弹窗时为 `null`；测试模式下 `scene.formOpen` 打开非模态同一 `SceneForm`，含 `isDefault/isNew/name/combine/submitted/resultName/resultId/errorText/snapshot/conditions[]/bindOptions[{monitorId,tokens[]}]`）。`scene.formBind` 的按屏壁纸源选择器走解耦后的 `DisplaySourceForm` 草稿上下文：`bindOptions` 只含草稿中启用的源，勾选只改弹窗草稿 `snapshot.displaySources`，不改 `Config`/ini。

## 语义控件 ID

`ui.click` / `ui.select` / `ui.toggle` 使用以下语义 ID；`ui.*` 要求控件所属页等于当前页（overview=0、sources=1、display=2、scenes=3、general=4），否则 `409 not_on_visible_page`。切换页面用 `page.show`。场景页控件不提供通用 `ui.*` 目标，统一走 `scene.*` 领域动作。

| 语义 ID | 真实控件/字段 | 允许操作 |
|---|---|---|
| `overview.preview` | `nowPreview` | state-only |
| `overview.prev` / `overview.next` | `btnPrev` / `btnNext` | `ui.click`（异步 job，走 `FlatButton.PerformClick()`） |
| `overview.style` | `cmbStyle` | `ui.select`，index 0..5（Fill/Fit/Stretch/Tile/Center/Span） |
| `overview.interval` | `cmbInterval` | `ui.select`，index 0..7（1/5/10/30/60/360/720/1440 分钟） |
| `overview.order` | `cmbOrder` | `ui.select`，index 0..2（random/newest/oldest） |
| `overview.history` | `histList` | state-only（内容见 `history`） |
| `sources.list` | `srcList` | 行级操作只用 `sources.*` 领域动作 |
| `sources.add` | `btnAddFolder` | **不可 `ui.click`**（原生文件夹对话框）；用动作 `sources.add` |
| `sources.recount` / `sources.allOn` / `sources.allOff` | `btnRecount` / `btnAllOn` / `btnAllOff` | `ui.click`（同步；recount 触发后台计数，轮询 state） |
| `sources.subscribe` | `btnSubscribe` | `ui.click`（真实按钮；测试模式打开非模态的同一 `CloudSourceForm` 供 `cloud.ui*` 驱动，不阻塞消息循环） |
| `sources.clearCache` | `btnClearCache`（常规页缓存卡片上的「清理缓存」） | `ui.click`（同步；缓存为 0 时 `409 control_disabled`；测试模式跳过确认弹窗直接执行真实清理按钮路径） |
| `sources.manualPick` | `btnManualPick` | **不可 `ui.click`**（模态选择器）；用动作 `manual.set` |
| `sources.manualBadge` | `lblManualBadge` | state-only（`ui.labels.manualBadge`） |
| `general.autoStart` | `swAutoStart` | `ui.toggle`（真实 `CheckedChanged`；只写沙箱 ini，不写 `.lnk`） |
| `general.startMinimized` | `swStartTray` | `ui.toggle`（`Enabled=false` 时 `409 control_disabled`） |
| `general.theme` | `segTheme` | `ui.select`，index 0..1（light/dark） |
| `general.language` | `cmbLang` | `ui.select`，index 0..2（zh/en/ja） |
| `general.hotkeyNext` / `general.hotkeyPrev` | `keyNext` / `keyPrev` | 用动作 `hotkey.set` 写入；不模拟按键捕获 |
| `general.configPath` | `lblCfgPath` | state-only |
| `general.openConfigFolder` | `btnOpenFolder` | **不可 `ui.click`**（会启动 explorer.exe） |
| `general.updateCheck` | `swUpdateCheck` | `ui.toggle`（仅持久化偏好，不联网） |
| `general.aspectAware` | `swAspectAware` | `ui.toggle`（屏幕比例感知开关，写沙箱 ini 的 `aspect_aware=`） |
| `general.colorMode` | `swColorMode` | `ui.toggle`（色彩作息总开关，写 `color_mode=`；关掉时下方子项卡片隐藏） |
| `general.colorSlide` | `swColorSlide` | `ui.toggle`（色彩滑行子项，写 `color_slide=`） |
| `general.colorRhythm` | `swColorRhythm` | `ui.toggle`（昼夜节律子项，写 `color_rhythm=`；`color_mode=0` 时卡片隐藏） |
| `general.colorDim` | `swColorDim` | `ui.toggle`（夜间压暗子项，写 `color_dim=`；`color_mode=0` 时卡片隐藏） |
| `general.updateCheckButton` / `general.updatePrimary` / `general.updateLink` | 更新按钮 | **不可 `ui.click`**（网络/安装/外链） |
| `display.mode` | `segDisplayMode` | `ui.select` 0=共用 / 1=独立；单屏或 `Span` 时禁用 |
| `display.update` | `segDisplayUpdate` | `ui.select` 0=同时 / 1=依次（每次下一张/上一张只操作一台，按显示器顺序循环）；仅独立模式可用，禁用时返回 `409 control_disabled` |
| `nav.rail` / `status.bar` / `title.bar` | `rail` / `footer` / `bar` | state-only（暂停用 `rotation.togglePause`） |

对 `sources.add`、`sources.manualPick`、`general.openConfigFolder`、更新按钮或未知 ID 调 `ui.click` 返回 `422 invalid_argument`（`field:"target"`），不会打开对话框、启动外部程序或联网。

## 动作

`POST /v1/actions` 的 body 为 `{"name":"<动作>","args":{...}}`。领域动作不要求目标页可见。

| 动作 | args | 行为 / 结果 |
|---|---|---|
| `page.show` | `{"page":0\|1\|2\|3\|4}` | 调用真实 `ShowPage(page)`；越界 422 `invalid_argument`；page 2（显示器配置）在单显示器时留在 page 0 |
| `ui.click` | `{"target":"overview.prev\|overview.next\|sources.recount\|sources.allOn\|sources.allOff\|sources.subscribe\|sources.clearCache"}` | 仅接受这 7 个目标；`overview.next/prev` 是异步 job，其余同步 |
| `ui.select` | `{"target":"overview.style\|overview.interval\|overview.order\|general.theme\|general.language\|display.mode\|display.update","index":N}` | 校验页、启用状态与索引后设置真实控件 `SelectedIndex`，真实处理器写沙箱 ini；越界 422，禁用 409 `control_disabled` |
| `ui.toggle` | `{"target":"general.autoStart\|general.startMinimized\|general.updateCheck\|general.aspectAware\|general.colorMode\|general.colorSlide\|general.colorRhythm\|general.colorDim"}` | 翻转真实 `Checked` 并触发处理器；禁用 409 `control_disabled` |
| `rotation.togglePause` | `{}` | 调用 `TogglePause()`，写沙箱 `rotation_paused=`，更新计时器与文案 |
| `rotation.auto` | `{}` | 异步 job：调用真实 `AutoRotate()`（等同定时器触发，非手动），完成后返回；`rotation_paused=1` 时不动作 |
| `features.warm` | `{"paths":["<绝对文件>",...]}` | 对每个文件走真实缩略图流水线（测试进程内生成缩略图并计算特征），然后立即落盘 features.json；返回 `warmed`；路径须在允许根内且为文件 |
| `features.get` | `{"path":"<绝对文件>"}` | 读特征缓存（含 size/mtime 新鲜度校验）；返回 `found` 及 `w/h/bright/warm/sat` |
| `time.set` | `{"hour":0..23,"minute":0..59}` | 把色彩作息用的本地时间固定到今天的这个时刻（`ColorClock.FixedNow`），不依赖真实时钟；越界 422 |
| `time.clear` | `{}` | 取消固定时间，恢复系统本地时间 |
| `night.evict` | `{}` | 调用 `NightFilter.Evict()` 做一次夜间缓存 LRU 清理，返回剩余 `*.jpg` 数 `remaining` |
| `sources.add` | `{"path":"<绝对目录>"}` | 路径须在允许根内、存在且为目录；重复 409 `duplicate_source`；不存在 422 `invalid_argument`；越界/重解析点 422 `path_not_allowed` |
| `sources.remove` | `{"path":"..."}` | 不区分大小写匹配后移除；找不到 422 `source_not_found` |
| `sources.setEnabled` | `{"path":"...","enabled":true\|false}` | 单行启用/禁用并保存；找不到 422 `source_not_found` |
| `sources.setAll` | `{"enabled":true\|false}` | 全部启用/禁用并保存 |
| `manual.set` | `{"paths":["<绝对文件>",...]}` | `[]` 清除；每项须在允许根内、存在且为支持的图片；去重并忽略空项/空白项；保存失败 500 `save_failed`；之后 next 只从勾选池挑选 |
| `hotkey.set` | `{"next":-1..9,"prev":-1..9}` | 委托 `CommitHotkey`；测试模式只做逻辑校验和内存更新，不调用 `RegisterHotKey`；冲突/拒绝 422 `hotkey_rejected` 且配置回滚；越界/非整数 422 `invalid_argument`（`field` 为 `next`/`prev`） |
| `simulate.apply` | `{"mode":"success\|fail","delayMs":0..5000,"target":"<可选 monitorId>"}` | 设置 dry-run 行为（默认 `success`/0）；给 `target` 时只有该显示器的逐台写入失败，共用/全局写入仍全部失败；`delayMs` 模拟耗时；不影响生产引擎；非法参数 422 |
| `simulate.monitors` | `{"count":1..4,"sizes":[{"width","height"},...]}` | 替换测试进程的活动显示器为 N 台模拟屏并刷新拓扑；不读写真实桌面；越界 422。可选 `sizes` 每台一项（100..10000），省略时全部 1920x1080，用来模拟竖屏 |
| `display.setSources` | `{"monitor":"<monitorId>","paths":["<已启用的源目录或 cloud:<云源 id>>",...]}` | 设置该屏的壁纸源绑定（`paths` 为空数组 = 跟随全局），写沙箱 ini 的 `display_sources=`；本地文件夹路径与 `cloud:<id>` 云源 token 都须是已启用源；未知显示器 422 `invalid_argument`，非已启用源 422 `unknown_source` |
| `simulate.thumbnail` | `{"delayMs":0..5000}` | 仅测试：本进程每次缩略图生成在写盘前等待 `delayMs`（默认 0）；验证慢缩略图不阻塞 UI 线程；不改变预览内容；非法参数 422 |
| `simulate.cloud` | `{"kind":"commons\|wallhaven","failure":"offline\|unauthorized\|rate_limited\|server\|empty\|bad_json\|","items":[{"id","path","title?","author?","width?","height?","published?","licenseName?","fileSize?","declaredSize?","skipDeclaredCheck?","minimalQualified?","downloadError?"}],"retryDelayMs?","maxCacheBytes?","reserveBytes?}` | 仅测试：替换该图源的假目录/失败模式；每个 `path` 必须是允许根内的真实图片夹具；可选测试预算和退避覆盖；不访问真实图源 |
| `simulate.saveFailure` | `{"config":0..100,"scenes":0..100}` | 仅测试：让接下来 N 次 `Config.Save()` / `SceneStore.Save()` 返回失败（默认 0），用于验证回滚；返回设置的计数 |
| `cloud.subscribe` | `{"kind":"commons\|wallhaven","query?","categories?","key?}` | 订阅云源并写沙箱 ini；Wallhaven `categories` 为三位 0/1；`key` 用 DPAPI 加密保存，响应只返回 `keyUnreadable`，不返回 key |
| `cloud.update` | `{"id","query?","categories?","key?}` | 编辑已有订阅并立即重试；`kind/query/categories/tags` 变化时清掉该源旧缓存（保留当前/pin 与 skipped 记忆）并按新条件补货；找不到 422 `source_not_found` |
| `cloud.unsubscribe` | `{"id"}` | 取消订阅；非当前/非临时保留缓存删除，当前显示文件降级为 retired 孤立文件，下次成功切换后回收 |
| `cloud.setEnabled` | `{"id","enabled":true\|false"}` | 启停云源；停用保留缓存、不参与轮换，重新启用可复用就绪缓存 |
| `cloud.clearCache` | `{}` | 清理可删云缓存，保留当前显示和 10 分钟内临时保留文件；订阅保留并重新补货；返回 `freedBytes` |
| `cloud.pin` | `{"path":"<云缓存文件>"}` | 仅测试：模拟“在文件夹中显示”后的 10 分钟临时保留 |
| `cloud.hide` | `{"path":"<本地或云缓存文件>"}` | 加入全局隐藏记录（SHA-256/来源作品 ID/规范化本地路径）；云文件非当前/非保留时立即删除；当前图不撤下，重做栈同步移除 |
| `cloud.restoreHidden` | `{"index":N}` | 按当前隐藏列表索引恢复一条；越界 422 |
| `cloud.restoreAllHidden` | `{}` | 恢复全部隐藏记录 |
| `cloud.uiOpen` | `{"id?":N}` | 仅测试：用真实构造函数打开单页订阅表单（无 `id` 时按当前订阅回填，首次为默认值；`id` 不存在 422）；不进入模态循环 |
| `cloud.uiToggleTag` | `{"token":"popular\|nature\|animals\|astronomy\|architecture\|city\|ocean\|flowers"}` 或 `{"index":0..7}` | 点选/取消标签 chip；返回 `selected` 与 `selectedTags` |
| `cloud.uiToggleSource` | `{"kind":"commons\|wallhaven"}` | 勾选/取消壁纸源复选框行；返回 `kind` 与 `checked` |
| `cloud.uiOpenLink` | `{"target":"commons.title\|wallhaven.title"}` | 触发与真实点击相同的官网链接路径；测试模式只把 URL 写入 `lastOpenedUrl`，不启动浏览器；未知目标 422 |
| `cloud.uiSubmit` | `{}` | 点击「保存订阅配置」校验；失败返回 `submitted:false` 与字段错误且表单保留；成功按源对齐订阅（每个勾选源创建/更新一个启用订阅，取消勾选的源暂停保留缓存，同源重复行合并）、写 ini 并关闭测试表单；返回 `tags/kinds[]` |
| `cloud.uiCancel` | `{}` | 取消并丢弃表单，不写配置 |
| `cloud.uiToggleRow` | `{"id"}` | 通过真实 `SourceList` 云行开关路径启停并保存/刷新 |
| `scene.list` | `{}` | 返回 `activeSceneId`、`count` 与 `items[]`（`id/name/isDefault/current/triggerSummary`） |
| `scene.create` | `{"name":"...","snapshot?":{...},"triggers?":{...}}` | 走真实 `TryCreateScene`（不激活）；`snapshot` 省略时取当前配置快照，字段缺省沿用当前配置；`triggers.combine` 为 `all/any`；校验失败 422 `validation_failed`；成功返回 `id/name` |
| `scene.update` | `{"id":"...","name?":..,"snapshot?":..,"triggers?":..}` | 编辑用户场景（省略字段保留原值；`snapshot` 内缺省字段沿用原快照）；当前场景编辑后立即重新应用；默认场景（`"default"`）只允许改快照，改名/加触发器 422 `default_protected`；未知 id 404 `not_found`；校验失败 422 `validation_failed` |
| `scene.delete` | `{"id":"..."}` | 删除用户场景；当前场景先切回默认并应用默认快照；默认场景 409 `default_protected`；未知 id 404 `not_found` |
| `scene.duplicate` | `{"id":"..."}` | 复制场景（走真实 `TryDuplicateScene`，含快照与触发器，不激活）：名称按本地化的「新场景」及「新场景（1）」等递增；允许与源场景触发条件相同；未知 id 404 `not_found`；失败 422 `validation_failed`；返回 `id/name` |
| `scene.activate` | `{"id":"..."}` | 手动切换（等同托盘/场景菜单点击，必要时设置 `manualHold`；active 改变成功后触发一次新的壁纸切换并等到完成；对当前场景再次激活会重新应用其快照、覆盖实时修改并清除漂移提示，不额外切换壁纸）；未知 id 404 `not_found`；返回 `activeSceneId/lastSatisfied/manualHold` |
| `scene.validate` | `{"id?":..,"name?":..,"snapshot?":..,"triggers?":..}` | 只校验不写入；返回 `valid/nameError/sourceError/triggerError/firstErrorCondition/errors[]/conflicts[{sceneId,sceneName,message}]`；带 `id` 时排除该场景自身 |
| `scene.simulate` | `{"now?":ISO 或 {"date":"YYYY-MM-DD","hour":0..23,"minute":0..59,"second?":0..59} 或 null,"exe?":字符串或 null,"power?":"ac\|battery\|null"}` | 注入触发评估的时间/前台程序/电源来源（独立于色彩作息 `ColorClock`）；`null` 清空恢复真实来源；返回生效值 |
| `scene.tick` | `{}` | 跑一次自动触发评估器（`MainForm` 忙碌、场景弹窗打开、诊断模式下本轮延后）；触发切换场景时换一次壁纸并等到完成；返回 `activeSceneId/lastSatisfied/manualHold/autoBase` |
| `scene.formOpen` | `{"id?":"..."}` | 打开真实 `SceneForm`（省略 `id`=新建；测试模式为非模态同一构造，不阻塞消息循环）；已打开 409 `form_open`；未知 id 404 `not_found` |
| `scene.formClose` | `{}` | 关闭测试场景弹窗；未打开 409 `no_form` |
| `scene.formName` | `{"name":"..."}` | 把名称写入真实名称文本框（触发实时校验）；未打开 409 `no_form` |
| `scene.formSave` | `{}` | 走真实保存路径（校验/落盘/当前场景重应用）；失败 422 `validation_failed` 且弹窗保留、`state.scenes.form.errorText` 有错误；成功关闭弹窗并返回 `id/name`；未打开 409 `no_form` |
| `scene.formFillCurrent` | `{}` | 「从当前设置填入」：把实时配置快照字段刷进弹窗草稿（不改名称与触发器） |
| `scene.formBind` | `{"monitor":"<monitorId>","tokens?":["<快照启用源>",...]}` | 走解耦的 `DisplaySourceForm` 草稿上下文：`tokens` 省略=清空绑定；token 须在草稿启用源内否则 422 `not_in_options`；只改弹窗草稿，不写 `Config`/ini；返回 `options[]` 与更新后的 `bound[]` |

### 路径规则

- 所有路径先用 `Path.GetFullPath` 规范化；必须位于允许根内（沙箱目录或 `--test-fixtures-dir`，前缀匹配不区分大小写）。
- 拒绝任何祖先或自身为 `ReparsePoint`（junction/符号链接）的路径、`:` 备用数据流（ADS）、结尾空格或点的路径组件、非法字符、控制字符和 UNC 越界路径 → `422 path_not_allowed`（`field` 为 `path` 或 `paths`）。
- seed ini 里的 `folder=` / `picked=` / `disabled=` / `last_applied=` 路径以及 `display_last=` 解码后的路径不合法时，进程在创建窗口和 ready 文件前以退出码 3 拒绝并清理沙箱。

## 隔离与限制

1. **沙箱**：启动即在 `--test-sandbox-root`（默认系统临时目录）下创建唯一目录 `wc-test-<pid>-<8hex>`；配置、日志、缩略图都在其中。`--test-fixtures-dir` 只读，不会被删除。
2. **无真实副作用**：`WallpaperEngine.Apply`/`ApplyMonitor` 替换为 dry-run 记录器（不调用 SPI/COM/注册表），显示器拓扑默认使用 1 台假屏；场景数据只读写沙箱 `scenes.json`（不碰真实数据目录），5 秒场景评估器不启动（用 `scene.simulate` + `scene.tick` 驱动），场景弹窗在测试模式下非模态；`ThumbCache` 使用沙箱 `thumbs` 且进程内生成，不启动 `/thumb` 子进程；`AutoStartHelper` 不写/删真实 Startup `.lnk`；`HotkeyManager` 不调用 `RegisterHotKey`；托盘图标不可见且不弹气泡；不读取真实桌面壁纸；不发起更新网络请求；`sources.add`/`manual.set` 不打开原生对话框；`general.openConfigFolder` 不可触发。
3. **仅隐藏窗口**：真实 `MainForm` 以隐藏方式构造并运行消息循环，不抢前台、不移动光标；测试通过 UI 线程 `BeginInvoke` 串行调用控件/业务方法，不依赖鼠标坐标。
4. **限制**：不提供 UIA 无障碍树或浏览器 DOM 驱动，不支持坐标点击/键盘注入；不驱动原生模态对话框（文件夹选择、手动选择器、更新弹窗），逻辑由既有 `/pickertest` 等 headless 诊断覆盖；不提供跨机器访问、TLS 或 CORS；异步任务靠 `waitMs`、动作查询与状态长轮询；动作记录只保留最近 64 条，未认证请求不进入动作表；强杀进程无法执行 `finally` 清理，残留临时根目录由测试 harness 负责删除；监听端口随进程终止释放。
5. **日志脱敏**：沙箱日志不记录令牌、`Authorization` 头、请求体或原始 query；HTTP 错误响应也不回显令牌。

## 扩展

- 新增语义控件：在 `native/WallpaperChanger/TestMode/MainForm.TestAccessors.cs` 添加只读/语义方法 → 在 `TestState.cs` 暴露所需字段（如需）→ 在 `TestActions.cs` 的目标校验与 `UiClick`/`UiSelect`/`UiToggle` 分支接入 → 更新本文控件表与 `tests/`。优先复用真实控件属性/事件，不写绕过处理器的新 setter。
- 新增领域动作：在 `TestActions.Execute` 的 `switch` 增加分支，参数解析用现有 `TryString/TryInt/TryBool` 辅助，返回 `Error(status, code, message, field)` 或 `Success(json)`；涉及路径时用 `TestPaths.Validate`。同步动作在 UI 线程执行；需要等待真实异步流程的动作可在 `TestSession` 注册为 job。
- 新增副作用缝：只在副作用边界增加默认空/默认关闭的静态缝（参考 `TestHooks`）或用 `Program.TestMode` 守卫，保持生产默认路径不变。
- 协议兼容：v1 内只做增量（新增字段、动作、可选参数）；破坏性变更必须升级为 `/v2` + `protocol: 2`，并同步更新本文与测试。协议常量（`TestOptions.Protocol`、退出码、限额）必须与本文一致，否则 `tests/test_production_gate.py` 失败。

## 排查

- **ready 文件没出现**：看进程退出码（见上表）；5 时看沙箱日志里的异常类型名。
- **所有请求 401**：从 ready 文件读取 `token`，放到 `Authorization: Bearer <token>`；不要把令牌放 URL（`?token=` 也返回 401）。
- **`409 not_on_visible_page`**：先用 `page.show` 切到目标页；领域动作（`sources.*`、`manual.set`、`hotkey.set`、`rotation.togglePause`、`simulate.apply`）不受页面限制。
- **`409 busy`**：已有 job 在跑，读取 `error.activeActionId` 后轮询 `GET /v1/actions/{id}` 或 `GET /v1/state?sinceRevision=...&waitMs=...`。
- **`422 path_not_allowed` / seed 退出 3**：路径必须在沙箱或 `--test-fixtures-dir` 内，且不能经过重解析点、带 ADS 或结尾空格/点。
- **`500 save_failed`**：沙箱目录被外部占用或不可写；检查文件锁。
- **清理残留**：正常 shutdown、运行时限与可捕获的启动失败都会删除 ready 文件和带所有权标记的沙箱目录；强杀后请删除测试 harness 的临时根目录。
- **回归命令**：先构建 Debug：

```powershell
dotnet build native\WallpaperChanger\WallpaperChanger.csproj -c Debug -p:PublishAot=false --nologo
$env:WC_EXE = (Resolve-Path 'native\WallpaperChanger\bin\Debug\net8.0-windows\win-x64\WallpaperChanger.exe').Path
python -m unittest tests.test_test_mode_contract tests.test_test_mode_state tests.test_test_mode_actions tests.test_test_mode_apply tests.test_test_mode_domains tests.test_test_mode_isolation -v
```

发布门禁：

```powershell
dotnet publish native\WallpaperChanger\WallpaperChanger.csproj -c Release -r win-x64 -o "$env:TEMP\wc-release-gate" --nologo
$env:WC_RELEASE_EXE = "$env:TEMP\wc-release-gate\WallpaperChanger.exe"
python -m unittest tests.test_production_gate -v
```

## PowerShell 示例

示例 1：启动测试模式并读取 health/state（令牌只从 ready 文件读取，示例中不写死）：

```powershell
$tmp = Join-Path $env:TEMP ("wc-demo-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$ready = Join-Path $tmp "ready.json"
$p = Start-Process -FilePath ".\WallpaperChanger.exe" -ArgumentList @(
  "--test-mode", "--test-ready-file", $ready, "--test-sandbox-root", $tmp
) -PassThru
while (-not (Test-Path $ready)) { Start-Sleep -Milliseconds 50 }
$info = Get-Content $ready -Raw | ConvertFrom-Json
$headers = @{ Authorization = "Bearer $($info.token)" }
Invoke-RestMethod -Uri "http://127.0.0.1:$($info.port)/v1/health" -Headers $headers
Invoke-RestMethod -Uri "http://127.0.0.1:$($info.port)/v1/state" -Headers $headers
```

示例 2：切换页面并用语义控件改设置（当前页不匹配会得到 409，先 `page.show`）：

```powershell
$base = "http://127.0.0.1:$($info.port)"
$body = @{ name = "page.show"; args = @{ page = 4 } } | ConvertTo-Json -Depth 5
Invoke-RestMethod -Method Post -Uri "$base/v1/actions" -Headers $headers -ContentType "application/json" -Body $body

$body = @{ name = "ui.select"; args = @{ target = "general.theme"; index = 1 } } | ConvertTo-Json -Depth 5
Invoke-RestMethod -Method Post -Uri "$base/v1/actions" -Headers $headers -ContentType "application/json" -Body $body

$body = @{ name = "ui.toggle"; args = @{ target = "general.updateCheck" } } | ConvertTo-Json -Depth 5
Invoke-RestMethod -Method Post -Uri "$base/v1/actions" -Headers $headers -ContentType "application/json" -Body $body
```

示例 3：dry-run 延迟应用 + 轮询任务 + 关闭：

```powershell
$base = "http://127.0.0.1:$($info.port)"
$body = @{ name = "simulate.apply"; args = @{ mode = "success"; delayMs = 200 } } | ConvertTo-Json -Depth 5
Invoke-RestMethod -Method Post -Uri "$base/v1/actions" -Headers $headers -ContentType "application/json" -Body $body

$body = @{ name = "ui.click"; args = @{ target = "overview.next" } } | ConvertTo-Json -Depth 5
$r = Invoke-RestMethod -Method Post -Uri "$base/v1/actions?waitMs=50" -Headers $headers -ContentType "application/json" -Body $body
$id = $r.action.id
do {
  Start-Sleep -Milliseconds 100
  $status = Invoke-RestMethod -Uri "$base/v1/actions/$id" -Headers $headers
} while ($status.action.status -eq "running")

Invoke-RestMethod -Method Post -Uri "$base/v1/shutdown" -Headers $headers -ContentType "application/json" -Body "{}"
```
