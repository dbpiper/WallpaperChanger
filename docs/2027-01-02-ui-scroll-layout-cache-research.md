# UI 滚动/布局缓存与显式失效：一手资料研究

- 日期：2027-01-02
- 问题来源：对「缓存场景列表布局/测量与滚动布局」提案的质疑——「缓存意味着潜在的冲突。我们的做法是大家都有的共识么？」
- 研究对象：`H:\Project\WallpaperChanger`（C# / .NET 8 NativeAOT，手写 Win32/WinForms Shim，自绘控件）
- 结论定位：本文区分**一手文档/源码原文明确说明**与**基于原文的推断**，所有结论均给出出处 URL。

---

## 0. 结论摘要

1. **「缓存派生布局 + 显式失效」是主流 UI 框架的共同做法，且是一手文档/源码直接写明的事实**，不是社区习惯。WPF、WinUI、Android、Flutter、Chromium LayoutNG 都在缓存布局结果（测量尺寸、排列矩形、物理片段/布局片段），并通过脏标记、失效 API、约束/输入相等性判断来控制重算。
2. **缓存的对象不同**：主流框架缓存的是**派生布局（derived layout）**——由输入状态（可用空间、约束、样式、子项列表、DPI/缩放、文本等）计算出的几何结果；业务状态（配置、场景数据、用户输入）仍然是可变的单一数据源。派生缓存可以随时丢弃重算，因此与「业务状态缓存冲突」不是同一类问题。
3. **冲突/过期不是靠「不要缓存」，而是靠「缓存键 + 脏标记 + 显式失效」防住**：
   - WPF 用 Measure/Arrange 双队列、`InvalidateMeasure`/`InvalidateArrange` 和 `AffectsMeasure`/`AffectsArrange` 元数据；
   - Flutter 用 `_needsLayout` 脏标记 + `constraints == _constraints` 相等性判断 + relayout boundary 截断传播；
   - Chromium LayoutNG 用输入元组（样式、子节点、`ConstraintSpace`）相等性缓存 `PhysicalFragment`，并明确要求布局不得读取该集合之外的信息，否则「破坏缓存行为」；
   - Android 用测量/布局两遍，`requestLayout()` 触发遍历，`invalidate()` 只重绘；RecyclerView 明确允许「未请求布局的干净 View 可被 LayoutManager 直接重新定位而无需重新测量」。
4. **仓库当前「每滚一格就全量重排/重新测文字」不是主流做法**。它更像「用全量布局来模拟滚动」，而不是主流框架的「滚动只改偏移/视口，不重算布局」。是否必须立即改需结合工作量判断，但从一手资料看它属于**实现上的少数派/性能上的 outlier**。
5. **Win32 层面**：`WS_EX_COMPOSITED` 的官方承诺只有「按自底向上绘制所有后代窗口 + 双缓冲避免闪烁」，并注明与 `CS_OWNDC`/`CS_CLASSDC`/`CS_PARENTDC` 不兼容；Win32 官方滚动 API（`ScrollWindowEx`）明确提示跨视口子窗口应使用 `DeferWindowPos`，高精度滚轮（`WHEEL_DELTA=120`）要求累加 delta 或按比例滚动。官方文档没有要求「每个滚轮刻度移动所有子 HWND」，也没有说不能这样做；从文档给出的机制看，主流做法是用滚动偏移/裁剪/虚拟化避免整棵子树重排。

---

## 1. 布局缓存 + 显式失效是标准模式

### 1.1 WPF（Windows Presentation Foundation）

**原文明确：**

- WPF 布局由 Measure 和 Arrange 两个 pass 组成：Measure 计算 `DesiredSize` 并由 `Measure` 保存供 Arrange 使用；Arrange 使用父元素生成的矩形确定子元素最终位置。参见 Microsoft Learn《Layout》"Measuring and Arranging Children"：
  - <https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/layout>
  - 原文：*"The DesiredSize value is stored by Measure for use during the content arrange pass."*
- 布局系统维护 **Measure 和 Arrange 两个独立的失效队列**，按视觉树顺序排序；**重复项自动移除**，已通过布局校验的元素自动从队列移除；先清 Measure 队列再清 Arrange 队列。参见 `UIElement.Measure(Size)` 的 Remarks：
  - <https://learn.microsoft.com/en-us/dotnet/api/system.windows.uielement.measure?view=windowsdesktop-11.0>
  - 原文：*"The layout system keeps two separate queues of invalid layouts, one for Measure and one for Arrange. The layout queue is sorted based upon the order of elements in the visual tree ... Duplicate entries are automatically removed from the queue, and elements are automatically removed from the queue if they are already layout-validated."*
- 显式失效 API：
  - `UIElement.InvalidateMeasure()`：使元素的测量状态失效，内部同时调用 `InvalidateArrange()`；布局更新**异步**发生，除非调用 `UpdateLayout()`。原文还警告频繁调用有显著性能后果，且通常只在自定义完整布局实现、直接操作元素树等高级场景才需要调用：
    - <https://learn.microsoft.com/en-us/dotnet/api/system.windows.uielement.invalidatemeasure?view=windowsdesktop-11.0>
  - `UIElement.InvalidateArrange()`：使排列状态失效；同样提示频繁调用有显著性能后果：
    - <https://learn.microsoft.com/en-us/dotnet/api/system.windows.uielement.invalidatearrange?view=windowsdesktop-11.0>
