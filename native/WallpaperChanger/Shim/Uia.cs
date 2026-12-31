// Uia.cs — native UI Automation provider for the self-drawn shim controls.
//
// The application keeps painting and handling input itself.  Every exposed
// control describes its real role, localized name and live state; this file
// turns that description into native UIA COM providers.  Pattern actions are
// dispatched back to the owning control's normal UI-thread command path.
//
// No managed COM RCW is used: NativeAOT gets plain vtable shells allocated
// with Marshal, exactly like the COM clients elsewhere in the shim.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace System.Windows.Forms
{
    public enum UiaControlType : int
    {
        Button = 50000,
        CheckBox = 50002,
        ComboBox = 50003,
        Edit = 50004,
        Hyperlink = 50005,
        Image = 50006,
        ListItem = 50007,
        List = 50008,
        MenuItem = 50011,
        ProgressBar = 50012,
        RadioButton = 50013,
        StatusBar = 50017,
        TabItem = 50019,
        Text = 50020,
        Custom = 50025,
        Group = 50026,
        Window = 50032,
        Pane = 50033,
        TitleBar = 50037,
        ToolTip = 50022
    }

    [Flags]
    public enum UiaPatterns
    {
        None = 0,
        Invoke = 1,
        Toggle = 2,
        Value = 4,
        RangeValue = 8,
        Selection = 16,
        SelectionItem = 32,
        ExpandCollapse = 64
    }

    // Description is produced from the same model fields the paint code reads.
    public sealed class UiaInfo
    {
        public UiaControlType Type = UiaControlType.Custom;
        public UiaPatterns Patterns = UiaPatterns.None;
        public string Name = "";
        public string HelpText = "";
        public string AutomationId = "";
        public string Value = "";
        public bool Enabled = true;
        public bool Offscreen;
        public bool KeyboardFocusable;
        public bool IsControlElement = true;
        public bool IsContentElement = true;
        // Popup rows (drop-down options) live in a separate window and may
        // extend beyond their owner's rectangle without being clipped.
        public bool Floating;
        public bool IsReadOnly;
        public int ToggleState;
        public bool Selected;
        public int ExpandCollapseState; // 0 collapsed, 1 expanded
        public bool CanSelectMultiple;
        public bool IsSelectionRequired;
        public double RangeValue;
        public double RangeMinimum;
        public double RangeMaximum;
        public double RangeSmallChange;
        public double RangeLargeChange;

        public UiaInfo(UiaControlType type) { Type = type; }
    }

    public interface IUiaElement
    {
        UiaInfo Describe();
        Rectangle GetBounds();
        IList<IUiaElement> GetChildren();
        bool HasFocus();
        bool InvokeAction();
        bool ToggleAction();
        bool SetValueAction(string value);
        bool SelectAction();
        bool ExpandAction();
        bool CollapseAction();
        void FocusAction();
        IList<IUiaElement> SelectedItems();
    }

    public abstract class UiaVirtualElement : IUiaElement
    {
        internal readonly Control Owner;
        protected UiaVirtualElement(Control owner) { Owner = owner; }

        internal abstract UiaInfo UiaDescribe();
        internal abstract Rectangle UiaBounds();
        internal virtual IList<IUiaElement> UiaChildren() { return null; }
        internal virtual bool UiaInvoke() { return false; }
        internal virtual bool UiaToggle() { return false; }
        internal virtual bool UiaSetValue(string value) { return false; }
        internal virtual bool UiaSelect() { return false; }
        internal virtual bool UiaExpand() { return false; }
        internal virtual bool UiaCollapse() { return false; }
        internal virtual void UiaFocus() { if (Owner != null && Owner.CanFocus) Owner.Focus(); }
        internal virtual IList<IUiaElement> UiaSelected() { return null; }
        internal virtual bool UiaHasFocus() { return false; }

        UiaInfo IUiaElement.Describe() { return UiaDescribe(); }
        Rectangle IUiaElement.GetBounds() { return UiaBounds(); }
        IList<IUiaElement> IUiaElement.GetChildren() { return UiaChildren(); }
        bool IUiaElement.HasFocus() { return UiaHasFocus(); }
        bool IUiaElement.InvokeAction() { return UiaInvoke(); }
        bool IUiaElement.ToggleAction() { return UiaToggle(); }
        bool IUiaElement.SetValueAction(string value) { return UiaSetValue(value); }
        bool IUiaElement.SelectAction() { return UiaSelect(); }
        bool IUiaElement.ExpandAction() { return UiaExpand(); }
        bool IUiaElement.CollapseAction() { return UiaCollapse(); }
        void IUiaElement.FocusAction() { UiaFocus(); }
        IList<IUiaElement> IUiaElement.SelectedItems() { return UiaSelected(); }
    }

    internal static class UiaProvider
    {
        // ---- HRESULTs -----------------------------------------------------
        internal const int S_OK = 0;
        internal const int S_FALSE = 1;
        internal const int E_NOINTERFACE = unchecked((int)0x80004002);
        internal const int E_POINTER = unchecked((int)0x80004003);
        internal const int E_FAIL = unchecked((int)0x80004005);
        internal const int UIA_E_ELEMENTNOTENABLED = unchecked((int)0x80040200);
        internal const int UIA_E_ELEMENTNOTAVAILABLE = unchecked((int)0x80040201);
        internal const int UIA_E_NOTSUPPORTED = unchecked((int)0x80040204);
        internal const int UIA_E_INVALIDOPERATION = unchecked((int)0x80131509);

        // ---- native UIA entry points -------------------------------------
        [DllImport("uiautomationcore.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern IntPtr UiaReturnRawElementProvider(IntPtr hwnd, IntPtr wParam, IntPtr lParam, IntPtr provider);

        [DllImport("uiautomationcore.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern int UiaHostProviderFromHwnd(IntPtr hwnd, out IntPtr provider);

        [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SysAllocString(string value);

        [DllImport("oleaut32.dll")]
        private static extern IntPtr SafeArrayCreateVector(ushort vt, int lLbound, uint cElements);

        [DllImport("oleaut32.dll")]
        private static extern int SafeArrayPutElement(IntPtr psa, ref int index, IntPtr value);

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize;
            public uint flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public Win32.RECT rcCaret;
        }

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO info);

        internal static bool IsFocused(Control c)
        {
            if (c == null || !c.IsHandleCreated) return false;
            try
            {
                GUITHREADINFO gti = new GUITHREADINFO();
                gti.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (!GetGUIThreadInfo((uint)Application.UiNativeThreadId, ref gti)) return false;
                return gti.hwndFocus == c.handle;
            }
            catch { return false; }
        }

        // ---- WM_GETOBJECT --------------------------------------------------
        internal static bool HandleWmGetObject(IntPtr hwnd, IntPtr wParam, IntPtr lParam, out IntPtr result)
        {
            result = IntPtr.Zero;
            Control c = Control.FromHandle(hwnd);
            if (c == null) return false;
            UiaInfo info = ((IUiaElement)c).Describe();
            if (info == null) return false;
            UiaNode node = GetNode((IUiaElement)c);
            IntPtr provider = node.GetWrapper(Ifc.Simple);
            result = UiaReturnRawElementProvider(hwnd, wParam, lParam, provider);
            return true;
        }

        internal static void ForgetWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try { UiaReturnRawElementProvider(hwnd, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        // ---- managed side of the tree ------------------------------------
        private static bool EffectiveEnabled(Control c)
        {
            Control p = c;
            while (p != null)
            {
                if (!p.Enabled) return false;
                p = p.parent;
            }
            return true;
        }

        internal static bool IsEffectivelyEnabled(IUiaElement el)
        {
            if (el == null) return false;
            if (el is Control c) return EffectiveEnabled(c);
            UiaVirtualElement v = el as UiaVirtualElement;
            if (v != null) return EffectiveEnabled(v.Owner);
            UiaInfo i = el.Describe();
            return i != null && i.Enabled;
        }

        internal static Control OwnerOf(IUiaElement el)
        {
            Control c = el as Control;
            if (c != null) return c;
            UiaVirtualElement v = el as UiaVirtualElement;
            return v != null ? v.Owner : null;
        }

        private static bool IsRoot(IUiaElement el)
        {
            // Each exposed HWND is a fragment root; UIA Core stitches the
            // native parent/child HWND hierarchy together.
            return el is Control;
        }

        private static Rectangle ControlScreenRect(Control c)
        {
            Win32.RECT r;
            if (c.IsHandleCreated && Win32.GetWindowRect(c.handle, out r))
                return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            return c.RectangleToScreen(c.ClientRectangle);
        }

        private static Rectangle BoundsOf(IUiaElement el)
        {
            try
            {
                if (el is Control c) return ControlScreenRect(c);
                return el.GetBounds();
            }
            catch { return Rectangle.Empty; }
        }

        private static bool OffscreenOf(IUiaElement el, UiaInfo info, Rectangle bounds)
        {
            if (info == null || info.Offscreen) return true;
            if (bounds.Width <= 0 || bounds.Height <= 0) return true;
            if (info.Floating) return false;
            Control owner = OwnerOf(el);
            if (owner == null) return true;
            // A virtual child shares its owner's HWND; an actual control is
            // clipped by its parents.  If the element and its nearest clipping
            // ancestor no longer intersect it is offscreen.
            Control p = el is Control actual ? actual.parent : owner;
            while (p != null)
            {
                if (p.IsHandleCreated)
                {
                    Win32.RECT r;
                    if (Win32.GetWindowRect(p.handle, out r))
                    {
                        Rectangle pr = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                        if (pr.Width > 0 && pr.Height > 0 && !bounds.IntersectsWith(pr)) return true;
                    }
                }
                p = p.parent;
            }
            return false;
        }

        private static List<IUiaElement> ChildrenOf(IUiaElement el)
        {
            List<IUiaElement> result = new List<IUiaElement>();
            if (el == null) return result;
            IList<IUiaElement> raw = null;
            try { raw = el.GetChildren(); } catch { }
            if (raw != null)
            {
                for (int i = 0; i < raw.Count; i++)
                {
                    IUiaElement k = raw[i];
                    if (k == null) continue;
                    UiaInfo ki = null;
                    try { ki = k.Describe(); } catch { }
                    if (ki != null) result.Add(k);
                }
            }
            return result;
        }

        private static IUiaElement ParentOf(IUiaElement el)
        {
            UiaVirtualElement v = el as UiaVirtualElement;
            if (v != null) return v.Owner;
            return null; // actual controls are roots of their own HWND fragment
        }

        private static IUiaElement Sibling(IUiaElement el, bool next)
        {
            IUiaElement parent = ParentOf(el);
            if (parent == null) return null;
            List<IUiaElement> kids = ChildrenOf(parent);
            for (int i = 0; i < kids.Count; i++)
            {
                if (!object.ReferenceEquals(kids[i], el)) continue;
                int j = next ? i + 1 : i - 1;
                return j >= 0 && j < kids.Count ? kids[j] : null;
            }
            return null;
        }

        private static IUiaElement DeepestAt(IUiaElement root, Point pt)
        {
            if (root == null) return null;
            Rectangle b = BoundsOf(root);
            if (!b.Contains(pt)) return null;
            UiaInfo info = null;
            try { info = root.Describe(); } catch { }
            if (info == null) return null;
            List<IUiaElement> kids = ChildrenOf(root);
            // Later siblings are painted on top; inspect reverse visual order.
            for (int i = kids.Count - 1; i >= 0; i--)
            {
                IUiaElement hit = DeepestAt(kids[i], pt);
                if (hit != null) return hit;
            }
            return root;
        }

        private static IUiaElement FindFocus(IUiaElement root)
        {
            if (root == null) return null;
            List<IUiaElement> kids = ChildrenOf(root);
            for (int i = 0; i < kids.Count; i++)
            {
                IUiaElement hit = FindFocus(kids[i]);
                if (hit != null) return hit;
            }
            bool f = false;
            try { f = root.HasFocus(); } catch { }
            return f ? root : null;
        }

        // ---- action dispatch ----------------------------------------------
        private delegate bool UiaUiAction();

        // Runs on the control's UI thread.  A pattern normally returns after
        // the action has completed; if the command opened a modal loop (the
        // manual picker is one) we return accepted after a short grace period
        // instead of deadlocking the independent UIA client.
        private static int RunAction(Control owner, UiaUiAction action)
        {
            if (owner == null) return UIA_E_ELEMENTNOTAVAILABLE;
            try
            {
                if (!owner.InvokeRequired)
                {
                    bool ok = action();
                    return ok ? S_OK : UIA_E_INVALIDOPERATION;
                }
                ManualResetEventSlim done = new ManualResetEventSlim(false);
                int hr = S_OK;
                Exception failure = null;
                Application.PostInvoke(delegate
                {
                    try
                    {
                        bool ok = action();
                        hr = ok ? S_OK : UIA_E_INVALIDOPERATION;
                    }
                    catch (Exception ex) { failure = ex; hr = E_FAIL; }
                    finally { done.Set(); }
                });
                if (!done.Wait(500)) return S_OK; // accepted; modal command still running
                if (failure != null) return E_FAIL;
                return hr;
            }
            catch { return E_FAIL; }
        }

        private static int PatternAction(IntPtr self, int which)
        {
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            IUiaElement el = node.Element;
            UiaInfo info = null;
            try { info = el.Describe(); } catch { }
            if (info == null) return UIA_E_ELEMENTNOTAVAILABLE;
            if (!IsEffectivelyEnabled(el)) return UIA_E_ELEMENTNOTENABLED;
            return RunAction(OwnerOf(el), delegate
            {
                switch (which)
                {
                    case 0: return el.InvokeAction();
                    case 1: return el.ToggleAction();
                    case 2: return el.SelectAction();
                    case 3: return el.ExpandAction();
                    case 4: return el.CollapseAction();
                }
                return false;
            });
        }

        // ---- native wrapper storage --------------------------------------
        private enum Ifc
        {
            Simple = 0, Fragment = 1, Root = 2, Invoke = 3, Toggle = 4,
            Value = 5, RangeValue = 6, Selection = 7, SelectionItem = 8,
            ExpandCollapse = 9
        }

        private sealed class UiaNode
        {
            internal readonly IUiaElement Element;
            internal readonly int Id;
            private readonly IntPtr[] wrappers = new IntPtr[10];
            private readonly object sync = new object();
            internal UiaNode(IUiaElement element, int id) { Element = element; Id = id; }
            internal IntPtr GetWrapper(Ifc kind)
            {
                lock (sync)
                {
                    int i = (int)kind;
                    if (wrappers[i] == IntPtr.Zero) wrappers[i] = CreateNativeWrapper(Id, kind);
                    return wrappers[i];
                }
            }
        }

        private static readonly object tableLock = new object();
        private static readonly Dictionary<IUiaElement, UiaNode> nodesByElement = new Dictionary<IUiaElement, UiaNode>();
        private static readonly Dictionary<int, UiaNode> nodesById = new Dictionary<int, UiaNode>();
        private static int nextNodeId = 1;
        private static int cachedProcessId;

        private static UiaNode GetNode(IUiaElement el)
        {
            if (el == null) return null;
            lock (tableLock)
            {
                UiaNode n;
                if (nodesByElement.TryGetValue(el, out n)) return n;
                int id = nextNodeId++;
                n = new UiaNode(el, id);
                nodesByElement[el] = n;
                nodesById[id] = n;
                return n;
            }
        }

        private static UiaNode NodeByElement(IUiaElement el) { return GetNode(el); }
        private static UiaNode NodeFromSelf(IntPtr self)
        {
            if (self == IntPtr.Zero) return null;
            int id = Marshal.ReadInt32(self, 8);
            lock (tableLock)
            {
                UiaNode n;
                nodesById.TryGetValue(id, out n);
                return n;
            }
        }

        private static IntPtr WrapperFor(IUiaElement el, Ifc kind)
        {
            if (el == null) return IntPtr.Zero;
            return GetNode(el).GetWrapper(kind);
        }

        private static IntPtr CreateNativeWrapper(int id, Ifc kind)
        {
            IntPtr p = Marshal.AllocHGlobal(16);
            Marshal.WriteIntPtr(p, 0, NativeVtables.Table[(int)kind]);
            Marshal.WriteInt32(p, 8, id);
            Marshal.WriteInt32(p, 12, (int)kind);
            return p; // COM lifetime is the process; Release never frees live providers.
        }

        private static bool PatternAvailable(UiaPatterns p, UiaPatterns flag) { return (p & flag) != 0; }

        private static bool SupportsKind(UiaNode node, Ifc kind)
        {
            switch (kind)
            {
                case Ifc.Simple:
                case Ifc.Fragment: return true;
                case Ifc.Root: return IsRoot(node.Element);
            }
            UiaInfo info = null;
            try { info = node.Element.Describe(); } catch { }
            if (info == null) return false;
            switch (kind)
            {
                case Ifc.Invoke: return PatternAvailable(info.Patterns, UiaPatterns.Invoke);
                case Ifc.Toggle: return PatternAvailable(info.Patterns, UiaPatterns.Toggle);
                case Ifc.Value: return PatternAvailable(info.Patterns, UiaPatterns.Value);
                case Ifc.RangeValue: return PatternAvailable(info.Patterns, UiaPatterns.RangeValue);
                case Ifc.Selection: return PatternAvailable(info.Patterns, UiaPatterns.Selection);
                case Ifc.SelectionItem: return PatternAvailable(info.Patterns, UiaPatterns.SelectionItem);
                case Ifc.ExpandCollapse: return PatternAvailable(info.Patterns, UiaPatterns.ExpandCollapse);
            }
            return false;
        }

        private static readonly Guid IID_IUnknown = new Guid("00000000-0000-0000-C000-000000000046");
        private static readonly Guid IID_Simple = new Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c");
        private static readonly Guid IID_Fragment = new Guid("f7063da8-8359-439c-9297-bbc5299a7d87");
        private static readonly Guid IID_Root = new Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58");
        private static readonly Guid IID_Invoke = new Guid("54fcb24b-e18e-47a2-b4d3-eccbe77599a2");
        private static readonly Guid IID_Toggle = new Guid("56d00bd0-c4f4-433c-a836-1a52a57e0892");
        private static readonly Guid IID_Value = new Guid("c7935180-6fb3-4201-b174-7df73adbf64a");
        private static readonly Guid IID_RangeValue = new Guid("36dc7aef-33e6-4691-afe1-2be7274b3d33");
        private static readonly Guid IID_Selection = new Guid("fb8b03af-3bdf-48d4-bd36-1a65793be168");
        private static readonly Guid IID_SelectionItem = new Guid("2acad808-b2d4-452d-a407-91ff1ad167b2");
        private static readonly Guid IID_ExpandCollapse = new Guid("d847d3a5-cab0-4a98-8c32-ecb45c59ad24");

        private static Guid GuidFor(Ifc kind)
        {
            switch (kind)
            {
                case Ifc.Simple: return IID_Simple;
                case Ifc.Fragment: return IID_Fragment;
                case Ifc.Root: return IID_Root;
                case Ifc.Invoke: return IID_Invoke;
                case Ifc.Toggle: return IID_Toggle;
                case Ifc.Value: return IID_Value;
                case Ifc.RangeValue: return IID_RangeValue;
                case Ifc.Selection: return IID_Selection;
                case Ifc.SelectionItem: return IID_SelectionItem;
                case Ifc.ExpandCollapse: return IID_ExpandCollapse;
            }
            return Guid.Empty;
        }

        private static bool KindFromGuid(Guid id, out Ifc kind)
        {
            if (id == IID_Simple) { kind = Ifc.Simple; return true; }
            if (id == IID_Fragment) { kind = Ifc.Fragment; return true; }
            if (id == IID_Root) { kind = Ifc.Root; return true; }
            if (id == IID_Invoke) { kind = Ifc.Invoke; return true; }
            if (id == IID_Toggle) { kind = Ifc.Toggle; return true; }
            if (id == IID_Value) { kind = Ifc.Value; return true; }
            if (id == IID_RangeValue) { kind = Ifc.RangeValue; return true; }
            if (id == IID_Selection) { kind = Ifc.Selection; return true; }
            if (id == IID_SelectionItem) { kind = Ifc.SelectionItem; return true; }
            if (id == IID_ExpandCollapse) { kind = Ifc.ExpandCollapse; return true; }
            kind = Ifc.Simple;
            return false;
        }

        // ---- VARIANT / BSTR / SAFEARRAY helpers ---------------------------
        private static void ClearVariant(IntPtr pv)
        {
            Marshal.WriteInt64(pv, 0);
            Marshal.WriteInt64(pv, 8);
            Marshal.WriteInt64(pv, 16);
        }

        private static void PutEmpty(IntPtr pv) { ClearVariant(pv); }
        private static void PutBool(IntPtr pv, bool v)
        {
            ClearVariant(pv);
            Marshal.WriteInt16(pv, 0, 11); // VT_BOOL
            Marshal.WriteInt16(pv, 8, (short)(v ? -1 : 0));
        }
        private static void PutInt(IntPtr pv, int v)
        {
            ClearVariant(pv);
            Marshal.WriteInt16(pv, 0, 3); // VT_I4
            Marshal.WriteInt32(pv, 8, v);
        }
        private static void PutDouble(IntPtr pv, double v)
        {
            ClearVariant(pv);
            Marshal.WriteInt16(pv, 0, 5); // VT_R8
            Marshal.WriteInt64(pv, 8, BitConverter.DoubleToInt64Bits(v));
        }
        private static bool PutString(IntPtr pv, string s)
        {
            ClearVariant(pv);
            IntPtr b = SysAllocString(s ?? "");
            if (b == IntPtr.Zero) return false;
            Marshal.WriteInt16(pv, 0, 8); // VT_BSTR
            Marshal.WriteIntPtr(pv, 8, b);
            return true;
        }

        private static unsafe IntPtr IntArray(params int[] values)
        {
            IntPtr sa = SafeArrayCreateVector(3 /* VT_I4 */, 0, (uint)values.Length);
            if (sa == IntPtr.Zero) return IntPtr.Zero;
            for (int i = 0; i < values.Length; i++)
            {
                int v = values[i];
                int hr = SafeArrayPutElement(sa, ref i, (IntPtr)(&v));
                if (hr != 0) return sa;
            }
            return sa;
        }

        private static IntPtr ProviderArray(IList<IUiaElement> items)
        {
            int n = items == null ? 0 : items.Count;
            IntPtr sa = SafeArrayCreateVector(13 /* VT_UNKNOWN */, 0, (uint)n);
            if (sa == IntPtr.Zero) return IntPtr.Zero;
            for (int i = 0; i < n; i++)
            {
                IntPtr ptr = WrapperFor(items[i], Ifc.Simple);
                // For VT_UNKNOWN SafeArrayPutElement takes the interface
                // pointer itself (not the address of a pointer variable).
                int hr = SafeArrayPutElement(sa, ref i, ptr);
            }
            return sa;
        }

        // ---- IRawElementProviderSimple ------------------------------------
        private static int Qi(IntPtr self, ref Guid riid, out IntPtr ppv)
        {
            ppv = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            int currentKind = Marshal.ReadInt32(self, 12);
            Ifc current = (Ifc)currentKind;
            if (riid == IID_IUnknown || riid == GuidFor(current))
            {
                ppv = self;
                return S_OK;
            }
            Ifc want;
            if (KindFromGuid(riid, out want) && SupportsKind(node, want))
            {
                ppv = node.GetWrapper(want);
                return S_OK;
            }
            return E_NOINTERFACE;
        }

        private static int AddRef(IntPtr self) { return 1; }
        private static int Release(IntPtr self) { return 1; }

        private static int GetProviderOptions(IntPtr self, out int options)
        {
            options = 2; // ServerSideProvider: UIA calls us on the UI thread
            return S_OK;
        }

        private static int GetPatternProvider(IntPtr self, int patternId, out IntPtr result)
        {
            result = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            Ifc kind;
            switch (patternId)
            {
                case 10000: kind = Ifc.Invoke; break;
                case 10001: kind = Ifc.Selection; break;
                case 10002: kind = Ifc.Value; break;
                case 10003: kind = Ifc.RangeValue; break;
                case 10005: kind = Ifc.ExpandCollapse; break;
                case 10010: kind = Ifc.SelectionItem; break;
                case 10015: kind = Ifc.Toggle; break;
                default: return S_OK;
            }
            if (!SupportsKind(node, kind)) return S_OK;
            result = node.GetWrapper(kind);
            return S_OK;
        }

        private static int GetPropertyValue(IntPtr self, int id, IntPtr pv)
        {
            if (pv == IntPtr.Zero) return E_POINTER;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            IUiaElement el = node.Element;
            UiaInfo info = null;
            try { info = el.Describe(); } catch { }
            if (info == null) return UIA_E_ELEMENTNOTAVAILABLE;
            switch (id)
            {
                case 30002: // ProcessId
                    if (cachedProcessId == 0) cachedProcessId = System.Diagnostics.Process.GetCurrentProcess().Id;
                    PutInt(pv, cachedProcessId); return S_OK;
                case 30003: PutInt(pv, (int)info.Type); return S_OK;
                case 30005: return PutString(pv, info.Name) ? S_OK : E_FAIL;
                case 30008: PutBool(pv, el.HasFocus()); return S_OK;
                case 30009: PutBool(pv, info.KeyboardFocusable); return S_OK;
                case 30010: PutBool(pv, IsEffectivelyEnabled(el)); return S_OK;
                case 30011: return PutString(pv, info.AutomationId ?? "") ? S_OK : E_FAIL;
                case 30013:
                    if (string.IsNullOrEmpty(info.HelpText)) { PutString(pv, ""); return S_OK; }
                    return PutString(pv, info.HelpText) ? S_OK : E_FAIL;
                case 30016: PutBool(pv, info.IsControlElement); return S_OK;
                case 30017: PutBool(pv, info.IsContentElement); return S_OK;
                case 30019: PutBool(pv, false); return S_OK;
                case 30020:
                    // Only the window root is an HWND element.  Fragments are
                    // logical controls; reporting an HWND for them makes UIA
                    // discard the fragment and fall back to the generic proxy.
                    if (!IsRoot(el)) { PutEmpty(pv); return S_OK; }
                    Control hc = el as Control;
                    PutInt(pv, hc != null && hc.IsHandleCreated ? hc.handle.ToInt32() : 0); return S_OK;
                case 30022: PutBool(pv, OffscreenOf(el, info, BoundsOf(el))); return S_OK;
                case 30024: return PutString(pv, "Win32") ? S_OK : E_FAIL;
                case 30028: PutBool(pv, PatternAvailable(info.Patterns, UiaPatterns.ExpandCollapse)); return S_OK;
                case 30031: PutBool(pv, PatternAvailable(info.Patterns, UiaPatterns.Invoke)); return S_OK;
                case 30033: PutBool(pv, PatternAvailable(info.Patterns, UiaPatterns.RangeValue)); return S_OK;
                case 30034: PutBool(pv, false); return S_OK;
                case 30036: PutBool(pv, PatternAvailable(info.Patterns, UiaPatterns.SelectionItem)); return S_OK;
                case 30037: PutBool(pv, PatternAvailable(info.Patterns, UiaPatterns.Selection)); return S_OK;
                case 30041: PutBool(pv, PatternAvailable(info.Patterns, UiaPatterns.Toggle)); return S_OK;
                case 30043: PutBool(pv, PatternAvailable(info.Patterns, UiaPatterns.Value)); return S_OK;
                case 30045: return PutString(pv, info.Value ?? "") ? S_OK : E_FAIL;
                case 30046: PutBool(pv, info.IsReadOnly); return S_OK;
                case 30047: PutDouble(pv, info.RangeValue); return S_OK;
                case 30048: PutBool(pv, info.IsReadOnly); return S_OK;
                case 30049: PutDouble(pv, info.RangeMinimum); return S_OK;
                case 30050: PutDouble(pv, info.RangeMaximum); return S_OK;
                case 30051: PutDouble(pv, info.RangeLargeChange); return S_OK;
                case 30052: PutDouble(pv, info.RangeSmallChange); return S_OK;
                case 30070: PutInt(pv, info.ExpandCollapseState); return S_OK;
                case 30079: PutBool(pv, info.Selected); return S_OK;
                case 30086: PutInt(pv, info.ToggleState); return S_OK;
                case 30107: return PutString(pv, "WallpaperChanger native provider") ? S_OK : E_FAIL;
            }
            PutEmpty(pv);
            return S_OK;
        }

        private static int GetHostRaw(IntPtr self, out IntPtr host)
        {
            host = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            Control c = node.Element as Control;
            if (c == null || !c.IsHandleCreated) return S_OK;
            return UiaHostProviderFromHwnd(c.handle, out host);
        }

        // ---- IRawElementProviderFragment / Root ---------------------------
        private static int Navigate(IntPtr self, int direction, out IntPtr result)
        {
            result = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            IUiaElement target = null;
            if (direction == 0) target = ParentOf(node.Element);
            else if (direction == 1) target = Sibling(node.Element, true);
            else if (direction == 2) target = Sibling(node.Element, false);
            else if (direction == 3 || direction == 4)
            {
                List<IUiaElement> kids = ChildrenOf(node.Element);
                if (kids.Count > 0) target = direction == 3 ? kids[0] : kids[kids.Count - 1];
            }
            if (target != null) result = WrapperFor(target, Ifc.Fragment);
            return S_OK;
        }

        private static int GetRuntimeId(IntPtr self, out IntPtr result)
        {
            result = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            if (IsRoot(node.Element)) return S_OK; // top-level HWND fragment => NULL
            result = IntArray(3 /* UiaAppendRuntimeId */, node.Id);
            return result == IntPtr.Zero ? E_FAIL : S_OK;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct UiaRect
        {
            public double left, top, width, height;
        }

        private static int GetBoundingRectangle(IntPtr self, out UiaRect rect)
        {
            rect = new UiaRect();
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            Rectangle r = BoundsOf(node.Element);
            rect.left = r.Left; rect.top = r.Top; rect.width = r.Width; rect.height = r.Height;
            return S_OK;
        }

        private static int GetEmbeddedFragmentRoots(IntPtr self, out IntPtr roots)
        {
            roots = IntPtr.Zero;
            return S_OK;
        }

        private static int SetFocus(IntPtr self)
        {
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            if (!IsEffectivelyEnabled(node.Element)) return UIA_E_ELEMENTNOTENABLED;
            return RunAction(OwnerOf(node.Element), delegate { node.Element.FocusAction(); return true; });
        }

        private static int GetFragmentRoot(IntPtr self, out IntPtr root)
        {
            root = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            IUiaElement e = node.Element;
            while (true)
            {
                IUiaElement p = ParentOf(e);
                if (p == null) break;
                e = p;
            }
            root = WrapperFor(e, Ifc.Fragment);
            return S_OK;
        }

        private static int ElementProviderFromPoint(IntPtr self, double x, double y, out IntPtr result)
        {
            result = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            IUiaElement hit = DeepestAt(node.Element, new Point((int)Math.Round(x), (int)Math.Round(y)));
            if (hit != null) result = WrapperFor(hit, Ifc.Simple);
            return S_OK;
        }

        private static int GetFocus(IntPtr self, out IntPtr result)
        {
            result = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            IUiaElement hit = FindFocus(node.Element);
            if (hit != null) result = WrapperFor(hit, Ifc.Simple);
            return S_OK;
        }

        // ---- pattern native entry points ---------------------------------
        private static int InvokeFn(IntPtr self) { return PatternAction(self, 0); }
        private static int ToggleFn(IntPtr self) { return PatternAction(self, 1); }
        private static int SelectFn(IntPtr self) { return PatternAction(self, 2); }
        private static int ExpandFn(IntPtr self) { return PatternAction(self, 3); }
        private static int CollapseFn(IntPtr self) { return PatternAction(self, 4); }

        private static int GetToggleState(IntPtr self, out int state)
        {
            state = 0;
            UiaNode node = NodeFromSelf(self);
            UiaInfo i = node == null ? null : node.Element.Describe();
            if (i == null) return UIA_E_ELEMENTNOTAVAILABLE;
            state = i.ToggleState;
            return S_OK;
        }

        private static int GetExpandState(IntPtr self, out int state)
        {
            state = 0;
            UiaNode node = NodeFromSelf(self);
            UiaInfo i = node == null ? null : node.Element.Describe();
            if (i == null) return UIA_E_ELEMENTNOTAVAILABLE;
            state = i.ExpandCollapseState;
            return S_OK;
        }

        private static int ValueSetValue(IntPtr self, IntPtr newValue)
        {
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            UiaInfo info = null;
            try { info = node.Element.Describe(); } catch { }
            if (info == null) return UIA_E_ELEMENTNOTAVAILABLE;
            if (!IsEffectivelyEnabled(node.Element)) return UIA_E_ELEMENTNOTENABLED;
            if (!PatternAvailable(info.Patterns, UiaPatterns.Value) || info.IsReadOnly) return UIA_E_NOTSUPPORTED;
            string text = newValue == IntPtr.Zero ? "" : Marshal.PtrToStringUni(newValue);
            if (text == null) text = "";
            return RunAction(OwnerOf(node.Element), delegate { return node.Element.SetValueAction(text); });
        }

        private static int GetValueString(IntPtr self, out IntPtr value)
        {
            value = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            UiaInfo i = node == null ? null : node.Element.Describe();
            if (i == null) return UIA_E_ELEMENTNOTAVAILABLE;
            value = SysAllocString(i.Value ?? "");
            return value == IntPtr.Zero ? E_FAIL : S_OK;
        }

        private static int GetIsReadOnly(IntPtr self, out short ro)
        {
            ro = 0;
            UiaNode node = NodeFromSelf(self);
            UiaInfo i = node == null ? null : node.Element.Describe();
            if (i == null) return UIA_E_ELEMENTNOTAVAILABLE;
            ro = (short)(i.IsReadOnly ? -1 : 0);
            return S_OK;
        }

        private static int RangeSetValue(IntPtr self, double value) { return UIA_E_NOTSUPPORTED; }

        private static int GetRangeDouble(IntPtr self, int which, out double value)
        {
            value = 0;
            UiaNode node = NodeFromSelf(self);
            UiaInfo i = node == null ? null : node.Element.Describe();
            if (i == null) return UIA_E_ELEMENTNOTAVAILABLE;
            if (which == 0) value = i.RangeValue;
            else if (which == 1) value = i.RangeMinimum;
            else if (which == 2) value = i.RangeMaximum;
            else if (which == 3) value = i.RangeLargeChange;
            else value = i.RangeSmallChange;
            return S_OK;
        }

        private static int SelectionItemAdd(IntPtr self) { return UIA_E_INVALIDOPERATION; }
        private static int SelectionItemRemove(IntPtr self) { return UIA_E_INVALIDOPERATION; }

        private static int GetSelectionItemSelected(IntPtr self, out short selected)
        {
            selected = 0;
            UiaNode node = NodeFromSelf(self);
            UiaInfo i = node == null ? null : node.Element.Describe();
            if (i == null) return UIA_E_ELEMENTNOTAVAILABLE;
            selected = (short)(i.Selected ? -1 : 0);
            return S_OK;
        }

        private static int GetSelectionContainer(IntPtr self, out IntPtr container)
        {
            container = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            IUiaElement parent = ParentOf(node.Element);
            if (parent != null) container = WrapperFor(parent, Ifc.Simple);
            return S_OK;
        }

        private static int SelectionGetSelection(IntPtr self, out IntPtr selection)
        {
            selection = IntPtr.Zero;
            UiaNode node = NodeFromSelf(self);
            if (node == null) return E_FAIL;
            IList<IUiaElement> selected = null;
            try { selected = node.Element.SelectedItems(); } catch { }
            selection = ProviderArray(selected);
            return selection == IntPtr.Zero ? E_FAIL : S_OK;
        }

        private static int SelectionGetFlag(IntPtr self, int which, out short flag)
        {
            flag = 0;
            UiaNode node = NodeFromSelf(self);
            UiaInfo i = node == null ? null : node.Element.Describe();
            if (i == null) return UIA_E_ELEMENTNOTAVAILABLE;
            bool v = which == 0 ? i.CanSelectMultiple : i.IsSelectionRequired;
            flag = (short)(v ? -1 : 0);
            return S_OK;
        }

        // ---- static unmanaged vtables ------------------------------------
        private static class NativeVtables
        {
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_Qi(IntPtr self, ref Guid riid, out IntPtr ppv);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_Ref(IntPtr self);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_Options(IntPtr self, out int options);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_GetPattern(IntPtr self, int id, out IntPtr result);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_GetProp(IntPtr self, int id, IntPtr pv);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_OutPtr(IntPtr self, out IntPtr result);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_Navigate(IntPtr self, int direction, out IntPtr result);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_GetRect(IntPtr self, out UiaRect rect);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_SetFocus(IntPtr self);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_Point(IntPtr self, double x, double y, out IntPtr result);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_Action(IntPtr self);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_OutInt(IntPtr self, out int value);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_SetValue(IntPtr self, IntPtr newValue);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_OutShort(IntPtr self, out short value);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_RangeSet(IntPtr self, double value);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_OutDouble(IntPtr self, out double value);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_RangeGet(IntPtr self, int which, out double value);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_Flag(IntPtr self, int which, out short value);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_GetSelection(IntPtr self, out IntPtr selection);

            // Root the delegates for process lifetime; native vtables hold raw pointers.
            private static readonly D_Qi qi = Qi;
            private static readonly D_Ref addRef = AddRef;
            private static readonly D_Ref release = Release;
            private static readonly D_Options options = GetProviderOptions;
            private static readonly D_GetPattern getPattern = GetPatternProvider;
            private static readonly D_GetProp getProp = GetPropertyValue;
            private static readonly D_OutPtr hostRaw = GetHostRaw;
            private static readonly D_Navigate navigate = Navigate;
            private static readonly D_OutPtr runtimeId = GetRuntimeId;
            private static readonly D_GetRect getRect = GetBoundingRectangle;
            private static readonly D_OutPtr embedded = GetEmbeddedFragmentRoots;
            private static readonly D_SetFocus setFocus = SetFocus;
            private static readonly D_OutPtr fragmentRoot = GetFragmentRoot;
            private static readonly D_Point point = ElementProviderFromPoint;
            private static readonly D_OutPtr getFocus = GetFocus;
            private static readonly D_Action invoke = InvokeFn;
            private static readonly D_Action toggle = ToggleFn;
            private static readonly D_Action select = SelectFn;
            private static readonly D_Action expand = ExpandFn;
            private static readonly D_Action collapse = CollapseFn;
            private static readonly D_Action addToSelection = SelectionItemAdd;
            private static readonly D_Action removeFromSelection = SelectionItemRemove;
            private static readonly D_OutInt toggleState = GetToggleState;
            private static readonly D_OutInt expandState = GetExpandState;
            private static readonly D_SetValue valueSet = ValueSetValue;
            private static readonly D_OutPtr valueGet = GetValueString;
            private static readonly D_OutShort valueReadOnly = GetIsReadOnly;
            private static readonly D_RangeSet rangeSet = RangeSetValue;
            private static readonly D_OutDouble rangeValue = GetRangeDouble0;
            private static readonly D_OutDouble rangeMin = GetRangeDouble1;
            private static readonly D_OutDouble rangeMax = GetRangeDouble2;
            private static readonly D_OutDouble rangeLarge = GetRangeDouble3;
            private static readonly D_OutDouble rangeSmall = GetRangeDouble4;
            private static readonly D_OutShort labelReadOnly = GetIsReadOnly;
            private static readonly D_OutShort selSelected = GetSelectionItemSelected;
            private static readonly D_OutPtr selContainer = GetSelectionContainer;
            private static readonly D_GetSelection selGet = SelectionGetSelection;
            private static readonly D_OutShort selMultiple = SelectionGetFlag0;
            private static readonly D_OutShort selRequired = SelectionGetFlag1;

            private static int GetRangeDouble0(IntPtr s, out double v) { return GetRangeDouble(s, 0, out v); }
            private static int GetRangeDouble1(IntPtr s, out double v) { return GetRangeDouble(s, 1, out v); }
            private static int GetRangeDouble2(IntPtr s, out double v) { return GetRangeDouble(s, 2, out v); }
            private static int GetRangeDouble3(IntPtr s, out double v) { return GetRangeDouble(s, 3, out v); }
            private static int GetRangeDouble4(IntPtr s, out double v) { return GetRangeDouble(s, 4, out v); }
            private static int SelectionGetFlag0(IntPtr s, out short v) { return SelectionGetFlag(s, 0, out v); }
            private static int SelectionGetFlag1(IntPtr s, out short v) { return SelectionGetFlag(s, 1, out v); }

            private static IntPtr Build(params Delegate[] methods)
            {
                IntPtr table = Marshal.AllocHGlobal(IntPtr.Size * methods.Length);
                for (int i = 0; i < methods.Length; i++)
                    Marshal.WriteIntPtr(table, i * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(methods[i]));
                return table;
            }

            internal static readonly IntPtr[] Table = CreateAll();

            private static IntPtr[] CreateAll()
            {
                IntPtr[] tables = new IntPtr[10];
                tables[(int)Ifc.Simple] = Build(qi, addRef, release, options, getPattern, getProp, hostRaw);
                tables[(int)Ifc.Fragment] = Build(qi, addRef, release, navigate, runtimeId, getRect, embedded, setFocus, fragmentRoot);
                tables[(int)Ifc.Root] = Build(qi, addRef, release, point, getFocus);
                tables[(int)Ifc.Invoke] = Build(qi, addRef, release, invoke);
                tables[(int)Ifc.Toggle] = Build(qi, addRef, release, toggle, toggleState);
                tables[(int)Ifc.Value] = Build(qi, addRef, release, valueSet, valueGet, valueReadOnly);
                tables[(int)Ifc.RangeValue] = Build(qi, addRef, release, rangeSet, rangeValue, labelReadOnly, rangeMax, rangeMin, rangeLarge, rangeSmall);
                tables[(int)Ifc.SelectionItem] = Build(qi, addRef, release, select, addToSelection, removeFromSelection, selSelected, selContainer);
                tables[(int)Ifc.Selection] = Build(qi, addRef, release, selGet, selMultiple, selRequired);
                tables[(int)Ifc.ExpandCollapse] = Build(qi, addRef, release, expand, collapse, expandState);
                return tables;
            }
        }
    }
}
