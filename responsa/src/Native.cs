// IT-780: Win32 layer. Every call that can block uses SendMessageTimeout.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace ResponsaMcp
{
    internal static class Native
    {
        public delegate bool EnumProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, EnumProc f, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumDesktopWindows(IntPtr desk, EnumProc f, IntPtr l);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, StringBuilder l, uint f, uint t, out IntPtr r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, uint f, uint t, out IntPtr r);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr h);
        // IT-794: DPI awareness of a window and of the calling thread (Windows 10 1607 and later).
        [DllImport("user32.dll")] public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
        [DllImport("user32.dll")] public static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateDesktop(string name, IntPtr dev, IntPtr devmode, uint flags, uint access, IntPtr sa);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr OpenDesktop(string name, uint flags, bool inherit, uint access);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetThreadDesktop(IntPtr h);
        [DllImport("user32.dll")] public static extern bool CloseDesktop(IntPtr h);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)] public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcess(string app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        public const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;   // IT-868
        // IT-937 (finding 4): the tool's instance is put in a Job object that ends it when the server's handle closes
        public const uint CREATE_SUSPENDED = 0x00000004;
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int size);
        public const int JobObjectExtendedLimitInformation = 9;
        public const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit;
            public UIntPtr Affinity; public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct IO_COUNTERS { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }
        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation; public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] public static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] public static extern bool GetExitCodeProcess(IntPtr h, out uint code);
        [DllImport("kernel32.dll")] public static extern bool GetProcessTimes(IntPtr h, out long creation, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        public const uint PROCESS_TERMINATE = 0x0001, PROCESS_QUERY_LIMITED = 0x1000, SYNCHRONIZE = 0x00100000;
        public const uint WAIT_OBJECT_0 = 0, WAIT_TIMEOUT = 0x102;
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, uint size, uint type, uint protect);
        [DllImport("kernel32.dll")] public static extern bool VirtualFreeEx(IntPtr p, IntPtr a, uint size, uint type);
        [DllImport("kernel32.dll")] public static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, uint size, out IntPtr written);
        [DllImport("kernel32.dll")] public static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, uint size, out IntPtr read);

        public const uint WM_SETTEXT = 0x0C, WM_GETTEXT = 0x0D, WM_GETTEXTLENGTH = 0x0E, WM_CLOSE = 0x10, WM_COMMAND = 0x111;
        public const uint BM_GETCHECK = 0xF0, BM_SETCHECK = 0xF1, BM_GETSTATE = 0xF2, BM_CLICK = 0xF5;
        public const uint WM_MDIACTIVATE = 0x222, WM_MDIGETACTIVE = 0x229;
        public const uint LB_RESETCONTENT = 0x184, LB_GETCOUNT = 0x18B, LB_GETCURSEL = 0x188, LB_SETCURSEL = 0x186, LB_GETTEXT = 0x189, LB_GETTEXTLEN = 0x18A;
        public const uint LVM_GETITEMCOUNT = 0x1004, LVM_GETITEMTEXTW = 0x1073;
        public const uint PSM_SETCURSEL = 0x465;
        // IT-933: the text view's own vertical scroll bar, read and paged without saving anything
        public const uint WM_VSCROLL = 0x115, WM_MDIMAXIMIZE = 0x225;
        public const int SB_VERT = 1, SB_PAGEDOWN = 3, SB_TOP = 6, GWL_STYLE = -16, WS_VSCROLL = 0x00200000;
        [StructLayout(LayoutKind.Sequential)] public struct SCROLLINFO { public uint cbSize, fMask; public int nMin, nMax; public uint nPage; public int nPos, nTrackPos; }
        [DllImport("user32.dll")] public static extern bool GetScrollInfo(IntPtr h, int bar, ref SCROLLINFO si);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        // IT-934: the frame's menu bar, read only (nothing is opened, chosen or changed), to find a command id by its text
        [DllImport("user32.dll")] public static extern IntPtr GetMenu(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] public static extern IntPtr GetSubMenu(IntPtr menu, int pos);
        [DllImport("user32.dll")] public static extern uint GetMenuItemID(IntPtr menu, int pos);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetMenuString(IntPtr menu, uint item, StringBuilder s, int n, uint flags);
        public const uint MF_BYPOSITION = 0x400;
        const uint SMTO_ABORTIFHUNG = 0x0002;
        public const uint DESKTOP_ALL = 0x01FF;
        const uint PROC_VM = 0x0008 | 0x0010 | 0x0020 | 0x0400;
    }

    /// <summary>Small helpers over Native, for windows of one Responsa process.</summary>
    internal static class Win
    {
        public static IntPtr Send(IntPtr h, uint msg, long w, long l, uint timeoutMs)
        {
            IntPtr r; Native.SendMessageTimeout(h, msg, (IntPtr)w, (IntPtr)l, 0x0002, timeoutMs, out r); return r;
        }
        public static IntPtr Send(IntPtr h, uint msg, long w, long l) { return Send(h, msg, w, l, 5000); }

        public static string Text(IntPtr h)
        {
            IntPtr n; Native.SendMessageTimeout(h, Native.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero, 0x0002, 2000, out n);
            int len = Math.Max(0, Math.Min((int)n, 100000));
            var sb = new StringBuilder(len + 2); IntPtr r;
            Native.SendMessageTimeout(h, Native.WM_GETTEXT, (IntPtr)(len + 1), sb, 0x0002, 2000, out r);
            return sb.ToString();
        }
        /// <summary>IT-868: the text of list box item i ("" if it has none or cannot be read; the system marshals LB_GETTEXT).</summary>
        public static string ListBoxItem(IntPtr lb, int i)
        {
            IntPtr n; Native.SendMessageTimeout(lb, Native.LB_GETTEXTLEN, (IntPtr)i, IntPtr.Zero, 0x0002, 2000, out n);
            int len = (int)n;
            if (len <= 0 || len > 4000) return "";
            var sb = new StringBuilder(len + 2); IntPtr r;
            Native.SendMessageTimeout(lb, Native.LB_GETTEXT, (IntPtr)i, sb, 0x0002, 2000, out r);
            return (int)r > 0 ? sb.ToString().Trim() : "";
        }
        public static void SetText(IntPtr h, string s) { IntPtr r; Native.SendMessageTimeout(h, Native.WM_SETTEXT, IntPtr.Zero, s, 0x0002, 5000, out r); }
        public static Native.RECT Rect(IntPtr h) { Native.RECT r; Native.GetWindowRect(h, out r); return r; }
        public static string Class(IntPtr h) { var sb = new StringBuilder(256); Native.GetClassName(h, sb, 256); return sb.ToString(); }
        public static uint Pid(IntPtr h) { uint p; Native.GetWindowThreadProcessId(h, out p); return p; }

        /// <summary>Top-level windows of pid on the calling thread's desktop.</summary>
        public static List<IntPtr> Tops(uint pid)
        {
            var r = new List<IntPtr>();
            Native.EnumWindows(delegate (IntPtr h, IntPtr l) { if (Pid(h) == pid) r.Add(h); return true; }, IntPtr.Zero);
            return r;
        }
        public static List<IntPtr> Kids(IntPtr parent)
        {
            var r = new List<IntPtr>();
            if (parent == IntPtr.Zero) return r;
            Native.EnumChildWindows(parent, delegate (IntPtr h, IntPtr l) { r.Add(h); return true; }, IntPtr.Zero);
            return r;
        }
        public static IntPtr Kid(IntPtr parent, int id)
        {
            foreach (var k in Kids(parent)) if (Native.GetDlgCtrlID(k) == id) return k;
            return IntPtr.Zero;
        }
        public static IntPtr KidOfClass(IntPtr parent, string cls)
        {
            foreach (var k in Kids(parent)) if (Class(k) == cls) return k;
            return IntPtr.Zero;
        }
        /// <summary>Visible dialogs (#32770) of pid.</summary>
        public static List<IntPtr> Dialogs(uint pid)
        {
            var r = new List<IntPtr>();
            foreach (var h in Tops(pid)) if (Native.IsWindowVisible(h) && Class(h) == "#32770") r.Add(h);
            return r;
        }
        /// <summary>IT-892: every visible top-level window of pid, of any class (Dialogs lists only #32770).</summary>
        public static List<IntPtr> VisibleTops(uint pid)
        {
            var r = new List<IntPtr>();
            foreach (var h in Tops(pid)) if (Native.IsWindowVisible(h)) r.Add(h);
            return r;
        }
        /// <summary>IT-892: the buttons of a window (any depth), with their labels as shown ("&amp;" removed, trimmed).</summary>
        public static List<KeyValuePair<IntPtr, string>> Buttons(IntPtr w)
        {
            var r = new List<KeyValuePair<IntPtr, string>>();
            foreach (var k in Kids(w))
                if (Class(k) == "Button" && Native.IsWindowVisible(k)) r.Add(new KeyValuePair<IntPtr, string>(k, Text(k).Replace("&", "").Trim()));
            return r;
        }
        /// <summary>
        /// IT-892: presses one button by its handle, as Press does by id: WM_COMMAND (BN_CLICKED, its id, its handle) to the
        /// button's own parent. For a window whose ids were never measured (Responsa 33's results-by-database window).
        /// </summary>
        public static void PressButton(IntPtr button)
        {
            int id = Native.GetDlgCtrlID(button);
            Native.PostMessage(Native.GetParent(button), Native.WM_COMMAND, (IntPtr)(id & 0xFFFF), button);
        }
        /// <summary>All visible static/edit texts of a dialog, joined (buttons excluded).</summary>
        public static string DialogMessage(IntPtr d)
        {
            var parts = new List<string>();
            foreach (var k in Kids(d))
            {
                string c = Class(k);
                if (c != "Static" && c != "Edit") continue;
                string t = Text(k).Trim();
                if (t.Length > 0) parts.Add(t);
            }
            return string.Join(" | ", parts.ToArray());
        }
        /// <summary>Presses a dialog button by id, through WM_COMMAND to its parent (works without focus).</summary>
        public static void Press(IntPtr dlg, int id)
        {
            IntPtr b = Kid(dlg, id);
            IntPtr parent = b != IntPtr.Zero ? Native.GetParent(b) : dlg;
            Native.PostMessage(parent, Native.WM_COMMAND, (IntPtr)(id & 0xFFFF), b);
        }
        public static void Click(IntPtr button) { Native.PostMessage(button, Native.BM_CLICK, IntPtr.Zero, IntPtr.Zero); }

        /// <summary>
        /// IT-794: runs `a` with the calling thread in the DPI awareness of window `h`, then restores the thread's own.
        /// Measured on Responsa 29 at 125% display scaling: Responsa's windows are system-DPI-aware (120 DPI) and this exe
        /// is DPI-unaware, so Windows scaled the client point of a posted WM_LBUTTONDOWN/UP by 120/96 on its way to the tree
        /// (a click on row 5 landed on row 6, rows past 24 fell below the tree). The tree's own messages (TVM_GETITEMRECT,
        /// TVM_HITTEST) are not scaled. Posted from a thread in the tree's own awareness, the point arrives as sent.
        /// Without the API (before Windows 10 1607) or for a window without a context, `a` runs unchanged.
        /// </summary>
        public static void InDpiOf(IntPtr h, Action a)
        {
            IntPtr old = IntPtr.Zero;
            try
            {
                IntPtr ctx = Native.GetWindowDpiAwarenessContext(h);
                if (ctx != IntPtr.Zero) old = Native.SetThreadDpiAwarenessContext(ctx);
            }
            catch (EntryPointNotFoundException) { }
            try { a(); }
            finally { if (old != IntPtr.Zero) Native.SetThreadDpiAwarenessContext(old); }
        }

        // ---- cross-process reads (the target is 32-bit, and so is this exe) ----
        const uint PROC_VM = 0x0008 | 0x0010 | 0x0020 | 0x0400;

        /// <summary>Rows of a SysListView32 in another process.</summary>
        public static List<string[]> ListView(IntPtr lv, int cols)
        {
            var res = new List<string[]>();
            IntPtr hp = Native.OpenProcess(PROC_VM, false, Pid(lv));
            if (hp == IntPtr.Zero) return res;
            IntPtr mem = Native.VirtualAllocEx(hp, IntPtr.Zero, 4096, 0x3000, 0x04);
            try
            {
                int count = (int)Send(lv, Native.LVM_GETITEMCOUNT, 0, 0);
                for (int i = 0; i < count && i < 2000; i++)
                {
                    var row = new string[cols];
                    for (int c = 0; c < cols; c++)
                    {
                        var item = new byte[60]; // LVITEMW (32-bit layout)
                        BitConverter.GetBytes(0x1u).CopyTo(item, 0);
                        BitConverter.GetBytes(i).CopyTo(item, 4);
                        BitConverter.GetBytes(c).CopyTo(item, 8);
                        BitConverter.GetBytes((uint)(mem.ToInt64() + 256)).CopyTo(item, 20);
                        BitConverter.GetBytes(1000).CopyTo(item, 24);
                        IntPtr w; Native.WriteProcessMemory(hp, mem, item, (uint)item.Length, out w);
                        Send(lv, Native.LVM_GETITEMTEXTW, i, mem.ToInt64());
                        var buf = new byte[2000]; IntPtr rd;
                        Native.ReadProcessMemory(hp, (IntPtr)(mem.ToInt64() + 256), buf, 2000, out rd);
                        string s = Encoding.Unicode.GetString(buf); int z = s.IndexOf('\0');
                        row[c] = z >= 0 ? s.Substring(0, z) : s;
                    }
                    res.Add(row);
                }
            }
            finally { Native.VirtualFreeEx(hp, mem, 0, 0x8000); Native.CloseHandle(hp); }
            return res;
        }
    }
}
