using System;
using System.IO;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 加载器下载/解压用的临时目录命名：{loader}yymmddhhmmss（年份取后两位）。
    /// 所有临时目录仍在 App.tempPath 下；同一秒内重名时追加 _1、_2…。
    /// </summary>
    public static class LoaderTempDirectory
    {
        // 多个下载线程会在同一秒并发调用 Create；选择目录名和创建必须是原子的，
        // 否则两个线程可能同时选中同一个 _N 目录并共用 download.tmp，导致文件占用/删除互相干扰。
        private static readonly object SyncRoot = new object();

        public static string Create(string loader)
        {
            lock (SyncRoot)
            {
                string prefix = string.IsNullOrEmpty(loader) ? "loader" : loader.ToLowerInvariant();
                string stamp = prefix + DateTime.Now.ToString("yyMMddHHmmss");

                string root = App.tempPath;
                try { if (!Directory.Exists(root)) Directory.CreateDirectory(root); }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/LoaderTempDirectory.cs:19");
                }

                string dir = Path.Combine(root, stamp);
                int suffix = 1;
                while (Directory.Exists(dir) || File.Exists(dir))
                {
                    dir = Path.Combine(root, stamp + "_" + suffix);
                    suffix++;
                }

                Directory.CreateDirectory(dir);
                return dir;
            }
        }
    }
}
