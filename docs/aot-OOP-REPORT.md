# WallpaperChanger NativeAOT 内存最终报告（重型工作隔离进程）

日期：2026-12-18｜测量对象：NativeAOT 单文件发布产物（7,605,760 bytes，SHA256 `8C1AFBBADC5070434C8ABF26C9BEF340284246201017C5AE96A03B9ED6F4B99F`）。
历史测量目录在 `tmp\aot-live\`、`tmp\aot-publish\`、`tmp\aot-heavy\`（均已忽略，不在版本控制内）。

## 结论

最终候选版在全部稳态场景中主进程 Working Set 最大 **48.9 MB**（≤ 50.0 MB），未使用 `EmptyWorkingSet` 等任何人为 trim。切换 20 张后静置 5 分钟稳态 43.5 MB；手动选择器打开期间 48.9 MB、关闭后 41.6 MB；轮换到 2700 万像素 JPG、4.9 MB 无损 WebP、10 MB PNG 时主进程峰值仅 40.1 MB，且模块数保持 40→40、不再加载 `Windows.Media.dll` / `MFPlat.DLL` / `AppXDeploymentClient.dll`。

重型图片的解码发生在短命子进程中（瞬时子进程峰值：27MP JPG 208.5 MB、WebP 84.2 MB、10MB PNG 22.0 MB，退出即归还）：**主进程常驻占用达标，系统瞬时总内存另计**。

## 改动

- `Helpers.cs`：新增 `SelfHost.Create`（AOT 为 exe；JIT 测试为 dotnet 时自动补 dll）启动子进程。`AutoStartHelper` 的 `/lnkcheck`、`/lnkset` 在子进程执行，接口签名不变。
- `ThumbCache.cs`：`Generate` 只查缓存并调度 `/thumb <w> <h> <path>` 子进程（30s 超时强杀）；解码/缩放/落缓存搬到 `GenerateCore`，由 `Program.Main` 在 `Config.Load()` 之前分派 `/thumb`。主进程只读缓存 PNG。
- `Shim/Dialogs.cs`：文件夹选择对话框同样经 `SelfHost.Create` 启子进程。
- `Program.cs` / `Config.cs`：新增 `/thumb`、`/lnkcheck`、`/lnkset`；`AppPaths.KnownFolder` 替代 `Environment.GetFolderPath`。

## 稳态场景（10 次 × 1s）

| 场景 | 说明 | WS 稳态 (MB) | Private WS (MB) | Private Bytes (MB) | Peak WS (MB) |
|---|---|---:|---:|---:|---:|
| S1 隐藏托盘 | `/tray` 冷启动隐藏 | 35.1 | 11.3 | 13.8 | 35.1 |
| S2 显示主窗 | 概览页，非激活 | 36.4 | 11.9 | 14.3 | 37.0 |
| S3 切页 | 概览→壁纸源→常规 | 36.7–36.8 | 12.1 | 14.4 | 37.4 |
| S4 手动选择器打开 | 573 张图、网格显示中 | **48.9** | 23.5 | 26.1 | 49.2 |
| S4 手动选择器关闭后 | 关闭 3s 后 | 41.6 | 16.2 | 19.4 | 49.2（历史峰值） |
| S4 文件夹选择框 | 打开后取消 | 45.4 | 20.3 | 22.8 | 46.7 |
| S5 连续 20 次切换 | 全部落地 | 44.8 | 19.7 | 22.2 | 46.4 |
| S5 最终 soak | 20 次切换后静置 300s | **43.5** | 19.1 | 21.2 | 44.7 |

主口径为 Working Set（`Get-Process.WorkingSet64` / 性能计数器交叉校验）；每场景 10 个采样点。连续切换轨迹两轮加最终 soak 共 60 次全部落地，日志无 error/exception/unhandled；最终 soak 静置 300s 的 10 个点 43.4–43.5 MB，无增长趋势。

## 重型图片定点隔离

| 目标 | 大小/特征 | 结果 | 切换前 WS | 切换后 WS | 父进程 Peak WS | 模块变化 | 解码子进程峰值 |
|---|---|---|---:|---:|---:|---|---:|
| `109714318_p0.jpg` | 3.82 MB，~27 MP JPG | 成功 | 36.3 | 39.5 | 40.1 | 40→40 | 208.5 |
| `未命名3.webp` | 4.88 MB，WebP 无损 | 成功 | 36.2 | 39.1 | 39.6 | 40→40 | 84.2 |
| `ComfyUI_00002_.png` | 10.1 MB PNG | 成功 | 35.6 | 38.5 | 39.1 | 40→40 | 22.0 |

三次期间父进程均未加载 `Windows.Media.dll`、`MFPlat.DLL`、`AppXDeploymentClient.dll`、`wintypes.dll`。

## 回归验证

- Debug 构建 0 error；AOT publish 成功。
- headless（JIT 与 AOT 均跑过）：`/foldertest`、`/cfgtest`、`/updatetest`、`/langtest`、`/ordertest`、`/pickertest` 全通过。
- 真实 Startup lnk、真实 ini、桌面壁纸在测试后核对未改动；无遗留进程。

## 边界

48.9 MB 余量约 1.1 MB；手动选择器以后若增加同进程常驻资源需要重测。测试模式协议与沙箱见 `docs/test-mode.md`。
