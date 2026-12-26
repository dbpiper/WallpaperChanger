# WallpaperChanger 内存测量脚本 — 交付报告

任务：task-1「固化内存测量脚本与验收场景」（mem-harness）｜2026-12-18

## 1. 交付物（均在 `H:\Project\WallpaperChanger\tmp\measure`）

| 文件 | 说明 |
|---|---|
| `Measure-ProcessMemory.ps1` | 主脚本（pwsh 7） |
| `Test-MeasureProcessMemory.ps1` | 自测 19 项，`pass=19 fail=0`，退出码 0 |
| `WindowProbe.ps1` | 短暂显示窗口的 .NET WinForms 测试目标（-Hidden 隐藏） |
| `test-run.log` | 最近一次自测输出 |
| `test-baseline.csv` / `test-launch.csv` / `test-counters.csv` | 实测明细证据 |
| CSV 列 | Index,Timestamp,ElapsedMs,Pid,WorkingSet64,WorkingSetMB,PrivateWorkingSet,PrivateWorkingSetMB,PrivateBytes,PrivateBytesMB,PeakWorkingSet64,PeakWorkingSetMB |

## 2. 用法

```powershell
# 按 PID：默认 10s、1000ms → 正好 10 个采样点
pwsh -NoProfile -File .\Measure-ProcessMemory.ps1 -ProcessId 1234 -DurationSeconds 10 -IntervalMs 1000 -CsvPath .\mem.csv

# 按进程名（同名多实例会 exit 3 并列出 “name (PID n)”，改用 -ProcessId）
pwsh -NoProfile -File .\Measure-ProcessMemory.ps1 -Name WallpaperChanger -DurationSeconds 10

# -Launch 模式：自己启动、warmup、采样、默认停掉自己启动的 PID（-KeepRunning 保留）
& .\Measure-ProcessMemory.ps1 -Launch -Exe 'H:\Project\WallpaperChanger\native\WallpaperChanger\bin\Release\net8.0-windows\win-x64\publish\WallpaperChanger.exe' -Arguments @('/tray') -WarmupSeconds 300 -DurationSeconds 10 -IntervalMs 1000 -CsvPath .\s1.csv
```

- 参数：`-ProcessId <int>` / `-Name <string>` / `-Exe <path>`（`-Launch`）三选一；`-DurationSeconds`（默认 10）、`-IntervalMs`（默认 1000）、`-CsvPath` 可选；`-Arguments <string[]>`、`-WarmupSeconds`（默认 0）、`-KeepRunning`、`-WorkingDirectory` 仅 Launch 用。
- `-Arguments` 是 string[]：在 pwsh 会话里用 `& script ... -Arguments @(...)` 调用；`pwsh -File` 的 argv 拆不开数组。
- 采样点数 = `max(1, ceil(DurationSeconds*1000/IntervalMs))`；`-DurationSeconds 10 -IntervalMs 1000` 给 10 点（t=0..9s）。`-DurationSeconds 0` 给 1 点。
- 每个采样点：时间（Timestamp）、ElapsedMs、**WorkingSet64（主口径，Get-Process）**、PrivateWorkingSet（`Win32_PerfRawData_PerfProc_Process.WorkingSetPrivate`，经 `IDProcess == PID` 精确匹配）、PrivateBytes（Get-Process.PrivateMemorySize64，提交）、PeakWorkingSet64。
- 摘要打印 `Working Set` 的 Avg/Max/Last、`Private Working Set` 的 Avg/Last、`Private Bytes (commit)` 的 Avg/Last、Peak Working Set（MB，1 位小数）+ `SampleCount`；另打一行可机读的 `SUMMARY_JSON {...}`。
- 退出码：0 成功；2 参数错；3 进程不存在 / -Name 多实例歧义；4 目标提前退出（含 -Launch 启动即退出，消息含 exit code 与耗时）。
- `-Launch` 只 Kill 自己 `Process.Start` 得到的 PID，不动别的进程；启动即退出会在 warmup 轮询里立刻报错（实测 0.19s/exit 7 → exit 4）。
- 可选托管堆：脚本不依赖。已把 dotnet-counters 重装到 `H:\tmp\wc-diag-tools`（10.0.750501，走 127.0.0.1:7897 代理）；例：`& H:\tmp\wc-diag-tools\dotnet-counters.exe collect -p <PID> --counters System.Runtime --refresh-interval 1 --duration 00:00:03 -o counters.csv`（实测 exit 0，含 dotnet.gc.last_collection.heap.size 等）。仅用于托管堆，不能替代 Working Set 主口径。