- 哪些属性变化会触发重排由依赖属性元数据标记 `AffectsMeasure` / `AffectsArrange` 表达；《Layout》"Layout Performance Considerations" 明确说这些 flag 提供了「哪些属性值变化会强制递归更新布局系统」的线索：
  - <https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/layout>
- 性能指南《Optimizing Performance: Layout and Design》明确说布局 pass 是数学密集型过程，子元素越多计算越多，应「尽可能减少不必要的布局 pass 调用」，并列出了触发新布局 pass 的条件（增删子项、LayoutTransform、`UpdateLayout`、带影响 Measure/Arrange 元数据的依赖属性变化）：
  - <https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-layout-and-design>
- 虚拟化：同一篇性能文档建议大子项集合使用 `VirtualizingStackPanel`，只保留视口内对象在内存中，性能显著提升：
  - <https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-layout-and-design>
  - `VirtualizingStackPanel` API 文档：*"The VirtualizingStackPanel calculates the number of visible items ... to create UI elements only for visible items."*，且默认 `IsVirtualizing=true`：
    - <https://learn.microsoft.com/en-us/dotnet/api/system.windows.controls.virtualizingstackpanel?view=windowsdesktop-11.0>

**推断（基于原文）：** WPF 的缓存键是「可用空间/约束 + 依赖属性状态 + 树结构变化 + 显式失效标记」；布局结果是派生数据，不需要和业务状态形成第二份真相，因为它由布局系统从元素树和属性推导，失效后异步重算。所谓「缓存冲突」在 WPF 中的防法是**单一失效入口 + 队列去重 + 先 Measure 后 Arrange 的顺序约束**。

### 1.2 WinUI / WinAppSDK（XAML）

**原文明确：**

- `UIElement.InvalidateMeasure()`（WinUI）Remarks：
  - `UpdateLayout` 大致等价于依次调用 `InvalidateMeasure` 和 `InvalidateArrange`；
  - 应用代码强制布局「通常不建议」，过度使用会导致性能差；
  - 布局系统会**异步处理更新**，并**自带父子级联布局变化的优化**，应用代码强制布局可能**与这些优化相悖**（原文：*"forcing layout with app code can work against such optimizations"*）；
  - 建议「deliberately and sparingly」使用。
  - <https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.uielement.invalidatemeasure?view=windows-app-sdk-1.5>
- `UIElement.InvalidateArrange()`（WinUI）同样说明布局更新是异步的：
  - <https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.uielement.invalidatearrange?view=windows-app-sdk-1.5>
- ListView/GridView UI 虚拟化：靠近视口（几页之外）时框架生成 UI 并**缓存**；不太可能再显示时**回收内存**：
  - <https://learn.microsoft.com/en-us/windows/apps/develop/performance/optimize-gridview-and-listview>
  - 原文：*"When items are close to being scrolled into view (a few pages away), the framework generates the UI for the items and caches them. When it's unlikely that the items will be shown again, the framework reclaims the memory."*
  - 文档还警告：自定义 `ItemsPanel` 若使用非虚拟化面板（`StackPanel`/`WrapGrid` 等）就不会获得虚拟化：
    - 同页 "UI virtualization" 小节。

**推断：** WinUI 与 WPF 同源，都把布局视为可失效的派生状态，由框架批量异步执行；应用层应通过修改状态/属性触发失效，而非在滚动时手动强制全量布局。

### 1.3 Android Views

**原文明确：**

- Android 绘制是两遍流程：**measure pass**（`measure(int,int)` 自顶向下遍历，结束时每个 View 保存测量值）和 **layout pass**（`layout(int,int,int,int)` 自顶向下，父级用测量尺寸定位所有子级）。参见 Android Developers《How Android draws views》：
  - <https://developer.android.com/guide/topics/ui/how-android-draws>
  - 原文：*"At the end of the measure pass, every View stores its measurements. The framework performs the second pass in layout(int, int, int, int) and is also top-down."*
- 同一页说明 `invalidate()` 是请求重绘；`requestLayout()` 是发起布局：
  - <https://developer.android.com/guide/topics/ui/how-android-draws>
- 《Optimize a custom view》明确：`requestLayout()` 会让 Android UI 系统**遍历整个 View 层级**计算每个 View 需要多大；如果发现冲突测量，可能**多次遍历**；深层嵌套 ViewGroup 会造成性能问题，应保持层级浅；复杂 UI 可写自定义 `ViewGroup`，利用应用特定假设**避免遍历子级计算测量**：
  - <https://developer.android.com/develop/ui/views/layout/custom-views/optimizing-view>
  - 原文：*"When a view calls requestLayout(), the Android UI system traverses the entire view hierarchy to find how big each view needs to be. If it finds conflicting measurements, it might traverse the hierarchy multiple times."*
- `RecyclerView` 的回收/复用：
  - 《Create dynamic lists with RecyclerView》原文：*"When an item scrolls off the screen, RecyclerView doesn't destroy its view. Instead, RecyclerView reuses the view for new items that have scrolled onscreen."*
    - <https://developer.android.com/develop/ui/views/layout/recyclerview>
  - `RecyclerView.Recycler` API 文档原文：*"Clean views that have not requested layout may be repositioned by a LayoutManager without remeasurement."*
    - <https://developer.android.com/reference/androidx/recyclerview/widget/RecyclerView.Recycler>

