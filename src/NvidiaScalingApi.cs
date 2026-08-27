using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace ValorantStretch
{
    // Uses NVIDIA's public NVAPI display-configuration interface. The implementation
    // lives in the installed NVIDIA driver (nvapi64.dll); no third-party helper or
    // undocumented registry value is required.
    internal static class NvidiaScalingApi
    {
        private const uint NvApiInitializeId = 0x0150E828;
        private const uint NvApiUnloadId = 0xD22BDD7E;
        private const uint NvApiGetErrorMessageId = 0x6C2D048C;
        private const uint NvApiGetDisplayConfigId = 0x11ABCCF8;
        private const uint NvApiSetDisplayConfigId = 0x5D8CF8DE;

        private const int NvApiOk = 0;
        private const int ForceGpuFullScreen = 2; // NV_SCALING_GPU_SCALING_TO_NATIVE
        private const uint SaveToPersistence = 0x00000002;
        private const uint ForceCommitVidPn = 0x00000010;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int InitializeDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int UnloadDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetErrorMessageDelegate(int status, StringBuilder message);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetDisplayConfigDelegate(ref uint pathInfoCount, IntPtr pathInfo);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SetDisplayConfigDelegate(uint pathInfoCount, IntPtr pathInfo, uint flags);

        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr QueryInterface(uint interfaceId);

        internal static bool TryGetPrimaryScaling(out int scaling, out string message)
        {
            return TryAccessPrimaryScaling(false, out scaling, out message);
        }

        internal static bool TryForceGpuFullScreen(out string message)
        {
            int scaling;
            return TryAccessPrimaryScaling(true, out scaling, out message);
        }

        internal static bool ValidateInteropLayout(out string message)
        {
            int path = Marshal.SizeOf(typeof(NvDisplayConfigPathInfo));
            int target = Marshal.SizeOf(typeof(NvDisplayConfigTargetInfo));
            int source = Marshal.SizeOf(typeof(NvDisplayConfigSourceModeInfo));
            bool valid = path == 48 && target == 24 && source == 32;
            message = "path=" + path + ", target=" + target + ", source=" + source;
            return valid;
        }

        internal static string DescribeScaling(int scaling)
        {
            switch (scaling)
            {
                case 1: return "Balanced / Full Screen";
                case 2: return "Force GPU / Full Screen";
                case 3: return "Force GPU / Centered";
                case 5: return "Force GPU / Aspect Ratio";
                case 6: return "Balanced / Aspect Ratio";
                case 7: return "Balanced / Centered";
                case 8: return "Force GPU / Integer Aspect";
                case 255: return "Customized";
                default: return "Driver default (" + scaling + ")";
            }
        }

        private static bool TryAccessPrimaryScaling(bool forceFullScreen, out int scaling, out string message)
        {
            scaling = 0;
            List<IntPtr> allocations = new List<IntPtr>();
            UnloadDelegate unload = null;
            GetErrorMessageDelegate getError = null;
            try
            {
                string layout;
                if (!ValidateInteropLayout(out layout))
                {
                    message = "NVAPI 结构布局不兼容：" + layout;
                    return false;
                }

                InitializeDelegate initialize = GetDelegate<InitializeDelegate>(NvApiInitializeId);
                unload = GetDelegate<UnloadDelegate>(NvApiUnloadId);
                getError = GetDelegate<GetErrorMessageDelegate>(NvApiGetErrorMessageId);
                GetDisplayConfigDelegate getConfig = GetDelegate<GetDisplayConfigDelegate>(NvApiGetDisplayConfigId);
                SetDisplayConfigDelegate setConfig = GetDelegate<SetDisplayConfigDelegate>(NvApiSetDisplayConfigId);
                if (initialize == null || getConfig == null || (forceFullScreen && setConfig == null))
                {
                    message = "NVIDIA 驱动没有公开所需的 NVAPI 显示接口。";
                    return false;
                }

                int status = initialize();
                if (status != NvApiOk)
                {
                    message = "NVAPI 初始化失败：" + ExplainStatus(status, getError);
                    return false;
                }

                uint pathCount = 0;
                status = getConfig(ref pathCount, IntPtr.Zero);
                if (status != NvApiOk || pathCount == 0 || pathCount > 16)
                {
                    message = "无法读取 NVIDIA 显示路径数量：" + ExplainStatus(status, getError);
                    return false;
                }

                int pathSize = Marshal.SizeOf(typeof(NvDisplayConfigPathInfo));
                int targetSize = Marshal.SizeOf(typeof(NvDisplayConfigTargetInfo));
                int sourceSize = Marshal.SizeOf(typeof(NvDisplayConfigSourceModeInfo));
                IntPtr paths = AllocateZeroed(pathSize * (int)pathCount, allocations);
                uint pathVersion = MakeVersion(pathSize, 2);
                for (int i = 0; i < (int)pathCount; i++)
                {
                    NvDisplayConfigPathInfo path = new NvDisplayConfigPathInfo();
                    path.Version = pathVersion;
                    Marshal.StructureToPtr(path, IntPtr.Add(paths, i * pathSize), false);
                }

                status = getConfig(ref pathCount, paths);
                if (status != NvApiOk)
                {
                    message = "无法读取 NVIDIA 显示路径概要：" + ExplainStatus(status, getError);
                    return false;
                }

                for (int i = 0; i < (int)pathCount; i++)
                {
                    IntPtr pathPointer = IntPtr.Add(paths, i * pathSize);
                    NvDisplayConfigPathInfo path = (NvDisplayConfigPathInfo)Marshal.PtrToStructure(pathPointer, typeof(NvDisplayConfigPathInfo));
                    if (path.TargetInfoCount == 0 || path.TargetInfoCount > 16)
                    {
                        message = "NVIDIA 显示路径返回了无效的目标数量。";
                        return false;
                    }

                    path.SourceModeInfo = AllocateZeroed(sourceSize, allocations);
                    path.TargetInfo = AllocateZeroed(targetSize * (int)path.TargetInfoCount, allocations);
                    for (int j = 0; j < (int)path.TargetInfoCount; j++)
                    {
                        NvDisplayConfigTargetInfo target = new NvDisplayConfigTargetInfo();
                        target.Details = AllocateZeroed(128, allocations);
                        Marshal.WriteInt32(target.Details, 0, (int)MakeVersion(128, 1));
                        Marshal.StructureToPtr(target, IntPtr.Add(path.TargetInfo, j * targetSize), false);
                    }
                    Marshal.StructureToPtr(path, pathPointer, false);
                }

                status = getConfig(ref pathCount, paths);
                if (status != NvApiOk)
                {
                    message = "无法读取 NVIDIA 完整显示配置：" + ExplainStatus(status, getError);
                    return false;
                }

                int selectedPath = FindPrimaryNvidiaPath(paths, pathCount, pathSize);
                if (selectedPath < 0)
                {
                    message = "NVAPI 没有找到 NVIDIA 主显示路径。";
                    return false;
                }

                IntPtr selectedPointer = IntPtr.Add(paths, selectedPath * pathSize);
                NvDisplayConfigPathInfo selected = (NvDisplayConfigPathInfo)Marshal.PtrToStructure(selectedPointer, typeof(NvDisplayConfigPathInfo));
                NvDisplayConfigTargetInfo firstTarget = (NvDisplayConfigTargetInfo)Marshal.PtrToStructure(selected.TargetInfo, typeof(NvDisplayConfigTargetInfo));
                if (firstTarget.Details == IntPtr.Zero)
                {
                    message = "NVIDIA 主显示路径没有高级缩放信息。";
                    return false;
                }
                scaling = Marshal.ReadInt32(firstTarget.Details, 8);

                if (!forceFullScreen)
                {
                    message = DescribeScaling(scaling);
                    return true;
                }

                for (int j = 0; j < (int)selected.TargetInfoCount; j++)
                {
                    IntPtr targetPointer = IntPtr.Add(selected.TargetInfo, j * targetSize);
                    NvDisplayConfigTargetInfo target = (NvDisplayConfigTargetInfo)Marshal.PtrToStructure(targetPointer, typeof(NvDisplayConfigTargetInfo));
                    if (target.Details != IntPtr.Zero)
                        Marshal.WriteInt32(target.Details, 8, ForceGpuFullScreen);
                }

                status = setConfig(pathCount, paths, SaveToPersistence | ForceCommitVidPn);
                if (status != NvApiOk)
                {
                    message = "NVIDIA 全屏 GPU 缩放提交失败：" + ExplainStatus(status, getError);
                    return false;
                }

                scaling = ForceGpuFullScreen;
                message = "NVAPI 已强制并持久化 Force GPU / Full Screen。";
                return true;
            }
            catch (DllNotFoundException)
            {
                message = "未找到 nvapi64.dll；请安装 NVIDIA 显卡驱动。";
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                message = "当前 NVIDIA 驱动没有 nvapi_QueryInterface。";
                return false;
            }
            catch (Exception ex)
            {
                message = "NVAPI 缩放操作失败：" + ex.Message;
                return false;
            }
            finally
            {
                if (unload != null)
                {
                    try { unload(); }
                    catch { }
                }
                for (int i = allocations.Count - 1; i >= 0; i--)
                {
                    if (allocations[i] != IntPtr.Zero) Marshal.FreeHGlobal(allocations[i]);
                }
            }
        }

        private static int FindPrimaryNvidiaPath(IntPtr paths, uint pathCount, int pathSize)
        {
            int firstNvidia = -1;
            for (int i = 0; i < (int)pathCount; i++)
            {
                NvDisplayConfigPathInfo path = (NvDisplayConfigPathInfo)Marshal.PtrToStructure(
                    IntPtr.Add(paths, i * pathSize), typeof(NvDisplayConfigPathInfo));
                if ((path.Flags & 1U) != 0 || path.TargetInfo == IntPtr.Zero) continue;
                if (firstNvidia < 0) firstNvidia = i;
                if (path.SourceModeInfo == IntPtr.Zero) continue;
                NvDisplayConfigSourceModeInfo source = (NvDisplayConfigSourceModeInfo)Marshal.PtrToStructure(
                    path.SourceModeInfo, typeof(NvDisplayConfigSourceModeInfo));
                if ((source.Flags & 1U) != 0) return i;
            }
            return firstNvidia;
        }

        private static T GetDelegate<T>(uint interfaceId) where T : class
        {
            IntPtr pointer = QueryInterface(interfaceId);
            return pointer == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(pointer, typeof(T)) as T;
        }

        private static IntPtr AllocateZeroed(int bytes, IList<IntPtr> allocations)
        {
            IntPtr pointer = Marshal.AllocHGlobal(bytes);
            allocations.Add(pointer);
            byte[] zero = new byte[bytes];
            Marshal.Copy(zero, 0, pointer, bytes);
            return pointer;
        }

        private static uint MakeVersion(int size, int version)
        {
            return (uint)(size | (version << 16));
        }

        private static string ExplainStatus(int status, GetErrorMessageDelegate getError)
        {
            if (status == NvApiOk) return "OK";
            if (getError != null)
            {
                try
                {
                    StringBuilder buffer = new StringBuilder(64);
                    if (getError(status, buffer) == NvApiOk && buffer.Length > 0)
                        return buffer + " (" + status + ")";
                }
                catch { }
            }
            return "NVAPI status " + status;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvDisplayConfigPathInfo
        {
            public uint Version;
            public uint SourceId;
            public uint TargetInfoCount;
            public IntPtr TargetInfo;
            public IntPtr SourceModeInfo;
            public uint Flags;
            public IntPtr OsAdapterId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvDisplayConfigTargetInfo
        {
            public uint DisplayId;
            public IntPtr Details;
            public uint TargetId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvResolution
        {
            public uint Width;
            public uint Height;
            public uint ColorDepth;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvPosition
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvDisplayConfigSourceModeInfo
        {
            public NvResolution Resolution;
            public int ColorFormat;
            public NvPosition Position;
            public int SpanningOrientation;
            public uint Flags;
        }
    }
}