## 3. 实测摘要（`pwsh -NoProfile -File tmp\measure\Test-MeasureProcessMemory.ps1` → RESULT: pass=19 fail=0，exit 0）

| 实测项 | 读数 |
|---|---|
| 基线：自起/自停 `pwsh -NoProfile -Command 'Start-Sleep 60'`，-ProcessId，5s/500ms | 10 样本；Working Set avg/max/last 79.9/79.9/79.8 MB；PrivateWS 21.4 MB；PrivateBytes 29.1 MB；Peak 79.9 MB；与 Get-Process 同时刻 deltaWS=0MB、deltaPB=0MB；CSV 10 行；exit 0 |
| WinForms 窗口探针（显示）：-ProcessId，2s/500ms | 4 样本，max WS 110.8 MB，PrivateWS 26.5 MB，MainWindowHandle=1379388、title=`Measure-ProcessMemory probe`，exit 0 |
| WinForms 隐藏探针（-Hidden） | handle=0，2 样本，max WS 91.3 MB，exit 0 |
| -Launch：pwsh child，warmup 1s、2s/500ms | 4 样本，exit 0；启动的 PID 采样后消失，旁观 child 仍存活 |
| -Launch 启动即退：`-Command 'exit 7'`，warmup 2s | exit 4，0.2s 报 `exited before sampling: exit code 7 after 0.19s (WarmupSeconds=2)` |
| -KeepRunning | 启动的 PID 保持存活（test 再收拾它） |
| 参数边界 | 无参 exit 2；未知 -Name exit 3；-Name pwsh 多实例 exit 3 并列出 PID；Duration 0 → 1 样本；-Name 唯一目标（measureprobe）成功 |

（以上 19 项全 PASS；test-run.log 有逐行输出。）

## 4. 验收场景（草稿，中文，可执行）

统一做法：场景动作完成并安静到「稳定期」后，立刻 `Measure-ProcessMemory.ps1 -ProcessId <pid> -DurationSeconds 10 -IntervalMs 1000 -CsvPath <scene>.csv`（正好 10 个采样点），读 `SUMMARY_JSON.WorkingSetMaxMB`。**判据：每场景稳定期 10 次采样的 Working Set 最大值 ≤ 50.0 MB（主口径）**；同时记录 PrivateWorkingSetLastMB（专用工作集）与 PrivateBytesLastMB（私有提交），只记录不设阈值。**禁止 EmptyWorkingSet / SetProcessWorkingSetSize(-1) 等任何人为 trim**；测量前确认只有一个 WallpaperChanger 实例，同一场景全程同一 PID（S1 除外，用 -Launch 自启）。

| # | 场景 | 操作 | 稳定期 |
|---|---|---|---|
| S1 | 冷启动 /tray 隐藏托盘空闲 5 分钟 | 无实例时 `-Launch -Exe <WallpaperChanger.exe> -Arguments @('/tray') -WarmupSeconds 300 -DurationSeconds 10 -IntervalMs 1000`（warmup 即空闲 5 分钟） | 300 s |
| S2 | 显示主窗概览页 | 托盘唤起主窗，确认停在概览页 | 等 5 s 后采样 |
| S3 | 依次切到来源页、常规页 | 左侧导航依次点「来源页」→「常规页」，每页停 2 s，最后停常规页 | 等 5 s 后采样 |
| S4 | 打开并关闭手动选择器 | 主窗打开「手动选择壁纸」，等扫描结束，关闭窗口 | 等 5 s 后采样 |
| S5 | 连续切换 ≥20 张壁纸后稳定 5 分钟 | 触发「下一张」≥20 次（每张确认已落地），随后空闲 | 300 s 后采样 |

补充：2 小时 soak 属额外长时间测试，**须另行征得用户同意**，不纳入本轮默认验收。
