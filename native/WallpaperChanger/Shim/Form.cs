using System;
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
        protected override bool ShowWithoutActivation { get { return UiaPassive; } }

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
            if (IsHandleCreated)
            {
                Win32.SetForegroundWindow(handle);
                Win32.SetActiveWindow(handle);
            }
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

            if (ownerF != null) ownerF.Enabled = false;

            dialogResult = DialogResult.None;
            wasShownModal = true;
            modalRunning = true;
            try
            {
                Show();
                Application.RunModalLoop(this);
            }
            finally
            {
                modalRunning = false;
                wasShownModal = false;
                if (ownerF != null && !ownerF.IsDisposed) ownerF.Enabled = true;
            }
            return dialogResult;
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
                }
                return cp;
            }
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
