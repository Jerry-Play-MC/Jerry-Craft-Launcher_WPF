using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// Portal.XUserHook.dll 的会话管道服务端。
    ///
    /// Hook 会在游戏进程里打开 \\.\pipe\BMCBL.XUser.{pid}（只读），并校验：
    ///   1) 管道服务端 PID == 游戏进程的父进程 PID；      → 所以我们必须在父进程里跑
    ///   2) 头部 magic "BMCBLXU1" / 版本 / 目标 PID / 长度；
    ///   3) 签发时间不晚于 now+30s、过期时间晚于 now、时间窗 ≤120s；
    ///   4) 载荷 SHA256 与头部摘要一致。
    /// 80 字节头 = magic(8) + version(4) + targetPid(4) + serverPid(4) + issued(8) + expires(8) + len(4) + sha256(32)
    /// </summary>
    public sealed class XUserPipeServer : IDisposable
    {
        private const string PipeMagic = "BMCBLXU1";
        private const int HeaderSize = 80;
        private const int MaxPayloadSize = 262144;
        private const uint PipeAccessOutbound = 0x00000002;
        private const uint FileFlagFirstPipeInstance = 0x00080000;
        private const uint PipeRejectRemoteClients = 0x00000008;
        private const uint PipeNowait = 0x00000001;
        private const int ErrorPipeConnected = 535;
        private const int ErrorNoData = 232;
        private const int ErrorFileNotFound = 2;
        private const int ErrorPipeBusy = 231;
        private const int ErrorPipeListening = 536;

        private readonly int _targetPid;
        private readonly byte[] _payload;
        private readonly TimeSpan _timeout;
        private IntPtr _pipe;

        public XUserPipeServer(int targetPid, byte[] payload, TimeSpan timeout)
        {
            if (payload == null || payload.Length == 0 || payload.Length > MaxPayloadSize)
                throw new ArgumentException("会话载荷长度非法", "payload");
            _targetPid = targetPid;
            _payload = payload;
            _timeout = timeout;
        }

        /// <summary>在后台等待 Hook 连接，连上后写头 + 写载荷。必须在本进程创建游戏进程之后、注入之前调用。</summary>
        public Task StartAsync()
        {
            return Task.Run(() => Serve());
        }

        private void Serve()
        {
            using (var timeoutCts = new CancellationTokenSource(_timeout))
            {
                try
                {
                    CreatePipe();
                    var deadline = DateTime.UtcNow + _timeout;
                    bool connected = false;
                    while (!connected && DateTime.UtcNow < deadline)
                    {
                        if (ConnectNamedPipe(_pipe, IntPtr.Zero)) { connected = true; break; }
                        int error = Marshal.GetLastWin32Error();
                        if (error == ErrorPipeConnected) { connected = true; break; }
                        if (error == ErrorNoData) { connected = true; break; }
                        if (error != ErrorFileNotFound && error != ErrorPipeBusy && error != ErrorPipeListening) break;
                        Thread.Sleep(20);
                    }

                    if (!connected) return;

                    WriteAll(BuildHeader());
                    WriteAll(_payload);
                    FlushFileBuffers(_pipe);
                }
                finally
                {
                    if (_pipe != IntPtr.Zero && _pipe != new IntPtr(-1))
                    {
                        DisconnectNamedPipe(_pipe);
                        CloseHandle(_pipe);
                        _pipe = IntPtr.Zero;
                    }
                }
            }
        }

        private byte[] BuildHeader()
        {
            var header = new byte[HeaderSize];
            byte[] magic = Encoding.ASCII.GetBytes(PipeMagic);
            Buffer.BlockCopy(magic, 0, header, 0, 8);

            long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            WriteUInt32LittleEndian(header, 8, 1);                      // version
            WriteUInt32LittleEndian(header, 12, (uint)_targetPid);      // 目标（游戏）PID
            WriteUInt32LittleEndian(header, 16, (uint)GetCurrentProcessId());
            WriteUInt64LittleEndian(header, 24, (ulong)now);            // issued
            WriteUInt64LittleEndian(header, 32, (ulong)(now + 60));     // expires（Hook 要求 ≤120s 窗口）
            WriteUInt32LittleEndian(header, 40, (uint)_payload.Length);

            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(_payload);
                Buffer.BlockCopy(digest, 0, header, 48, 32);
            }
            return header;
        }

        private void CreatePipe()
        {
            IntPtr descriptor = IntPtr.Zero;
            try
            {
                if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("D:P(A;;GA;;;SY)(A;;GA;;;OW)", 1,
                        out descriptor, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "构造管道安全描述符失败");

                var attributes = new SecurityAttributes
                {
                    Length = (uint)Marshal.SizeOf(typeof(SecurityAttributes)),
                    SecurityDescriptor = descriptor,
                    InheritHandle = 0
                };

                string name = @"\\.\pipe\BMCBL.XUser." + _targetPid;
                _pipe = CreateNamedPipeW(name,
                    PipeAccessOutbound | FileFlagFirstPipeInstance,
                    PipeRejectRemoteClients | PipeNowait,
                    1,
                    (uint)(HeaderSize + _payload.Length),
                    0,
                    0,
                    ref attributes);

                if (_pipe == IntPtr.Zero || _pipe == new IntPtr(-1))
                {
                    _pipe = IntPtr.Zero;
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "创建命名管道失败");
                }
            }
            finally
            {
                if (descriptor != IntPtr.Zero) LocalFree(descriptor);
            }
        }

        private void WriteAll(byte[] data)
        {
            int offset = 0;
            while (offset < data.Length)
            {
                uint written;
                IntPtr buffer = Marshal.AllocHGlobal(data.Length - offset);
                try
                {
                    Marshal.Copy(data, offset, buffer, data.Length - offset);
                    if (!WriteFile(_pipe, buffer, (uint)(data.Length - offset), out written, IntPtr.Zero) || written == 0)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "写入管道失败");
                    offset += (int)written;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }

        private static void WriteUInt32LittleEndian(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        private static void WriteUInt64LittleEndian(byte[] buffer, int offset, ulong value)
        {
            for (int i = 0; i < 8; i++) buffer[offset + i] = (byte)(value >> (8 * i));
        }

        public void Dispose()
        {
            if (_pipe != IntPtr.Zero && _pipe != new IntPtr(-1))
            {
                CloseHandle(_pipe);
                _pipe = IntPtr.Zero;
            }
        }

        // ---------------- P/Invoke ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes
        {
            public uint Length;
            public IntPtr SecurityDescriptor;
            public int InheritHandle;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string stringSecurityDescriptor,
            uint stringSdRevision, out IntPtr securityDescriptor, IntPtr securityDescriptorSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateNamedPipeW(string name, uint openMode, uint pipeMode, uint maxInstances,
            uint outBufferSize, uint inBufferSize, uint defaultTimeout, ref SecurityAttributes securityAttributes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ConnectNamedPipe(IntPtr pipe, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DisconnectNamedPipe(IntPtr pipe);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(IntPtr file, IntPtr buffer, uint bytesToWrite, out uint bytesWritten,
            IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FlushFileBuffers(IntPtr file);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr handle);
    }
}