**推断：** Android 将「布局（昂贵、可能遍历整棵树）」与「重绘（`invalidate`，较便宜）」严格分开；RecyclerView 更明确把「未请求布局的干净 View 直接重新定位而不重新测量」作为设计前提。滚动复用/重新定位路径必须避免无谓的 `requestLayout()`。

### 1.4 Flutter

**原文明确：**

- `RenderObject.markNeedsLayout()`：把布局信息标脏并注册到 `PipelineOwner`，或按是否为 **relayout boundary** 上抛给父级；机制目的是**批量合并多次连续写入、去掉重复计算**：
  - <https://api.flutter.dev/flutter/rendering/RenderObject/markNeedsLayout.html>
  - 原文：*"Rather than eagerly updating layout information ... we instead mark the layout information as dirty ... This mechanism batches the layout work so that multiple sequential writes are coalesced, removing redundant computation."*
- `RenderObject.layout(Constraints, {parentUsesSize})`：
  - 若父级读取子级布局信息，必须传 `parentUsesSize: true`，此时子级标脏会一并标记父级；否则子级可在约束内改变布局信息而不通知父级；
  - 父级 `performLayout` 应无条件调用所有子级 `layout()`，而由 `layout()` 在子级无需更新时提前返回；
  - 实现源码：`if (!_needsLayout && constraints == _constraints) { ... return; }`，即**缓存命中键 = 未标脏 + 约束相等**；relayout boundary 由 `!parentUsesSize || sizedByParent || constraints.isTight || parent == null` 定义。
  - <https://api.flutter.dev/flutter/rendering/RenderObject/layout.html>
  - 实现地址（API 文档内链）：`packages/flutter/lib/src/rendering/object.dart`

**推断：** Flutter 的核心布局缓存条件完全可以类比为：`dirty == false && key == currentKey` 才复用；否则重算。缓存键是「约束 + 父级是否依赖子级尺寸」；任何输入变化必须让节点标脏，否则会命中旧布局（框架通过 setter 自动 `markNeedsLayout` 与 `parentUsesSize` 传播来避免）。

### 1.5 Chromium / Blink LayoutNG

**原文明确：**

- LayoutNG 的每个 `LayoutAlgorithm` 输入是固定元组：`BlockNode`、`ComputedStyle`、子 `BlockNode` 列表及各自样式、`ConstraintSpace`（以及 TODO 中的 BreakTokens）。文档明确：*"The current layout should not access any information outside this set, this will break invariants in the system. (As a concrete example we intend to cache PhysicalFragments based on this set, accessing additional information outside this set will break caching behaviour)."*
  - <https://chromium.googlesource.com/chromium/src/+/HEAD/third_party/blink/renderer/core/layout/layout_ng.md>（"High level overview"）
- "Fragment Caching" 小节：
  - 布局后缓存结果片段；
  - 在 `LayoutBlockFlow` 上存储**输入 constraint space** 与**结果 fragment**；
  - 只有 **constraint space 完全相同（`operator==`）**、**没有 break token**、且**节点未被标记为需要布局**时才复用；
  - `CachedLayoutResult` 每次克隆 fragment（不含 offset）供父算法定位；
  - 原文解释 `NeedsLayout()` 检查的原因：*"We need the NeedsLayout() check because we currently have no other way to ensure that relayout happens when style or children change."*
  - 同页 "Fragment Caching" 小节。

**推断（原文已接近直说）：** 这是一个最明确的「缓存派生布局 + 用输入相等性 + 脏标记防过期」范本。它同时暴露了缓存的代价：**必须保证输入集合完整**；一旦布局依赖了元组外的状态（例如全局字体/主题/语言/DOM 外部状态），缓存就会读到旧值，所以文档把「只读输入元组」列为系统不变量，并用 `NeedsLayout()` 兜底。

---

## 2. Win32 滚动的最佳实践

### 2.1 滚轮消息与高精度滚轮/触控板

**原文明确：**

- `WM_MOUSEWHEEL`：
  - `wParam` 高位表示滚轮旋转距离，以 `WHEEL_DELTA`（120）的倍数或分数表示；
  - 原文：*"The wheel rotation will be a multiple of WHEEL_DELTA, which is set at 120. This is the threshold for action to be taken, and one such action ... should occur for each delta."*
  - 原文：*"The delta was set to 120 to allow Microsoft or other vendors to build finer-resolution wheels ... To use this feature, you can either add the incoming delta values until WHEEL_DELTA is reached ..., or scroll partial lines in response to the more frequent messages. You can also choose your scroll granularity and accumulate deltas until it is reached."*
  - <https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-mousewheel>
- 高精度触控板：
  - 《Windows precision touchpad devices》：默认产生 **ultra-high precision** 滚轮消息；应用应查看鼠标滚轮消息中的 scroll delta 并相应调整；若不处理，可能过度滚动或滚动不正确；可选通过 manifest 退到 high precision（`delta = 40`）或标准消息（`delta = 120`）。
  - <https://learn.microsoft.com/en-us/windows/win32/w8cookbook/windows-precision-touchpad-devices>
- `WM_POINTERWHEEL`（指针输入/触控板相关）：`wParam` 含指针 ID 与滚轮 delta，可用 `GET_WHEEL_DELTA_WPARAM` 提取，返回带符号 short；应用处理则返回 0，否则调用 `DefWindowProc`：
  - <https://learn.microsoft.com/en-us/windows/win32/inputmsg/wm-pointerwheel>

