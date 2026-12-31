using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>通过 Windows 存储查询判断游戏目录所在盘是否为机械硬盘（有寻道惩罚）。</summary>
    internal static class DrivePerformanceDetector
    {
        private const uint IoctlStorageQueryProperty = 0x0002D1400;
        private static readonly Dictionary<string, bool> Cache =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static readonly object CacheLock = new object();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle, uint ioctl,
            byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

        public static bool IsGameDriveHardDisk()
        {
            try
            {
                string gameDir = App.Config != null ? App.Config.GameDir : null;
                return IsHardDiskPath(gameDir);
            }
            catch { return false; }
        }

        public static bool IsHardDiskPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string root = null;
            try { root = Path.GetPathRoot(Path.GetFullPath(path)); } catch { }
            if (string.IsNullOrEmpty(root) || root.Length < 2) return false;
            lock (CacheLock)
            {
                bool cached;
                if (Cache.TryGetValue(root, out cached)) return cached;
                bool hdd = false;
                SafeFileHandle handle = null;
                try
                {
                    handle = CreateFile(@"\\.\" + root.TrimEnd('\\'), 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (!handle.IsInvalid)
                    {
                        byte[] query = new byte[12];
                        BitConverter.GetBytes(7).CopyTo(query, 0); // StorageDeviceSeekPenaltyProperty
                        byte[] output = new byte[16];
                        int returned;
                        if (DeviceIoControl(handle, IoctlStorageQueryProperty, query, query.Length,
                                output, output.Length, out returned, IntPtr.Zero) && returned >= 9)
                            hdd = BitConverter.ToBoolean(output, 8);
                    }
                }
                catch { hdd = false; }
                finally { if (handle != null) handle.Dispose(); }
                Cache[root] = hdd;
                return hdd;
            }
        }

        public static string DescribeGameDrive()
        {
            try
            {
                string gameDir = App.Config != null ? App.Config.GameDir : null;
                string root = Path.GetPathRoot(Path.GetFullPath(gameDir));
                bool hdd = IsGameDriveHardDisk();
                return "游戏目录所在磁盘 " + root + (hdd
                    ? " 检测为机械硬盘：默认下载线程 16、分片 1024KB、跳过已有文件 SHA-1 全量校验"
                    : " 未检测到机械硬盘寻道惩罚：默认下载线程 48、分片 256KB");
            }
            catch { return "无法检测游戏目录磁盘类型，使用常规默认下载参数"; }
        }
    }
}
