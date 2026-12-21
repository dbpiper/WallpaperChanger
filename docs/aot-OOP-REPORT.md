# WallpaperChanger NativeAOT 内存最终报告（重型工作隔离进程）

日期：2026-12-18｜测量对象：`tmp\aot-live\WallpaperChanger.exe`（`tmp\aot-publish\out-aot2` 发布产物）
SHA256：`8C1AFBBADC5070434C8ABF26C9BEF340284246201017C5AE96A03B9ED6F4B99F`，7,605,760 bytes，单文件、无 .NET 运行时依赖。

## 1. 结论

**最终候选版在全部稳态场景中主进程 Working Set 最大 48.9 MB（≤ 50.0 MB），未使用 `EmptyWorkingSet` 等任何人为 trim。** 切换 20 张后静置 5 分钟稳态 43.5 MB；手动选择器打开期间 48.9 MB、关闭后 41.6 MB；专门轮换到 2700 万像素 JPG、4.9 MB 无损 WebP、10 MB PNG 时主进程峰值仅 40.1 MB，且模块数保持 40→40、不再加载 `Windows.Media.dll` / `MFPlat.DLL` / `AppXDeploymentClient.dll`。

注意：重型图片的解码现在发生在短命子进程中（瞬时子进程峰值：27MP JPG 208.5 MB、WebP 84.2 MB、10MB PNG 22.0 MB，退出即归还），**主进程常驻占用达标，但不是解码瞬时全系统总内存下降**。目前仅交付并测量候选版；`C:\Program Files\WallpaperChanger` 中的旧版 v2.1.2 未替换，真实用户配置与 Startup 快捷方式未被改动，测试结束后桌面壁纸已还原。

## 2. 本轮改动