**对本仓库的直接含义（原文依据）：** 当前 `PageStack.HandleMouseWheel` 用 `Math.Sign(-delta)` 决定步长，`SceneForm.HandleMouseWheel` 固定每消息 ±72 设计像素，都忽略了 delta 大小；按 `WM_MOUSEWHEEL`/precision touchpad 文档，应**累加余量并按比例滚动**（例如维护 wheel remainder，按 `delta / WHEEL_DELTA` 换算，或支持部分滚动），否则高精度触控板会以 delta=1/40 发送消息时出现滚动幅度不符或过滚。

### 2.2 `ScrollWindowEx`

**原文明确：**

- `ScrollWindowEx` 滚动窗口客户区内容；`SW_INVALIDATE` 在滚动后使 `hrgnUpdate` 区域失效，`SW_ERASE` 在配合 `SW_INVALIDATE` 时发送 `WM_ERASEBKGND`；若不指定 `SW_ERASE`/`SW_INVALIDATE`，滚出区域不会被失效。
  - <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-scrollwindowex>
- `SW_SCROLLCHILDREN` 的明确警告：滚动与 `prcScroll` 矩形相交的子窗口时，若子窗口只有一部分在源矩形内，系统**不能正确更新屏幕**——滚出部分不会擦除、也不会正确重绘到新位置。文档建议：*"To move child windows that do not lie completely within the rectangle specified by prcScroll, use the DeferWindowPos function."*
  - 同上。

**推断：** Win32 文档本身承认「滚动时搬动子 HWND」是受支持但棘手的路径，并给出了批量/正确的替代 API（`DeferWindowPos`）。它并没有说每刻度移动所有子 HWND 是最佳实践；相反，对大量子窗口，文档更推荐滚动客户区/无效区域重绘或批量移动。

### 2.3 `BeginDeferWindowPos` / `DeferWindowPos` / `EndDeferWindowPos`

**原文明确：**

- `BeginDeferWindowPos(nNumWindows)` 为多窗口位置结构分配内存并返回句柄；
- `DeferWindowPos` 填充一个或多个待移动窗口的目标位置；`EndDeferWindowPos` 一次性按结构中的信息重定位窗口；
- 若结构需要扩容而系统内存不足，整个序列失败；应指定所需最大窗口数以便早期检测失败。
- <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-begindeferwindowpos>

**对本仓库的含义（推断）：** 如果仍保留「移动每个卡片 HWND」的实现，至少应在一个滚动帧内用 `BeginDeferWindowPos`/`DeferWindowPos`/`EndDeferWindowPos` 批量提交，而不是每个卡片、每次 `SetBounds` 立即 `SetWindowPos`（当前 `PageStack.Relayout` 每卡片还调用两次 `SetBounds`）。这能减少中间帧和逐窗口刷新。

### 2.4 `SetWindowPos`

**原文明确：**

- `SetWindowPos` 改变窗口大小、位置、Z 序；
- `SWP_NOREDRAW`：不重绘变化，设置后应用必须显式失效/重绘窗口和父窗口需要重绘的部分；
- `SWP_NOCOPYBITS`：丢弃客户区全部内容；不设置时，系统会保存有效内容并在移动/调整后拷回（说明默认行为涉及复制位图内容）；
- `SWP_NOACTIVATE` 不激活窗口；`SWP_NOZORDER` 保持 Z 序。
- <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos>

**推断：** 逐个 `SetWindowPos` 移动子窗口，默认会触发子窗口/父窗口的保存位复制与重绘；在滚动高频路径上每帧每卡片调用两次，会放大窗口管理器与 GDI 重绘工作。官方文档没有单独给出 `SetWindowPos` 性能基准，但给出了 `DeferWindowPos` 作为批量移动设施。

### 2.5 「移动所有子 HWND」是否标准？

- **原文没有直接说「每滚轮刻度移动每个子 HWND 是非标准/错误的」**（不能伪造直接引文）。
- 可确认的事实：
  - Win32 文档提供 `ScrollWindowEx`（滚动客户区内容 + 失效区域）和 `DeferWindowPos`（批量移动子窗口）；
  - `WM_MOUSEWHEEL` 要求处理 delta 累积/细粒度滚动；
  - `WS_EX_COMPOSITED` 的官方定义是「按自底向上绘制所有后代窗口并双缓冲」，并不改变布局计算，只是合成/绘制方式。
- **推断：** 主流桌面框架（WPF/WinUI）与移动/网页框架（Android/Flutter/Chromium）都让**滚动只修改滚动偏移/视口，不重新执行完整布局**；Win32 的 `ScrollWindowEx` + `WM_PAINT` 偏移绘制也是同一思路。因此「每个 wheel notch 全量 `Relayout()` + 双重 `SetBounds` + 重新测文字」在方法上偏离主流。

---

## 3. 双缓冲/合成 vs 逐子重绘

### 3.1 `WS_EX_COMPOSITED` 官方定义与限制

- 原文定义（《Extended Window Styles》）：`WS_EX_COMPOSITED`（0x02000000L）
  - *"Paints all descendants of a window in bottom-to-top painting order using double-buffering. Bottom-to-top painting order allows a descendent window to have translucency (alpha) and transparency (color-key) effects, but only if the descendent window also has the WS_EX_TRANSPARENT bit set. Double-buffering allows the window and its descendents to be painted without flicker. This cannot be used if the window has a class style of CS_OWNDC, CS_CLASSDC, or CS_PARENTDC."*
  - Windows 2000 不支持该样式。
  - <https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles>
