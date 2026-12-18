# WallpaperChanger NativeAOT 重构——Phase 1 分工与契约

目标：原 `H:\Project\WallpaperChanger\*.cs`（WinForms/.NET 8 JIT，工作集 ~90MB）的**完整功能**迁移到
`native\WallpaperChanger\`：C# NativeAOT + 手写 Win32/GDI+/WIC，不引用 WinForms/WPF，稳态工作集目标 ≤50MB。
原则：**尽量不改应用源码**，靠 `Shim/` 里同名命名空间（`System.Windows.Forms`、`System.Drawing`、
`System.Drawing.Drawing2D/Text/Imaging`、`System.Windows.Media.Imaging`）的兼容类型让现有 15 个 .cs 编译。
只允许最小必要修改应用源码（WPF 解码改 WIC、AOT 反射/JSON、Theme 里 WinForms 死类型）。
禁止引入第三方 NuGet 包。旧工程文件保持不动（只读参考）。

## 构建

```
cd H:\Project\WallpaperChanger
dotnet build native\WallpaperChanger\WallpaperChanger.csproj -c Debug -p:PublishAot=false --nologo   # JIT 快速编译验证
```
AOT 发布（lead 负责，需 vcvars64，见 tmp/proto-native/REPORT.md）：
```
cmd /c 'call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul && dotnet publish native\WallpaperChanger\WallpaperChanger.csproj -c Release -r win-x64 -o native\out'
```
（先 `$env:HTTP_PROXY=$env:HTTPS_PROXY="http://127.0.0.1:7897"`；`where.exe link` 必须指向 MSVC link.exe，否则 LNK 错。）

单测各自用临时工程 `tmp\shim-tests\<agent>\` 链接自己拥有的 Shim 文件（不要动 csproj 主清单）。
本机 **不加代理也能访问的网络忽略**，改完不许 commit/push。

## 文件所有权（只有 owner 能改；需要别人改动→send_message 给对方/lead）

| owner (agent name) | 文件 |
|---|---|
| lead | `native\WallpaperChanger\WallpaperChanger.csproj`、`native\ARCHITECTURE.md`、集成修复 |
| sd-drawing | `Shim\GdiPlus.cs`(GDI+/GDI P/Invoke 底层)、`Shim\Drawing.cs`、`Shim\TextRenderer.cs` |
| wf-core | `Shim\Win32.cs`、`Shim\Control.cs`、`Shim\Form.cs`、`Shim\Application.cs`(可并入) |
| wf-shell | `Shim\NativeControls.cs`、`Shim\Menus.cs`、`Shim\Dialogs.cs`、`Shim\Misc.cs` |
| wic-codec | `Shim\Wic.cs`（WPF 同名类型 + WIC COM）、`ThumbCache.cs`、`PickerCanvas.cs` 的 WPF 部分 |
| app-logic | `Updater.cs`、`Theme.cs`、`Program.cs`、`Helpers.cs`、`HotkeyManager.cs`、`WallpaperEngine.cs`、`Config.cs` 等应用源码编译/AOT 适配（不改 Shim） |

**不要**碰别人拥有的文件；发现对方 API 缺方法，先看对方已写的源码，再发消息。文件名可按上面微调，但归属不变；新增 Shim 文件请归到对应 owner 并在完成报告里列出。

现有源码（native\WallpaperChanger\*.cs）是从旧工程拷来的原始版本；应用源码的改动要小而可审。

## 分层契约（按依赖顺序）

### 1. sd-drawing —— System.Drawing 兼容层
- 基元类型（`Color/Point/PointF/Size/SizeF/Rectangle/RectangleF/ColorTranslator?/SystemColors`）里：net8 已自带
  `System.Drawing.Primitives` 中的 `Color/Point/PointF/Size/SizeF/Rectangle/RectangleF`，**不要重复定义**（会 CS0436/冲突）；
  只补缺失的（如 `SystemColors` 在 System.Drawing.Primitives 已有，需确认；`ColorTranslator` 有）。用 `dotnet build`/tmp\precheck 验证。
- `Graphics`（GDI+ flat API 直调 `gdiplus.dll`，或对 Paint 的 HDC 场景用 GDI；自行选择但须满足语义与性能）：
  先 grep 全部源码里 `g\.` / `Graphics\.` / `new Pen` / `new SolidBrush` / `new FontFamily` / `new GraphicsPath` / `new Bitmap` / `new Icon` / `new Font` / `Region` / `LinearGradientBrush` / `ImageAttributes` / `Matrix` 等实际用到的成员清单，再实现。
  已知高频：`Graphics.FromHwnd(IntPtr)`、`FromImage(Image)`、`Clear(Color)`、`FillRectangle/FillEllipse/FillPath/FillPolygon(Draw…)` 的 int/float/Rectangle/RectangleF 重载、`DrawLine`、`DrawArc`、`DrawPath`、`DrawImage` 多种重载、`DrawString`、`MeasureString`(返回 SizeF)、`SmoothingMode/InterpolationMode/PixelOffsetMode/TextRenderingHint/CompositingQuality`、`Clip`（`Region`）、`Save()/Restore()`、`TranslateTransform/RotateTransform/ScaleTransform` 若被使用、`GetHdc/ReleaseHdc` 若被使用。
  注意：`Graphics.FromHwnd` 的释放必须 `ReleaseDC`；调用方大量 `using (Graphics g = CreateGraphics())`。
- `Pen`、`SolidBrush`、`LinearGradientBrush`、`Region`、`GraphicsPath`、`Matrix`、`StringFormat`、`ImageAttributes`、`Image`、`Bitmap`（`new Bitmap(w,h)`、`new Bitmap(w,h,PixelFormat)`、`FromStream/FromFile/FromHbitmap?`、`LockBits/UnlockBits`、`Save(string/Stream, ImageFormat)`、`Width/Height`、`Dispose`、`SetResolution`、`Clone`）、`Icon`（`ExtractAssociatedIcon`、`FromHandle`?、`Dispose`、`Width/Height`、`ToBitmap`）、`SystemIcons`（Application/Shield/…按源码）、`ImageFormat`(Png/Jpeg/Bmp/MemoryBmp)、`PixelFormat`、`ImageLockMode`、`BitmapData`。
- `Font`：ctor `(string family, float size[, FontStyle style[, GraphicsUnit unit]])`、`(FontFamily, float, FontStyle, GraphicsUnit)`；属性 `FontFamily/Size/Height?/Style/Name/OriginalFontName?`；`Dispose()`；`ToHfont()`/`FromHfont` 若被用。`GraphicsUnit.Pixel` 时 size 即像素高；Point 时 = size*dpi/72（96dpi 基准）。
  `FontFamily`：`Families` 静态属性（InstalledFontCollection）、`Name`、`IsStyleAvailable`、`Dispose`。`InstalledFontCollection`：`Families`、`Dispose`。`SystemFonts.DefaultFont` 若被用。
  原生缺字体（segui variable semibold 等）要回退到可用字体（Microsoft YaHei UI / Segoe UI / Arial），不能崩。
  GDI 侧给 TextRenderer 用的 HFONT 与 GDI+ 侧 Font 可分别创建，统一在 Font 里管理并 Dispose。
- `TextRenderer`（namespace System.Windows.Forms，可放 Shim\TextRenderer.cs）：`MeasureText(string, Font)`、`MeasureText(string, Font, Size proposed, TextFormatFlags)`、`MeasureText(IDeviceContext, string, Font[, Size, TextFormatFlags])`≈`(Graphics,…)`，`DrawText(Graphics, string, Font, Point/Rectangle, Color[, TextFormatFlags])` 重载。用 `DrawTextExW/GetTextExtentPoint32W`（user32.dll！不是 gdi32）；默认加 `DT_NOPREFIX`（WinForms 默认不解析 &），TextFormatFlags 映射：Left/Center/Right, Top/Middle/Bottom, SingleLine, WordBreak, EndEllipsis, PathEllipsis, NoPrefix, PreserveGraphicsClipping, NoClipping, TextBoxControl?。注意 CJK 字体链接。
- `Color/ColorTranslator` 等尽量用基元自带的。
- 交付：独立 tmp 工程编译通过 + 一个控制台/绘图自测（画中文/圆角/渐变到 PNG 并目测像素或尺寸）报告结果。

### 2. wf-core —— Control / Form / Application / Timer
真实 HWND 模型（每个 Control 一个子窗口，Form 一个顶层窗口），自研窗口类 + WndProc；`protected virtual WndProc(ref Message m)` 必须可被应用源码 override（Message{IntPtr HWnd; uint Msg; IntPtr WParam; IntPtr LParam; IntPtr Result}）。
- `Control`：`Handle`(lazy CreateHandle，可被 `CreateControl()/CreateGraphics()` 触发)、`CreateParams`(Style/ExStyle/ClassName/Caption 等) protected virtual、`WndProc`、`DefWndProc`、`SendMessage`? 否。
  属性：`Parent/Controls`(ControlCollection: Add/AddRange/Remove/Clear/Contains/Count/this[int]/GetEnumerator)、`Tag/Name/Text/Font/BackColor/ForeColor/Visible/Enabled/TabStop/TabIndex/Cursor/Bounds/Left/Top/Right/Bottom/Width/Height/Location/Size/ClientSize/ClientRectangle/TopLevel?/DeviceDpi/Anchor/Dock(仅 None|Fill 实用)/Padding/Margin/AutoSize?/RightToLeft?(略)/Handle/IsHandleCreated/IsDisposed/InvokeRequired/CanFocus/Focused/ContainsFocus/Capture`。
  方法：`SetBounds(x,y,w,h[,Bindspecified])`、`SetBoundsCore/UpdateBounds`、`PointToScreen/PointToClient/RectangleToScreen/RectangleToClient`、`CreateGraphics()`、`CreateControl()`、`Focus()`、`Select()`、`Invalidate()`/`Invalidate(Rectangle)`/`Update()`/`Refresh()`、`BeginInvoke(Delegate[,params])`/`Invoke(Delegate[,params])`、`BringToFront/SendToBack`、`Dispose()`、`SuspendLayout/ResumeLayout/PerformLayout`(空实现即可)、`GetNextControl?`、`SelectNextControl?` 若源码用到。
  事件：`Click/MouseClick/DoubleClick/MouseDoubleClick/MouseDown/MouseUp/MouseMove/MouseEnter/MouseLeave/MouseWheel/KeyDown/KeyUp/KeyPress/Paint/Resize/SizeChanged/LocationChanged/Enter/Leave/GotFocus/LostFocus/TextChanged/Validating?/HandleCreated/HandleDestroyed/VisibleChanged/EnabledChanged/BackColorChanged/ForeColorChanged/FontChanged/ParentChanged`（EventHandler / MouseEventHandler / KeyEventHandler / KeyPressEventHandler / PaintEventHandler / CancelEventHandler…）。
  virtual：`OnPaint/OnPaintBackground/OnMouseDown/Up/Move/Enter/Leave/Wheel/OnClick/OnDoubleClick/OnKeyDown/Up/Press/OnResize/OnSizeChanged/OnLocationChanged/OnGotFocus/OnLostFocus/OnEnter/OnLeave/OnTextChanged/OnVisibleChanged/OnEnabledChanged/OnHandleCreated/OnHandleDestroyed/OnMouseCaptureChanged/OnParentChanged/OnDpiChanged?/OnMouseHover?/OnScroll?`、`IsInputKey(Keys)/IsCharInput?`、`ProcessDialogKey/ProcessCmdKey`、`DefaultSize?`。
  `CreateParams` 尊重 `WS_*`/`WS_EX_*` 掩码；`Region` 属性支持（若有使用：`new Region(GraphicsPath)`→SetWindowRgn）。
  双缓冲绘制：WM_PAINT 用内存 DC 画再 BitBlt（或 WS_EX_COMPOSITED），`OnPaintBackground` 默认填 BackColor（若为 Transparent/alpha=0 用父 BackColor）；不要擦除闪烁（处理 WM_ERASEBKGND return 1）。
  鼠标：WM_MOUSEMOVE/LBUTTONDOWN/UP/DBLCLK/RBUTTON…、TrackMouseEvent 触发 WM_MOUSELEAVE、WM_MOUSEWHEEL 路由、WM_SETCURSOR 用 Cursor 属性、按下时 SetCapture/释放；按钮/文本等由子类行为自己处理（基类只发事件）。
  键盘：WM_KEYDOWN/UP/CHAR → OnKeyDown/Up/Press + 事件；`Form.KeyPreview`；`ProcessDialogKey/ProcessCmdKey`（Escape/Enter/Tab）供 Form/KitDropdown 列表使用；WM_SETFOCUS/KILLFOCUS → OnGotFocus/OnLostFocus + Enter/Leave。
  `Control.BeginInvoke`：投递到创建线程（PostMessage WM_APP 队列），即使 handle 未创建也排队到该控件的 UI 线程；`Invoke` 同步等待。
  `Timer`（System.Windows.Forms.Timer）：Interval/Enabled/Tick/Start()/Stop()/Dispose()；用本线程 SetTimer（隐藏 timer 窗口）+ WM_TIMER 派发；Enabled=true 时在 UI 线程派发；dispose 后不再派发。
- `Form : Control`：`Show()/Show(owner)/ShowDialog()/ShowDialog(owner)/Close()/Activate()/Hide()`、`DialogResult`、`AcceptButton/CancelButton`、`KeyPreview`、`FormBorderStyle`(None/FixedSingle/FixedDialog/Sizable…)、`StartPosition`(Manual/CenterScreen/WindowsDefaultLocation/CenterParent…)、`WindowState`(Normal/Maximized/Minimized)、`MaximizeBox/MinimizeBox`、`ShowInTaskbar`、`TopMost`、`ActiveForm`、`Owner`、`Icon`、`ClientSize/Size/Location`(含非客户区换算 AdjustWindowRectEx)、`AutoScaleMode`/`AutoScaleDimensions`(仅存储、不崩)、`DialogResult` 的 ShowDialog 模态循环（EnableWindow(owner,false)，WM_QUIT/关闭返回）、`OnLoad/OnShown?/OnFormClosing(FormClosingEventArgs)/OnFormClosed/OnClosing?/OnActivated/OnDeactivate`、`CloseReason`(UserClosing/None/WindowsShutDown…)、`Application.ExitThread?`、`WM_CLOSE` 默认→OnFormClosing（可 Cancel）→Destroy→EndDialog loop；WM_NCDESTROY 清理。
  `Form.Show()`：非模态—创建顶层 HWND、ShowWindow、UpdateWindow，返回后继续；`ShowDialog` 模态阻塞；`Application.Run(form)` 消息循环直到 WM_QUIT 或主窗关闭→退出。`Application.Exit()`→PostQuitMessage/关闭循环。`Application.DoEvents()` PeekMessage 泵。`Application.OpenForms`、`AddMessageFilter/IMessageFilter`、`ExecutablePath`、`ProductVersion`、`EnableVisualStyles/SetCompatibleTextRenderingDefault/SetHighDpiMode/SetUnhandledExceptionMode/ThreadException`（兼容 no-op 或接 Application.ThreadException；AppDomain.UnhandledException 原生可用）。
  `Application.SetHighDpiMode` → 初始化时 `SetProcessDpiAwarenessContext(PER_MONITOR_AWARE_V2)`（最好在 Form 创建前/Program.Main 开头）。DPI：`GetDpiForWindow`，没有则 96。
  顶层窗体需要支持无边框拖动（应用直接 `SendMessage(frame.Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0)` → 原 DefWindowProc 处理 WM_NCLBUTTONDOWN 即可）、`WM_DPICHANGED` 通知帧并调用 `OnDpiChanged`(若源码 override 名称匹配，查 MainForm 实际签名)；`ShowWindow(SW_HIDE/SW_SHOW)`、托盘唤起 `ShowFromTray` 用 `Visible=true` 等。
  `Application.Run` 前允许 `Application.ThreadException` 等注册；全局异常：消息循环 DispatchMessage 外包 try/catch → 触发 ThreadException。
- `Win32.cs`：集中 P/Invoke（user32/gdi32/kernel32/shell32/comdlg32/dwmapi/ole32/imm32…）和常量，供 core/shell 共用；不要与 sd-drawing 的 GdiPlus.cs 重复声明 gdiplus 函数。
- 交付：tmp 独立工程能编译并起一个自测窗口/消息泵（无头自动化可用定时关闭）。

### 3. wf-shell —— 原生控件 + 托盘/菜单 + 对话框/杂项（依赖 wf-core 的 Control/Form；边写边看 wf-core 文件，接口不一致发消息对齐）
- `Button`（FlatStyle/FlatAppearance{BorderSize,BorderColor,MouseOverBackColor,MouseDownBackColor}/UseVisualStyleBackColor/DialogResult/Click/Text… Theme.cs 会对它们设这些属性）、`Label`（AutoSize/AutoEllipsis/TextAlign/平铺背景）、`TextBox`（Text/TextChanged/Enter/Leave/Focus/SelectAll?/Multiline?/BorderStyle?/MaxLength? 按使用）、`ComboBox`（DropDownStyle=DropDownList、Items(Add/AddRange/Clear/Count/this/Clear/AddRange)、SelectedIndex/SelectedItem/SelectedIndexChanged/SelectedValue?、DropDownHeight/DropDownWidth/IntegralHeight/MaxDropDownItems、BeginUpdate/EndUpdate?）、`ScrollableControl`（AutoScroll/AutoScrollPosition/AutoScrollMinSize、ClientSize；PickerCanvas 自绘滚动：需要鼠标滚轮→改 AutoScrollPosition 并触发 OnScroll/Invalidate/布局；必须显示/可拖滚动条或至少滚轮+拖动可用；与真实 WinForms 一样 AutoScrollPosition 读回为负偏移）、`Panel`（容器，也可自绘）、`ToolTip`（存属性 + SetToolTip，可先空实现）、`Padding`（若 Drawing 未提供）。
  Button/Label 可自绘实现；TextBox/ComboBox 推荐用标准 Win32 EDIT/COMBOBOX 子类化以保留输入法/选择/下拉行为，但必须正确响应主题颜色（dark 的底色/字色/下拉列表 owner-draw）、字体、焦点、Visible/Enabled；具体自定。全部控件必须与 `Theme.ApplyTo` 的 `is Button/is ComboBox/is TextBox` 分支和 `FlatAppearance` 兼容。
- `Menus.cs`：`ContextMenuStrip`（Items: Add(string, EventHandler)/Add(ToolStripItem)/AddRange/Remove/Clear/Count/this）；`ToolStripMenuItem`（Text/Click/Enabled/Checked/Image?/ForeColor?/DropDownItems?/ShortcutKeyDisplayString?）；`ToolStripSeparator`；`NotifyIcon`（ctor(IContainer?)或()、`Icon/Text/Visible/ContextMenuStrip/ShowBalloonTip(int,string,string,ToolTipIcon)`、`MouseClick/MouseDoubleClick/MouseMove`、`Dispose`）→ Shell_NotifyIconW、托盘回调、右键弹出自绘菜单（暗/亮主题色取 Theme/DarkMenu 颜色；键盘 Esc、失焦关闭；点击项触发 Click）。检查 MainForm 实际传给 ContextMenuStrip/ToolStripMenuItem 的全部成员和事件（Opening? Items.Add 形式?）再定接口。
- `Dialogs.cs`：`MessageBox.Show(...)`（多种重载、MessageBoxButtons/MessageBoxIcon/MessageBoxDefaultButton/DialogResult、指定 owner）→ MessageBoxW；`FolderBrowserDialog`（Description/ShowNewFolderButton/SelectedPath/ShowDialog()/Dispose）与 `OpenFileDialog`（Filter/Title/InitialDirectory/Multiselect/FileName/FileNames/FilterIndex/ShowDialog()…）先 grep MainForm/Updater 等真实用法；能用 COM IFileOpenDialog/IFileDialog 或 SHBrowseForFolder/GetOpenFileName 即可，深色不要求。`DialogResult` enum 已由 wf-core 定义（或 shell 定义，协调）。
- `Misc.cs`：`Screen`（PrimaryScreen/FromControl/FromRectangle/AllScreens、Bounds/WorkingArea/DeviceName）→ Monitor API；`Cursors`(Default/Hand/IBeam/SizeNS/SizeWE/SizeNWSE/SizeNESW/No/Wait/AppStarting…) + `Cursor` 类（`Current`?）；`SystemInformation`（VerticalScrollBarWidth/HorizontalScrollBarWidth…按使用）；`SystemColors` 若 Drawing 未提供；`ToolTipIcon`、`CloseReason`、`FormBorderStyle`、`FormStartPosition`、`FormWindowState`、`DialogResult`、`MouseButtons`、`Keys`（含 modifiers 组合 KeyCode 掩码；`Keys.Control|Keys.D1`、`Keys.NumPad0` 等，值须与 Win32 VK 一致，Keys=uint enum；修饰符 Modifiers=0x10000? 与真实 WinForms 不同也行但源码内部一致；KeyEventArgs/KeyPressEventArgs/KeyEventHandler 等在 wf-core 定义）。凡两边都可能定义的枚举/EventArgs 只放 wf-core，shell 依赖之，不要重复。
- 交付：tmp 独立工程编译；报告实现取舍/未实现项。

### 4. wic-codec —— WPF 解码替换为 WIC
- 参考原型 `tmp\proto-native\Wic.cs`（已实测：直连 COM vtable，扁平接口；解码 1200x800 JPEG/PNG；不用 WIC 时 .NET 自带无位图解码）。
- 方案自选：在 `Shim\Wic.cs` 提供 `System.Windows.Media.Imaging` 最小同名类型（BitmapDecoder/BitmapFrame/BitmapSource/FormatConvertedBitmap/BitmapImage?/BitmapCacheOption/BitmapCreateOptions/PixelFormats/TransformedBitmap?/BitmapEncoder?…按 ThumbCache 实际用到的）让 `ThumbCache.cs`、`PickerCanvas.cs` 不改或极少改；解码结果必须能落到 sd-drawing 的 `Bitmap/Image`（如 `Bitmap.FromWic`/内部构造，或由你与 sd-drawing 协商其 Bitmap 的像素构造入口——发消息给 sd-drawing）。
- 保留功能：EXIF 方向处理（ThumbCache 原有逻辑）、WIC 边解码边降采样、≤50MP 防线、缩略图生成尺寸（374x210/264x148/picker 格）、alpha、JPEG/PNG/BMP/GIF/TIFF/WebP 能解（WIC 内置）。要求 `ThumbCache.cs` 既有语义（缓存键/目录/prune）不动。
- 不要编辑别人的 Shim 文件；需要 sd-drawing 的 `Bitmap` 增加构造/像素入口就消息协商，或使用其已提供的 API。
- 交付：先交 Wic 最小测试（临时工程，从 `tmp\proto-native\samples` 或本机图片解码出指定尺寸并保存 PNG），再改源码文件。

### 5. app-logic —— 应用源码 AOT 适配
- `Theme.cs`：去掉 shim 不提供的 WinForms 死类型分支（RichTextBox/ListView/GroupBox、DarkMenuRenderer/ToolStripProfessionalRenderer/ToolStripProfessionalRenderer/ProfessionalColorTable）；`ApplyMenuStrip` 改为适配自研 `ContextMenuStrip`（与 wf-shell 对齐，可先写 `if (menu != null) {…}` 设置自研属性或调用 `menu.ApplyTheme()`）；`ApplyTo` 里对 `is Button/is ComboBox/is TextBox` 的属性赋值保留（Theme 引用的 FlatAppearance 等由 shell 提供）。其余颜色/字体逻辑一字不改。字体相关用 sd-drawing 的 InstalledFontCollection/FontFamily/Font。
- `Updater.cs`：`SocketsHttpHandler`→可保留或 `HttpClientHandler`（无 AOT 问题）；`System.Text.Json` 的 `JsonSerializer.Deserialize<T>` 改为 `JsonDocument`/`Utf8JsonReader` 手写解析，行为对齐 `/updatetest` 断言（版本比较、Release JSON 解析、digest/SHA256、镜像顺序、check_updates 往返）。
- `Program.cs`：编译适配 + 保证诊断开关在 AOT 下工作（lead 已在 csproj 设 `TrimmerRootAssembly` 保留反射元数据；若仍有反射问题向 lead 报告具体位置，改调用内部接口要小）。`Application.SetHighDpiMode` 等由 shim 提供。
- `WallpaperEngine.cs/HotkeyManager.cs/Helpers.cs/Config.cs/ImageScanner.cs/Loc.cs/ManualPickerForm.cs/MainForm.cs`：只修编译错误（Win32 P/Invoke 与 shim 重名/冲突等），不改逻辑；若必须改大块先消息 lead。
- 编译：用 `dotnet build native\WallpaperChanger\WallpaperChanger.csproj -c Debug -p:PublishAot=false`；其他 agent 的文件可能暂缺，只关注属于你文件的错误，并向对应 owner 发消息说明缺的成员。可先建自己的临时工程验证局部。
- 不要编辑 Shim/*。

## 验收阶段（lead）
1. JIT 构建通过 → 2. headless 回归：`/pickertest /ordertest /cfgtest /langtest /updatetest` 与原型验证项 → 3. AOT publish（vcvars64）→ 4. 实机截图对比 `/dpiwindow`、`/pickerwindow`、托盘、手动挑选、换壁纸 → 5. tmp\measure\Measure-ProcessMemory.ps1 测稳态 WS，场景：托盘隐藏/显示主窗/选择器与缩略图/切页/轮换后。

## 协作规则
- 完成或遇到阻塞：立刻 send_message 给 lead（及受影响的 owner），说明状态/文件/需要的接口/复现方式。
- 中间检查点也简短汇报；不要等全部完美才报。
- 修改应用源码要记录在你给 lead 的最终报告里（文件+原因），便于 code review。
- 所有验证用真实命令输出，不臆测。
