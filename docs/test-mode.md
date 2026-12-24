# WallpaperChanger 测试模式（开发）

测试模式是一个**默认关闭、仅显式开启、仅回环、令牌认证、沙箱化**的进程内测试宿主：它以真实隐藏的 `MainForm` 运行完整业务路径，通过本地 HTTP JSON 接收语义动作并返回状态快照，壁纸应用走 dry-run，不触碰真实配置、桌面壁纸、注册表、缩略图缓存、开机启动项或全局热键。

本文档是协议 v1 的人类可读基线；`native/WallpaperChanger/TestMode/TestOptions.cs` 中的协议版本、限制和退出码常量与本文一致（`tests/test_production_gate.py` 会校验）。

## 启动参数

```text
WallpaperChanger.exe --test-mode --test-ready-file <绝对路径>
  [--test-sandbox-root <绝对目录>] [--test-seed-ini <绝对文件>]
  [--test-fixtures-dir <绝对目录>] [--test-port <0..65535>]
  [--test-max-runtime-ms <1000..3600000>]
```

| 参数 | 必填 | 默认 | 约束 |
|---|---|---|---|
| `--test-mode` | 是 | — | 必须是 `args[0]`（忽略大小写）；否则走正常生产入口 |
| `--test-ready-file` | 是 | — | 绝对路径；父目录存在且可写；目标不得已存在；干净退出时由宿主删除 |
| `--test-sandbox-root` | 否 | 系统临时目录 | 必须存在且为目录；宿主在其下新建唯一子目录 `wc-test-<pid>-<8hex>`，绝不直接使用该根目录 |
| `--test-seed-ini` | 否 | 无（写入确定性基线 ini） | 常规文件、≤1 MiB；复制到沙箱 `WallpaperChanger.ini` 后加载；不修改原文件；其中所有 `folder=` / `picked=` / `disabled=` / `last_applied=` 路径必须在允许根内 |
| `--test-fixtures-dir` | 否 | 无 | 必须存在且为目录；作为只读源图根，宿主不删除它，并加入允许路径根 |
| `--test-port` | 否 | `0`（临时端口） | `0..65535`；只绑定 `127.0.0.1` |
| `--test-max-runtime-ms` | 否 | `120000` | `1000..3600000`；到期触发受控关闭并退出 6 |

- 未知参数、重复参数、缺值、相对路径、非数字/越界数字 → 退出码 2。
- 测试模式**不读取任何环境变量开关或令牌**；不要依赖环境变量控制协议行为。
- 未传 `--test-seed-ini` 时写入的基线 ini：`language=zh`、`theme=light`、`interval_minutes=10`、`style=Fill`、`rotate_order=0`、`rotation_paused=0`、`auto_start=0`、`autostart_minimized=1`、`check_updates=0`、`recursive=1`、`sort=0`、`hotkey=-1`、`hotkey_prev=-1`。
- 沙箱目录内写有归属标记 `.wc-test-sandbox`，内容为 `wc-test-v1:<pid>:<8hex>`；清理前校验标记、目录名前缀，不匹配时拒绝删除。

## 退出码

| 退出码 | 含义 |
|---|---|
| `0` | 收到 `POST /v1/shutdown`（或受控结束）并完成清理 |
| `2` | CLI 用法错误：缺 `--test-mode` / `--test-ready-file`、未知/重复参数、非绝对路径、数字非法或越界 |
| `3` | 前置条件失败：ready 文件已存在、父目录不可写、沙箱根/seed/fixtures 不合法、seed 超过 1 MiB、seed 中路径越界或为不合法路径 |
| `4` | 监听绑定失败或 ready 文件写入失败 |
| `5` | 宿主未预期致命异常（含清理失败） |
| `6` | `--test-max-runtime-ms` 到期，受控关闭并清理 |

普通启动（没有 `--test-mode`）退出码规则不变。

## ready 文件

监听已绑定、`MainForm` 已构造且句柄已创建后，宿主以「临时文件 + `File.Move`」原子写入 ready 文件（UTF-8 无 BOM）：

```json
{"protocol":1,"pid":23456,"port":51873,"token":"<64位小写hex>","dataDir":"C:\\Users\\me\\AppData\\Local\\Temp\\wc-test-23456-ab12cd34","fixturesDir":null,"version":"3.0.3","startedAt":"2026-12-22T08:00:00.000Z"}
```