- WinForms `Control.DoubleBuffered` 文档：`true` 表示用辅助缓冲区重绘表面以减少/防止闪烁；原文解释缓冲图形先把更新写入缓冲区再快速转到显示表面，因此减少逐步重绘造成的闪烁：
  - <https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.control.doublebuffered?view=windowsdesktop-11.0>

**事实 vs 本地测量：**

- 官方文档只承诺「无闪烁」与「自底向上双缓冲」以及类样式限制；**未给出内存开销数值**。
- 仓库注释中「约占 3 MB 工作集」是本地测量，不是 Microsoft 文档数据；应作为本机观测值而非普遍规律。
- 推断：`WS_EX_COMPOSITED` 并不减少布局/重排计算量，也不减少子窗口移动次数；它是在**合成阶段**把整棵后代窗口树离屏绘制后一次呈现，以换取原子帧。代价是该子树内容需要额外离屏表面与整树重绘。若滚动本身不再移动/重绘每个子 HWND（改为滚动偏移绘制或只更新视口），对合成样式的依赖也会下降。

### 3.2 保留模式/合成框架的做法

- WPF/WinUI：布局结果是保留的（Measure/Arrange + 后续只更新变化部分），滚动由 `VirtualizingStackPanel`/`ScrollViewer`/ListView 的视口和虚拟化面板处理；`VirtualizingStackPanel` 只为可见项创建 UI 元素（见 §1.1、§1.2 引用）。
- Flutter：`markNeedsLayout` 把布局标脏后由 pipeline 批量更新；`layout()` 在约束相同时可提前返回（§1.4）；`markNeedsPaint` 文档说明 `RepaintBoundary` 把子树限定到自己的 layer，从而限制需要标脏的节点数量（见 <https://api.flutter.dev/flutter/rendering/RenderEditable/markNeedsPaint.html> 引用的 See also 说明；`RepaintBoundary` 作为独立重绘边界）。
- Chromium LayoutNG：缓存 `PhysicalFragment` 后，滚动/绘制/命中测试遍历 fragment 树而非重跑布局（§1.5）。

**推断：** 主流框架对滚动容器的共同点是：**布局阶段与滚动/绘制阶段解耦**。滚动偏移是绘制/合成的输入，不应该重新进入测量阶段；只有尺寸、约束、内容、样式等变化才失效布局。

---

## 4. 虚拟化/回收：缓存布局/测量是共识的进一步证据

| 框架 | 一手原文事实 | 出处 |
|---|---|---|
| WinUI | ListView/GridView 在项接近视口（几页外）时生成并缓存 UI，不太可能再显示时回收内存；用 `StackPanel` 等非虚拟化面板则没有虚拟化 | <https://learn.microsoft.com/en-us/windows/apps/develop/performance/optimize-gridview-and-listview> |
| WPF | `VirtualizingStackPanel` 只为可见项创建 UI 元素，默认启用虚拟化；性能文档建议大集合使用虚拟化面板 | <https://learn.microsoft.com/en-us/dotnet/api/system.windows.controls.virtualizingstackpanel?view=windowsdesktop-11.0>；<https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-layout-and-design> |
| Android | RecyclerView 复用滚出屏幕的 View；`RecyclerView.Recycler`：「未请求布局的干净 View 可被 LayoutManager 重新定位而无需重新测量」 | <https://developer.android.com/develop/ui/views/layout/recyclerview>；<https://developer.android.com/reference/androidx/recyclerview/widget/RecyclerView.Recycler> |
| Chromium | LayoutNG 缓存输入 constraint space 和结果 fragment，条件为约束空间相等、无 break token、未 NeedsLayout | <https://chromium.googlesource.com/chromium/src/+/HEAD/third_party/blink/renderer/core/layout/layout_ng.md> |
| Flutter | `layout()` 在 `!_needsLayout && constraints == _constraints` 时提前返回；`markNeedsLayout` 合并多次写入 | <https://api.flutter.dev/flutter/rendering/RenderObject/layout.html>；<https://api.flutter.dev/flutter/rendering/RenderObject/markNeedsLayout.html> |

**结论（原文支持的归纳）：** 主流框架普遍认为**重复测量文字/几何是昂贵操作**，因此要么缓存已测结果，要么只测可见项，要么在约束未变且未标脏时直接复用。没有哪个一手文档把「滚动时每次重新测全部文本并全量布局」列为推荐做法。

---

## 5. 一手资料中的缓存警告与推荐实践

### 5.1 缓存必须绑定完整输入键，否则会读到旧值

- Chromium LayoutNG：布局只能读取固定输入元组；读取元组外信息会「break caching behaviour」；Fragment Caching 仅当 constraint space 相等、无 break token、且未标记 NeedsLayout 时复用；`NeedsLayout()` 检查存在的原因是「目前没有其他方法确保样式或子节点变化时触发重新布局」。
  - <https://chromium.googlesource.com/chromium/src/+/HEAD/third_party/blink/renderer/core/layout/layout_ng.md>
- Flutter：`layout()` 只在未标脏且约束相等时提前返回；`parentUsesSize` 决定子级脏标记是否上传父级；relayout boundary 把脏传播截断在边界内。
  - <https://api.flutter.dev/flutter/rendering/RenderObject/layout.html>
  - <https://api.flutter.dev/flutter/rendering/RenderObject/markNeedsLayout.html>

