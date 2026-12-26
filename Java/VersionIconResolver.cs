using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 版本图标解析。
    ///
    /// Mojang 的版本 JSON 里没有图标字段，各家启动器都是把图片文件放在版本目录里：
    ///   HMCL : versions\&lt;版本&gt;\icon.png
    ///   PCL2 : versions\&lt;版本&gt;\PCL\Logo.png
    ///
    /// 我们自己的整合包安装流程还会再把封面存一份到启动器数据目录：
    ///   Launcher Setting\version\&lt;版本名&gt;\icon.png / icon.webp
    /// 显示时优先用后者（可以保留网站返回的 WEBP 原图），没有再看版本目录。
    /// </summary>
    public static class VersionIconResolver
    {
        /// <summary>版本目录里按优先级排列的候选文件（相对路径）。</summary>
        private static readonly string[] Candidates =
        {
            "icon.png",              // HMCL 版本图标
            "icon.webp",
            "PCL\\Logo.png",         // PCL2 版本图标
            "PCL\\logo.png",
            "PCL\\icon.png",
            "logo.png",
            "icon.jpg",
            "icon.jpeg",
            "icon.bmp",
            "pack.png",              // 部分整合包会放这个
        };

        /// <summary>返回版本目录里实际存在的图标路径；没有返回 null。</summary>
        public static string FindIconPath(string versionFolder)
        {
            if (string.IsNullOrEmpty(versionFolder)) return null;

            try
            {
                if (!Directory.Exists(versionFolder)) return null;

                foreach (string rel in Candidates)
                {
                    string path = Path.Combine(versionFolder, rel);
                    if (!File.Exists(path)) continue;

                    // 0 字节文件当没有，免得图片解码报错刷日志
                    try
                    {
                        if (new FileInfo(path).Length == 0) continue;
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/VersionIconResolver.cs:55");
 continue; }

                    return path;
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/VersionIconResolver.cs:60");
 }

            return null;
        }

        /// <summary>读取版本图标；没有图标或图片损坏时返回 null。</summary>
        public static ImageSource Load(string versionFolder)
        {
            // 1) 版本目录里的图片优先（PCL / HMCL 放的，或玩家自己换的，允许覆盖启动器缓存）
            var local = LoadFromFile(FindIconPath(versionFolder));
            if (local != null) return local;

            // 2) 启动器侧图标库（整合包安装时保存的封面）
            string name = "";
            try { name = Path.GetFileName((versionFolder ?? "").TrimEnd('\\', '/')); }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/VersionIconResolver.cs:75");
 }

            if (string.IsNullOrEmpty(name)) return null;
            return LoadFromFile(VersionIconStore.FindIconPath(name));
        }

        /// <summary>按文件路径读取图标（支持 png/jpg/gif/bmp/webp），读不到返回 null。</summary>
        public static ImageSource LoadFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

            try
            {
                // WEBP：WPF 自身解码不了，交给 WebPHelper（底层 libwebp，App 启动时已加载）
                if (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) || IsWebPFile(path))
                {
                    byte[] data = File.ReadAllBytes(path);
                    return WebPHelper.DecodeToBitmapSource(data, "image/webp");
                }

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;             // 读完立即释放文件句柄
                bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bmp.DecodePixelWidth = 64;                              // 列表里只显示 40px，解小一点省内存
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();                                           // 冻结后可被多处绑定
                return bmp;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/VersionIconResolver.cs:105");

                return null;
            }
        }

        private static bool IsWebPFile(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    if (fs.Length < 12) return false;

                    var head = new byte[12];
                    if (fs.Read(head, 0, 12) != 12) return false;

                    return head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46 &&
                           head[8] == 0x57 && head[9] == 0x45 && head[10] == 0x42 && head[11] == 0x50;
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/VersionIconResolver.cs:126");
 return false; }
        }
    }

    /// <summary>
    /// 启动器侧的版本图标仓库：Launcher Setting\version\&lt;版本名&gt;\icon.{png|webp|jpg|...}
    /// 整合包安装时把网站返回的图标原样存进来（WEBP 也照存），版本管理列表优先读这里。
    /// </summary>
    public static class VersionIconStore
    {
        /// <summary>某个版本的名字（版本目录名）对应的图标目录。</summary>
        public static string GetVersionDir(string versionName)
        {
            string safe = Sanitize(versionName);
            if (string.IsNullOrEmpty(safe)) return null;

            return Path.Combine(App.settingPath, "version", safe);
        }

        /// <summary>查找已保存的图标；没有返回 null。</summary>
        public static string FindIconPath(string versionName)
        {
            string dir = GetVersionDir(versionName);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

            string[] names = { "icon.png", "icon.webp", "icon.jpg", "icon.jpeg", "icon.bmp", "icon.gif" };
            foreach (string n in names)
            {
                string path = Path.Combine(dir, n);
                try
                {
                    if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/VersionIconResolver.cs:159");
 }
            }

            return null;
        }

        /// <summary>
        /// 保存图标原始字节（不转码，WEBP 就存成 icon.webp）。
        /// 返回保存路径；失败返回 null。
        /// </summary>
        public static string Save(string versionName, byte[] data)
        {
            if (data == null || data.Length == 0) return null;

            string dir = GetVersionDir(versionName);
            if (string.IsNullOrEmpty(dir)) return null;

            try
            {
                Directory.CreateDirectory(dir);

                string ext = SniffExtension(data);
                string path = Path.Combine(dir, "icon." + ext);

                // 换过格式时清掉旧图标，避免同一版本留两份
                foreach (string old in Directory.GetFiles(dir, "icon.*"))
                {
                    if (!string.Equals(old, path, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(old); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/VersionIconResolver.cs:188");
 }
                    }
                }

                File.WriteAllBytes(path, data);
                return path;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/VersionIconResolver.cs:195");

                return null;
            }
        }

        /// <summary>按文件头猜扩展名，猜不到按 png 处理。</summary>
        private static string SniffExtension(byte[] data)
        {
            if (data.Length >= 12 &&
                data[0] == 0x52 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x46 &&
                data[8] == 0x57 && data[9] == 0x45 && data[10] == 0x42 && data[11] == 0x50)
                return "webp";

            if (data.Length >= 4 &&
                data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
                return "png";

            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8)
                return "jpg";

            if (data.Length >= 3 && data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F')
                return "gif";

            if (data.Length >= 2 && data[0] == (byte)'B' && data[1] == (byte)'M')
                return "bmp";

            return "png";
        }

        private static string Sanitize(string versionName)
        {
            if (string.IsNullOrEmpty(versionName)) return null;

            string safe = versionName.Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
                safe = safe.Replace(c, '_');

            return safe;
        }
    }
}
