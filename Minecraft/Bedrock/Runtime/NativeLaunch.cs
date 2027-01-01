using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>从本地 PE 文件里查导出函数的 RVA（当前只需要读导出表，不做完整 PE 解析）。</summary>
    internal static class PeExport
    {
        public static int FindRva(string path, string exportName)
        {
            byte[] image = File.ReadAllBytes(path);
            int peOffset = BitConverter.ToInt32(image, 0x3C);
            if (peOffset <= 0 || peOffset + 0x40 >= image.Length) return 0;

            int optionalOffset = peOffset + 24;
            ushort magic = BitConverter.ToUInt16(image, optionalOffset);
            if (magic != 0x10B && magic != 0x20B) return 0;

            int dataDirectoryOffset = optionalOffset + (magic == 0x20B ? 112 : 96);
            uint exportRva = BitConverter.ToUInt32(image, dataDirectoryOffset);
            if (exportRva == 0) return 0;

            int sectionCount = BitConverter.ToUInt16(image, peOffset + 6);
            int sectionTableOffset = optionalOffset + (magic == 0x20B ? 240 : 224);
            int exportOffset = RvaToOffset(image, sectionTableOffset, sectionCount, exportRva);
            if (exportOffset < 0 || exportOffset + 40 > image.Length) return 0;

            uint numberOfNames = BitConverter.ToUInt32(image, exportOffset + 24);
            uint addressOfFunctions = BitConverter.ToUInt32(image, exportOffset + 28);
            uint addressOfNames = BitConverter.ToUInt32(image, exportOffset + 32);
            uint addressOfNameOrdinals = BitConverter.ToUInt32(image, exportOffset + 36);

            for (uint i = 0; i < numberOfNames; i++)
            {
                int nameRvaOffset = RvaToOffset(image, sectionTableOffset, sectionCount, addressOfNames + i * 4);
                if (nameRvaOffset < 0) return 0;

                uint nameRva = BitConverter.ToUInt32(image, nameRvaOffset);
                int nameOffset = RvaToOffset(image, sectionTableOffset, sectionCount, nameRva);
                if (nameOffset < 0) return 0;

                if (!AsciiEquals(image, nameOffset, exportName)) continue;

                int ordinalOffset = RvaToOffset(image, sectionTableOffset, sectionCount, addressOfNameOrdinals + i * 2);
                if (ordinalOffset < 0) return 0;
                ushort ordinal = BitConverter.ToUInt16(image, ordinalOffset);

                int functionOffset = RvaToOffset(image, sectionTableOffset, sectionCount,
                    addressOfFunctions + (uint)ordinal * 4);
                if (functionOffset < 0) return 0;

                return (int)BitConverter.ToUInt32(image, functionOffset);
            }

            return 0;
        }

        private static int RvaToOffset(byte[] image, int sectionTableOffset, int sectionCount, uint rva)
        {
            for (int i = 0; i < sectionCount; i++)
            {
                int sectionOffset = sectionTableOffset + i * 40;
                if (sectionOffset + 40 > image.Length) return -1;

                uint virtualSize = Math.Max(BitConverter.ToUInt32(image, sectionOffset + 8),
                    BitConverter.ToUInt32(image, sectionOffset + 16));
                uint virtualAddress = BitConverter.ToUInt32(image, sectionOffset + 12);
                uint sizeOfRawData = BitConverter.ToUInt32(image, sectionOffset + 16);
                uint pointerToRawData = BitConverter.ToUInt32(image, sectionOffset + 20);

                if (rva >= virtualAddress && rva < virtualAddress + virtualSize &&
                    rva - virtualAddress < sizeOfRawData)
                    return (int)(pointerToRawData + (rva - virtualAddress));
            }

            return -1;
        }

        private static bool AsciiEquals(byte[] image, int offset, string expected)
        {
            if (offset < 0 || offset + expected.Length >= image.Length) return false;
            for (int i = 0; i < expected.Length; i++)
            {
                if (image[offset + i] != (byte)expected[i]) return false;
            }
            return image[offset + expected.Length] == 0;
        }
    }

    /// <summary>以挂起方式创建进程，便于在游戏执行任何代码之前把预加载组件灌进去。</summary>
    public sealed class SuspendedProcess : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            public uint Cb;
            public IntPtr Reserved;
            public IntPtr Desktop;
            public IntPtr Title;
            public uint X;
            public uint Y;
            public uint XSize;
            public uint YSize;
            public uint XCountChars;
            public uint YCountChars;
            public uint FillAttribute;
            public uint Flags;
            public ushort ShowWindow;
            public ushort Reserved2;
            public IntPtr Reserved2Pointer;
            public IntPtr StandardInput;
            public IntPtr StandardOutput;
            public IntPtr StandardError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInformation
        {
            public IntPtr Process;
            public IntPtr Thread;
            public uint ProcessId;
            public uint ThreadId;
        }

        private const uint CreateSuspended = 0x00000004;
        private const uint CreateUnicodeEnvironment = 0x00000400;

        private IntPtr _process;
        private IntPtr _thread;
        private bool _resumed;

        private SuspendedProcess(ProcessInformation information)
        {
            _process = information.Process;
            _thread = information.Thread;
            ProcessId = unchecked((int)information.ProcessId);
        }

        public int ProcessId { get; private set; }

        public static SuspendedProcess Start(string executable, string arguments, string workingDirectory)
        {
            string commandLine = "\"" + Path.GetFullPath(executable) + "\"" +
                                 (string.IsNullOrWhiteSpace(arguments) ? string.Empty : " " + arguments);
            var startup = new StartupInfo { Cb = (uint)Marshal.SizeOf(typeof(StartupInfo)) };
            var information = new ProcessInformation();

            if (!CreateProcessW(Path.GetFullPath(executable), commandLine, IntPtr.Zero, IntPtr.Zero, false,
                    CreateSuspended | CreateUnicodeEnvironment, IntPtr.Zero, workingDirectory, ref startup,
                    out information))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcess 失败");

            return new SuspendedProcess(information);
        }

        public void Resume()
        {
            if (_resumed) return;
            if (ResumeThread(_thread) == uint.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error(), "ResumeThread 失败");
            _resumed = true;
        }

        public void Terminate()
        {
            if (_process != IntPtr.Zero) TerminateProcess(_process, 1);
        }

        public void Dispose()
        {
            IntPtr thread = System.Threading.Interlocked.Exchange(ref _thread, IntPtr.Zero);
            if (thread != IntPtr.Zero) CloseHandle(thread);
            IntPtr process = System.Threading.Interlocked.Exchange(ref _process, IntPtr.Zero);
            if (process != IntPtr.Zero) CloseHandle(process);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(string applicationName, string commandLine,
            IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint creationFlags,
            IntPtr environment, string currentDirectory, ref StartupInfo startupInfo,
            out ProcessInformation processInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint ResumeThread(IntPtr thread);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }

    /// <summary>
    /// 把 NativeAOT 的 Portal.Preload.dll 注入目标进程并调用它的 Load 导出。
    ///
    /// 为什么不用 Portal 的"改导入表 + 入口点 INT3"那套：
    ///   - 那套需要改写游戏 exe，风险高且无法回滚；
    ///   - 我们这里有 CreateProcess 的完整控制权，用 CREATE_SUSPENDED 先建进程、
    ///     注入并调用 Load，再 ResumeThread，时机比入口点还早，效果等价、侵入更小。
    ///
    /// 注意 NativeAOT 共享库的模块初始化是延迟的，所以 LoadLibrary 之后必须显式调一次 Load，
    /// 否则文件钩子不会装上。
    /// </summary>
    public static class NativeInjector
    {
        private const uint ProcessCreateThread = 0x0002;
        private const uint ProcessVmOperation = 0x0008;
        private const uint ProcessVmRead = 0x0010;
        private const uint ProcessVmWrite = 0x0020;
        private const uint ProcessQueryInformation = 0x0400;
        private const uint MemCommit = 0x1000;
        private const uint MemReserve = 0x2000;
        private const uint MemRelease = 0x8000;
        private const uint PageReadWrite = 0x04;
        private const uint Infinite = 0xFFFFFFFF;

        public static void LoadAndCallExport(int processId, string dllPath, string exportName, TimeSpan timeout)
        {
            if (!File.Exists(dllPath)) throw new FileNotFoundException("预加载组件不存在", dllPath);
            if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("注入器必须 64 位运行");

            int exportRva = PeExport.FindRva(dllPath, exportName);
            if (exportRva == 0) throw new InvalidOperationException(dllPath + " 没有导出 " + exportName);

            IntPtr process = OpenProcess(
                ProcessCreateThread | ProcessVmOperation | ProcessVmRead | ProcessVmWrite | ProcessQueryInformation,
                false, processId);
            if (process == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcess 失败");

            IntPtr remotePath = IntPtr.Zero;
            try
            {
                // 用 LoadLibraryW + UTF-16：LoadLibraryA 会走目标进程的 ANSI 代码页，
                // 而 GDK 应用常用 UTF-8 作为活动代码页，中文路径会被解错。
                byte[] pathBytes = Encoding.Unicode.GetBytes(dllPath + "\0");
                remotePath = VirtualAllocEx(process, IntPtr.Zero, (UIntPtr)pathBytes.Length, MemCommit | MemReserve,
                    PageReadWrite);
                if (remotePath == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualAllocEx 失败");

                UIntPtr written;
                if (!WriteProcessMemory(process, remotePath, pathBytes, (UIntPtr)pathBytes.Length, out written))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory 失败");

                IntPtr kernel32 = GetModuleHandleW("kernel32.dll");
                IntPtr loadLibrary = GetProcAddress(kernel32, "LoadLibraryW");
                if (loadLibrary == IntPtr.Zero) throw new Win32Exception("找不到 LoadLibraryW");

                RunRemoteThread(process, loadLibrary, remotePath, timeout, out uint loadResult);
                if (loadResult == 0)
                    throw new InvalidOperationException(
                        "目标进程里 LoadLibrary 失败（路径含非 ASCII 字符时可先用纯英文目录试试；也可能是被安全软件拦截）");

                IntPtr moduleBase = FindModuleBase(process, Path.GetFileName(dllPath));
                if (moduleBase == IntPtr.Zero)
                    throw new InvalidOperationException("注入后找不到模块基址：" + Path.GetFileName(dllPath));

                RunRemoteThread(process, (IntPtr)((long)moduleBase + exportRva), IntPtr.Zero, timeout, out _);
            }
            finally
            {
                if (remotePath != IntPtr.Zero) VirtualFreeEx(process, remotePath, UIntPtr.Zero, MemRelease);
                CloseHandle(process);
            }
        }

        private static void RunRemoteThread(IntPtr process, IntPtr startAddress, IntPtr parameter, TimeSpan timeout,
            out uint exitCode)
        {
            uint threadId;
            IntPtr thread = CreateRemoteThread(process, IntPtr.Zero, UIntPtr.Zero, startAddress, parameter, 0, out threadId);
            if (thread == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateRemoteThread 失败");

            try
            {
                uint wait = WaitForSingleObject(thread, (uint)timeout.TotalMilliseconds);
                if (wait != 0) throw new TimeoutException("远程线程等待超时：" + wait);

                if (!GetExitCodeThread(thread, out exitCode))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "GetExitCodeThread 失败");
            }
            finally
            {
                CloseHandle(thread);
            }
        }

        private static IntPtr FindModuleBase(IntPtr process, string moduleName)
        {
            for (int capacity = 64; capacity <= 4096; capacity *= 2)
            {
                var modules = new IntPtr[capacity];
                uint needed;
                if (!EnumProcessModulesEx(process, modules, (uint)(capacity * IntPtr.Size), out needed, 0x03))
                    return IntPtr.Zero;

                if (needed > (uint)(capacity * IntPtr.Size)) continue;

                int count = (int)(needed / (uint)IntPtr.Size);
                for (int i = 0; i < count; i++)
                {
                    var name = new StringBuilder(260);
                    if (GetModuleBaseNameW(process, modules[i], name, (uint)name.Capacity) == 0) continue;
                    if (string.Equals(name.ToString(), moduleName, StringComparison.OrdinalIgnoreCase))
                        return modules[i];
                }

                break;
            }

            return IntPtr.Zero;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size,
            uint allocationType, uint protect);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer,
            UIntPtr size, out UIntPtr written);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string moduleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr threadAttributes, UIntPtr stackSize,
            IntPtr startAddress, IntPtr parameter, uint creationFlags, out uint threadId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeThread(IntPtr thread, out uint exitCode);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool EnumProcessModulesEx(IntPtr process, IntPtr[] modules, uint size,
            out uint needed, uint filterFlag);

        [DllImport("psapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetModuleBaseNameW(IntPtr process, IntPtr module, StringBuilder baseName,
            uint size);
    }
}
