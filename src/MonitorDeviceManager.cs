using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ValorantStretch
{
    internal sealed class MonitorDeviceInfo
    {
        internal string InstanceId;
        internal string FriendlyName;
        internal string InterfacePath;
        internal bool IsDisabled;

        internal string DisplayName
        {
            get { return string.IsNullOrEmpty(FriendlyName) ? "当前监视器" : FriendlyName; }
        }
    }

    internal sealed class MonitorDeviceActionResult
    {
        internal bool Success;
        internal bool Relaunched;
        internal bool RestartRequired;
        internal MonitorDeviceInfo Device;
        internal string Message;
    }

    internal static class MonitorDeviceManager
    {
        private const uint DIGCF_PRESENT = 0x00000002;
        private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;
        private const uint SPDRP_DEVICEDESC = 0x00000000;
        private const uint SPDRP_FRIENDLYNAME = 0x0000000C;
        private const int DIF_PROPERTYCHANGE = 0x00000012;
        private const int DICS_ENABLE = 0x00000001;
        private const int DICS_DISABLE = 0x00000002;
        private const int DICS_FLAG_GLOBAL = 0x00000001;
        private const uint DI_NEEDRESTART = 0x00000080;
        private const uint DI_NEEDREBOOT = 0x00000100;
        private const uint CR_SUCCESS = 0x00000000;
        private const uint CM_PROB_DISABLED = 0x00000016;

        private static readonly Guid MonitorInterfaceGuid = new Guid("E6F07B5F-EE97-4A90-B076-33F57BF4EAA7");
        private static readonly Guid MonitorClassGuid = new Guid("4D36E96E-E325-11CE-BFC1-08002BE10318");
        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);

        internal static bool TryGetPrimaryMonitor(out MonitorDeviceInfo monitor, out string message)
        {
            monitor = null;
            string interfacePath;
            string displayName;
            if (!DisplayApi.TryGetPrimaryMonitorInterface(out interfacePath, out displayName, out message))
                return false;

            Guid interfaceGuid = MonitorInterfaceGuid;
            IntPtr deviceSet = SetupDiGetClassDevs(
                ref interfaceGuid,
                null,
                IntPtr.Zero,
                DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (deviceSet == InvalidHandleValue)
            {
                message = "无法枚举 Windows 监视器接口：" + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            try
            {
                uint index = 0;
                while (true)
                {
                    SP_DEVICE_INTERFACE_DATA interfaceData = new SP_DEVICE_INTERFACE_DATA();
                    interfaceData.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(deviceSet, IntPtr.Zero, ref interfaceGuid, index, ref interfaceData))
                        break;

                    uint requiredSize;
                    SetupDiGetDeviceInterfaceDetail(deviceSet, ref interfaceData, IntPtr.Zero, 0, out requiredSize, IntPtr.Zero);
                    if (requiredSize == 0 || Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER)
                    {
                        index++;
                        continue;
                    }

                    IntPtr detailBuffer = Marshal.AllocHGlobal((int)requiredSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);
                        SP_DEVINFO_DATA deviceData = NewDeviceInfoData();
                        if (!SetupDiGetDeviceInterfaceDetail(
                            deviceSet,
                            ref interfaceData,
                            detailBuffer,
                            requiredSize,
                            out requiredSize,
                            ref deviceData))
                        {
                            index++;
                            continue;
                        }

                        string candidatePath = Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
                        if (!SameInterfacePath(candidatePath, interfacePath))
                        {
                            index++;
                            continue;
                        }

                        string instanceId = GetDeviceInstanceId(deviceSet, ref deviceData);
                        if (string.IsNullOrEmpty(instanceId))
                        {
                            message = "已找到当前监视器接口，但无法读取设备实例 ID。";
                            return false;
                        }

                        monitor = BuildInfo(
                            deviceSet,
                            ref deviceData,
                            instanceId,
                            string.IsNullOrEmpty(displayName) ? GetFriendlyName(deviceSet, ref deviceData) : displayName,
                            candidatePath);
                        message = "已锁定当前主显示器：" + monitor.DisplayName + " / " + monitor.InstanceId;
                        return true;
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detailBuffer);
                    }
                }

                message = "Windows 当前显示源没有匹配到唯一的 Monitor 设备实例；为避免禁用错误设备，操作已停止。";
                return false;
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(deviceSet);
            }
        }

        internal static bool TryGetByInstanceId(string instanceId, out MonitorDeviceInfo monitor, out string message)
        {
            monitor = null;
            if (string.IsNullOrEmpty(instanceId))
            {
                message = "尚未保存由本工具管理的监视器设备。";
                return false;
            }

            IntPtr deviceSet;
            SP_DEVINFO_DATA deviceData;
            if (!TryOpenMonitor(instanceId, out deviceSet, out deviceData, out message)) return false;
            try
            {
                monitor = BuildInfo(deviceSet, ref deviceData, instanceId, GetFriendlyName(deviceSet, ref deviceData), string.Empty);
                message = (monitor.IsDisabled ? "监视器设备已禁用：" : "监视器设备当前已启用：") + monitor.DisplayName;
                return true;
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(deviceSet);
            }
        }

        internal static MonitorDeviceActionResult SetEnabled(string instanceId, bool enabled)
        {
            MonitorDeviceActionResult result = new MonitorDeviceActionResult();
            IntPtr deviceSet;
            SP_DEVINFO_DATA deviceData;
            string openMessage;
            if (!TryOpenMonitor(instanceId, out deviceSet, out deviceData, out openMessage))
            {
                result.Message = openMessage;
                return result;
            }

            try
            {
                MonitorDeviceInfo before = BuildInfo(deviceSet, ref deviceData, instanceId, GetFriendlyName(deviceSet, ref deviceData), string.Empty);
                result.Device = before;
                if (before.IsDisabled == !enabled)
                {
                    result.Success = true;
                    result.Message = enabled ? "监视器设备已经启用。" : "监视器设备已经禁用。";
                    return result;
                }

                SP_PROPCHANGE_PARAMS parameters = new SP_PROPCHANGE_PARAMS();
                parameters.ClassInstallHeader.cbSize = Marshal.SizeOf(typeof(SP_CLASSINSTALL_HEADER));
                parameters.ClassInstallHeader.InstallFunction = DIF_PROPERTYCHANGE;
                parameters.StateChange = enabled ? DICS_ENABLE : DICS_DISABLE;
                parameters.Scope = DICS_FLAG_GLOBAL;
                parameters.HwProfile = 0;

                if (!SetupDiSetClassInstallParams(deviceSet, ref deviceData, ref parameters, Marshal.SizeOf(typeof(SP_PROPCHANGE_PARAMS))))
                {
                    result.Message = "无法设置监视器状态参数：" + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return result;
                }
                if (!SetupDiCallClassInstaller(DIF_PROPERTYCHANGE, deviceSet, ref deviceData))
                {
                    result.Message = "Windows 拒绝更改监视器设备状态：" + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return result;
                }

                SP_DEVINSTALL_PARAMS installParameters = new SP_DEVINSTALL_PARAMS();
                installParameters.cbSize = Marshal.SizeOf(typeof(SP_DEVINSTALL_PARAMS));
                if (SetupDiGetDeviceInstallParams(deviceSet, ref deviceData, ref installParameters))
                    result.RestartRequired = (installParameters.Flags & (DI_NEEDRESTART | DI_NEEDREBOOT)) != 0;

                DateTime deadline = DateTime.UtcNow.AddSeconds(4);
                MonitorDeviceInfo verified = null;
                string verifyMessage = string.Empty;
                while (DateTime.UtcNow < deadline)
                {
                    if (TryGetByInstanceId(instanceId, out verified, out verifyMessage) && verified.IsDisabled == !enabled)
                    {
                        result.Success = true;
                        result.Device = verified;
                        result.Message = enabled
                            ? "已重新启用监视器设备：" + verified.DisplayName
                            : "已按视频步骤禁用监视器设备：" + verified.DisplayName;
                        if (result.RestartRequired) result.Message += "（Windows 提示需要重启后完全生效）";
                        return result;
                    }
                    Thread.Sleep(180);
                }

                result.Device = verified ?? before;
                result.Message = "Windows 已接收状态变更，但复核未通过：" + verifyMessage;
                return result;
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(deviceSet);
            }
        }

        private static bool TryOpenMonitor(string instanceId, out IntPtr deviceSet, out SP_DEVINFO_DATA deviceData, out string message)
        {
            deviceData = NewDeviceInfoData();
            Guid classGuid = MonitorClassGuid;
            deviceSet = SetupDiGetClassDevs(ref classGuid, null, IntPtr.Zero, DIGCF_PRESENT);
            if (deviceSet == InvalidHandleValue)
            {
                message = "无法打开 Windows Monitor 设备类：" + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            if (!SetupDiOpenDeviceInfo(deviceSet, instanceId, IntPtr.Zero, 0, ref deviceData))
            {
                message = "找不到已保存的监视器设备 “" + instanceId + "”：" + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                SetupDiDestroyDeviceInfoList(deviceSet);
                deviceSet = InvalidHandleValue;
                return false;
            }
            message = "成功";
            return true;
        }

        private static MonitorDeviceInfo BuildInfo(IntPtr deviceSet, ref SP_DEVINFO_DATA deviceData, string instanceId, string fallbackName, string interfacePath)
        {
            MonitorDeviceInfo monitor = new MonitorDeviceInfo();
            monitor.InstanceId = instanceId;
            monitor.FriendlyName = GetFriendlyName(deviceSet, ref deviceData);
            if (string.IsNullOrEmpty(monitor.FriendlyName)) monitor.FriendlyName = fallbackName;
            monitor.InterfacePath = interfacePath;
            monitor.IsDisabled = IsDisabled(deviceData.DevInst);
            return monitor;
        }

        private static bool IsDisabled(uint devInst)
        {
            uint status;
            uint problem;
            uint configurationResult = CM_Get_DevNode_Status(out status, out problem, devInst, 0);
            return configurationResult == CR_SUCCESS && problem == CM_PROB_DISABLED;
        }

        private static string GetFriendlyName(IntPtr deviceSet, ref SP_DEVINFO_DATA deviceData)
        {
            string value = GetRegistryProperty(deviceSet, ref deviceData, SPDRP_FRIENDLYNAME);
            if (string.IsNullOrEmpty(value)) value = GetRegistryProperty(deviceSet, ref deviceData, SPDRP_DEVICEDESC);
            return value;
        }

        private static string GetRegistryProperty(IntPtr deviceSet, ref SP_DEVINFO_DATA deviceData, uint property)
        {
            StringBuilder value = new StringBuilder(512);
            uint propertyType;
            uint requiredSize;
            if (!SetupDiGetDeviceRegistryProperty(deviceSet, ref deviceData, property, out propertyType, value, (uint)(value.Capacity * 2), out requiredSize))
                return string.Empty;
            return value.ToString().Trim();
        }

        private static string GetDeviceInstanceId(IntPtr deviceSet, ref SP_DEVINFO_DATA deviceData)
        {
            StringBuilder value = new StringBuilder(512);
            uint requiredSize;
            if (!SetupDiGetDeviceInstanceId(deviceSet, ref deviceData, value, (uint)value.Capacity, out requiredSize))
                return string.Empty;
            return value.ToString().Trim();
        }

        private static bool SameInterfacePath(string left, string right)
        {
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return false;
            return string.Equals(left.TrimEnd('\0'), right.TrimEnd('\0'), StringComparison.OrdinalIgnoreCase);
        }

        private static SP_DEVINFO_DATA NewDeviceInfoData()
        {
            SP_DEVINFO_DATA value = new SP_DEVINFO_DATA();
            value.cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
            return value;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceId(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, uint property, out uint propertyRegDataType, StringBuilder propertyBuffer, uint propertyBufferSize, out uint requiredSize);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiOpenDeviceInfo(IntPtr deviceInfoSet, string deviceInstanceId, IntPtr hwndParent, uint openFlags, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiSetClassInstallParams(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, ref SP_PROPCHANGE_PARAMS classInstallParams, int classInstallParamsSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiCallClassInstaller(int installFunction, IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstallParams(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, ref SP_DEVINSTALL_PARAMS deviceInstallParams);

        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_DevNode_Status(out uint status, out uint problemNumber, uint devInst, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public UIntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public int cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public UIntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_CLASSINSTALL_HEADER
        {
            public int cbSize;
            public int InstallFunction;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_PROPCHANGE_PARAMS
        {
            public SP_CLASSINSTALL_HEADER ClassInstallHeader;
            public int StateChange;
            public int Scope;
            public int HwProfile;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SP_DEVINSTALL_PARAMS
        {
            public int cbSize;
            public uint Flags;
            public uint FlagsEx;
            public IntPtr hwndParent;
            public IntPtr InstallMsgHandler;
            public IntPtr InstallMsgHandlerContext;
            public IntPtr FileQueue;
            public UIntPtr ClassInstallReserved;
            public uint Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DriverPath;
        }
    }
}
