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
    /// The FILETIME is two 32-bit DWORDs (dwLowDateTime, dwHighDateTime).
    [StructLayout(LayoutKind.Sequential)]
    public struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetSystemTimes", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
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
        return ((ulong)fileTime.HighDateTime << 32) | fileTime.LowDateTime;
    }

    #endregion

    #region MEMORYSTATUSEX & GlobalMemoryStatusEx

    /// <summary>Windows MEMORYSTATUSEX structure (winnt.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwFlags;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    /// <summary>
    /// Queries the system memory status via <c>GlobalMemoryStatusEx</c>.
    /// The <c>dwLength</c> field is initialized before the call.
    /// Returns <c>null</c> when the API fails.
    /// </summary>
    public static MEMORYSTATUSEX? GetMemoryStatus()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
        if (!GlobalMemoryStatusEx(ref status))
        {
            return null;
        }

        return status;
    }

    #endregion

    #region DXGI / VRAM helpers

    [DllImport("dxgi.dll", EntryPoint = "CreateDXGIFactory1", SetLastError = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    /// <summary>
    /// Queries the total local dedicated VRAM usage (bytes) across DXGI adapters,
    /// using <c>IDXGIAdapter3::QueryVideoMemoryInfo</c> with
    /// <c>DXGI_MEMORY_SEGMENT_GROUP_LOCAL</c>. Returns <c>null</c> when no
    /// adapter info is available.
    /// </summary>
    public static ulong? GetLocalDedicatedVramUsedBytes()
    {
        Guid factoryIid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(ref factoryIid, out IntPtr factoryPtr) != 0)
        {
            return null;
        }

        try
        {
            var factory = Marshal.GetTypedObjectForIUnknown(factoryPtr, typeof(IDXGIFactory1)) as IDXGIFactory1;
            if (factory == null)
            {
                return null;
            }

            try
            {
                IntPtr adapterPtr;
                if (factory.EnumAdapters1(0, out adapterPtr) != 0 || adapterPtr == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    // The adapter also supports IDXGIAdapter3; get its IDXGIAdapter3 interface.
                    Guid adapter3Iid = new Guid("645967A4-1392-4310-A798-8053CE3E93FD");
                    IntPtr adapter3Ptr;
                    if (Marshal.QueryInterface(adapterPtr, adapter3Iid, out adapter3Ptr) != 0 || adapter3Ptr == IntPtr.Zero)
                    {
                        return null;
                    }

                    var adapter3 = Marshal.GetTypedObjectForIUnknown(adapter3Ptr, typeof(IDXGIAdapter3)) as IDXGIAdapter3;
                    if (adapter3 == null)
                    {
                        return null;
                    }

                    try
                    {
                        DxgiQueryVideoMemoryInfo info;
                        if (adapter3.QueryVideoMemoryInfo(0, DxgiMemorySegmentGroup.Local, out info) != 0)
                        {
                            return null;
                        }

                        return info.CurrentUsage > 0 ? info.CurrentUsage : (ulong?)null;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(adapter3);
                        Marshal.Release(adapter3Ptr);
                    }
                }
                finally
                {
                    Marshal.Release(adapterPtr);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }
        catch
        {
            // Any failure (missing DXGI, COM errors, etc.) is treated as "unavailable".
            return null;
        }
        finally
        {
            // Release the raw factory interface pointer.
            Marshal.Release(factoryPtr);
        }
    }

    #endregion

    #region PDH (Performance Counter Data Provider) interop

    // PDH status codes (from pdh.h / pdhmsg.h).
    public const int PDH_CSTATUS_VALID_DATA = 0;
    public const int PDH_CSTATUS_NEW_DATA = 1;
    public const int PDH_CSTATUS_INVALID_DATA = unchecked((int)0xC0000BBA);
    public const int PDH_MORE_DATA = unchecked((int)0x800007D2);

    // Formatting option: return counter values as doubles (PDH_FMT_DOUBLE).
    public const int PDH_FMT_DOUBLE = unchecked((int)0x00000200);

    // Counter path for the GPU Engine utilization counter (wildcard instance path).
    public const string GpuEngineUtilizationCounterPath = @"\GPU Engine(*engtype_3D)\Utilization Percentage";

    /// <summary>
    /// PDH formatted counter value layout. When the requested format is
    /// <see cref="PDH_FMT_DOUBLE"/>, the union's first 8 bytes hold the double value.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PdhFmtCounterValue
    {
        public int CStatus;
        public double Value;
    }

    /// <summary>
    /// PDH_FMT_COUNTERVALUE_ITEM layout for wildcard counters:
    /// { LPWSTR szName; PDH_FMT_COUNTERVALUE FmtValue; }.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PdhFmtCounterValueItem
    {
        public IntPtr szName;
        public PdhFmtCounterValue FmtValue;
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int PdhOpenQueryW(string? szDataSource, UIntPtr dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int PdhAddEnglishCounterW(IntPtr hQuery, string? szFullCounterPath, UIntPtr dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll", EntryPoint = "PdhCollectQueryData", SetLastError = true)]
    private static extern int PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int PdhGetFormattedCounterArrayW(IntPtr hCounter, int dwFormat, ref int lpdwBufferSize, ref int lpdwItemCount, IntPtr pItems);

    [DllImport("pdh.dll", EntryPoint = "PdhCloseQuery", SetLastError = true)]
    private static extern int PdhCloseQuery(IntPtr hQuery);

    /// <summary>
    /// Opens a PDH query and adds the GPU Engine utilization counter
    /// (<see cref="GpuEngineUtilizationCounterPath"/> with wildcard instances).
    /// Returns the query and counter handles, or null when PDH is unavailable.
    /// </summary>
    public static (IntPtr? Query, IntPtr? Counter)? OpenGpuEngineQuery()
    {
        IntPtr query;
        if (PdhOpenQueryW(null, UIntPtr.Zero, out query) != 0 || query == IntPtr.Zero)
        {
            return null;
        }

        IntPtr counter;
        if (PdhAddEnglishCounterW(query, GpuEngineUtilizationCounterPath, UIntPtr.Zero, out counter) != 0 || counter == IntPtr.Zero)
        {
            PdhCloseQuery(query);
            return null;
        }

        return (query, counter);
    }

    /// <summary>
    /// Collects the current utilization percentages for each counter instance
    /// (one value per GPU engine/adapter instance). Returns null when the
    /// collection fails.
    /// </summary>
    public static double?[]? CollectGpuEngineUtilizations(IntPtr query, IntPtr counter)
    {
        // Warm-up: the first collect can report PDH_CSTATUS_INVALID_DATA.
        // Retry until a valid data collection so the first poll is not
        // discarded; bounded to avoid spinning on a broken query.
        int collectStatus = PDH_CSTATUS_INVALID_DATA;
        int attempts = 0;
        while (collectStatus != PDH_CSTATUS_VALID_DATA && collectStatus != PDH_CSTATUS_NEW_DATA && attempts < 10)
        {
            collectStatus = PdhCollectQueryData(query);
            attempts++;
        }

        if (collectStatus != PDH_CSTATUS_VALID_DATA && collectStatus != PDH_CSTATUS_NEW_DATA)
        {
            return null;
        }

        return CollectCounterValues(counter);
    }

    /// <summary>
    /// Reads the formatted counter array (requested as doubles) into one
    /// utilization percentage per instance. Returns null on failure.
    /// </summary>
    private static double?[]? CollectCounterValues(IntPtr hCounter)
    {
        int bufferSize = 0;
        int itemCount = 0;
        int status = PdhGetFormattedCounterArrayW(hCounter, PDH_FMT_DOUBLE, ref bufferSize, ref itemCount, IntPtr.Zero);
        if (status == PDH_MORE_DATA)
        {
            // First call: retrieve the required buffer size and item count.
            if (itemCount <= 0 || bufferSize <= 0)
            {
                return null;
            }

            IntPtr pItems = IntPtr.Zero;
            try
            {
                // PdhGetFormattedCounterArrayW writes the instance name
                // strings after the item array, inside bufferSize bytes,
                // so the buffer must be at least bufferSize bytes.
                pItems = Marshal.AllocHGlobal(bufferSize);
                status = PdhGetFormattedCounterArrayW(hCounter, PDH_FMT_DOUBLE, ref bufferSize, ref itemCount, pItems);
                if (status != PDH_CSTATUS_VALID_DATA && status != PDH_CSTATUS_NEW_DATA)
                {
                    return null;
                }

                var values = new List<double?>();
                for (int i = 0; i < itemCount; i++)
                {
                    var item = Marshal.PtrToStructure<PdhFmtCounterValueItem>(IntPtr.Add(pItems, i * Marshal.SizeOf<PdhFmtCounterValueItem>()));
                    // Accept both valid and new data items; invalid items yield null.
                    values.Add(item.FmtValue.CStatus == PDH_CSTATUS_VALID_DATA || item.FmtValue.CStatus == PDH_CSTATUS_NEW_DATA ? item.FmtValue.Value : null);
                }

                return values.ToArray();
            }
            finally
            {
                if (pItems != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(pItems);
                }
            }
        }

        if (status != PDH_CSTATUS_VALID_DATA && status != PDH_CSTATUS_NEW_DATA)
        {
            return null;
        }

        // Buffer already sufficient: no items to read.
        return Array.Empty<double?>();
    }

    /// <summary>
    /// Closes the PDH query handle. The query's counter handles are owned by
    /// the query and are released with it.
    /// </summary>
    public static void CloseGpuEngineQuery(IntPtr query)
    {
        if (query != IntPtr.Zero)
        {
            PdhCloseQuery(query);
        }
    }

    #endregion
}

// ===================== DXGI / VRAM interop declarations =====================

/// <summary>DXGI_QUERY_VIDEO_MEMORY_INFO (dxgi1_4.idl).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DxgiQueryVideoMemoryInfo
{
    public ulong Budget;
    public ulong CurrentUsage;
    public ulong AvailableForReservation;
    public ulong CurrentReservation;
}

/// <summary>DXGI_MEMORY_SEGMENT_GROUP (dxgi1_4.idl).</summary>
public enum DxgiMemorySegmentGroup
{
    Local = 0,
    NonLocal = 1
}

// Flat [ComImport] interfaces (no C# inheritance between them).
// C# interface inheritance does not inherit base vtable slots in .NET COM
// interop: each interface below redeclares every base slot in exact vtable
// order (dxgi.idl / dxgi1_4.idl). The IUnknown slots (0-2) are implicit:
// for a flat InterfaceIsIUnknown interface the CLR maps the i-th declared
// method to vtable slot (i + 3).

[ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDXGIFactory1
{
    // IDXGIFactory base / IDXGIObject slots (vtable 3-6).
    [PreserveSig] int SetPrivateData(ref Guid Name, uint DataSize, IntPtr pData);
    [PreserveSig] int SetPrivateDataInterface(ref Guid Name, IntPtr pUnknown);
    [PreserveSig] int GetPrivateData(ref Guid Name, out uint pDataSize, out IntPtr pData);
    [PreserveSig] int GetParent(ref Guid riid, out IntPtr ppParent);
    // IDXGIFactory slots (vtable 7-11).
    [PreserveSig] int EnumAdapters(uint Adapter, out IntPtr ppAdapter);
    [PreserveSig] int MakeWindowAssociation(nint hwnd, uint Flags);
    [PreserveSig] int GetWindowAssociation(out nint pWindowHandle);
    [PreserveSig] int CreateSwapChain(nint pDevice, IntPtr pDesc, out IntPtr ppSwapChain);
    [PreserveSig] int CreateSoftwareAdapter(nint hModule, out IntPtr ppAdapter);
    // IDXGIFactory1 slots (vtable 12-13).
    [PreserveSig] int EnumAdapters1(uint Adapter, out IntPtr ppAdapter);
    bool IsCurrent();
}

[ComImport, Guid("645967A4-1392-4310-A798-8053CE3E93FD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDXGIAdapter3
{
    // IDXGIFactory base / IDXGIObject slots (vtable 3-6).
    [PreserveSig] int SetPrivateData(ref Guid Name, uint DataSize, IntPtr pData);
    [PreserveSig] int SetPrivateDataInterface(ref Guid Name, IntPtr pUnknown);
    [PreserveSig] int GetPrivateData(ref Guid Name, out uint pDataSize, out IntPtr pData);
    [PreserveSig] int GetParent(ref Guid riid, out IntPtr ppParent);
    // IDXGIAdapter slots (vtable 7-9).
    [PreserveSig] int EnumOutputs(uint Output, out IntPtr ppOutput);
    [PreserveSig] int GetDesc(out IntPtr pDesc);
    [PreserveSig] int CheckInterfaceSupport(ref Guid InterfaceName, out IntPtr pUMDVersion);
    // IDXGIAdapter1 / IDXGIAdapter2 slots (vtable 10-11).
    [PreserveSig] int GetDesc1(out IntPtr pDesc);
    [PreserveSig] int GetDesc2(out IntPtr pDesc);
    // IDXGIAdapter3 slots (vtable 12-17).
    [PreserveSig] int RegisterHardwareContentProtectionTeardownStatusEvent(nint hEvent, out uint dwCookie);
    void UnregisterHardwareContentProtectionTeardownStatus(uint dwCookie);
    [PreserveSig] int QueryVideoMemoryInfo(uint NodeIndex, DxgiMemorySegmentGroup MemorySegmentGroup, out DxgiQueryVideoMemoryInfo pVideoMemoryInfo);
    [PreserveSig] int SetVideoMemoryReservation(uint NodeIndex, DxgiMemorySegmentGroup MemorySegmentGroup, ulong Reservation);
    [PreserveSig] int RegisterVideoMemoryBudgetChangeNotificationEvent(nint hEvent, out uint dwCookie);
    void UnregisterVideoMemoryBudgetChangeNotification(uint dwCookie);
}

// ===================== NVML (NVIDIA) interop declarations =====================

/// <summary>
/// NVML entry point stubs (Cdecl). Used by NvmlGpuTemperatureBackend after the
/// library was probed via NativeLibrary.TryLoad.
/// </summary>
internal static class NvmlStubs
{
    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int NvmlInit_v2();

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int NvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int NvmlDeviceGetTemperature(IntPtr device, int sensorType, out uint temp);

    [DllImport("nvml.dll", EntryPoint = "nvmlShutdown", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int NvmlShutdown();
}
