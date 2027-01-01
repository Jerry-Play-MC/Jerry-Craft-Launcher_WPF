using System;
using System.IO;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class AppConfig
    {
        /// <summary>
        /// Java 游戏目录。由统一目录布局决定，当前为 exe 同级的 JavaEdition\Client。
        /// </summary>
        public string GameDir { get; set; } = LauncherLayout.Current.JavaClient;

        /// <summary>
        /// Java 基准目录。可传父目录（下面有多个 jdk-xxx 子文件夹），
        /// 也可传 Java home 本身（根目录直接有 bin\java.exe）。
        /// </summary>
        public string JavaBaseDir { get; set; } = @"C:\Program Files\Java";

        /// <summary>
        /// 当前选中的版本名，对应 Java 客户端目录下 versions 的文件夹名。
        /// </summary>
        public string CurrentVersion { get; set; }

        /// <summary>
        /// 是否开启版本隔离（仅 client 有效）。
        /// </summary>
        public bool Isolated { get; set; } = false;
    }
}
