using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace System.Windows.Forms
{
    // ---------------------------------------------------------------------
    // Form: a top-level window with the WinForms lifecycle on top of Control.
    // ---------------------------------------------------------------------
    public class Form : Control
    {
        private FormBorderStyle formBorderStyle = FormBorderStyle.Sizable;
        private FormStartPosition startPosition = FormStartPosition.WindowsDefaultLocation;
        private FormWindowState windowState = FormWindowState.Normal;
        private bool maximizeBox = true;
        private bool minimizeBox = true;
        private bool controlBox = true;
        private bool showInTaskbar = true;
        private bool topMost;
        private bool keyPreview;
        private bool loaded;
        private bool shown;
        private bool closing;
        private bool wasShownModal;
        internal bool modalRunning;
        private DialogResult dialogResult = DialogResult.None;
        private bool closedInForeground;
        private Control acceptButton;
        private Control cancelButton;
        private Form ownerForm;
        private Icon icon;
        private SizeF autoScaleDimensions = new SizeF(6F, 13F);
        private AutoScaleMode autoScaleMode = AutoScaleMode.Font;
        private Rectangle maximizedBounds = Rectangle.Empty;
        private Rectangle restoreBounds = Rectangle.Empty;
        private CloseReason pendingCloseReason = CloseReason.UserClosing;

        public Form()
        {
            SetVisibleRaw(false);
        }

        // ---- properties -----------------------------------------------------
        public FormBorderStyle FormBorderStyle
        {
            get { return formBorderStyle; }
            set { formBorderStyle = value; }
        }

        public FormStartPosition StartPosition
        {
            get { return startPosition; }
            set { startPosition = value; }
        }

        public FormWindowState WindowState
        {
            get
            {
                if (IsHandleCreated)
                {
                    if (Win32.IsIconic(handle)) return FormWindowState.Minimized;
                    if (Win32.IsZoomed(handle)) return FormWindowState.Maximized;
                    return FormWindowState.Normal;
                }
                return windowState;
            }
            set
            {
                FormWindowState before = WindowState;
                if (before == FormWindowState.Normal && value != FormWindowState.Normal)
                    restoreBounds = Bounds;
                windowState = value;
                if (IsHandleCreated)
                {
                    if (value == FormWindowState.Normal) Win32.ShowWindow(handle, Win32.SW_RESTORE);
                    else if (value == FormWindowState.Minimized) Win32.ShowWindow(handle, Win32.SW_SHOWMINIMIZED);
                    else Win32.ShowWindow(handle, Win32.SW_SHOWMAXIMIZED);
                }
            }
        }

        public bool MaximizeBox { get { return maximizeBox; } set { maximizeBox = value; } }
        public bool MinimizeBox { get { return minimizeBox; } set { minimizeBox = value; } }
        public bool ControlBox { get { return controlBox; } set { controlBox = value; } }
        public bool KeyPreview { get { return keyPreview; } set { keyPreview = value; } }

        public bool ShowInTaskbar
        {
            get { return showInTaskbar; }
            set
            {
                if (showInTaskbar == value) return;
                showInTaskbar = value;
                if (IsHandleCreated) ApplyTaskbarStyle();
            }
        }

        public bool TopMost
        {
            get { return topMost; }
            set
            {
                if (topMost == value) return;
                topMost = value;
                if (IsHandleCreated)
                    Win32.SetWindowPos(handle, value ? Win32.HWND_TOPMOST : Win32.HWND_NOTOPMOST,
                        0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
            }
        }

        public Icon Icon { get { return icon; } set { icon = value; } }

        public Control AcceptButton { get { return acceptButton; } set { acceptButton = value; } }
        public Control CancelButton { get { return cancelButton; } set { cancelButton = value; } }

        public DialogResult DialogResult
        {
            get { return dialogResult; }
            set
            {
                dialogResult = value;
                if (value != DialogResult.None && modalRunning) Close();
            }
        }

        public Form Owner { get { return ownerForm; } set { ownerForm = value; } }

        public SizeF AutoScaleDimensions { get { return autoScaleDimensions; } set { autoScaleDimensions = value; } }
        public AutoScaleMode AutoScaleMode { get { return autoScaleMode; } set { autoScaleMode = value; } }

        public Rectangle MaximizedBounds { get { return maximizedBounds; } set { maximizedBounds = value; } }

        public Rectangle RestoreBounds
        {
            get
            {
                if (WindowState == FormWindowState.Normal) return Bounds;
                return restoreBounds;
            }
        }

        // ---- lifecycle -------------------------------------------------------
        // Set by transient popups opened through UI Automation so showing the
        // list does not pull foreground focus away from whatever the user is doing.
        internal bool UiaPassive;
        // Set when a modal is opened while another application is in the
        // foreground: the dialog appears without taking activation and any
        // programmatic Activate() during its show is ignored until it closes.
        private bool preserveBackground;
        protected override bool ShowWithoutActivation { get { return UiaPassive || preserveBackground; } }

        protected override void SetVisibleCore(bool value)
        {
            if (value)
            {
                if (IsDisposed) return;
                if (!IsHandleCreated) CreateHandle();
                if (!loaded)
                {
                    loaded = true;
                    OnLoad(EventArgs.Empty);
                }
                if (!shown) ApplyStartPosition();
                base.SetVisibleCore(true);
                if (!shown)
                {
                    shown = true;
                    OnShown(EventArgs.Empty);
                }
            }
            else
            {
                base.SetVisibleCore(false);
            }
        }

        private void ApplyStartPosition()
        {
            if (startPosition == FormStartPosition.Manual) return;
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Rectangle source = area;
            bool center = false;

            if (startPosition == FormStartPosition.CenterScreen)
            {
                center = true;
            }
            else if (startPosition == FormStartPosition.CenterParent && ownerForm != null && ownerForm.IsHandleCreated)
            {
                source = ownerForm.Bounds;
                center = true;
            }

            if (center)
            {
                int nx = source.Left + (source.Width - Width) / 2;
                int ny = source.Top + (source.Height - Height) / 2;
                int xNow = xField, yNow = yField;
                if (nx != xNow || ny != yNow) SetBounds(nx, ny, widthField, heightField);
            }
        }

        public void Show()
        {
            Visible = true;
        }

        public void Show(IWin32Window owner)
        {
            Form f = owner as Form;
            if (f != null) ownerForm = f;
            Visible = true;
        }

        public void Hide()
        {
            Visible = false;
        }

        public void Activate()
        {
            if (IsHandleCreated && !preserveBackground) Win32.ForceForeground(handle);
        }

        public void Close()
        {
            if (IsDisposed) return;
            if (IsHandleCreated)
                Win32.SendMessageW(handle, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        public void CenterToScreen()
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int nx = area.Left + (area.Width - Width) / 2;
            int ny = area.Top + (area.Height - Height) / 2;
            SetBounds(nx, ny, Width, Height);
        }

        internal void CloseForApplicationExit()
        {
            pendingCloseReason = CloseReason.ApplicationExitCall;
            if (IsHandleCreated) Win32.SendMessageW(handle, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            else HandleCloseRequest();
        }

        public DialogResult ShowDialog()
        {
            return ShowDialog(null);
        }

        public DialogResult ShowDialog(IWin32Window owner)
        {
            Form ownerF = owner as Form;
            if (ownerF == null && owner != null && owner.Handle != IntPtr.Zero)
            {
                Control c = Control.FromHandle(owner.Handle);
                if (c != null) ownerF = c.FindForm();
            }
            if (ownerF == this) ownerF = null;
            if (ownerF != null) ownerForm = ownerF;
            WallpaperChanger.HoverTip.HideAll();

            if (ownerF != null) ownerF.Enabled = false;
            if (ownerF != null)
            {
                // Focus mode is application-modal only: the owner is dimmed
                // behind a scrim and the dialog stays above it inside this
                // application, while other programs remain free to come to the
                // foreground and cover us.
                ownerF.BeginModal();
            }

            closedInForeground = false;
            preserveBackground = !Win32.IsForegroundOwnedByCurrentProcess();
            dialogResult = DialogResult.None;
            wasShownModal = true;
            modalRunning = true;
            try
            {
                Show();
                if (ownerF != null) ownerF.OrderModalLayers(handle);
                Application.RunModalLoop(this);
            }
            finally
            {
                modalRunning = false;
                wasShownModal = false;
                preserveBackground = false;
                if (ownerF != null && !ownerF.IsDisposed)
                {
                    ownerF.EndModal();
                    ownerF.Enabled = true;
                    // Hand foreground/activation back to the window that opened
                    // the modal only if our app was still the active one; when
                    // the user switched to another program while the dialog was
                    // open, that program keeps the foreground.
                    if (ownerF.Visible
                        && (closedInForeground || Win32.IsForegroundOwnedByCurrentProcess()))
                    {
                        ownerF.BringToFront();
                        ownerF.Activate();
                    }
                }
            }
            return dialogResult;
        }

        // ---- modal focus mode ---------------------------------------------
        // While a modal child is open the owner is covered by a semi-transparent
        // black scrim window owned by it and the owned dialog sits directly
        // above the scrim. The stack stays in the normal z-order band: other
        // applications keep their normal position above or below the app.
        private int modalDepth;
        private IntPtr modalScrim;
        private EventHandler modalBoundsHook;

        private const string ModalScrimClassName = "WallpaperChangerModalScrim";
        private const byte ModalScrimAlpha = 110;
        private static bool modalScrimRegistered;
        private static Win32.WndProcDelegate modalScrimProc;
        private static IntPtr modalScrimBrush;
        private static readonly Dictionary<IntPtr, Form> modalScrimOwners = new Dictionary<IntPtr, Form>();
        private bool scrimDragging;
        private Win32.POINT scrimDragOrigin;
        private Win32.RECT scrimDragRect;

        // Design-pixel height of the owner's top drag band that the modal scrim
        // still lets the user drag the owner by; -1 = standard title bar height.
        public int ModalDragBandDesign { get; set; } = -1;

        private static void EnsureModalScrimClass()
        {
            if (modalScrimRegistered) return;
            modalScrimProc = new Win32.WndProcDelegate(ModalScrimProc);
            modalScrimBrush = Win32.CreateSolidBrush(0);
            Win32.WNDCLASSEXW wc = new Win32.WNDCLASSEXW();
            wc.cbSize = (uint)Marshal.SizeOf(typeof(Win32.WNDCLASSEXW));
            wc.style = Win32.CS_HREDRAW | Win32.CS_VREDRAW;
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(modalScrimProc);
            wc.hInstance = Win32.GetModuleHandleW(null);
            wc.hbrBackground = modalScrimBrush;
            wc.lpszClassName = ModalScrimClassName;
            Win32.RegisterClassExW(ref wc);
            modalScrimRegistered = true;
        }

        private void BeginModal()
        {
            modalDepth++;
            if (modalDepth > 1) return;
            if (!IsHandleCreated || !Visible || Win32.IsIconic(handle)) return;
            EnsureModalScrimClass();
            Win32.RECT r;
            if (Win32.GetWindowRect(handle, out r))
            {
                modalScrim = Win32.CreateWindowExW(
                    Win32.WS_EX_LAYERED | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW,
                    ModalScrimClassName, "", Win32.WS_POPUP | Win32.WS_VISIBLE,
                    r.Left, r.Top, Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top),
                    handle, IntPtr.Zero, Win32.GetModuleHandleW(null), IntPtr.Zero);
                if (modalScrim != IntPtr.Zero)
                {
                    Win32.SetLayeredWindowAttributes(modalScrim, 0, ModalScrimAlpha, Win32.LWA_ALPHA);
                    modalScrimOwners[modalScrim] = this;
                }
            }
            modalBoundsHook = delegate { UpdateModalScrim(); };
            LocationChanged += modalBoundsHook;
            SizeChanged += modalBoundsHook;
            VisibleChanged += modalBoundsHook;
        }

        private void OrderModalLayers(IntPtr dialogHandle)
        {
            if (modalDepth <= 0 || modalScrim == IntPtr.Zero) return;
            // Put the scrim directly below the dialog, then the owner below the
            // scrim, using normal z-order only (no topmost band).
            if (dialogHandle != IntPtr.Zero)
            {
                Win32.SetWindowPos(modalScrim, dialogHandle, 0, 0, 0, 0,
                    Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
            }
            Win32.SetWindowPos(handle, modalScrim, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }

        private void UpdateModalScrim()
        {
            if (modalScrim == IntPtr.Zero || !IsHandleCreated) return;
            if (!Visible || Win32.IsIconic(handle))
            {
                Win32.ShowWindow(modalScrim, Win32.SW_HIDE);
                return;
            }
            Win32.RECT r;
            if (!Win32.GetWindowRect(handle, out r)) return;
            Win32.SetWindowPos(modalScrim, IntPtr.Zero, r.Left, r.Top,
                Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top),
                Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
        }

        private void EndModal()
        {
            if (modalDepth <= 0) return;
            modalDepth--;
            if (modalDepth > 0) return;
            if (modalBoundsHook != null)
            {
                LocationChanged -= modalBoundsHook;
                SizeChanged -= modalBoundsHook;
                VisibleChanged -= modalBoundsHook;
                modalBoundsHook = null;
            }
            scrimDragging = false;
            if (modalScrim != IntPtr.Zero)
            {
                modalScrimOwners.Remove(modalScrim);
                Win32.DestroyWindow(modalScrim);
                modalScrim = IntPtr.Zero;
            }
        }

        // The scrim swallows every click meant for the disabled owner, except a
        // press inside the owner's top drag band, which moves the owner while the
        // modal stays active (the owner itself must stay Enabled=false).
        private static IntPtr ModalScrimProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            Form owner;
            if (modalScrimOwners.TryGetValue(hwnd, out owner) && owner != null && !owner.IsDisposed)
            {
                switch (msg)
                {
                    case Win32.WM_MOUSEACTIVATE:
                        return (IntPtr)Win32.MA_NOACTIVATE;
                    case Win32.WM_LBUTTONDOWN:
                        owner.BeginScrimDrag(hwnd, lParam);
                        return IntPtr.Zero;
                    case Win32.WM_MOUSEMOVE:
                        if (owner.scrimDragging) { owner.MoveScrimDrag(); return IntPtr.Zero; }
                        break;
                    case Win32.WM_LBUTTONUP:
                        if (owner.scrimDragging) { owner.EndScrimDrag(); return IntPtr.Zero; }
                        break;
                    case Win32.WM_CAPTURECHANGED:
                        owner.scrimDragging = false;
                        break;
                    case Win32.WM_LBUTTONDBLCLK:
                    case Win32.WM_RBUTTONDOWN:
                    case Win32.WM_RBUTTONUP:
                    case Win32.WM_MBUTTONDOWN:
                        return IntPtr.Zero;
                }
            }
            return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        private void BeginScrimDrag(IntPtr scrim, IntPtr lParam)
        {
            if (!IsHandleCreated) return;
            int x = unchecked((short)((long)lParam & 0xFFFF));
            int y = unchecked((short)(((long)lParam >> 16) & 0xFFFF));
            Win32.POINT pt;
            pt.X = x;
            pt.Y = y;
            Win32.ClientToScreen(scrim, ref pt);
            Win32.ScreenToClient(handle, ref pt);
            int bandDesign = ModalDragBandDesign >= 0 ? ModalDragBandDesign : WallpaperChanger.Theme.TitleBarH;
            int band = (int)Math.Round(bandDesign * (DeviceDpi / 96.0));
            if (pt.X < 0 || pt.X > ClientSize.Width || pt.Y < 0 || pt.Y > band) return;
            Win32.POINT cur;
            if (!Win32.GetCursorPos(out cur)) return;
            Win32.RECT r;
            if (!Win32.GetWindowRect(handle, out r)) return;
            scrimDragging = true;
            scrimDragOrigin = cur;
            scrimDragRect = r;
            Win32.SetCapture(scrim);
        }

        private void MoveScrimDrag()
        {
            Win32.POINT cur;
            if (!Win32.GetCursorPos(out cur)) return;
            int w = Math.Max(1, scrimDragRect.Right - scrimDragRect.Left);
            int h = Math.Max(1, scrimDragRect.Bottom - scrimDragRect.Top);
            int nx = scrimDragRect.Left + (cur.X - scrimDragOrigin.X);
            int ny = scrimDragRect.Top + (cur.Y - scrimDragOrigin.Y);
            Win32.SetWindowPos(handle, IntPtr.Zero, nx, ny, 0, 0,
                Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
            if (modalScrim != IntPtr.Zero)
                Win32.SetWindowPos(modalScrim, IntPtr.Zero, nx, ny, w, h,
                    Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        }

        private void EndScrimDrag()
        {
            scrimDragging = false;
            if (modalScrim != IntPtr.Zero && Win32.GetCapture() == modalScrim)
                Win32.ReleaseCapture();
        }

        // ---- close sequence ---------------------------------------------------
        internal void HandleCloseRequest()
        {
            if (closing) return;
            CloseReason reason = pendingCloseReason;
            pendingCloseReason = CloseReason.UserClosing;

            FormClosingEventArgs e = new FormClosingEventArgs(reason, false);
            OnFormClosing(e);
            if (e.Cancel) return;

            closing = true;
            try
            {
                closedInForeground = Win32.IsForegroundOwnedByCurrentProcess();
                modalRunning = false;
                if (IsHandleCreated) Win32.ShowWindow(handle, Win32.SW_HIDE);
                SetVisibleRaw(false);
                OnFormClosed(new FormClosedEventArgs(reason));
                Application.UnregisterOpenForm(this);
                bool modal = wasShownModal;
                if (!modal) Dispose();
            }
            finally
            {
                closing = false;
            }
        }

        internal void HandleSizeChanged()
        {
        }

        internal void RaiseActivated() { OnActivated(EventArgs.Empty); }
        internal void RaiseDeactivate() { OnDeactivate(EventArgs.Empty); }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.Window);
            i.Name = UiaName(Text);
            i.HelpText = AccessibleDescription ?? "";
            i.Enabled = Enabled;
            return i;
        }

        // ---- events -----------------------------------------------------------
        public event EventHandler Load;
        public event EventHandler Shown;
        public event FormClosingEventHandler FormClosing;
        public event FormClosedEventHandler FormClosed;
        public event EventHandler Activated;
        public event EventHandler Deactivate;

        protected virtual void OnLoad(EventArgs e)
        {
            EventHandler h = Load;
            if (h != null) h(this, e);
        }

        protected virtual void OnShown(EventArgs e)
        {
            EventHandler h = Shown;
            if (h != null) h(this, e);
        }

        protected virtual void OnFormClosing(FormClosingEventArgs e)
        {
            FormClosingEventHandler h = FormClosing;
            if (h != null) h(this, e);
        }

        protected virtual void OnFormClosed(FormClosedEventArgs e)
        {
            FormClosedEventHandler h = FormClosed;
            if (h != null) h(this, e);
        }

        protected virtual void OnActivated(EventArgs e)
        {
            EventHandler h = Activated;
            if (h != null) h(this, e);
        }

        protected virtual void OnDeactivate(EventArgs e)
        {
            EventHandler h = Deactivate;
            if (h != null) h(this, e);
        }

        // ---- window plumbing --------------------------------------------------
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Application.RegisterOpenForm(this);
            ApplyTaskbarStyle();
        }

        private void ApplyTaskbarStyle()
        {
            if (!IsHandleCreated) return;
            long ex = Win32.GetWindowLongPtrW(handle, Win32.GWL_EXSTYLE).ToInt64();
            if (showInTaskbar)
            {
                ex &= ~(long)Win32.WS_EX_TOOLWINDOW;
                ex |= (long)Win32.WS_EX_APPWINDOW;
            }
            else
            {
                ex |= (long)Win32.WS_EX_TOOLWINDOW;
                ex &= ~(long)Win32.WS_EX_APPWINDOW;
            }
            Win32.SetWindowLongPtrW(handle, Win32.GWL_EXSTYLE, new IntPtr(ex));
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                if (parent == null)
                {
                    int style = cp.Style;
                    style &= ~Win32.WS_CHILD;
                    switch (formBorderStyle)
                    {
                        case FormBorderStyle.None:
                            style |= Win32.WS_POPUP | Win32.WS_CLIPCHILDREN;
                            break;
                        case FormBorderStyle.FixedSingle:
                            style |= Win32.WS_OVERLAPPED | Win32.WS_CAPTION | Win32.WS_SYSMENU
                                | Win32.WS_MINIMIZEBOX | Win32.WS_MAXIMIZEBOX;
                            break;
                        case FormBorderStyle.FixedDialog:
                            style |= Win32.WS_OVERLAPPED | Win32.WS_CAPTION | Win32.WS_SYSMENU;
                            break;
                        case FormBorderStyle.Fixed3D:
                            style |= Win32.WS_OVERLAPPED | Win32.WS_CAPTION | Win32.WS_SYSMENU;
                            break;
                        case FormBorderStyle.FixedToolWindow:
                            style |= Win32.WS_OVERLAPPED | Win32.WS_CAPTION | Win32.WS_SYSMENU;
                            break;
                        case FormBorderStyle.SizableToolWindow:
                            style |= Win32.WS_OVERLAPPEDWINDOW | Win32.WS_CLIPCHILDREN;
                            break;
                        default:
                            style |= Win32.WS_OVERLAPPEDWINDOW | Win32.WS_CLIPCHILDREN;
                            break;
                    }
                    if (!maximizeBox) style &= ~Win32.WS_MAXIMIZEBOX;
                    if (!minimizeBox) style &= ~Win32.WS_MINIMIZEBOX;
                    if (!controlBox) style &= ~Win32.WS_SYSMENU;
                    cp.Style = style;

                    int ex = cp.ExStyle;
                    if (!showInTaskbar) ex |= Win32.WS_EX_TOOLWINDOW;
                    if (topMost) ex |= Win32.WS_EX_TOPMOST;
                    if (formBorderStyle == FormBorderStyle.FixedToolWindow ||
                        formBorderStyle == FormBorderStyle.SizableToolWindow) ex |= Win32.WS_EX_TOOLWINDOW;
                    cp.ExStyle = ex;
                    // Owned top-level windows stay above their owner in normal
                    // z-order and follow it across app switches; modal dialogs
                    // must not rely on WS_EX_TOPMOST for that.
                    if (ownerForm != null && ownerForm.IsHandleCreated)
                        cp.Parent = ownerForm.Handle;

                    // Focus window: a borderless modal dialog is created from a
                    // class that carries CS_DROPSHADOW, so Windows draws the
                    // elevation shadow around it. The main window and the
                    // transient popups keep the plain class and stay flat.
                    if (wasShownModal && formBorderStyle == FormBorderStyle.None)
                    {
                        EnsureFocusWindowClass();
                        cp.ClassName = FocusWindowClassName;
                    }
                }
                return cp;
            }
        }

        private const string FocusWindowClassName = "WallpaperChangerFocusWindow";
        private static bool focusWindowClassRegistered;
        private static Win32.WndProcDelegate focusWindowProc;

        private static void EnsureFocusWindowClass()
        {
            if (focusWindowClassRegistered) return;
            focusWindowProc = new Win32.WndProcDelegate(Win32.DefWindowProcW);
            Win32.WNDCLASSEXW wc = new Win32.WNDCLASSEXW();
            wc.cbSize = (uint)Marshal.SizeOf(typeof(Win32.WNDCLASSEXW));
            wc.style = Win32.CS_DROPSHADOW | Win32.CS_DBLCLKS;
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(focusWindowProc);
            wc.hInstance = Win32.GetModuleHandleW(null);
            wc.hCursor = Win32.LoadCursorW(IntPtr.Zero, (IntPtr)32512);
            wc.hbrBackground = IntPtr.Zero;
            wc.lpszClassName = FocusWindowClassName;
            ushort atom = Win32.RegisterClassExW(ref wc);
            if (atom == 0)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != 1410) throw new InvalidOperationException("RegisterClassExW failed: " + err);
            }
            focusWindowClassRegistered = true;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == (int)Win32.WM_GETMINMAXINFO && m.LParam != IntPtr.Zero && !maximizedBounds.IsEmpty)
            {
                Win32.MINMAXINFO mmi = (Win32.MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(Win32.MINMAXINFO));
                mmi.ptMaxPosition.X = maximizedBounds.Left;
                mmi.ptMaxPosition.Y = maximizedBounds.Top;
                mmi.ptMaxSize.X = maximizedBounds.Width;
                mmi.ptMaxSize.Y = maximizedBounds.Height;
                Marshal.StructureToPtr(mmi, m.LParam, false);
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            Application.UnregisterOpenForm(this);
            base.Dispose(disposing);
        }
    }
}
