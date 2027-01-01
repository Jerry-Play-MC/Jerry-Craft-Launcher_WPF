using System;
using System.IO;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 服务端名称与默认目录规则：名称就是 Server 目录下的文件夹名，
    /// 安装界面不再要求用户单独选择服务端根目录。
    /// </summary>
    public static class ServerNameHelper
    {
        /// <summary>按核心/加载器与游戏版本生成默认名称，例如 paper-26.4.1、forge-1.20.1。</summary>
        public static string BuildDefaultName(string core, string version)
        {
            string token = SanitizeNamePart(core);
            if (string.IsNullOrEmpty(token)) token = "server";
            token = token.ToLowerInvariant();

            string ver = (version ?? "").Trim();
            string desired = string.IsNullOrEmpty(ver) ? token + "-server" : token + "-" + ver;
            string result = SanitizeNamePart(desired);
            return string.IsNullOrEmpty(result) ? "server" : result;
        }

        /// <summary>在 Server 目录下为默认名称追加 -2、-3 等序号，避免默认值直接撞上已有实例。</summary>
        public static string MakeUniqueServerName(string baseServerDir, string desiredName)
        {
            string name = SanitizeNamePart(desiredName);
            if (string.IsNullOrEmpty(name)) name = "server";

            string root = string.IsNullOrEmpty(baseServerDir)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Server")
                : baseServerDir;

            string candidate = name;
            int suffix = 2;
            while (Directory.Exists(Path.Combine(root, candidate)) ||
                   File.Exists(Path.Combine(root, candidate)))
            {
                candidate = name + "-" + suffix;
                suffix++;
            }
            return candidate;
        }

        private static string SanitizeNamePart(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";

            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = value.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0)
                    chars[i] = '-';
            }

            string result = new string(chars).Trim().TrimEnd('.');
            if (result == "." || result == "..") return "";
            return result;
        }
    }
}