**推论：** 缓存键必须覆盖所有影响布局结果的输入。对本仓库，至少包括：可用宽度/内容宽（`684` 设计宽或当前设备宽）、DPI/缩放（`Gfx.S` 依赖的 `DeviceDpi`）、语言/本地化文本（`Loc.T` 会改变 label/text）、主题中影响字体的部分（字体家族/字号/字重；纯颜色不影响测量）、行数据内容（场景名、触发器摘要、badges、details）、展开集合（`expanded`）、控件尺寸/内边距常量。颜色变化可只失效绘制，不必失效几何，除非主题切换同时改变字体度量。

### 5.2 显式失效是框架暴露给应用的标准入口，但应少用

- WPF：`InvalidateMeasure`/`InvalidateArrange` 存在且正常布局系统会自动调用等价操作；只有完整自定义布局等高级场景才应手动调；频繁调用（尤其 `UpdateLayout`）有显著性能后果。
  - <https://learn.microsoft.com/en-us/dotnet/api/system.windows.uielement.invalidatemeasure?view=windowsdesktop-11.0>
  - <https://learn.microsoft.com/en-us/dotnet/api/system.windows.uielement.invalidatearrange?view=windowsdesktop-11.0>
- WinUI：强制布局可能「work against」框架自带的级联优化，应克制使用。
  - <https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.uielement.invalidatemeasure?view=windows-app-sdk-1.5>
- Android：`requestLayout()` 遍历整棵 View 树，冲突测量可能使遍历多次；`invalidate()` 只触发绘制；自定义 ViewGroup 可利用应用假设避免遍历子级测量。
  - <https://developer.android.com/develop/ui/views/layout/custom-views/optimizing-view>

### 5.3 推荐模式（基于上述一手事实的工程结论）

1. **只缓存纯派生布局**：输入是只读快照/键，输出是几何结果（行顶/行高、内容总高、卡片位置、换行文本高度）；不把可变业务对象缓存在布局缓存里，业务状态仍以 `Config`/`SceneStore` 为唯一来源。
2. **显式失效键/版本号**：在会改变布局的入口（`SetRows`、`ToggleExpanded`、宽度变化、DPI/`SyncToCurrentDpi`、主题/字体变化、语言/文案变化、`SetCardHeight`、`RefreshLayout`）调用统一的 `InvalidateLayout()`，清空缓存或递增 `layoutVersion`。
3. **缓存命中必须校验键**：如 Chromium/Flutter 那样用「dirty flag + 输入相等性」；不要只靠调用方自觉，最好在读取时比对当前键（宽度、DPI、语言、数据版本、展开版本、字体键）。
4. **滚动路径与布局路径分离**：滚动只改 `scrollY` 并触发偏移/重绘，不调用测量或文字测量。若保留子 HWND 移动，用批量 `DeferWindowPos`，并跳过 bounds 未变化的 `SetBounds`。
5. **避免重复 `SetBounds`**：`PageStack.Relayout` 当前对每张卡先以设计高度 `SetBounds`，再按 `ContentHeight` 调大后第二次 `SetBounds`；可先计算/缓存实际高度（或由卡片在固定宽度下给出缓存高度）再一次性定位，减少 `SetWindowPos` 与 `InvalidateArea` 次数。
6. **滚轮 delta 正确性**：按 `WM_MOUSEWHEEL` 文档维护高精度滚动余量，按比例换算设计像素；支持 precision touchpad 的 delta=1/40，而不是 `Math.Sign` 或固定 ±72。
7. **`WS_EX_COMPOSITED` 作为闪烁修复手段保留/评估**：其官方承诺是双缓冲与自底向上合成；它不降低布局/测量成本。若滚动改为偏移绘制或减少子窗口移动，应重新测量其内存与重绘代价，并保留本地测量数据说明收益。

---

## 6. 对 WallpaperChanger 现状的逐项评估

### 6.1 现状事实（代码位置）

- `native/WallpaperChanger/UiKit.cs:4427-4623` `PageStack`：
  - `HandleMouseWheel`：`int step = Gfx.S(this, Theme.GapCard) * 3 * Math.Sign(-delta); ScrollTo(scrollY + step);`（忽略 delta 幅度）。
  - `ScrollTo` → `Relayout()`，每个滚轮消息都会执行一次完整 `Relayout()`。
  - `Relayout()`：遍历所有 `cards`，对每张卡最多调用 **两次 `cards[i].SetBounds(...)`**（先设计高度，再 `Math.Max(h, ContentHeight)` 后重复），每张卡还会访问 `cards[i].ContentHeight`（会触发卡片测量的潜在路径）。
  - `Relayout()` 在 `scrollY > maxScroll` 时把 `scrollY` 夹紧后**递归再调一次 `Relayout()`**。
  - `CreateParams` 设置 `WS_EX_COMPOSITED`；注释记录本机测量约 3 MB 工作集。
- `native/WallpaperChanger/Shim/Control.cs:731-756` `SetBounds`：
  - 即使 bounds 未变也会 `SetWindowPos`、执行 `parent.InvalidateArea(oldX, oldY, oldW, oldH)`（仅 changed 时）并总是 `OnLayoutChanged()`。每张卡两次 `SetBounds` 意味着滚动时两次窗口位置更新/布局通知。
