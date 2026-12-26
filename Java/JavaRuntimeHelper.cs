using System;
using System.IO;
using System.Threading.Tasks;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 启动器内置 Java 运行时管理。
    /// 路径约定：exe目录\Launcher Setting\Java\{major}\bin\java.exe
    /// 缺失时调用 Download_Java 项目下载。
    /// </summary>
    public static class JavaRuntimeHelper
    {
        public static string GetBuiltInJavaRoot()
        {
            // 与启动器其余部分共用同一个路径：<exe目录>\Launcher Setting\Java
            return App.javaPath;
        }

        public static string GetJavaExePath(int javaMajor)
        {
            return Path.Combine(GetBuiltInJavaRoot(),
                                javaMajor.ToString(),
                                "bin", "java.exe");
        }

        public static bool HasBuiltInJava(int javaMajor)
        {
            try
            {
                string p = GetJavaExePath(javaMajor);
                return File.Exists(p) && new FileInfo(p).Length > 0;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/JavaRuntimeHelper.cs:34");
 return false; }
        }

        /// <summary>
        /// 同步下载 Java（阻塞）。调用方负责放到后台线程。
        /// </summary>
        public static bool DownloadJava(int javaMajor)
        {
            return DownloadJava(javaMajor, null);
        }

        /// <summary>
        /// 同步下载 Java（阻塞），并回报下载进度。
        /// <paramref name="onProgress"/> 收到（已完成文件数, 总文件数），来自后台线程。
        /// </summary>
        public static bool DownloadJava(int javaMajor, Action<int, int> onProgress)
        {
            if (javaMajor <= 0) return false;

            string root = GetBuiltInJavaRoot();
            if (!Directory.Exists(root)) Directory.CreateDirectory(root);

            int rc = JavaDownloader.Run(javaMajor, root, onProgress);
            return rc == 0 && HasBuiltInJava(javaMajor);
        }

        public static Task<bool> DownloadJavaAsync(int javaMajor)
        {
            return DownloadJavaAsync(javaMajor, null);
        }

        public static Task<bool> DownloadJavaAsync(int javaMajor, Action<int, int> onProgress)
        {
            return Task.Run(() => DownloadJava(javaMajor, onProgress));
        }

        /// <summary>
        /// 校验并补全内置 Java：优先使用本地缓存的官方清单逐个文件比对 sha1/size，
        /// 只下载缺失或损坏的文件；缓存不在时才联网拉清单。
        /// </summary>
        public static JavaInstallResult RepairJava(int javaMajor, Action<int, int> onProgress)
        {
            if (javaMajor <= 0)
                return new JavaInstallResult { Error = "invalid java major" };

            string root = GetBuiltInJavaRoot();
            if (!Directory.Exists(root)) Directory.CreateDirectory(root);

            return JavaDownloader.Repair(javaMajor, root, onProgress);
        }

        /// <summary>异步版 <see cref="RepairJava"/>。</summary>
        public static Task<JavaInstallResult> RepairJavaAsync(int javaMajor,
                                                              Action<int, int> onProgress)
        {
            return Task.Run(() => RepairJava(javaMajor, onProgress));
        }
    }
}