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
        public static string Create(string loader)
        {
            string prefix = string.IsNullOrEmpty(loader) ? "loader" : loader.ToLowerInvariant();
            string stamp = prefix + DateTime.Now.ToString("yyMMddHHmmss");

            string root = App.tempPath;
            try { if (!Directory.Exists(root)) Directory.CreateDirectory(root); }
            catch { }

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
