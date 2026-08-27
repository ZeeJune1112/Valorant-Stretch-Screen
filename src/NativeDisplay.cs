using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;

namespace ValorantStretch
{
    internal sealed class DisplayMode
    {
        internal int Width;
        internal int Height;
        internal int BitsPerPixel;
        internal int Frequency;

        public override string ToString()
        {
            return string.Format("{0}×{1} @ {2} Hz", Width, Height, Frequency);
        }
    }

    internal static class HardwareInfo
    {
        internal static string GetNvidiaGpuName()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                {
                    foreach (ManagementObject item in searcher.Get())
                    {
                        string name = Convert.ToString(item["Name"]);
                        if (name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) return name;
                    }
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        internal static string GetOperatingSystemSummary()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Caption, Version FROM Win32_OperatingSystem"))
                {
                    foreach (ManagementObject item in searcher.Get())
                    {
                        string caption = Convert.ToString(item["Caption"]);
                        string version = Convert.ToString(item["Version"]);
                        caption = caption.Replace("Microsoft ", string.Empty).Trim();
                        return string.IsNullOrEmpty(version) ? caption : caption + "\r\n" + version;
                    }
                }
            }
            catch
            {
            }
            return Environment.OSVersion.VersionString;
        }

        internal static string GetProcessorSummary()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
                {
                    foreach (ManagementObject item in searcher.Get())
                    {
                        string name = Convert.ToString(item["Name"])
                            .Replace("(R)", string.Empty)
                            .Replace("(TM)", string.Empty)
                            .Replace("  ", " ")
                            .Trim();
                        string cores = Convert.ToString(item["NumberOfCores"]);
                        string threads = Convert.ToString(item["NumberOfLogicalProcessors"]);
                        return name + "\r\n" + cores + " Cores / " + threads + " Threads";
                    }
                }
            }
            catch
            {
            }
            return "未检测到";
        }

        internal static string GetMemorySummary()
        {
            try
            {
                ulong bytes = 0;
                uint speed = 0;
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT Capacity, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory"))
                {
                    foreach (ManagementObject item in searcher.Get())
                    {
                        object capacityValue = item["Capacity"];
                        if (capacityValue != null) bytes += Convert.ToUInt64(capacityValue);
                        object speedValue = item["ConfiguredClockSpeed"] ?? item["Speed"];
                        if (speed == 0 && speedValue != null) speed = Convert.ToUInt32(speedValue);
                    }
                }
                if (bytes > 0)
                {
                    double gigabytes = bytes / 1073741824D;
                    return Math.Round(gigabytes) + " GB" + (speed > 0 ? "\r\n" + speed + " MHz" : string.Empty);
                }
            }
            catch
            {
            }
            return "未检测到";
        }

        internal static string GetNvidiaDriverVersion()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT Name, DriverVersion FROM Win32_VideoController"))
                {
                    foreach (ManagementObject item in searcher.Get())
                    {
                        string name = Convert.ToString(item["Name"]);
                        if (name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string driver = Convert.ToString(item["DriverVersion"]);
                        return string.IsNullOrEmpty(driver) ? "NVIDIA / 未知" : "NVIDIA\r\n" + driver;
                    }
                }
            }
            catch
            {
            }
            return "未检测到";
        }
    }

    internal static class DisplayApi
    {
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int DISP_CHANGE_SUCCESSFUL = 0;
        private const int CDS_TEST = 0x00000002;
        private const int CDS_FULLSCREEN = 0x00000004;
        private const int DM_BITSPERPEL = 0x00040000;
        private const int DM_PELSWIDTH = 0x00080000;
        private const int DM_PELSHEIGHT = 0x00100000;
        private const int DM_DISPLAYFREQUENCY = 0x00400000;
        private const int DM_DISPLAYFIXEDOUTPUT = 0x20000000;
        private const int DMDFO_DEFAULT = 0;
        private const int DMDFO_STRETCH = 1;
        private const int DMDFO_CENTER = 2;
        private const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001;
        private const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004;
        private const uint EDD_GET_DEVICE_INTERFACE_NAME = 0x00000001;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string deviceName, ref DEVMODE devMode, IntPtr hwnd, int flags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
        private static extern int ChangeDisplaySettingsExNull(string deviceName, IntPtr devMode, IntPtr hwnd, int flags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string lpDevice, uint deviceIndex, ref DISPLAY_DEVICE displayDevice, uint flags);

        internal static string GetPrimaryDeviceName()
        {
            uint index = 0;
            while (true)
            {
                DISPLAY_DEVICE device = NewDisplayDevice();
                if (!EnumDisplayDevices(null, index, ref device, 0)) break;
                bool attached = (device.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0;
                bool primary = (device.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;
                if (attached && primary) return device.DeviceName;
                index++;
            }
            throw new InvalidOperationException("无法找到 Windows 主显示设备。");
        }

        internal static string GetPrimaryDeviceDescription()
        {
            uint index = 0;
            while (true)
            {
                DISPLAY_DEVICE device = NewDisplayDevice();
                if (!EnumDisplayDevices(null, index, ref device, 0)) break;
                bool attached = (device.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0;
                bool primary = (device.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;
                if (attached && primary) return device.DeviceString;
                index++;
            }
            return "未知显示设备";
        }

        internal static bool TryGetPrimaryMonitorInterface(out string interfacePath, out string monitorName, out string message)
        {
            interfacePath = string.Empty;
            monitorName = string.Empty;
            string primaryDevice;
            try
            {
                primaryDevice = GetPrimaryDeviceName();
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return false;
            }

            List<DISPLAY_DEVICE> activeMonitors = new List<DISPLAY_DEVICE>();
            for (uint index = 0; ; index++)
            {
                DISPLAY_DEVICE monitor = NewDisplayDevice();
                if (!EnumDisplayDevices(primaryDevice, index, ref monitor, EDD_GET_DEVICE_INTERFACE_NAME)) break;
                bool active = (monitor.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0;
                if (active && !string.IsNullOrEmpty(monitor.DeviceID)) activeMonitors.Add(monitor);
            }

            if (activeMonitors.Count != 1)
            {
                message = activeMonitors.Count == 0
                    ? "当前主显示源没有公开活动监视器接口。"
                    : "当前主显示源关联了 " + activeMonitors.Count + " 个活动监视器，无法安全确定唯一目标。";
                return false;
            }

            interfacePath = activeMonitors[0].DeviceID;
            monitorName = activeMonitors[0].DeviceString;
            message = "成功";
            return true;
        }

        internal static bool IsNvidiaDisplayAdapter(string description)
        {
            return !string.IsNullOrEmpty(description) &&
                   description.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool IsVirtualDisplayAdapter(string description)
        {
            if (string.IsNullOrEmpty(description)) return false;
            string[] markers =
            {
                "GameViewer",
                "Virtual Display",
                "Remote Display",
                "RDP",
                "Indirect Display",
                "Parsec",
                "Mirage Driver"
            };
            for (int i = 0; i < markers.Length; i++)
            {
                if (description.IndexOf(markers[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        internal static DisplayMode GetCurrentMode(string deviceName)
        {
            DEVMODE mode = NewDevMode();
            if (!EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref mode))
                throw new InvalidOperationException("读取当前分辨率失败。");
            return FromNative(mode);
        }

        internal static List<DisplayMode> GetSupportedModes(string deviceName)
        {
            List<DisplayMode> modes = new List<DisplayMode>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; ; index++)
            {
                DEVMODE native = NewDevMode();
                if (!EnumDisplaySettings(deviceName, index, ref native)) break;
                if (native.dmBitsPerPel < 32) continue;
                DisplayMode mode = FromNative(native);
                string key = mode.Width + "x" + mode.Height + "@" + mode.Frequency;
                if (seen.Add(key)) modes.Add(mode);
            }
            return modes;
        }

        internal static bool TryResolveMode(List<DisplayMode> modes, int width, int height, int preferredFrequency, out DisplayMode resolved)
        {
            resolved = null;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < modes.Count; i++)
            {
                DisplayMode candidate = modes[i];
                if (candidate.Width != width || candidate.Height != height) continue;
                int distance = Math.Abs(candidate.Frequency - preferredFrequency);
                if (resolved == null || distance < bestDistance || (distance == bestDistance && candidate.Frequency > resolved.Frequency))
                {
                    resolved = candidate;
                    bestDistance = distance;
                }
            }
            return resolved != null;
        }

        internal static bool TestMode(string deviceName, DisplayMode mode, out string message)
        {
            DEVMODE native = ToNative(mode, false);
            int result = ChangeDisplaySettingsEx(deviceName, ref native, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
            message = ExplainResult(result);
            return result == DISP_CHANGE_SUCCESSFUL;
        }

        internal static bool TestStretchedMode(string deviceName, DisplayMode mode, out string message)
        {
            DEVMODE native = ToNative(mode, true);
            int result = ChangeDisplaySettingsEx(deviceName, ref native, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
            message = ExplainResult(result);
            return result == DISP_CHANGE_SUCCESSFUL;
        }

        internal static bool ApplyTemporaryMode(string deviceName, DisplayMode mode, out string message)
        {
            DEVMODE native = ToNative(mode, false);
            int result = ChangeDisplaySettingsEx(deviceName, ref native, IntPtr.Zero, CDS_FULLSCREEN, IntPtr.Zero);
            message = ExplainResult(result);
            return result == DISP_CHANGE_SUCCESSFUL;
        }

        internal static bool ApplyTemporaryStretchedMode(string deviceName, DisplayMode mode, out string message)
        {
            DEVMODE native = ToNative(mode, true);
            int result = ChangeDisplaySettingsEx(deviceName, ref native, IntPtr.Zero, CDS_FULLSCREEN, IntPtr.Zero);
            message = ExplainResult(result);
            return result == DISP_CHANGE_SUCCESSFUL;
        }

        internal static bool TryGetCurrentFixedOutput(string deviceName, out int fixedOutput, out string message)
        {
            fixedOutput = DMDFO_DEFAULT;
            DEVMODE mode = NewDevMode();
            if (!EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref mode))
            {
                message = "读取驱动固定输出模式失败";
                return false;
            }

            fixedOutput = mode.dmDisplayFixedOutput;
            bool reported = (mode.dmFields & DM_DISPLAYFIXEDOUTPUT) != 0;
            string value;
            switch (fixedOutput)
            {
                case DMDFO_STRETCH: value = "拉伸"; break;
                case DMDFO_CENTER: value = "居中"; break;
                default: value = "驱动默认"; break;
            }
            message = reported ? value : value + "（驱动未公开确认字段）";
            return reported;
        }

        internal static bool WaitForMode(string deviceName, DisplayMode expected, int timeoutMilliseconds, int stableMilliseconds, out string message)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            DateTime stableSince = DateTime.MinValue;
            DisplayMode last = null;
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    last = GetCurrentMode(deviceName);
                    bool matches = last.Width == expected.Width &&
                                   last.Height == expected.Height &&
                                   (expected.Frequency <= 0 || last.Frequency == expected.Frequency);
                    if (matches)
                    {
                        if (stableSince == DateTime.MinValue) stableSince = DateTime.UtcNow;
                        if ((DateTime.UtcNow - stableSince).TotalMilliseconds >= stableMilliseconds)
                        {
                            message = "已稳定在 " + last + "。";
                            return true;
                        }
                    }
                    else
                    {
                        stableSince = DateTime.MinValue;
                    }
                }
                catch
                {
                    stableSince = DateTime.MinValue;
                }
                System.Threading.Thread.Sleep(150);
            }

            message = last == null
                ? "超时且无法读取当前显示模式"
                : "超时；当前仍为 " + last;
            return false;
        }

        internal static bool RestoreDefault(string deviceName, out string message)
        {
            int result = ChangeDisplaySettingsExNull(deviceName, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            message = ExplainResult(result);
            return result == DISP_CHANGE_SUCCESSFUL;
        }

        private static DEVMODE ToNative(DisplayMode mode, bool forceStretch)
        {
            DEVMODE native = NewDevMode();
            native.dmPelsWidth = mode.Width;
            native.dmPelsHeight = mode.Height;
            native.dmBitsPerPel = mode.BitsPerPixel <= 0 ? 32 : mode.BitsPerPixel;
            native.dmDisplayFrequency = mode.Frequency;
            native.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL | DM_DISPLAYFREQUENCY;
            if (forceStretch)
            {
                native.dmDisplayFixedOutput = DMDFO_STRETCH;
                native.dmFields |= DM_DISPLAYFIXEDOUTPUT;
            }
            return native;
        }

        private static DisplayMode FromNative(DEVMODE native)
        {
            DisplayMode mode = new DisplayMode();
            mode.Width = native.dmPelsWidth;
            mode.Height = native.dmPelsHeight;
            mode.BitsPerPixel = native.dmBitsPerPel;
            mode.Frequency = native.dmDisplayFrequency;
            return mode;
        }

        private static DEVMODE NewDevMode()
        {
            DEVMODE mode = new DEVMODE();
            mode.dmDeviceName = new string('\0', 32);
            mode.dmFormName = new string('\0', 32);
            mode.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            return mode;
        }

        private static DISPLAY_DEVICE NewDisplayDevice()
        {
            DISPLAY_DEVICE device = new DISPLAY_DEVICE();
            device.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            return device;
        }

        private static string ExplainResult(int result)
        {
            switch (result)
            {
                case 0: return "成功";
                case 1: return "需要重新启动电脑";
                case -1: return "显卡驱动拒绝了该模式";
                case -2: return "当前模式不受支持";
                case -3: return "写入显示设置失败";
                case -4: return "无效的显示参数";
                case -5: return "双显示模式失败";
                case -6: return "参数无效";
                default: return "Windows 返回错误代码 " + result;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }
    }

    internal static class DisplayConfigApi
    {
        private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        private const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x00000020;
        private const uint SDC_VALIDATE = 0x00000040;
        private const uint SDC_APPLY = 0x00000080;
        private const uint SDC_ALLOW_CHANGES = 0x00000400;
        private const uint DISPLAYCONFIG_PATH_ACTIVE = 0x00000001;
        private const uint DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE = 1;
        private const uint DISPLAYCONFIG_PATH_MODE_IDX_INVALID = 0xFFFFFFFF;

        internal const int ScalingIdentity = 1;
        internal const int ScalingCentered = 2;
        internal const int ScalingStretched = 3;
        internal const int ScalingAspectRatio = 4;
        internal const int ScalingPreferred = 128;

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathInfoArray, ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int SetDisplayConfig(uint numPathArrayElements, [In] DISPLAYCONFIG_PATH_INFO[] pathArray, uint numModeInfoArrayElements, [In] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, uint flags);

        internal static bool TryGetPrimaryScaling(out int scaling, out string message)
        {
            DISPLAYCONFIG_PATH_INFO[] paths;
            DISPLAYCONFIG_MODE_INFO[] modes;
            uint pathCount;
            uint modeCount;
            if (!TryQuery(out paths, out modes, out pathCount, out modeCount, out message))
            {
                scaling = ScalingPreferred;
                return false;
            }

            int pathIndex = FindPrimaryPath(paths, modes, pathCount, modeCount);
            if (pathIndex < 0)
            {
                scaling = ScalingPreferred;
                message = "未找到主显示路径";
                return false;
            }

            scaling = (int)paths[pathIndex].targetInfo.scaling;
            message = "成功";
            return true;
        }

        internal static bool TrySetPrimaryScaling(int scaling, out string message)
        {
            DISPLAYCONFIG_PATH_INFO[] paths;
            DISPLAYCONFIG_MODE_INFO[] modes;
            uint pathCount;
            uint modeCount;
            if (!TryQuery(out paths, out modes, out pathCount, out modeCount, out message)) return false;

            int pathIndex = FindPrimaryPath(paths, modes, pathCount, modeCount);
            if (pathIndex < 0)
            {
                message = "未找到主显示路径";
                return false;
            }

            paths[pathIndex].targetInfo.scaling = (uint)scaling;
            uint validationFlags = SDC_VALIDATE | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES;
            int result = SetDisplayConfig(pathCount, paths, modeCount, modes, validationFlags);
            if (result != 0)
            {
                message = "缩放模式验证失败，Windows 错误 " + result;
                return false;
            }

            uint applyFlags = SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES;
            result = SetDisplayConfig(pathCount, paths, modeCount, modes, applyFlags);
            message = result == 0 ? "成功" : "设置缩放失败，Windows 错误 " + result;
            return result == 0;
        }

        private static bool TryQuery(out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes, out uint pathCount, out uint modeCount, out string message)
        {
            paths = null;
            modes = null;
            int result = GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
            if (result != 0)
            {
                message = "读取显示配置容量失败，Windows 错误 " + result;
                return false;
            }

            paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            result = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (result != 0)
            {
                message = "读取显示配置失败，Windows 错误 " + result;
                return false;
            }
            message = "成功";
            return true;
        }

        private static int FindPrimaryPath(DISPLAYCONFIG_PATH_INFO[] paths, DISPLAYCONFIG_MODE_INFO[] modes, uint pathCount, uint modeCount)
        {
            for (int i = 0; i < (int)pathCount; i++)
            {
                if ((paths[i].flags & DISPLAYCONFIG_PATH_ACTIVE) == 0) continue;
                uint modeIndex = paths[i].sourceInfo.modeInfoIdx;
                if (modeIndex == DISPLAYCONFIG_PATH_MODE_IDX_INVALID || modeIndex >= modeCount) continue;
                DISPLAYCONFIG_MODE_INFO info = modes[(int)modeIndex];
                if (info.infoType != DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE) continue;
                if (info.sourceMode.position.x == 0 && info.sourceMode.position.y == 0) return i;
            }
            return pathCount > 0 ? 0 : -1;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL
        {
            public uint Numerator;
            public uint Denominator;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINTL
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_2DREGION
        {
            public uint cx;
            public uint cy;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SOURCE_MODE
        {
            public uint width;
            public uint height;
            public uint pixelFormat;
            public POINTL position;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_VIDEO_SIGNAL_INFO
        {
            public ulong pixelRate;
            public DISPLAYCONFIG_RATIONAL hSyncFreq;
            public DISPLAYCONFIG_RATIONAL vSyncFreq;
            public DISPLAYCONFIG_2DREGION activeSize;
            public DISPLAYCONFIG_2DREGION totalSize;
            public uint videoStandard;
            public uint scanLineOrdering;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_TARGET_MODE
        {
            public DISPLAYCONFIG_VIDEO_SIGNAL_INFO targetVideoSignalInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DESKTOP_IMAGE_INFO
        {
            public POINTL PathSourceSize;
            public RECT DesktopImageRegion;
            public RECT DesktopImageClip;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            [FieldOffset(0)] public uint infoType;
            [FieldOffset(4)] public uint id;
            [FieldOffset(8)] public LUID adapterId;
            [FieldOffset(16)] public DISPLAYCONFIG_TARGET_MODE targetMode;
            [FieldOffset(16)] public DISPLAYCONFIG_SOURCE_MODE sourceMode;
            [FieldOffset(16)] public DISPLAYCONFIG_DESKTOP_IMAGE_INFO desktopImageInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            [MarshalAs(UnmanagedType.Bool)] public bool targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }
    }
}