- `protocol` 固定为 `1`（与 URL 主版本 `/v1` 同时匹配）。
- `token` 是启动时随机生成的 32 字节令牌（64 位小写十六进制），只写入 ready 文件；不要记录或分享它。
- `dataDir` 是本次沙箱目录，配置、日志和缩略图都在其中；`fixturesDir` 为 `--test-fixtures-dir` 或 `null`。

## HTTP 约定

- 服务端用 `TcpListener(IPAddress.Loopback, port)` 监听 `127.0.0.1`，不绑 `0.0.0.0` 或 IPv6；HTTP/1.1，每个连接只处理一个请求，响应带 `Connection: close`。
- 限额：请求行 ≤ `8 KiB`，请求头 ≤ `16 KiB`，请求 body ≤ `64 KiB`；读/写/总超时 `5 秒`；并发连接上限 `8`，超限返回 `503 server_busy`（先短暂排空请求再关闭，避免 RST 吞掉响应）。
- 认证：除 `/v1/health` 等所有路由都要求 `Authorization: Bearer <token>`（`Bearer` 大小写不敏感，令牌精确比较、常量时间比较）。缺失、错误或在 URL 查询参数中携带令牌一律 `401 unauthorized`。**认证先于路由和 body 解析**。
- POST 必须带 `Content-Type: application/json`（允许 `application/json; charset=utf-8` 等参数，否则 `415 unsupported_media_type`），必须带 `Content-Length`（`Transfer-Encoding` 或缺少长度 → `400 bad_request`），body 超 64 KiB → `413 payload_too_large`，非合法 JSON → `400 bad_json`。
- 响应头固定包含 `Content-Type: application/json; charset=utf-8`、`Cache-Control: no-store`、`X-Content-Type-Options: nosniff`；**不发送任何 CORS 头**，不支持浏览器跨域访问，协议只面向本机回环上的测试进程。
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
| 404 | `not_found` | 未知路由 |
| 404 | `unknown_action` | 动作名不存在 |
| 404 | `unknown_action_id` | `/v1/actions/{id}` 不存在或已被淘汰（只保留最近 64 条） |
| 405 | `method_not_allowed` | 方法不匹配（响应带 `Allow` 头） |
| 409 | `busy` | 已有异步 job 运行或 `MainForm` 正忙（`error.activeActionId` 指向当前 job） |
| 409 | `control_disabled` | 控件处于禁用状态（如 `general.startMinimized`） |
| 409 | `not_on_visible_page` | `ui.*` 目标不在当前页 |
| 409 | `duplicate_source` | `sources.add` 添加已在列表中的源 |
| 413 | `payload_too_large` | POST body 超过 64 KiB |
| 415 | `unsupported_media_type` | POST 的 `Content-Type` 不是 JSON |
| 422 | `invalid_argument` | 参数缺失/类型错误/越界、未知控件、非法索引/模式等 |
| 422 | `source_not_found` | `sources.remove` / `sources.setEnabled` 找不到源 |
| 422 | `path_not_allowed` | 路径越界、经过重解析点、带 ADS、结尾空格/点等 |
| 422 | `hotkey_rejected` | 热键冲突或校验拒绝（配置已回滚） |
| 500 | `save_failed` | `manual.set` 保存配置失败 |
| 500 | `internal_error` | 宿主内部异常（message 固定文案，细节只写脱敏日志） |
| 503 | `server_busy` | 并发连接超过 8 |

异步 job 自身失败不是 HTTP 错误：`POST /v1/actions` 返回 200，`action.status` 为 `failed`，`action.error.code` 为 `apply_failed` 或 `no_pictures`。

## 端点

