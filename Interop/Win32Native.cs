namespace Kestrel.Interop;

using System.Runtime.InteropServices;

/// <summary>
/// Encapsulates P/Invoke signatures for Windows API interop.
/// Includes window styles, hotkey registration, process enumeration, and DirectX graphics interfaces.
/// </summary>
public static class Win32Native
{
    #region Window Styles & Extended Styles

    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_TOPMOST = 0x00000008;

    public const int GWL_EXSTYLE = -20;

    #endregion

    #region GetWindowLong/SetWindowLong

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    public static nint GetWindowLong(nint hWnd, int nIndex)
    {
        return Environment.Is64BitProcess ? GetWindowLongPtr(hWnd, nIndex) : new nint(GetWindowLongPtr(hWnd, nIndex));
    }

    public static void SetWindowLong(nint hWnd, int nIndex, nint dwNewLong)
    {
        if (Environment.Is64BitProcess)
        {
            SetWindowLongPtr(hWnd, nIndex, dwNewLong);
        }
        else
        {
            SetWindowLongPtr(hWnd, nIndex, new nint(dwNewLong));
        }
    }

    #endregion

    #region GetForegroundWindow & Process Info

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowThreadProcessId(nint hWnd, out int lpdwProcessId);

    #endregion

    #region Hotkey Registration

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(nint hWnd, int id);

    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_WIN = 0x0008;

    #endregion

    #region Window Visibility & Focus

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    public const int SWP_NOSIZE = 0x0001;
    public const int SWP_NOMOVE = 0x0002;
    public const int SWP_NOACTIVATE = 0x0010;
    public const int SWP_FRAMECHANGED = 0x0020;

    public const int SW_SHOW = 5;
    public const int SW_HIDE = 0;

    #endregion

    #region GetDesktopWindow & GetShellWindow

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetDesktopWindow();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetShellWindow();

    #endregion

    #region GetWindowRect

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(nint hWnd, out Rect lpRect);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    #endregion

    #region Monitor Information

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(nint hdc, nint lprcClip, MonitorEnumProc lpfnEnum, nint dwData);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(nint hMonitor, ref MonitorInfoEx lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool MonitorFromWindow(nint hwnd, uint dwFlags, out Rect lprcMonitor);

    public delegate bool MonitorEnumProc(nint hMonitor, nint hdcMonitor, ref Rect lprcMonitor, nint dwData);

    public const uint MONITOR_DEFAULTTOPRIMARY = 0x00000001;
    public const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfoEx
    {
        public uint cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    #endregion

    #region DPI Scaling

    [DllImport("user32.dll")]
    public static extern nint GetDpiForWindow(nint hWnd);

    [DllImport("user32.dll")]
    public static extern int GetDpiForSystem();

    #endregion

    #region EnumChildWindows & GetClassName

    /// <summary>Callback signature for EnumChildWindows.</summary>
    public delegate bool EnumChildWindowProc(nint hWnd, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool EnumChildWindows(nint hWnd, EnumChildWindowProc lpfnEnum, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetClassName(nint hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    /// <summary>Enumerates the child window handles of the given window.</summary>
    public static List<nint> EnumChildWindowHandles(nint hWnd)
    {
        var handles = new List<nint>();
        EnumChildWindows(hWnd, (nint childHwnd, nint lParam) =>
        {
            handles.Add(childHwnd);
            return true;
        }, IntPtr.Zero);
        return handles;
    }

    /// <summary>Get the class name of a window, or an empty string when unavailable.</summary>
    public static string GetClassNameSafe(nint hWnd)
    {
        var className = new System.Text.StringBuilder(256);
        if (GetClassName(hWnd, className, className.Capacity) > 0)
        {
            return className.ToString();
        }

        return string.Empty;
    }

    #endregion

    #region High-Resolution Performance Counter

    [DllImport("kernel32.dll")]
    private static extern bool QueryPerformanceCounter(out long lpPerformanceCount);

    /// <summary>
    /// Read the raw hardware QPC counter. On Windows this is the same clock underlying
    /// Stopwatch.GetTimestamp() and ETW event timestamps (TimeStampQPC).
    /// </summary>
    public static long GetQpcCounter()
    {
        QueryPerformanceCounter(out long qpc);
        return qpc;
    }

    #endregion

    #region System Times

    /// <summary>Windows FILETIME structure; 100 ns units since 1601.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FileTime
    {
        public ulong LowDateTime;
        public ulong HighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimesNative(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    /// <summary>
    /// Reads system-wide CPU times via GetSystemTimes. The returned values are
    /// 100 ns ticks since 1601. Note: kernelTime includes idleTime.
    /// </summary>
    public static (ulong Idle, ulong Kernel, ulong User) GetSystemTimes()
    {
        if (!GetSystemTimesNative(out FileTime idle, out FileTime kernel, out FileTime user))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        return (ToTicks(idle), ToTicks(kernel), ToTicks(user));
    }

    /// <summary>Converts a FILETIME to a ulong of 100 ns ticks since 1601.</summary>
    private static ulong ToTicks(FileTime fileTime)
    {
        return (ulong)(fileTime.HighDateTime << 32 | fileTime.LowDateTime);
    }

    #endregion
}
