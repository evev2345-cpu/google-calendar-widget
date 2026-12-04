using System.Runtime.InteropServices;
using System.Text;

namespace DesktopCalendarGlass.Interop;

public static class Win32Desktop
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_APPWINDOW = 0x00040000;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public static readonly IntPtr HWND_TOP = IntPtr.Zero;
    public static readonly IntPtr HWND_BOTTOM = new(1);

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_SHOWWINDOW = 0x0040;

    public const uint WM_NCLBUTTONDOWN = 0x00A1;
    public const int WM_WINDOWPOSCHANGING = 0x0046;
    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int MA_NOACTIVATE = 3;
    public const int HTCAPTION = 2;
    public const int HTBOTTOMRIGHT = 17;
    public const uint WM_SPAWN_WORKERW = 0x052C;
    public const uint GA_PARENT = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const uint WM_QUIT = 0x0012;
    private const uint LVM_HITTEST = 0x1012;

    private const uint PROCESS_VM_OPERATION = 0x0008;
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint PROCESS_VM_WRITE = 0x0020;
    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RESERVE = 0x2000;
    private const uint MEM_RELEASE = 0x8000;
    private const uint PAGE_READWRITE = 0x04;

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left; public int Right; public int Top; public int Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void EnableDwmGlassTransparency(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        int doNotRound = 1; // DWMWCP_DONOTROUND (let WPF ShellBorder own the crisp 16px rounded corners)
        DwmSetWindowAttribute(hwnd, 33, ref doNotRound, sizeof(int));
        int noBorder = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE (remove Win11 outer 1px gray DWM border)
        DwmSetWindowAttribute(hwnd, 34, ref noBorder, sizeof(int));
        int noneBackdrop = 1; // DWMSBT_NONE (prevents Win11 unfocused gray fallback)
        DwmSetWindowAttribute(hwnd, 38, ref noneBackdrop, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LVHITTESTINFO
    {
        public POINT pt;
        public uint flags;
        public int iItem;
        public int iSubItem;
        public int iGroup;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string? lclassName, string? windowTitle);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;
    private const int SW_SHOW = 5;
    private const uint RDW_INVALIDATE = 0x0001;
    private const uint RDW_ERASE = 0x0004;
    private const uint RDW_ALLCHILDREN = 0x0080;
    private const uint RDW_UPDATENOW = 0x0100;
    private const uint RDW_FRAME = 0x0400;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT Point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint Msg, UIntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint flAllocationType, uint flProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, IntPtr lpBuffer, uint nSize, out UIntPtr lpNumberOfBytesWritten);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint dwFreeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static (int X, int Y, int W, int H) GetVirtualScreenRect() =>
        (GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
         GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));

    public static (int X, int Y, int W, int H) EnsureRectOnScreen((int X, int Y, int W, int H) rect)
    {
        var r = new System.Drawing.Rectangle(rect.X, rect.Y, Math.Max(320, rect.W), Math.Max(300, rect.H));
        foreach (var scr in System.Windows.Forms.Screen.AllScreens)
        {
            var inter = System.Drawing.Rectangle.Intersect(r, scr.Bounds);
            if (inter.Width >= 120 && inter.Height >= 120)
                return (r.X, r.Y, r.Width, r.Height);
        }

        // Monitor was disconnected or window is off-screen: move cleanly onto Primary Monitor work area
        var wa = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea
            ?? new System.Drawing.Rectangle(0, 0, 1920, 1040);
        int w = Math.Min(r.Width, Math.Max(320, wa.Width - 40));
        int h = Math.Min(r.Height, Math.Max(300, wa.Height - 40));
        int x = wa.Left + (wa.Width - w) / 2;
        int y = wa.Top + (wa.Height - h) / 2;
        return (x, y, w, h);
    }

    public static (int X, int Y, int W, int H)? GetWindowScreenRect(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return null;
        return (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    public static IntPtr GetParentHwnd(IntPtr hwnd) =>
        hwnd == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hwnd, GA_PARENT);

    public static void ApplyToolWindowStyle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int ex = GetWindowLong32(hwnd, GWL_EXSTYLE);
        int next = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
        SetWindowLong32(hwnd, GWL_EXSTYLE, next);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static (IntPtr WorkerW, string Layout) FindDesktopWorkerW()
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return (IntPtr.Zero, "no_progman");

        SendMessageTimeout(progman, WM_SPAWN_WORKERW, new UIntPtr(0xD), new IntPtr(0x1), 0, 1000, out _);

        // Windows 11 24H2+ raised desktop (SHELLDLL_DefView + WorkerW both under Progman)
        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero)
        {
            var workerChild = FindWindowEx(progman, defView, "WorkerW", null);
            if (workerChild == IntPtr.Zero)
                workerChild = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (workerChild != IntPtr.Zero)
                return (workerChild, "win11_raised_workerw");
        }

        // Classic Windows 10 / Windows 11 <= 23H2 sibling WorkerW
        IntPtr found = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            var dv = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (dv != IntPtr.Zero)
            {
                var sibling = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
                if (sibling != IntPtr.Zero)
                {
                    found = sibling;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);

        if (found != IntPtr.Zero) return (found, "classic_sibling_workerw");
        if (defView == IntPtr.Zero) return (progman, "progman_fallback");
        return (IntPtr.Zero, "not_found");
    }

    public static (bool Embedded, IntPtr Parent, string Layout) AttachToDesktopMode(IntPtr hwnd, (int X, int Y, int W, int H) rect)
    {
        if (hwnd == IntPtr.Zero) return (false, IntPtr.Zero, "invalid");

        // Ensure top-level (NOT parented into Progman/WorkerW, which Win11 24H2 Raised Desktop + Wallpaper Engine occludes)
        if (GetParentHwnd(hwnd) != IntPtr.Zero)
            SetParent(hwnd, IntPtr.Zero);

        int ex = GetWindowLong32(hwnd, GWL_EXSTYLE);
        int nextEx = (ex | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW;
        SetWindowLong32(hwnd, GWL_EXSTYLE, nextEx);

        // Pin strictly at HWND_BOTTOM: always visible ABOVE Wallpaper Engine & wallpaper,
        // always BELOW every normal application window, and 100% click-through to desktop icons.
        SetWindowPos(hwnd, HWND_BOTTOM, rect.X, rect.Y, rect.W, rect.H, SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        EnableDwmGlassTransparency(hwnd);
        return (false, IntPtr.Zero, "desktop_bottom_layer");
    }

    public static void PinToBottom(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public static void RepositionAtBottom(IntPtr hwnd, (int X, int Y, int W, int H) rect)
    {
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, HWND_BOTTOM, rect.X, rect.Y, rect.W, rect.H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public static void DetachFromDesktopMode(IntPtr hwnd, (int X, int Y, int W, int H) rect, IntPtr prevParent)
    {
        if (hwnd == IntPtr.Zero) return;
        if (GetParentHwnd(hwnd) != IntPtr.Zero)
            SetParent(hwnd, IntPtr.Zero);

        int ex = GetWindowLong32(hwnd, GWL_EXSTYLE);
        int nextEx = (ex | WS_EX_TOOLWINDOW) & ~(WS_EX_APPWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
        SetWindowLong32(hwnd, GWL_EXSTYLE, nextEx);

        SetWindowPos(hwnd, HWND_TOP, rect.X, rect.Y, rect.W, rect.H, SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        EnableDwmGlassTransparency(hwnd);
        RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_ALLCHILDREN | RDW_UPDATENOW);
        if (prevParent != IntPtr.Zero && IsWindow(prevParent))
            InvalidateRect(prevParent, IntPtr.Zero, true);
    }

    public static void RaiseWithinParent(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public static void RepositionInParent(IntPtr hwnd, IntPtr parent, (int X, int Y, int W, int H) rect)
    {
        if (hwnd == IntPtr.Zero) return;
        var pt = new POINT { X = rect.X, Y = rect.Y };
        if (parent != IntPtr.Zero && IsWindow(parent))
            ScreenToClient(parent, ref pt);
        SetWindowPos(hwnd, HWND_TOP, pt.X, pt.Y, rect.W, rect.H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public static void CleanupDesktopWindow(IntPtr hwnd, IntPtr prevParent)
    {
        if (hwnd != IntPtr.Zero && IsWindow(hwnd) && GetParentHwnd(hwnd) != IntPtr.Zero)
            SetParent(hwnd, IntPtr.Zero);
        if (prevParent != IntPtr.Zero && IsWindow(prevParent))
            InvalidateRect(prevParent, IntPtr.Zero, true);
    }

    public static void BeginDrag(IntPtr hwnd)
    {
        ReleaseCapture();
        SendMessage(hwnd, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
    }

    public static void BeginResize(IntPtr hwnd)
    {
        ReleaseCapture();
        SendMessage(hwnd, WM_NCLBUTTONDOWN, new IntPtr(HTBOTTOMRIGHT), IntPtr.Zero);
    }

    private static string GetClassNameStr(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";
        var sb = new StringBuilder(128);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static IntPtr FindDesktopListView()
    {
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            var dv = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (dv != IntPtr.Zero)
            {
                var lv = FindWindowEx(dv, IntPtr.Zero, "SysListView32", null);
                if (lv != IntPtr.Zero) return lv;
            }
        }
        IntPtr found = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            var dv = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (dv != IntPtr.Zero)
            {
                var lv = FindWindowEx(dv, IntPtr.Zero, "SysListView32", null);
                if (lv != IntPtr.Zero) { found = lv; return false; }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static bool IsEmptyDesktopAt(int screenX, int screenY, IntPtr ownDesktopHwnd = default)
    {
        var hit = WindowFromPoint(new POINT { X = screenX, Y = screenY });
        if (hit == IntPtr.Zero) return false;

        IntPtr listView = IntPtr.Zero;
        if (ownDesktopHwnd != IntPtr.Zero && (hit == ownDesktopHwnd || GetAncestor(hit, 2) == ownDesktopHwnd))
        {
            // Click landed on our own bottom-layer click-through DesktopWindow (no regular app above it).
            listView = FindDesktopListView();
            if (listView == IntPtr.Zero) return true;
        }
        else
        {
            var cls = GetClassNameStr(hit);
            if (cls is not ("SysListView32" or "SHELLDLL_DefView" or "WorkerW" or "Progman"))
                return false;
            if (cls != "SysListView32") return true;
            if (GetClassNameStr(GetParentHwnd(hit)) != "SHELLDLL_DefView") return false;
            listView = hit;
        }

        GetWindowThreadProcessId(listView, out uint pid);
        if (pid == 0) return true;

        var cpt = new POINT { X = screenX, Y = screenY };
        ScreenToClient(listView, ref cpt);
        var info = new LVHITTESTINFO { pt = cpt, iItem = -1 };
        int sz = Marshal.SizeOf<LVHITTESTINFO>();

        IntPtr hProc = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, pid);
        if (hProc == IntPtr.Zero) return true;
        IntPtr remote = IntPtr.Zero;
        IntPtr local = IntPtr.Zero;
        try
        {
            remote = VirtualAllocEx(hProc, IntPtr.Zero, (uint)sz, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            if (remote == IntPtr.Zero) return true;
            local = Marshal.AllocHGlobal(sz);
            Marshal.StructureToPtr(info, local, false);
            WriteProcessMemory(hProc, remote, local, (uint)sz, out _);
            long idx = SendMessage(listView, LVM_HITTEST, IntPtr.Zero, remote).ToInt64();
            return idx < 0;
        }
        catch { return true; }
        finally
        {
            if (local != IntPtr.Zero) Marshal.FreeHGlobal(local);
            if (remote != IntPtr.Zero) VirtualFreeEx(hProc, remote, 0, MEM_RELEASE);
            CloseHandle(hProc);
        }
    }

    public sealed class DesktopClickWatcher : IDisposable
    {
        private readonly Action<int, int> _onClick;
        private Thread? _thread;
        private uint _threadId;
        private IntPtr _hook;
        private LowLevelMouseProc? _procRef;
        private volatile bool _stopping;
        private (int X, int Y)? _downPt;

        public DesktopClickWatcher(Action<int, int> onClick) => _onClick = onClick;

        public void Start()
        {
            if (_thread != null) return;
            _stopping = false;
            _thread = new Thread(Run) { IsBackground = true, Name = "dcg-click-hook" };
            _thread.Start();
        }

        public void Stop()
        {
            _stopping = true;
            if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
            _thread = null;
        }

        private void Run()
        {
            _threadId = GetCurrentThreadId();
            _procRef = HookProc;
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _procRef, IntPtr.Zero, 0);
            if (_hook == IntPtr.Zero) return;
            try
            {
                while (!_stopping && GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
            finally
            {
                if (_hook != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hook);
                    _hook = IntPtr.Zero;
                }
            }
        }

        private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            int wm = wParam.ToInt32();
            if (nCode >= 0 && (wm == WM_LBUTTONDOWN || wm == WM_LBUTTONUP))
            {
                var st = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (wm == WM_LBUTTONDOWN)
                {
                    _downPt = (st.pt.X, st.pt.Y);
                }
                else if (wm == WM_LBUTTONUP && _downPt is { } d)
                {
                    _downPt = null;
                    if (Math.Abs(st.pt.X - d.X) <= 6 && Math.Abs(st.pt.Y - d.Y) <= 6)
                    {
                        try { _onClick(st.pt.X, st.pt.Y); } catch { }
                    }
                }
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void Dispose() => Stop();
    }
}
