using System;
using System.Runtime.InteropServices;

// Never load a Windows DLL from the folder the exe was downloaded to
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Untweak.SystemCheck
{
    internal static class NativeMethods
    {
        public const uint SPI_GETMOUSE = 0x0003;
        public const uint SPI_SETMOUSE = 0x0004;
        public const uint SPI_GETFILTERKEYS = 0x0032;
        public const uint SPI_SETFILTERKEYS = 0x0033;
        public const uint SPI_GETTOGGLEKEYS = 0x0034;
        public const uint SPI_SETTOGGLEKEYS = 0x0035;
        public const uint SPI_GETSTICKYKEYS = 0x003A;
        public const uint SPI_SETSTICKYKEYS = 0x003B;
        public const uint SPI_GETMOUSESPEED = 0x0070;
        public const uint SPI_SETMOUSESPEED = 0x0071;
        public const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
        public const uint SPI_SETCLIENTAREAANIMATION = 0x1043;
        public const uint SPIF_UPDATEINIFILE = 0x01;
        public const uint SPIF_SENDCHANGE = 0x02;

        public const int SW_RESTORE = 9;
        public const int WM_HOTKEY = 0x0312;
        public const uint WM_SETTINGCHANGE = 0x001A;
        public const uint SMTO_ABORTIFHUNG = 0x0002;
        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
        public const uint ACCESS_SCHEME = 16;
        public const uint ERROR_NO_MORE_ITEMS = 259;
        public const uint VK_F11 = 0x7A;
        public const uint MOD_NOREPEAT = 0x4000;

        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWCP_ROUND = 2;

        public const uint DISPLAY_DEVICE_ACTIVE = 0x00000001;

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr childAfter, string className, string? windowName);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DISPLAY_DEVICEW
        {
            public uint cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

        public const uint DISPLAY_DEVICE_PRIMARY_DEVICE = 4;
        public const uint QDC_ONLY_ACTIVE_PATHS = 2;

        // Only the two endpoints are needed. Keep the native stride for arrays of paths and modes.
        [StructLayout(LayoutKind.Explicit, Size = 72)]
        internal struct DisplayPath
        {
            [FieldOffset(0)] public long SourceAdapter;
            [FieldOffset(8)] public uint SourceId;
            [FieldOffset(20)] public long TargetAdapter;
            [FieldOffset(28)] public uint TargetId;
        }

        [StructLayout(LayoutKind.Sequential, Size = 64)]
        internal struct DisplayMode { }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        internal struct DeviceHeader
        {
            public uint Type, Size;
            public long Adapter;
            public uint Id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        internal struct SourceName
        {
            public DeviceHeader Header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        internal struct TargetName
        {
            public DeviceHeader Header;
            public uint Flags, OutputTechnology;
            public ushort Manufacturer, Product;
            public uint Connector;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
        }

        [DllImport("user32.dll")]
        internal static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);

        [DllImport("user32.dll")]
        internal static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DisplayPath[] paths,
            ref uint modeCount, [Out] DisplayMode[] modes, IntPtr topology);

        [DllImport("user32.dll")]
        internal static extern int DisplayConfigGetDeviceInfo(ref SourceName source);

        [DllImport("user32.dll")]
        internal static extern int DisplayConfigGetDeviceInfo(ref TargetName target);

        // Same bits for Sticky, Filter and Toggle Keys (SKF_*, FKF_*, TKF_*)
        public const uint ACCESSKEYS_ON = 0x00000001;
        public const uint ACCESSKEYS_HOTKEYACTIVE = 0x00000004;
        public const uint ACCESSKEYS_CONFIRMHOTKEY = 0x00000008;

        public const int ENUM_CURRENT_SETTINGS = -1;

        public const uint ALLOC_LOG_CONF = 0x00000002;
        public const uint ResType_MemLarge = 0x00000007;

        public const uint BEGIN_SYSTEM_CHANGE = 100;
        public const uint END_SYSTEM_CHANGE = 101;
        public const uint MODIFY_SETTINGS = 12;

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODEW
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PERFORMANCE_INFORMATION
        {
            public uint cb;
            public UIntPtr CommitTotal;
            public UIntPtr CommitLimit;
            public UIntPtr CommitPeak;
            public UIntPtr PhysicalTotal;
            public UIntPtr PhysicalAvailable;
            public UIntPtr SystemCache;
            public UIntPtr KernelTotal;
            public UIntPtr KernelPaged;
            public UIntPtr KernelNonpaged;
            public UIntPtr PageSize;
            public uint HandleCount;
            public uint ProcessCount;
            public uint ThreadCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEM_LARGE_DES
        {
            public uint MLD_Count;
            public uint MLD_Type;
            public ulong MLD_Alloc_Base;
            public ulong MLD_Alloc_End;
            public uint MLD_Flags;
            public uint MLD_Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        public struct RESTOREPOINTINFOW
        {
            public uint dwEventType;
            public uint dwRestorePtType;
            public long llSequenceNumber;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szDescription;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct STATEMGRSTATUS
        {
            public uint nStatus;
            public long llSequenceNumber;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hFile, uint dwFlags);

        public static IntPtr LoadLibrary(string fileName) => LoadLibraryEx(fileName, IntPtr.Zero, 0x800); // LOAD_LIBRARY_SEARCH_SYSTEM32

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, [In, Out, MarshalAs(UnmanagedType.LPArray, SizeConst = 3)] int[] pvParam, uint fWinIni);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, [In, Out] uint[] pvParam, uint fWinIni);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out int pvParam, uint fWinIni);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

        internal const uint MONITOR_DEFAULTTONEAREST = 2;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct MONITORINFOEX
        {
            public int Size;
            public int Left, Top, Right, Bottom;
            public int WorkLeft, WorkTop, WorkRight, WorkBottom;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string Device;
        }

        internal static (int? Width, int? Height, int? Hz) WindowDisplay(IntPtr window)
        {
            static DEVMODEW? Current(string? device)
            {
                var mode = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
                return EnumDisplaySettingsExW(device, -1, ref mode, 0) &&
                    mode.dmPelsWidth > 0 && mode.dmPelsHeight > 0 && mode.dmDisplayFrequency > 0 ? mode : null;
            }

            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() };
            var monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
            var mode = monitor != IntPtr.Zero && GetMonitorInfoW(monitor, ref info) ? Current(info.Device) : null;
            mode ??= Current(null); // Primary display
            return ((int?)mode?.dmPelsWidth, (int?)mode?.dmPelsHeight, (int?)mode?.dmDisplayFrequency);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplaySettingsExW(string? lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode, uint dwFlags);

        [DllImport("psapi.dll", SetLastError = true)]
        public static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, uint cb);

        [DllImport("powrprof.dll", SetLastError = true)]
        public static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

        [DllImport("powrprof.dll", SetLastError = true)]
        public static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

        [DllImport("powrprof.dll", EntryPoint = "PowerGetEffectiveOverlayScheme")]
        public static extern uint PowerGetEffectiveOverlayScheme(out Guid effectiveOverlayGuid);

        [DllImport("powrprof.dll", EntryPoint = "PowerSetActiveOverlayScheme")]
        public static extern uint PowerSetActiveOverlayScheme(ref Guid overlaySchemeGuid);

        [DllImport("powrprof.dll")] // Windows 11
        public static extern uint PowerSetUserConfiguredACPowerMode(ref Guid powerModeGuid);

        [DllImport("powrprof.dll")] // Windows 11
        public static extern uint PowerSetUserConfiguredDCPowerMode(ref Guid powerModeGuid);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        [DllImport("powrprof.dll")]
        public static extern uint PowerEnumerate(IntPtr rootPowerKey, IntPtr schemeGuid, IntPtr subGroupOfPowerSettingsGuid, uint accessFlags, uint index, [Out] byte[]? buffer, ref uint bufferSize);

        [DllImport("powrprof.dll", CharSet = CharSet.Unicode)]
        public static extern uint PowerReadFriendlyName(
            IntPtr rootPowerKey,
            ref Guid schemeGuid,
            IntPtr subGroupOfPowerSettingsGuid,
            IntPtr powerSettingGuid,
            [Out] byte[]? buffer,
            ref uint bufferSize);

        [DllImport("kernel32.dll")]
        public static extern IntPtr LocalFree(IntPtr hMem);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern uint CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        public static extern uint CM_Get_First_Log_Conf(out IntPtr plcLogConf, uint dnDevInst, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        public static extern uint CM_Free_Log_Conf_Handle(IntPtr lcLogConf);

        [DllImport("cfgmgr32.dll")]
        public static extern uint CM_Get_Next_Res_Des(out IntPtr prdResDes, IntPtr rdResDes, uint forResource, out uint pResourceId, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        public static extern uint CM_Free_Res_Des_Handle(IntPtr rdResDes);

        [DllImport("cfgmgr32.dll")]
        public static extern uint CM_Get_Res_Des_Data_Size(out uint pulSize, IntPtr rdResDes, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        public static extern uint CM_Get_Res_Des_Data(IntPtr rdResDes, [Out] byte[] buffer, uint bufferLen, uint ulFlags);

        [DllImport("srclient.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SRSetRestorePointW(ref RESTOREPOINTINFOW pRestorePtSpec, out STATEMGRSTATUS pSMgrStatus);
    }
}
