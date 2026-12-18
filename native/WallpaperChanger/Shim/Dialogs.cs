// Dialogs.cs — wf-shell
// MessageBox (→ MessageBoxW) and FolderBrowserDialog (→ IFileOpenDialog in pick-folders mode).
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace System.Windows.Forms
{
    // ---------------------------------------------------------------------
    // MessageBox enums / class
    // ---------------------------------------------------------------------
    public enum MessageBoxButtons
    {
        OK = 0,
        OKCancel = 1,
        AbortRetryIgnore = 2,
        YesNoCancel = 3,
        YesNo = 4,
        RetryCancel = 5,
        CancelTryContinue = 6
    }

    public enum MessageBoxIcon
    {
        None = 0,
        Hand = 0x10,
        Question = 0x20,
        Exclamation = 0x30,
        Asterisk = 0x40,
        Stop = 0x10,
        Error = 0x10,
        Warning = 0x30,
        Information = 0x40
    }

    public enum MessageBoxDefaultButton
    {
        Button1 = 0x000,
        Button2 = 0x100,
        Button3 = 0x200
    }

    [Flags]
    public enum MessageBoxOptions
    {
        DefaultDesktopOnly = 0x20000,
        RightAlign = 0x80000,
        RtlReading = 0x100000,
        ServiceNotification = 0x200000
    }

    public static class MessageBox
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

        private const uint MB_SETFOREGROUND = 0x00010000;

        public static DialogResult Show(string text)
        {
            return Show(null, text, string.Empty, MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1);
        }

        public static DialogResult Show(string text, string caption)
        {
            return Show(null, text, caption, MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons)
        {
            return Show(null, text, caption, buttons, MessageBoxIcon.None, MessageBoxDefaultButton.Button1);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return Show(null, text, caption, buttons, icon, MessageBoxDefaultButton.Button1);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
        {
            return Show(null, text, caption, buttons, icon, defaultButton);
        }

        public static DialogResult Show(IWin32Window owner, string text)
        {
            return Show(owner, text, string.Empty, MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption)
        {
            return Show(owner, text, caption, MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons)
        {
            return Show(owner, text, caption, buttons, MessageBoxIcon.None, MessageBoxDefaultButton.Button1);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return Show(owner, text, caption, buttons, icon, MessageBoxDefaultButton.Button1);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
        {
            return Show(owner, text, caption, buttons, icon, defaultButton, MessageBoxOptions.DefaultDesktopOnly & 0);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton, MessageBoxOptions options)
        {
            IntPtr hwnd = IntPtr.Zero;
            if (owner != null)
            {
                try { hwnd = owner.Handle; }
                catch { hwnd = IntPtr.Zero; }
            }
            uint uType = (uint)(int)buttons | (uint)(int)icon | (uint)(int)defaultButton | (uint)(int)options | MB_SETFOREGROUND;
            int r = MessageBoxW(hwnd, text ?? string.Empty, caption ?? string.Empty, uType);
            switch (r)
            {
                case 1: return DialogResult.OK;
                case 2: return DialogResult.Cancel;
                case 3: return DialogResult.Abort;
                case 4: return DialogResult.Retry;
                case 5: return DialogResult.Ignore;
                case 6: return DialogResult.Yes;
                case 7: return DialogResult.No;
                default: return DialogResult.None;
            }
        }
    }

    // ---------------------------------------------------------------------
    // FolderBrowserDialog (IFileOpenDialog with FOS_PICKFOLDERS)
    // ---------------------------------------------------------------------
    public sealed class FolderBrowserDialog : IDisposable
    {
        public string Description { get; set; }
        public string SelectedPath { get; set; }
        public bool ShowNewFolderButton { get; set; }
        public string RootFolder { get; set; }
        public string InitialDirectory { get; set; }

        public FolderBrowserDialog()
        {
            ShowNewFolderButton = true;
        }

        public DialogResult ShowDialog()
        {
            return ShowDialog(null);
        }

        public DialogResult ShowDialog(IWin32Window owner)
        {
            IntPtr hwndOwner = IntPtr.Zero;
            if (owner != null)
            {
                try { hwndOwner = owner.Handle; }
                catch { hwndOwner = IntPtr.Zero; }
            }
            return ShowDialogOutOfProcess(hwndOwner);
        }

        // Out-of-process helper: IFileOpenDialog pulls the shell dialog stack
        // (explorerframe / shell32 etc.) into the calling process and those DLLs
        // never unload.  Measured on the AOT build: WS 48.9 MB -> 89.7 MB after
        // one "Add folder" and it never came back down.  Running the dialog in a
        // short-lived child keeps that ~40 MB out of the tray app.
        private DialogResult ShowDialogOutOfProcess(IntPtr hwndOwner)
        {
            string resultFile = Path.Combine(Path.GetTempPath(),
                "wc-pickfolder-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                string[] args = BuildHelperArgs(resultFile, hwndOwner, ShowNewFolderButton,
                    InitialDirectory, SelectedPath, Description);
                ProcessStartInfo psi = WallpaperChanger.SelfHost.Create(args);

                using (Process p = Process.Start(psi))
                {
                    if (p == null) return DialogResult.Cancel;
                    p.WaitForExit();
                }

                string picked = ReadResultFile(resultFile);
                if (picked.Length > 0)
                {
                    SelectedPath = picked;
                    return DialogResult.OK;
                }
                return DialogResult.Cancel;
            }
            catch
            {
                return DialogResult.Cancel;
            }
            finally
            {
                try { if (File.Exists(resultFile)) File.Delete(resultFile); }
                catch { }
            }
        }

        private static string[] BuildHelperArgs(string resultFile, IntPtr ownerHwnd, bool showNewFolder,
            string initialDirectory, string selectedPath, string description)
        {
            return new string[]
            {
                "/pickfolder",
                resultFile,
                ownerHwnd.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture),
                showNewFolder ? "1" : "0",
                initialDirectory ?? string.Empty,
                selectedPath ?? string.Empty,
                description ?? string.Empty
            };
        }

        private struct HelperArgs
        {
            public string ResultFile;
            public IntPtr OwnerHwnd;
            public bool ShowNewFolder;
            public string InitialDirectory;
            public string SelectedPath;
            public string Description;
        }

        private static bool TryParseHelperArgs(string[] args, out HelperArgs h)
        {
            h = new HelperArgs();
            if (args == null || args.Length < 4) return false;
            if (!string.Equals(args[0], "/pickfolder", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrEmpty(args[1])) return false;
            long hwnd;
            if (!long.TryParse(args[2], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out hwnd)) return false;
            h.ResultFile = args[1];
            h.OwnerHwnd = new IntPtr(hwnd);
            h.ShowNewFolder = args[3] == "1" || string.Equals(args[3], "true", StringComparison.OrdinalIgnoreCase);
            h.InitialDirectory = args.Length > 4 ? args[4] : null;
            h.SelectedPath = args.Length > 5 ? args[5] : null;
            h.Description = args.Length > 6 ? args[6] : null;
            return true;
        }

        // Entry point for "WallpaperChanger.exe /pickfolder <resultFile> <ownerHwnd> <showNewFolder>".
        // Called from Program.Main before Config.Load / Loc.Init / single-instance / visual styles.
        internal static int RunHelper(string[] args)
        {
            HelperArgs h;
            if (!TryParseHelperArgs(args, out h)) return 2;
            FolderBrowserDialog dlg = new FolderBrowserDialog();
            dlg.ShowNewFolderButton = h.ShowNewFolder;
            dlg.InitialDirectory = string.IsNullOrEmpty(h.InitialDirectory) ? null : h.InitialDirectory;
            dlg.SelectedPath = string.IsNullOrEmpty(h.SelectedPath) ? null : h.SelectedPath;
            dlg.Description = string.IsNullOrEmpty(h.Description) ? null : h.Description;
            DialogResult r;
            try { r = dlg.ShowDialogInProcess(h.OwnerHwnd); }
            catch { r = DialogResult.Cancel; }
            string picked = r == DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath) ? dlg.SelectedPath : string.Empty;
            try { WriteResultFile(h.ResultFile, picked); }
            catch { return 2; }
            return picked.Length > 0 ? 0 : 1;
        }

        internal static string ReadResultFile(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return string.Empty;
                return File.ReadAllText(path, Encoding.UTF8).TrimEnd('\r', '\n');
            }
            catch { return string.Empty; }
        }

        internal static void WriteResultFile(string path, string value)
        {
            File.WriteAllText(path, value ?? string.Empty, new UTF8Encoding(false));
        }

        // The original in-process COM path.  Only the /pickfolder child should
        // call this; the GUI process uses ShowDialog() above (out-of-process).
        internal DialogResult ShowDialogInProcess(IntPtr hwndOwner)
        {

            IntPtr dialog = IntPtr.Zero;
            try
            {
                Guid clsid = CLSID_FileOpenDialog;
                Guid iid = IID_IFileOpenDialog;
                int hr = CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, ref iid, out dialog);
                if (hr != 0 || dialog == IntPtr.Zero) return DialogResult.Cancel;

                uint options = 0;
                if (FileDialogVtbl.GetOptions(dialog, out options) == 0)
                {
                    options |= FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST;
                    if (!ShowNewFolderButton) options |= FOS_NOREADONLYRETURN;
                    FileDialogVtbl.SetOptions(dialog, options);
                }

                string title = string.IsNullOrEmpty(Description) ? null : Description;
                if (title != null) FileDialogVtbl.SetTitle(dialog, title);

                string start = SelectedPath;
                if (string.IsNullOrEmpty(start)) start = InitialDirectory;
                if (!string.IsNullOrEmpty(start))
                {
                    try
                    {
                        IntPtr item;
                        Guid shellItemIid = IID_IShellItem;
                        if (SHCreateItemFromParsingName(start, IntPtr.Zero, ref shellItemIid, out item) == 0 && item != IntPtr.Zero)
                        {
                            FileDialogVtbl.SetFolder(dialog, item);
                            ShellItemVtbl.Release(item);
                        }
                    }
                    catch { }
                }

                int showHr = FileDialogVtbl.Show(dialog, hwndOwner);
                if (showHr != 0) return DialogResult.Cancel;

                IntPtr result = IntPtr.Zero;
                if (FileDialogVtbl.GetResult(dialog, out result) == 0 && result != IntPtr.Zero)
                {
                    IntPtr psz;
                    if (ShellItemVtbl.GetDisplayName(result, SIGDN_FILESYSPATH, out psz) == 0 && psz != IntPtr.Zero)
                    {
                        try { SelectedPath = Marshal.PtrToStringUni(psz); }
                        finally { Marshal.FreeCoTaskMem(psz); }
                    }
                    ShellItemVtbl.Release(result);
                }
                return string.IsNullOrEmpty(SelectedPath) ? DialogResult.Cancel : DialogResult.OK;
            }
            catch
            {
                return DialogResult.Cancel;
            }
            finally
            {
                if (dialog != IntPtr.Zero) FileDialogVtbl.Release(dialog);
            }
        }

        public void Reset()
        {
            Description = null;
            SelectedPath = null;
            ShowNewFolderButton = true;
        }

        public void Dispose()
        {
        }

        // Headless self-test (/foldertest): exercises the COM activation and
        // the vtable calls without ever showing a dialog. This is the only way
        // to verify the NativeAOT build on CI / in an automated session where
        // stealing focus with a modal window is not acceptable.
        internal static int[] SelfTest(out string detail)
        {
            int pass = 0, fail = 0;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            IntPtr dialog = IntPtr.Zero;
            IntPtr item = IntPtr.Zero;
            try
            {
                Guid clsid = CLSID_FileOpenDialog;
                Guid iid = IID_IFileOpenDialog;
                int hr = CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, ref iid, out dialog);
                bool created = hr == 0 && dialog != IntPtr.Zero;
                sb.Append("create=" + hr.ToString("X8") + " ");
                if (created) pass++; else fail++;
                if (!created) { detail = sb.ToString(); return new int[] { pass, fail }; }

                uint options = 0;
                hr = FileDialogVtbl.GetOptions(dialog, out options);
                sb.Append("getOptions=" + hr.ToString("X8") + ":0x" + options.ToString("X") + " ");
                if (hr == 0) pass++; else fail++;

                uint wanted = options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST;
                hr = FileDialogVtbl.SetOptions(dialog, wanted);
                sb.Append("setOptions=" + hr.ToString("X8") + " ");
                if (hr == 0) pass++; else fail++;

                uint after = 0;
                hr = FileDialogVtbl.GetOptions(dialog, out after);
                bool flagSet = hr == 0 && (after & FOS_PICKFOLDERS) != 0;
                sb.Append("pickFolders=" + (flagSet ? "1" : "0") + " ");
                if (flagSet) pass++; else fail++;

                hr = FileDialogVtbl.SetTitle(dialog, "WallpaperChanger folder test");
                sb.Append("setTitle=" + hr.ToString("X8") + " ");
                if (hr == 0) pass++; else fail++;

                Guid itemIid = IID_IShellItem;
                string start = Environment.SystemDirectory;
                hr = SHCreateItemFromParsingName(start, IntPtr.Zero, ref itemIid, out item);
                bool itemOk = hr == 0 && item != IntPtr.Zero;
                sb.Append("shellItem=" + hr.ToString("X8") + " ");
                if (itemOk) pass++; else fail++;

                if (itemOk)
                {
                    hr = FileDialogVtbl.SetFolder(dialog, item);
                    sb.Append("setFolder=" + hr.ToString("X8") + " ");
                    if (hr == 0) pass++; else fail++;
                    ShellItemVtbl.Release(item);
                    item = IntPtr.Zero;
                }

                hr = FileDialogVtbl.Close(dialog, 0);
                sb.Append("close=" + hr.ToString("X8") + " ");
                if (hr == 0) pass++; else fail++;
            }
            catch (Exception ex)
            {
                sb.Append("exception=" + ex.GetType().Name + " ");
                fail++;
            }
            finally
            {
                if (item != IntPtr.Zero) ShellItemVtbl.Release(item);
                if (dialog != IntPtr.Zero) FileDialogVtbl.Release(dialog);
            }
            sb.Append("released=1");
            detail = sb.ToString();
            return new int[] { pass, fail };
        }

        internal static int[] HelperSelfTest(out string detail)
        {
            int pass = 0, fail = 0;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            string rf = Path.Combine(Path.GetTempPath(), "wc-foldertest-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                string[] a = BuildHelperArgs(rf, new IntPtr(0x1234), true,
                    "D:\\初始 目录", "D:\\已选 路径", "选择 文件夹");
                HelperArgs h;
                bool parsed = TryParseHelperArgs(a, out h);
                bool fields = parsed && h.ResultFile == rf && h.OwnerHwnd.ToInt64() == 0x1234
                    && h.ShowNewFolder && h.InitialDirectory == "D:\\初始 目录"
                    && h.SelectedPath == "D:\\已选 路径" && h.Description == "选择 文件夹";
                if (fields) pass++; else fail++;
                sb.Append("parse=" + (fields ? 1 : 0) + " ");

                bool bad = !TryParseHelperArgs(new string[] { "/pickfolder" }, out h);
                if (bad) pass++; else fail++;
                sb.Append("rejectShort=" + (bad ? 1 : 0) + " ");

                int rc = RunHelper(new string[] { "/pickfolder" });
                if (rc == 2) pass++; else fail++;
                sb.Append("runShortRc=" + rc + " ");

                WriteResultFile(rf, "D:\\中文 路径\\壁纸 文件夹");
                bool roundtrip = ReadResultFile(rf) == "D:\\中文 路径\\壁纸 文件夹";
                if (roundtrip) pass++; else fail++;
                sb.Append("roundtrip=" + (roundtrip ? 1 : 0) + " ");

                WriteResultFile(rf, "D:\\尾换行\\abc\r\n");
                bool trim = ReadResultFile(rf) == "D:\\尾换行\\abc";
                if (trim) pass++; else fail++;
                sb.Append("trimEol=" + (trim ? 1 : 0) + " ");

                WriteResultFile(rf, "");
                bool empty = ReadResultFile(rf) == "";
                if (empty) pass++; else fail++;
                sb.Append("empty=" + (empty ? 1 : 0) + " ");
            }
            catch (Exception ex)
            {
                sb.Append("exception=" + ex.GetType().Name + " ");
                fail++;
            }
            finally
            {
                try { if (File.Exists(rf)) File.Delete(rf); } catch { }
            }
            detail = sb.ToString();
            return new int[] { pass, fail };
        }

        // ---- COM (AOT-safe, manual vtables) -------------------------------
        // NativeAOT refuses the built-in [ComImport] RCW path ("FileOpenDialogRCW..ctor()
        // will always throw because Invalid IL or CLR metadata").  The IFileOpenDialog /
        // IShellItem vtables are stable, so call them through function pointers exactly
        // like WallpaperEngine.DesktopWallpaperCom does for IDesktopWallpaper.

        private static readonly Guid CLSID_FileOpenDialog = new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
        private static readonly Guid IID_IFileOpenDialog = new Guid("d57c7288-d4ad-4768-be02-9d969532d960");
        private static readonly Guid IID_IShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");

        private const uint CLSCTX_INPROC_SERVER = 0x1;
        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;
        private const uint FOS_NOREADONLYRETURN = 0x00001000;
        private const uint SIGDN_FILESYSPATH = 0x80058000;

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter,
            uint dwClsContext, ref Guid riid, out IntPtr ppv);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc,
            ref Guid riid, out IntPtr ppv);

        // IFileDialog vtable: IUnknown(0..2), Show=3, ..., SetOptions=9, GetOptions=10,
        // SetFolder=12, SetTitle=17, GetResult=20, Close=23.  IFileOpenDialog adds
        // GetResults=27, GetSelectedItems=28 (not needed here).
        private sealed unsafe class FileDialogVtbl
        {
            private static IntPtr Slot(IntPtr punk, int index)
            {
                return *(IntPtr*)(*(IntPtr*)punk + index * IntPtr.Size);
            }

            public static int Show(IntPtr punk, IntPtr hwndOwner)
            {
                return ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(punk, 3))(punk, hwndOwner);
            }

            public static int SetOptions(IntPtr punk, uint options)
            {
                return ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(punk, 9))(punk, options);
            }

            public static int GetOptions(IntPtr punk, out uint options)
            {
                return ((delegate* unmanaged[Stdcall]<IntPtr, out uint, int>)Slot(punk, 10))(punk, out options);
            }

            public static int SetFolder(IntPtr punk, IntPtr psi)
            {
                return ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(punk, 12))(punk, psi);
            }

            public static int SetTitle(IntPtr punk, string title)
            {
                if (title == null) return 0;
                fixed (char* p = title)
                {
                    return ((delegate* unmanaged[Stdcall]<IntPtr, char*, int>)Slot(punk, 17))(punk, p);
                }
            }

            public static int GetResult(IntPtr punk, out IntPtr ppsi)
            {
                return ((delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)Slot(punk, 20))(punk, out ppsi);
            }

            public static int Close(IntPtr punk, int hr)
            {
                return ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Slot(punk, 23))(punk, hr);
            }

            public static void Release(IntPtr punk)
            {
                if (punk == IntPtr.Zero) return;
                try { ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(punk, 2))(punk); }
                catch { }
            }
        }

        // IShellItem vtable: IUnknown(0..2), BindToHandler=3, GetParent=4,
        // GetDisplayName=5, GetAttributes=6, Compare=7.
        private sealed unsafe class ShellItemVtbl
        {
            private static IntPtr Slot(IntPtr punk, int index)
            {
                return *(IntPtr*)(*(IntPtr*)punk + index * IntPtr.Size);
            }

            public static int GetDisplayName(IntPtr punk, uint sigdnName, out IntPtr ppszName)
            {
                return ((delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)Slot(punk, 5))(punk, sigdnName, out ppszName);
            }

            public static void Release(IntPtr punk)
            {
                if (punk == IntPtr.Zero) return;
                try { ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(punk, 2))(punk); }
                catch { }
            }
        }
    }
}
