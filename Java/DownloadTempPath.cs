using System;
using System.Collections.Generic;
using System.IO;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 下载临时文件的短路径：深目录项目（例如 Release 路径已经很长）如果继续用
    /// dest + GUID + ".tmp"，很容易超过 Windows 260 字符限制。这里优先在同盘根目录
    /// 创建短临时文件名，失败时回退到系统临时目录。
    /// </summary>
    internal static class DownloadTempPath
    {
        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, string> TempRootCache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string Create(string destination, string suffix = ".tmp")
        {
            string name = "jcl_" + Guid.NewGuid().ToString("N").Substring(0, 16) + suffix;
            try
            {
                string full = Path.GetFullPath(destination);
                // 临时文件改为短路径后，SingleStreamDownloadCore 不再从临时文件的目录推导并创建
                // 目标目录；这里必须先保证目标父目录存在，否则移动临时文件会失败。
                string destDir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                string root = Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
                {
                    string tempRoot;
                    lock (CacheLock)
                    {
                        if (!TempRootCache.TryGetValue(root, out tempRoot))
                        {
                            tempRoot = root;
                            string probe = Path.Combine(root, "jcl_probe_" + Guid.NewGuid().ToString("N") + ".tmp");
                            try
                            {
                                using (File.Create(probe)) { }
                                File.Delete(probe);
                            }
                            catch
                            {
                                tempRoot = Path.GetTempPath();
                            }
                            TempRootCache[root] = tempRoot;
                        }
                    }
                    return Path.Combine(tempRoot, name);
                }
            }
            catch { }
            return Path.Combine(Path.GetTempPath(), name);
        }
    }
}