- `native/WallpaperChanger/SceneList.cs`：
  - `MeasureDesign()` 每次遍历所有行，对展开行的每个 detail line 调用两次 `TextRenderer.MeasureText`（`MeasureLineHDesign`，lines 140-177）。
  - `MeasureDevice()` 每次调用 `MeasureDesign()` 后重新生成设备坐标数组（lines 179-191）。
  - `MeasureDevice` 在 `OnPaint`/`OnMouseMove`（grep 见 267、324、350、436、479、509、573 等）以及 `PreferredHeight` 中反复被调用。
  - `SetRows`/`ToggleExpanded` 通过 `SyncHeight` 重算高度并触发父级 `CardPanel.Relayout` 或 `PageStack.RelayoutNow`。
- `native/WallpaperChanger/SceneForm.cs`：
  - `SetScrollDesign`（1302-1308）改 `scrollY` 后调用 `RelayoutContent()`；
  - `RelayoutContent`（2173 起，2480-2492 结束）重新执行全部内容块定位、`WrappedH`（文本换行测量）等，最后 `contentHost.Invalidate()`；若 `scrollY` 被夹紧或内容顶部起点变化，会再次递归 `RelayoutContent()`；
  - `HandleMouseWheel`（2494-2501）每个消息固定 `±72` 设计像素，忽略 delta 大小。

### 6.2 与主流做法的对照

| 维度 | 主流框架一手事实 | 本仓库现状 | 判定 |
|---|---|---|---|
| 缓存派生布局 | WPF/Flutter/Chromium 缓存测量/布局结果并用失效控制 | `SceneList.MeasureDesign`/`MeasureDevice` 在每次 paint/mousemove 重算并重新 `TextRenderer.MeasureText`；`SceneForm.RelayoutContent` 每次滚动重算文本换行 | 偏离主流；文字测量在滚动/绘制高频路径上重复执行 |
| 滚动与布局解耦 | 滚动通常只改偏移/视口；Android 区分 `invalidate` 与 `requestLayout`；RecyclerView 干净 View 可重新定位不重测 | 每个 wheel notch 触发全量 `Relayout`/`RelayoutContent` | 偏离主流（outlier），属于「用全量布局模拟滚动」 |
| 失效入口 | `InvalidateMeasure`/`InvalidateArrange`/`markNeedsLayout`/dirty flag/约束键 | 依赖调用点手动触发 `Relayout`，没有布局缓存键/版本号（当前无缓存，所以暂无 stale 风险，但一旦缓存必须有键） | 若引入缓存，需要按一手模式补齐失效键 |
| 批量移动子窗口 | `DeferWindowPos` 批量；`ScrollWindowEx` 处理滚动 | 每卡片两次 `SetBounds` → `SetWindowPos` + `InvalidateArea` + `OnLayoutChanged` | 可优化；非致命但高频成本明显 |
| 高精度滚轮 | `WM_MOUSEWHEEL` 要求累加 delta 或按部分滚动；precision touchpad delta 1/40/120 | `Math.Sign(-delta)` 或固定 ±72 | 与文档要求不符，触控板可能过滚/步幅失真 |
| 双缓冲/合成 | `WS_EX_COMPOSITED` 官方承诺双缓冲/自底向上合成；无内存数值 | 开启 `WS_EX_COMPOSITED`，本地测得约 3 MB 工作集 | 解决闪烁的合理手段；但它不减少布局/重排，不能替代缓存 |

### 6.3 建议的落地顺序（不涉及本轮改码）

1. 先给 `SceneList` 增加**派生布局缓存**：`layoutKey`/`layoutDirty`，缓存 `designTops/designHeights/totalDesignH` 与对应设备数组；`SetRows`/`ToggleExpanded`/`OnResize`/DPI/主题字体变化时失效；`OnPaint`/`OnMouseMove` 只读缓存，不再调用 `TextRenderer.MeasureText`。
2. 给 `SceneForm` 增加**内容布局缓存**：将 `RelayoutContent` 中纯测量结果（`WrappedH`、各块高度/位置、`contentH`）缓存为设计坐标结构；滚动只改 `scrollY` 并用缓存位置平移/重绘；仅在草稿内容、宽度、语言、DPI、错误文案、展开/增删条件变化时重算。
3. `PageStack` 分离布局与滚动：缓存每张卡的 `(y, height)`；`ScrollTo` 只更新 `scrollY` 并重绘/批量移动；去掉两次 `SetBounds`（先确定高度再定位一次）；修复 `scrollY` 夹紧后的递归重排。
4. 滚轮处理统一做 delta 累加/比例换算（`PageStack` 与 `SceneForm` 共用），兼容高精度触控板。
5. 重新评估 `WS_EX_COMPOSITED`：在缓存与批量移动落地后测量滚动 CPU/内存；保留本机测量记录，不把 3 MB 当作文档承诺。

---

## 7. 结论：是共识吗？

- **「缓存布局并用显式失效控制」：是主流共识/标准模式**，且有一手文档与源码依据（WPF、WinUI、Android、Flutter、Chromium LayoutNG）。主流缓存的是**由输入派生出的布局/测量结果**，不是业务状态；防冲突手段是单一来源 + 明确缓存键 + 脏标记 + 失效传播。
- **「滚动时每个刻度全量重排、重新测文字」：不是一手资料推荐的做法，属于少数派实现**。WPF/WinUI/Android/Flutter/Chromium 都把滚动/绘制与布局测量分离；Win32 也提供了 `ScrollWindowEx`/`DeferWindowPos` 与 delta 累积机制。
- 用户关于「缓存意味着潜在冲突」的担忧是合理的，但一手资料给出的答案不是「因此不要缓存」，而是**像框架一样把缓存限定为纯派生结果，并把失效条件设计成可验证的键（宽度/DPI/主题或字体/语言/行数据/展开状态），配合显式失效入口**；否则任何手动状态同步才真正容易产生两份真相冲突。

