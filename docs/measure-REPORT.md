# WallpaperChanger 内存测量脚本 — 交付报告

任务：固化内存测量脚本与验收场景｜2026-12-18。脚本在 `tmp\measure\Measure-ProcessMemory.ps1`（tmp 已忽略，不在版本控制内）。

## 用法

```powershell
# 按 PID：默认 10s、1000ms → 10 个采样点
pwsh -NoProfile -File .\Measure-ProcessMemory.ps1 -ProcessId 1234 -DurationSeconds 10 -IntervalMs 1000 -CsvPath .\mem.csv

# 按进程名（同名多实例 exit 3 并列出 PID）
pwsh -NoProfile -File .\Measure-ProcessMemory.ps1 -Name WallpaperChanger -DurationSeconds 10

# -Launch 模式：启动、warmup、采样，默认采样后停掉自己启动的 PID（-KeepRunning 保留）
& .\Measure-ProcessMemory.ps1 -Launch -Exe <publish>\WallpaperChanger.exe -Arguments @('/tray') -WarmupSeconds 300 -DurationSeconds 10 -IntervalMs 1000 -CsvPath .\s1.csv
```

- 参数：`-ProcessId` / `-Name` / `-Exe`（配合 `-Launch`）三选一；`-DurationSeconds`（默认 10）、`-IntervalMs`（默认 1000）、`-CsvPath`；`-Launch` 另有 `-Arguments <string[]>`、`-WarmupSeconds`、`-KeepRunning`、`-WorkingDirectory`。
- `-Arguments` 是 string[]：在 pwsh 会话里用 `& script ... -Arguments @(...)` 调用；`pwsh -File` 的 argv 拆不开数组。
- 采样点数 = `max(1, ceil(DurationSeconds*1000/IntervalMs))`。每个点记录 Timestamp、ElapsedMs、WorkingSet64（主口径，`Get-Process`）、PrivateWorkingSet、PrivateBytes、PeakWorkingSet64。
- 摘要打印各指标的 Avg/Max/Last 与 `SampleCount`，另打一行机读的 `SUMMARY_JSON {...}`。
- 退出码：0 成功；2 参数错；3 进程不存在 / `-Name` 多实例歧义；4 目标提前退出（消息含 exit code 与耗时）。
- `-Launch` 只停自己 `Process.Start` 得到的 PID。

## 验收判据

场景动作完成并安静到稳定期后，立刻 `Measure-ProcessMemory.ps1 -ProcessId <pid> -DurationSeconds 10 -IntervalMs 1000 -CsvPath <scene>.csv`，读 `SUMMARY_JSON.WorkingSetMaxMB`。**判据：每场景稳定期 10 次采样的 Working Set 最大值 ≤ 50.0 MB（主口径）**；PrivateWorkingSet/PrivateBytes 只记录不设阈值。**禁止 EmptyWorkingSet / SetProcessWorkingSetSize(-1) 等任何人为 trim**；测量前确认只有一个 WallpaperChanger 实例，同一场景全程同一 PID（S1 除外，用 `-Launch` 自启）。

| # | 场景 | 操作 | 稳定期 |
|---|---|---|---|
| S1 | 冷启动 `/tray` 隐藏托盘空闲 5 分钟 | `-Launch -Exe <WallpaperChanger.exe> -Arguments @('/tray') -WarmupSeconds 300 -DurationSeconds 10 -IntervalMs 1000` | 300 s |
| S2 | 显示主窗概览页 | 托盘唤起主窗，确认停在概览页 | 5 s |
| S3 | 依次切到来源页、常规页 | 左侧导航依次切页，每页停 2 s，最后停常规页 | 5 s |
| S4 | 打开并关闭手动选择器 | 打开「手动选择壁纸」，等扫描结束，关闭窗口 | 5 s |
| S5 | 连续切换 ≥20 张壁纸后稳定 5 分钟 | 触发「下一张」≥20 次（每张确认已落地），随后空闲 | 300 s |

2 小时 soak 属额外长时间测试，须另行征得用户同意，不纳入默认验收。实测结果见 `docs/aot-OOP-REPORT.md`。