- `Helpers.cs`：新增 `SelfHost.Create`，统一用当前 host（AOT 为 exe；JIT 测试为 dotnet 时自动补 dll）启动子进程。`AutoStartHelper` 的快捷方式读取/写入 `/lnkcheck`、`/lnkset` 在子进程执行，`AutoStartPointsHere` 通过退出码判断；接口签名保持不变。
- `ThumbCache.cs`：`Generate` 只做缓存查重并调度 `/thumb <w> <h> <path>` 子进程（30s 超时强杀）；原解码/缩放/落缓存路径搬到 `GenerateCore`，由 `Program.Main` 在 `Config.Load()` 之前分派 `/thumb`。主进程只读取缓存 PNG，WIC/JPEG 重缓冲与 WebP codec 栈不进入常驻进程。
- `Shim/Dialogs.cs`：文件夹选择对话框同样通过 `SelfHost.Create` 启动子进程。
- `Program.cs` / `Config.cs`：命令行入口 `/thumb`、`/lnkcheck`、`/lnkset`；`AppPaths.KnownFolder` 替代 `Environment.GetFolderPath`，并在此前已加 `AppPaths.DataRoot`/`DataDirOverride` 以隔离测试。
- `tmp\` 下的测量/自动化脚本不属于产品源码。

## 3. 稳态场景（`tmp\measure\Measure-ProcessMemory.ps1`，10 次 × 1s）

| 场景 | 说明 | WS 稳态 (MB) | Private WS (MB) | Private Bytes (MB) | Peak WS (MB) |
|---|---|---:|---:|---:|---:|
| S1 隐藏托盘 | `/tray` 冷启动隐藏，稳态 | 35.1 | 11.3 | 13.8 | 35.1 |
| S2 显示主窗 | 概览页，非激活显示 | 36.4 | 11.9 | 14.3 | 37.0 |
| S3 切页 | 概览→壁纸源→常规 | 36.7–36.8 | 12.1 | 14.4 | 37.4 |
| S4a 手动选择器打开 | 573 张图扫描完成、网格显示中 | **48.9** | 23.5 | 26.1 | 49.2 |
| S4a 手动选择器关闭 | 同一进程关闭对话框后 3s | 41.6 | 16.2 | 19.4 | 49.2（历史峰值） |
| S4b 文件夹选择框 | 打开后取消，子进程退出后采样 | 45.4 | 20.3 | 22.8 | 46.7 |
| S5 连续 20 次切换 | 见 §4，20 次全部落地 | 44.8（旧一轮） | 19.7 | 22.2 | 46.4 |
| S5 最终 soak | 20 次切换后静置 **300s** 再采样 | **43.5** | 19.1 | 21.2 | 44.7 |

- 稳态主口径：Working Set（`Get-Process.WorkingSet64` / `Win32_PerfRawData_PerfProc_Process` 交叉校验），每场景 10 个点。
- `S4b` 打开系统文件夹选择框时，瞬态子进程约 69.8 MB；取消后退出，不是常驻内存。
- `oop-s5-soak.csv`：20 次切换后 43.41 MB，静置 300s 后 10 个采样点 43.4–43.5 MB，无增长趋势。
- 对应 CSV：`oop-hidden.csv`、`oop-show.csv`、`oop-s3.csv`、`oop-s4-picker-open.csv`、`oop-s4-picker-closed.csv`、`oop-s4.csv`、`oop-s5-after20.csv`、`oop-s5-soak.csv`（均在 `tmp\aot-live\`）。

## 4. 连续切换轨迹

### 第一轮（新 PID 1300，起始隐藏态 36.84 MB，`oop-trace-1.csv`）
20 次全部成功（每次 1.5–4.4 s）：39.97, 42.55, 44.23, 44.27, 44.27, 44.26, 44.74, 44.64, 44.49, 44.49, 44.60, 44.59, 44.61, 44.69, 44.61, 44.62, 45.11, 44.86, 44.85, **44.87 MB**；Peak 46.38 MB，Handles 253→256，Threads 9–11。

### 第二轮 20 次（`oop-trace-2.csv`）
44.81→44.92…45.28…45.47→静置 2s **45.48 MB**；Peak 46.72 MB，Handles 254–255，Threads 7。两轮共 40 次全部落地，日志无 error/exception/unhandled。

### 最终独立 soak（PID 27436）
起始 34.93 MB；20 次后逐次 37.66, 40.71, 42.57, 43.00, 42.88, 42.74, 42.89, 43.16, 42.96, 42.79, 42.93, 43.15, 43.08, 43.27, 43.00, 43.00, 43.28, 43.51, 43.26, **43.41 MB**，Peak 44.66 MB；静置 300s 后稳态 **43.5 MB**，Peak 44.7 MB，Handles 247，Threads 8。

## 5. 重型图片定点隔离验证（`tmp\aot-heavy\run-heavy.ps1`）

通过隔离副本按最新修改顺序从真实源选定目标，向测试实例发 `Ctrl+9` 实际落地壁纸，然后读取父进程 WS：

| 目标 | 大小/特征 | 应用结果 | 切换前 WS | 切换后 WS | 切换后 Private Bytes | 父进程 Peak WS | 模块变化 | 解码子进程瞬时峰值 |
|---|---|---|---:|---:|---:|---:|---|---:|
| `109714318_p0.jpg` | 3.82 MB，~27 MP JPG | 成功 | 36.3 MB | 39.5 MB | 17.1 MB | 40.1 MB | 40→40，仅 `WindowsCodecs.dll` | 208.5 MB |
| `未命名3.webp` | 4.88 MB，WebP 无损（>50MP） | 成功 | 36.2 MB | 39.1 MB | 16.8 MB | 39.6 MB | 40→40，仅 `WindowsCodecs.dll` | 84.2 MB |
| `ComfyUI_00002_.png` | 10.1 MB PNG | 成功 | 35.6 MB | 38.5 MB | 16.6 MB | 39.1 MB | 40→40，仅 `WindowsCodecs.dll` | 22.0 MB |

三次执行期间父进程均未加载 `Windows.Media.dll`、`MFPlat.DLL`、`AppXDeploymentClient.dll`、`wintypes.dll`；这三个文件均是真实池中的目标（前驱分别为 `Image_20251120_115052_00001_.jpg`、`未命名5.webp`、`qwen-image-2.1_00007_.png`）。

## 6. 回归验证（最终构建）

- JIT `dotnet build native\WallpaperChanger\WallpaperChanger.csproj -c Debug -p:PublishAot=false`：0 error / 15 条既有警告。
- AOT `dotnet publish ... -c Release -r win-x64 -o tmp\aot-publish\out-aot2`：成功，产物 hash 同上。
- headless（JIT 与 AOT 均跑过）：`/foldertest` 8/0 + helper 6/0、`/cfgtest` 23/0、`/updatetest` 26/0、`/langtest` 27/0、`/ordertest` 34/0、`/pickertest` 38/0。
- `/lnkcheck`：对真实 Startup lnk（目标 `C:\Program Files\WallpaperChanger\WallpaperChanger.exe /tray`）对安装版返回 0、对测试副本返回 1；临时 `/lnkset` 写出的 lnk 用 `WScript.Shell` 读回 target/args 正确。
- 测试结束核对：真实 Startup lnk 仍指向安装版、真实 `%LOCALAPPDATA%\WallpaperChanger\WallpaperChanger.ini` 与 `.bak` 相同且 `last_applied` 仍为原壁纸；桌面壁纸已还原为 `C:\Users\Administrator\Pictures\hipc\21bi9\如果大圣会跳极乐净土.mp4_20250117_231458.728.jpg`，WallpaperStyle=10、TileWallpaper=0；无遗留 WallpaperChanger 进程。

## 7. 边界与说明

- 48.9 MB 的余量约 1.1 MB；S4 打开的是含 573 张图的真实源，子进程解码完成后内存主进程仍 48.9 MB。手动选择器以后若增加同进程常驻资源，需要重测。
- 隔离进程方案下，系统瞬时总内存可能高于主进程读数（重型解码子进程峰值见 §5），但子进程退出后归还；主进程不再保留 WebP 解码器栈与大图解码缓冲。
- 旧版 .NET 8 WinForms 工程仍为默认入口/回退路径，源码复制自根目录后独立演化；`native\WallpaperChanger` 新架构需按 `AGENTS.md §10` 维护。