| 方法与路径 | 语义 |
|---|---|
| `GET /v1/health` | `200 {"ok":true,"protocol":1,"pid":...,"version":"...","uiAttached":true}` |
| `GET /v1/state?sinceRevision=N&waitMs=M` | 返回状态快照。`waitMs` 默认 0、范围 0..30000；给出 `sinceRevision` 且 `waitMs>0` 时，长轮询到 `revision > sinceRevision` 或超时后返回 `200` 当前快照（不返回 304） |
| `POST /v1/actions?waitMs=M` | body 为 `{"name":"...","args":{...}}`；`waitMs` 默认 5000、范围 0..30000。同步动作在 UI 线程执行完返回 `200`；job 动作在期限内完成返回 `200`（`completed`/`failed`），超时返回 `202`（`running`） |
| `GET /v1/actions/{id}` | 返回动作记录（`id` 形如 `act-000001`）；状态为 `running` / `completed` / `failed`；只保留最近 64 条 |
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

- `page.show` 是唯一页面切换入口（调用 `MainForm.ShowPage(index)`，同步），页面 0=概览、1=壁纸源、2=常规。
- job 动作只有 `ui.click` 的 `overview.next` / `overview.prev`。同一时刻只允许一个 job；运行期间再发 job（或 `MainForm` 自身 busy）返回 `409 busy` 并带 `activeActionId`。
- 没有 SSE/WebSocket 推送：异步任务用 `waitMs` 长轮询 + `GET /v1/actions/{id}` + `GET /v1/state?sinceRevision&waitMs`。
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
    "pageTitles": ["", "壁纸源", "常规"],
    "labels": {"manualBadge": "关闭", "pauseMenu": "暂停轮换"},
    "preview": {"hasImage": false, "caption": ""},
    "status": {"main": "...", "sub": "...", "notice": "", "isError": false}
  },
  "config": {
    "folders": [], "disabledFolders": [], "manualPicked": [],
    "style": "Fill", "intervalMinutes": 10, "rotateOrder": 0, "rotationPaused": false,
    "autoStart": false, "autoStartMinimized": true, "checkUpdates": false,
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
- `ui.visible` 恒为 `false`（窗口隐藏）；`page` 为 0/1/2；`pageTitles[0]` 为空字符串。
- `ui.preview` 是概览页当前壁纸预览框的真实状态：`hasImage` 仅在预览持有已解码位图时为 `true`（否则界面显示"未设置壁纸"）；`caption` 为当前历史条目的文件名，无历史时为空字符串。预览位图或标题变化时推进 `revision`。
- `sources[].count` / `pending` 来自真实源列表的后台计数；计数未完成时 `pending=true`，完成后 `false`。
- `rotation.nextSwitchAt` 仅在计时器启用时返回带本地偏移的 ISO8601 时间，否则为 `null`。
- `apply.mode` 恒为 `dry-run`；`behavior` 为 `simulate.apply` 设置的故障注入参数；`attempts` 包含失败尝试；`last` 为 `null` 或 `{"path":"...","style":"Fill","ok":true,"at":"<ISO8601 UTC>"}`。
- `history.current` 为当前历史壁纸路径或 `null`；`entries` / `forward` 为真实历史/重做栈。

## 语义控件 ID

`ui.click` / `ui.select` / `ui.toggle` 使用以下语义 ID；除领域动作外，`ui.*` 还要求控件所属页等于当前页（overview=0、sources=1、general=2），否则返回 `409 not_on_visible_page`。切换页面用 `page.show`。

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
| `general.updateCheckButton` / `general.updatePrimary` / `general.updateLink` | 更新按钮 | **不可 `ui.click`**（网络/安装/外链） |
| `nav.rail` / `status.bar` / `title.bar` | `rail` / `footer` / `bar` | state-only（暂停用 `rotation.togglePause`） |

对 `sources.add`、`sources.manualPick`、`general.openConfigFolder`、更新按钮或未知 ID 调 `ui.click` 返回 `422 invalid_argument`（`field:"target"`），不会打开对话框、启动外部程序或联网。

## 动作

`POST /v1/actions` 的 body 为 `{"name":"<动作>","args":{...}}`。领域动作不要求目标页可见。

| 动作 | args | 行为 / 结果 |
|---|---|---|
| `page.show` | `{"page":0\|1\|2}` | 调用真实 `ShowPage(page)`；越界 422 `invalid_argument` |
| `ui.click` | `{"target":"overview.prev\|overview.next\|sources.recount\|sources.allOn\|sources.allOff"}` | 仅接受这 5 个目标；`overview.next/prev` 是异步 job，其余同步 |
| `ui.select` | `{"target":"overview.style\|overview.interval\|overview.order\|general.theme\|general.language","index":N}` | 校验页与索引后设置真实控件 `SelectedIndex`，真实处理器写入沙箱 ini；越界 422 |
| `ui.toggle` | `{"target":"general.autoStart\|general.startMinimized\|general.updateCheck"}` | 翻转真实 `Checked` 并触发处理器；禁用 409 `control_disabled` |
| `rotation.togglePause` | `{}` | 调用 `TogglePause()`，写沙箱 `rotation_paused=`，更新计时器与文案 |
| `sources.add` | `{"path":"<绝对目录>"}` | 路径须在允许根内、存在且为目录；重复 409 `duplicate_source`；不存在 422 `invalid_argument`；越界/重解析点 422 `path_not_allowed` |
| `sources.remove` | `{"path":"..."}` | 不区分大小写匹配后移除；找不到 422 `source_not_found` |
| `sources.setEnabled` | `{"path":"...","enabled":true\|false}` | 单行启用/禁用并保存；找不到 422 `source_not_found` |
| `sources.setAll` | `{"enabled":true\|false}` | 全部启用/禁用并保存 |
| `manual.set` | `{"paths":["<绝对文件>",...]}` | `[]` 清除；每项须在允许根内、存在且为支持的图片；去重并忽略空项/空白项；保存失败 500 `save_failed`；之后 next 只从勾选池挑选 |
| `hotkey.set` | `{"next":-1..9,"prev":-1..9}` | 委托 `CommitHotkey`；测试模式只做逻辑校验和内存更新，不调用 `RegisterHotKey`；冲突/拒绝 422 `hotkey_rejected` 且配置回滚；越界/非整数 422 `invalid_argument`（`field` 为 `next`/`prev`） |
| `simulate.apply` | `{"mode":"success\|fail","delayMs":0..5000}` | 设置 dry-run 行为（默认 `success`/0）；`delayMs` 模拟耗时；不影响生产引擎；非法参数 422 |
| `simulate.thumbnail` | `{"delayMs":0..5000}` | 仅测试：本进程每次缩略图生成在写盘前等待 `delayMs`（默认 0）；用于验证慢缩略图不会阻塞 UI 线程；不改变预览内容；非法参数 422 |

### 路径规则

- 所有路径先用 `Path.GetFullPath` 规范化；必须位于允许根内（沙箱目录或 `--test-fixtures-dir`，前缀匹配不区分大小写）。
- 拒绝任何祖先或自身为 `ReparsePoint`（junction/符号链接）的路径、`:` 备用数据流（ADS）、结尾空格或点的路径组件、非法字符、控制字符和 UNC 越界路径 → `422 path_not_allowed`（`field` 为 `path` 或 `paths`）。
- seed ini 里的 `folder=` / `picked=` / `disabled=` / `last_applied=` 路径不合法时，进程在创建窗口和 ready 文件前以退出码 3 拒绝并清理沙箱。

## 隔离与限制

测试模式的安全不变量：

1. **沙箱**：启动即在 `--test-sandbox-root`（默认系统临时目录）下创建唯一目录 `wc-test-<pid>-<8hex>`；配置、日志、缩略图都在其中。`--test-fixtures-dir` 只读，不会被删除。
2. **无真实副作用**：`WallpaperEngine.Apply` 被替换为 dry-run 记录器（不调用 SPI/COM/注册表）；`ThumbCache` 使用沙箱 `thumbs` 且进程内生成，不启动 `/thumb` 子进程；`AutoStartHelper` 不写/删真实 Startup `.lnk`；`HotkeyManager` 不调用 `RegisterHotKey`；托盘图标不可见且不弹气泡；不读取真实桌面壁纸；不发起更新网络请求；`sources.add`/`manual.set` 不打开原生对话框；`general.openConfigFolder` 不可触发。
3. **仅隐藏窗口**：真实 `MainForm` 以隐藏方式构造并运行消息循环，不抢前台、不移动光标；测试通过 UI 线程 `BeginInvoke` 串行调用控件/业务方法，不依赖鼠标坐标。
4. **限制**：
   - 不提供 UIA 无障碍树或浏览器 DOM 驱动，不支持坐标点击/键盘注入。
   - 不驱动原生模态对话框（文件夹选择、手动选择器、更新弹窗）；逻辑由既有 `/pickertest` 等 headless 诊断覆盖。
   - 不提供跨机器访问、TLS 或 CORS；只面向本机回环上的受信任测试。
   - 不提供 SSE/WebSocket；异步任务靠 `waitMs`、动作查询与状态长轮询。
   - 动作记录只保留最近 64 条；未认证请求不进入动作表。
   - 强杀进程无法执行宿主的 `finally` 清理，残留的临时根目录由测试 harness 负责删除；监听端口随进程终止释放。
5. **日志脱敏**：沙箱日志不记录令牌、`Authorization` 头、请求体或原始 query；HTTP 错误响应也不回显令牌。

## 扩展

- 新增语义控件：在 `native/WallpaperChanger/TestMode/MainForm.TestAccessors.cs` 添加只读/语义方法 → 在 `TestState.cs` 暴露所需字段（如需）→ 在 `TestActions.cs` 的目标校验与 `UiClick`/`UiSelect`/`UiToggle` 分支接入 → 更新本文控件表与 `tests/`。优先复用真实控件属性/事件，不写绕过处理器的新 setter。
- 新增领域动作：在 `TestActions.Execute` 的 `switch` 增加分支，参数解析用现有 `TryString/TryInt/TryBool` 辅助，返回 `Error(status, code, message, field)` 或 `Success(json)`；涉及路径时用 `TestPaths.Validate`。同步动作在 UI 线程执行；需要等待真实异步流程的动作可在 `TestSession` 注册为 job。
- 新增副作用缝：只在副作用边界增加默认空/默认关闭的静态缝（参考 `TestHooks`）或用 `Program.TestMode` 守卫，保持生产默认路径不变。
- 协议兼容：v1 内只做增量（新增字段、动作、可选参数）；破坏性变更必须升级为 `/v2` + `protocol: 2`，并同步更新本文与测试。协议常量（`TestOptions.Protocol`、退出码、限额）必须与本文一致，否则 `tests/test_production_gate.py` 失败。

## 排查

- **ready 文件没出现**：检查进程退出码。2=命令行参数错（`--test-mode` 必须在 `args[0]`，路径必须绝对）；3=ready 已存在、父目录不可写、seed/fixtures/沙箱根不合法、seed 路径越界或超过 1 MiB；4=端口绑定失败（固定端口被占）或 ready 写入失败；5=宿主异常（看沙箱日志中的异常类型名）；6=达到 `--test-max-runtime-ms`。
- **所有请求 401**：确认从 ready 文件读取 `token` 并在 `Authorization: Bearer <token>` 中发送；不要把令牌放 URL（`?token=` 也返回 401）。
- **`409 not_on_visible_page`**：先用 `page.show` 切到目标页（overview=0、sources=1、general=2）；领域动作（`sources.*`、`manual.set`、`hotkey.set`、`rotation.togglePause`、`simulate.apply`）不受页面限制。
- **`409 busy`**：已有 job 在跑，读取 `error.activeActionId` 后轮询 `GET /v1/actions/{id}` 或 `GET /v1/state?sinceRevision=...&waitMs=...`。
- **`422 path_not_allowed` / seed 退出 3**：路径必须在沙箱或 `--test-fixtures-dir` 内，且不能经过重解析点、带 ADS 或结尾空格/点。fixtures 外的路径不能作为源图或手动勾选。
- **`500 save_failed`**：沙箱目录被外部占用或不可写；检查是否有其他程序锁住沙箱文件。
- **清理残留**：正常 shutdown / 运行时限 / 可捕获的启动失败都会删除 ready 文件和带所有权标记的沙箱目录；强制结束进程后请删除测试 harness 的临时根目录（不是真实用户目录）。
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
# 也可把 WC_EXE 指向 Release 输出重跑协议测试
$env:WC_EXE = $env:WC_RELEASE_EXE
python -m unittest tests.test_test_mode_contract tests.test_test_mode_actions -v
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
$body = @{ name = "page.show"; args = @{ page = 2 } } | ConvertTo-Json -Depth 5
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
$status.action | ConvertTo-Json -Depth 6

Invoke-RestMethod -Method Post -Uri "$base/v1/shutdown" -Headers $headers -ContentType "application/json" -Body "{}"
```