---

## 8. 参考来源（一手文档/源码）

1. Microsoft Learn《Layout》— WPF 布局系统、Measure/Arrange、性能注意事项
   <https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/layout>
2. Microsoft Learn《Optimizing Performance: Layout and Design》— WPF 布局 pass、触发条件、VirtualizingStackPanel 建议
   <https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-layout-and-design>
3. Microsoft Learn `UIElement.Measure(Size)` — DesiredSize 存储、Measure/Arrange 双队列、去重
   <https://learn.microsoft.com/en-us/dotnet/api/system.windows.uielement.measure?view=windowsdesktop-11.0>
4. Microsoft Learn `UIElement.InvalidateMeasure()` — 显式失效、异步布局、性能警告
   <https://learn.microsoft.com/en-us/dotnet/api/system.windows.uielement.invalidatemeasure?view=windowsdesktop-11.0>
5. Microsoft Learn `UIElement.InvalidateArrange()` — 排列失效、异步、性能警告
   <https://learn.microsoft.com/en-us/dotnet/api/system.windows.uielement.invalidatearrange?view=windowsdesktop-11.0>
6. Microsoft Learn `VirtualizingStackPanel` — 只为可见项创建 UI 元素、默认虚拟化
   <https://learn.microsoft.com/en-us/dotnet/api/system.windows.controls.virtualizingstackpanel?view=windowsdesktop-11.0>
7. Microsoft Learn `UIElement.InvalidateMeasure()`（WinUI/Windows App SDK）— 异步布局、框架级联优化、克制强制布局
   <https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.uielement.invalidatemeasure?view=windows-app-sdk-1.5>
8. Microsoft Learn `UIElement.InvalidateArrange()`（WinUI/Windows App SDK）
   <https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.uielement.invalidatearrange?view=windows-app-sdk-1.5>
9. Microsoft Learn《Optimize ListView and GridView performance for WinUI》— UI 虚拟化、缓存与回收
   <https://learn.microsoft.com/en-us/windows/apps/develop/performance/optimize-gridview-and-listview>
10. Android Developers《How Android draws views》— measure/layout 两遍、测量值存储、invalidate/requestLayout
    <https://developer.android.com/guide/topics/ui/how-android-draws>
11. Android Developers《Optimize a custom view》— requestLayout 遍历整个层级、冲突测量可能多次遍历、自定义 ViewGroup 避免子级测量
    <https://developer.android.com/develop/ui/views/layout/custom-views/optimizing-view>
12. Android Developers《Create dynamic lists with RecyclerView》— 复用滚出屏幕的 View
    <https://developer.android.com/develop/ui/views/layout/recyclerview>
13. Android Developers `RecyclerView.Recycler` — 未请求布局的干净 View 可重新定位无需重测
    <https://developer.android.com/reference/androidx/recyclerview/widget/RecyclerView.Recycler>
14. Flutter API `RenderObject.markNeedsLayout` — 脏标记、批量合并、relayout boundary
    <https://api.flutter.dev/flutter/rendering/RenderObject/markNeedsLayout.html>
15. Flutter API `RenderObject.layout` — `parentUsesSize`、`!_needsLayout && constraints == _constraints` 提前返回、relayout boundary 条件
    <https://api.flutter.dev/flutter/rendering/RenderObject/layout.html>
16. Chromium LayoutNG 文档 — 输入元组、Fragment Caching、constraint space 相等性、NeedsLayout 检查
    <https://chromium.googlesource.com/chromium/src/+/HEAD/third_party/blink/renderer/core/layout/layout_ng.md>
17. Microsoft Learn《Extended Window Styles》— `WS_EX_COMPOSITED` 定义与限制
    <https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles>
18. Microsoft Learn `ScrollWindowEx` — 滚动客户区、SW_INVALIDATE/SW_ERASE、SW_SCROLLCHILDREN 警告与 DeferWindowPos 建议
    <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-scrollwindowex>
19. Microsoft Learn `BeginDeferWindowPos` — 多窗口批量定位结构
    <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-begindeferwindowpos>
20. Microsoft Learn `SetWindowPos` — SWP_NOREDRAW/SWP_NOCOPYBITS/SWP_NOACTIVATE 等标志
    <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos>
21. Microsoft Learn `WM_MOUSEWHEEL` — WHEEL_DELTA=120、细粒度滚轮累加/部分滚动说明
    <https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-mousewheel>
22. Microsoft Learn《Windows precision touchpad devices》— 默认 ultra-high precision 滚轮消息、delta 1/40/120 与 manifest 选项
    <https://learn.microsoft.com/en-us/windows/win32/w8cookbook/windows-precision-touchpad-devices>
23. Microsoft Learn `WM_POINTERWHEEL` — 指针滚轮消息、GET_WHEEL_DELTA_WPARAM
    <https://learn.microsoft.com/en-us/windows/win32/inputmsg/wm-pointerwheel>
24. Microsoft Learn `Control.DoubleBuffered` — 辅助缓冲区减少/消除闪烁
    <https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.control.doublebuffered?view=windowsdesktop-11.0>
25. Flutter API `RenderEditable.markNeedsPaint` / `RepaintBoundary` 说明（See also）— 重绘边界限制标脏节点数量
    <https://api.flutter.dev/flutter/rendering/RenderEditable/markNeedsPaint.html>
