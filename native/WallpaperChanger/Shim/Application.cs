using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace System.Windows.Forms
{
    // ---------------------------------------------------------------------
    // Application.OpenForms
    // ---------------------------------------------------------------------
    public sealed class FormCollection : IEnumerable
    {
        internal readonly List<Form> list = new List<Form>();

        public int Count { get { return list.Count; } }
        public Form this[int index] { get { return list[index]; } }

        public Form this[string name]
        {
            get
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Name, name, StringComparison.OrdinalIgnoreCase)) return list[i];
                }
                return null;
            }
        }

        public IEnumerator GetEnumerator() { return list.GetEnumerator(); }

        internal void Add(Form f) { if (!list.Contains(f)) list.Add(f); }
        internal void Remove(Form f) { list.Remove(f); }
        internal void Clear() { list.Clear(); }
        internal Form[] ToArray() { return list.ToArray(); }
    }

    // ---------------------------------------------------------------------
    // Application: message loop, message filters, OpenForms, exceptions
    // ---------------------------------------------------------------------
    public static class Application
    {
        private static int uiThreadId;
        private static int uiManagedThreadId;
        internal static int UiNativeThreadIdForTimer { get { EnsureUiThread(); return uiThreadId; } }
        private static bool exitRequested;
        private static bool loopRunning;
        private static Form mainForm;

        private static readonly List<IMessageFilter> messageFilters = new List<IMessageFilter>();
        private static readonly object filterLock = new object();
        private static readonly Queue<Action> postedInvokes = new Queue<Action>();
        private static readonly object postedLock = new object();

        private static readonly FormCollection openForms = new FormCollection();
        private static System.Threading.ThreadExceptionEventHandler threadException;
        private static UnhandledExceptionMode unhandledMode = UnhandledExceptionMode.Automatic;

        internal const uint WmShimInvoke = Win32.WM_APP + 0x51;

        public static FormCollection OpenForms { get { return openForms; } }

        // Managed id for InvokeRequired; uiThreadId (OS id) is only for PostThreadMessageW.
        public static int UiThreadId
        {
            get { EnsureUiThread(); return uiManagedThreadId; }
        }

        // Internal OS-level id used for posting thread messages.
        internal static int UiNativeThreadId
        {
            get { EnsureUiThread(); return uiThreadId; }
        }

        internal static void EnsureUiThread()
        {
            if (uiThreadId == 0)
            {
                uiThreadId = unchecked((int)Win32.GetCurrentThreadId());
                uiManagedThreadId = Thread.CurrentThread.ManagedThreadId;
            }
        }

        // ---- events --------------------------------------------------------
        public static event System.Threading.ThreadExceptionEventHandler ThreadException
        {
            add { threadException = (System.Threading.ThreadExceptionEventHandler)Delegate.Combine(threadException, value); }
            remove { threadException = (System.Threading.ThreadExceptionEventHandler)Delegate.Remove(threadException, value); }
        }

        internal static void RaiseThreadException(Exception ex)
        {
            System.Threading.ThreadExceptionEventHandler h = threadException;
            if (h != null)
            {
                try { h(null, new System.Threading.ThreadExceptionEventArgs(ex)); }
                catch { }
            }
        }

        // ---- startup switches ----------------------------------------------
        public static void EnableVisualStyles() { }

        public static void SetCompatibleTextRenderingDefault(bool defaultValue) { }

        public static bool SetHighDpiMode(HighDpiMode highDpiMode)
        {
            try
            {
                if (highDpiMode == HighDpiMode.PerMonitorAwareV2)
                    Win32.SetProcessDpiAwarenessContext(new IntPtr(-4));
                else if (highDpiMode == HighDpiMode.PerMonitorAware)
                    Win32.SetProcessDpiAwarenessContext(new IntPtr(-3));
                else
                    Win32.SetProcessDPIAware();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void SetUnhandledExceptionMode(UnhandledExceptionMode mode)
        {
            unhandledMode = mode;
        }

        public static void SetUnhandledExceptionMode(UnhandledExceptionMode mode, bool threadScope)
        {
            unhandledMode = mode;
        }

        // ---- info -----------------------------------------------------------
        public static string ExecutablePath
        {
            get
            {
                try
                {
                    string p = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(p)) return p;
                    p = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                    return p ?? "";
                }
                catch
                {
                    return "";
                }
            }
        }

        public static string StartupPath
        {
            get
            {
                try { return System.IO.Path.GetDirectoryName(ExecutablePath) ?? ""; }
                catch { return ""; }
            }
        }

        public static string ProductVersion
        {
            get
            {
                try
                {
                    Assembly asm = typeof(Application).Assembly;
                    object[] attrs = asm.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                    if (attrs != null && attrs.Length > 0)
                    {
                        string v = ((AssemblyInformationalVersionAttribute)attrs[0]).InformationalVersion;
                        if (!string.IsNullOrEmpty(v))
                        {
                            int i = v.IndexOf('+');
                            if (i > 0) v = v.Substring(0, i);
                            return v;
                        }
                    }
                    Version ver = asm.GetName().Version;
                    if (ver != null) return ver.Major + "." + ver.Minor + "." + ver.Build;
                    return "";
                }
                catch
                {
                    return "";
                }
            }
        }

        // ---- message filters -------------------------------------------------
        public static void AddMessageFilter(IMessageFilter value)
        {
            if (value == null) return;
            lock (filterLock)
            {
                if (!messageFilters.Contains(value)) messageFilters.Add(value);
            }
        }

        public static void RemoveMessageFilter(IMessageFilter value)
        {
            if (value == null) return;
            lock (filterLock) { messageFilters.Remove(value); }
        }

        private static bool FilterMessage(ref Win32.MSG msg)
        {
            IMessageFilter[] snap;
            lock (filterLock) { snap = messageFilters.ToArray(); }
            for (int i = 0; i < snap.Length; i++)
            {
                Message m = Message.Create(msg.hwnd, unchecked((int)msg.message), msg.wParam, msg.lParam);
                if (snap[i].PreFilterMessage(ref m)) return true;
            }
            return false;
        }

        // ---- posted (BeginInvoke) work ---------------------------------------
        internal static void PostInvoke(Action action)
        {
            if (action == null) return;
            EnsureUiThread();
            lock (postedLock) { postedInvokes.Enqueue(action); }
            if (uiThreadId != 0 && Thread.CurrentThread.ManagedThreadId != uiManagedThreadId)
            {
                Win32.PostThreadMessageW(unchecked((uint)uiThreadId), WmShimInvoke, IntPtr.Zero, IntPtr.Zero);
            }
        }

        internal static void DrainPostedInvokes()
        {
            while (true)
            {
                Action a = null;
                lock (postedLock)
                {
                    if (postedInvokes.Count > 0) a = postedInvokes.Dequeue();
                }
                if (a == null) break;
                try { a(); }
                catch (Exception ex) { RaiseThreadException(ex); }
            }
        }

        internal static void RegisterOpenForm(Form f)
        {
            if (f != null) openForms.Add(f);
        }

        internal static void UnregisterOpenForm(Form f)
        {
            if (f != null) openForms.Remove(f);
        }

        internal static bool ExitRequested { get { return exitRequested; } }
        internal static bool LoopRunning { get { return loopRunning; } }

        // ---- message pumps ---------------------------------------------------
        // Returns false when the loop should stop.
        private static bool PumpOne(bool block)
        {
            if (exitRequested) return false;
            DrainPostedInvokes();

            Win32.MSG msg;
            if (block)
            {
                int r = Win32.GetMessageW(out msg, IntPtr.Zero, 0, 0);
                if (r <= 0) return false;
            }
            else
            {
                if (!Win32.PeekMessageW(out msg, IntPtr.Zero, 0, 0, Win32.PM_REMOVE)) return true;
            }

            if (msg.message == Win32.WM_QUIT) { exitRequested = true; return false; }

            HideHintsForInput(msg.message);
            bool filtered = false;
            try { filtered = FilterMessage(ref msg); }
            catch { }

            if (!filtered)
            {
                if (msg.message == Win32.WM_TIMER && msg.hwnd == IntPtr.Zero)
                {
                    try { Timer.FireThreadTimer(msg.wParam); }
                    catch (Exception ex) { RaiseThreadException(ex); }
                }
                else
                {
                    try
                    {
                        Win32.TranslateMessage(ref msg);
                        Win32.DispatchMessageW(ref msg);
                    }
                    catch (Exception ex)
                    {
                        RaiseThreadException(ex);
                    }
                }
            }
            DrainPostedInvokes();
            return true;
        }

        public static void Run(Form mainForm)
        {
            if (mainForm == null) throw new ArgumentNullException("mainForm");
            EnsureUiThread();
            Application.mainForm = mainForm;
            loopRunning = true;
            exitRequested = false;
            try
            {
                if (!mainForm.Visible) mainForm.Show();
                while (!exitRequested)
                {
                    if (!PumpOne(true)) break;
                }
            }
            finally
            {
                loopRunning = false;
                Application.mainForm = null;
                exitRequested = false;
            }
        }

        public static void DoEvents()
        {
            EnsureUiThread();
            DrainPostedInvokes();
            Win32.MSG msg;
            while (Win32.PeekMessageW(out msg, IntPtr.Zero, 0, 0, Win32.PM_REMOVE))
            {
                if (msg.message == Win32.WM_QUIT) { exitRequested = true; break; }
                HideHintsForInput(msg.message);
                bool filtered = false;
                try { filtered = FilterMessage(ref msg); }
                catch { }
                if (!filtered)
                {
                    if (msg.message == Win32.WM_TIMER && msg.hwnd == IntPtr.Zero)
                    {
                        try { Timer.FireThreadTimer(msg.wParam); }
                        catch (Exception ex) { RaiseThreadException(ex); }
                    }
                    else
                    {
                        try
                        {
                            Win32.TranslateMessage(ref msg);
                            Win32.DispatchMessageW(ref msg);
                        }
                        catch (Exception ex)
                        {
                            RaiseThreadException(ex);
                        }
                    }
                }
                DrainPostedInvokes();
            }
            DrainPostedInvokes();
        }

        // A hover hint never survives a click, wheel turn or key press: it goes
        // away before the message reaches the control, so no handler has to
        // remember to dismiss it.
        private static void HideHintsForInput(uint message)
        {
            if (message != Win32.WM_LBUTTONDOWN && message != Win32.WM_RBUTTONDOWN
                && message != Win32.WM_MBUTTONDOWN && message != Win32.WM_MOUSEWHEEL
                && message != Win32.WM_KEYDOWN && message != Win32.WM_SYSKEYDOWN
                && message != 0x00A1u && message != 0x00A4u) return;
            try { WallpaperChanger.HoverTip.HideAll(); }
            catch { }
        }

        internal static void RunModalLoop(Form form)
        {
            EnsureUiThread();
            while (form.modalRunning && !exitRequested)
            {
                if (!PumpOne(true)) break;
            }
        }

        public static void Exit()
        {
            EnsureUiThread();
            exitRequested = true;
            Form[] snap = openForms.ToArray();
            for (int i = snap.Length - 1; i >= 0; i--)
            {
                try { snap[i].CloseForApplicationExit(); }
                catch { }
            }
            if (uiThreadId != 0)
                Win32.PostThreadMessageW(unchecked((uint)uiThreadId), Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }

        public static void ExitThread()
        {
            exitRequested = true;
        }
    }

    // ---------------------------------------------------------------------
    // Timer: a thread timer (SetTimer(hWnd = NULL)) delivered by the pump.
    // The WM_TIMER comes back through GetMessage with hwnd == NULL and is
    // routed to the owning Timer by its timer id.  Works before Application.Run
    // (the timer is already armed; ticks start as soon as a pump runs).
    // ---------------------------------------------------------------------
    public class Timer : IDisposable
    {
        private static readonly object sync = new object();
        private static readonly Dictionary<UIntPtr, Timer> active = new Dictionary<UIntPtr, Timer>();
        private static long nextId = 0x50000;

        private int interval = 100;
        private bool enabled;
        private bool disposed;
        private UIntPtr id = UIntPtr.Zero;
        private object tag;

        public event EventHandler Tick;

        public int Interval
        {
            get { return interval; }
            set
            {
                if (value <= 0) return;
                interval = value;
                if (enabled && !disposed) { StopTimer(); StartTimer(); }
            }
        }

        public bool Enabled
        {
            get { return enabled; }
            set
            {
                if (enabled == value) return;
                enabled = value;
                if (disposed) return;
                if (value) StartTimer(); else StopTimer();
            }
        }

        public object Tag { get { return tag; } set { tag = value; } }

        public void Start() { Enabled = true; }
        public void Stop() { Enabled = false; }

        private void StartTimer()
        {
            long n = Interlocked.Increment(ref nextId);
            id = new UIntPtr(unchecked((ulong)n));
            lock (sync) { active[id] = this; }
            UIntPtr r = Win32.SetTimer(IntPtr.Zero, id, (uint)interval, IntPtr.Zero);
            if (r == UIntPtr.Zero)
            {
                lock (sync) { active.Remove(id); }
                id = UIntPtr.Zero;
                return;
            }
            lock (sync) { active.Remove(id); active[r] = this; nativeIds[r.ToUInt32()] = this; }
        }

        private void StopTimer()
        {
            if (id != UIntPtr.Zero)
            {
                UIntPtr timerId = id;
                id = UIntPtr.Zero;
                lock (sync) { active.Remove(timerId); }
                Win32.KillTimer(IntPtr.Zero, timerId);
            }
        }

        private static readonly Dictionary<uint, Timer> nativeIds = new Dictionary<uint, Timer>();

        // WM_TIMER.wParam carries the timer id returned by SetTimer, which is an
        // atom in the low 16 bits while the high bits should be zero; some
        // hosts return a value whose high bits are meaningful, so map the
        // actual return value back to the Timer instance.
        internal static void FireThreadTimer(IntPtr wParam)
        {
            uint nativeId = unchecked((uint)(long)wParam);
            Timer t = null;
            lock (sync) { nativeIds.TryGetValue(nativeId, out t); }
            if (t == null || t.disposed || !t.enabled) return;
            t.OnTick(EventArgs.Empty);
        }

        protected virtual void OnTick(EventArgs e)
        {
            EventHandler h = Tick;
            if (h != null) h(this, e);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            enabled = false;
            StopTimer();
            GC.SuppressFinalize(this);
        }
    }
}
