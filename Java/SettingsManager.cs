using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 启动器设置读写：Launcher Setting\Settings.json
    /// JSON 结构：{ "Game": { "IsolationGameData": false } }
    /// </summary>
    public static class SettingsManager
    {
        private static string _path;
        private static Dictionary<string, object> _root = new Dictionary<string, object>();

        public static event Action SettingsChanged;

        public static void Initialize()
        {
            recordLog(LogLevel.Info, "========== 读取启动器设置 ==========");

            string dir = LauncherLayout.Current.SettingDirectory;
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
                recordLog(LogLevel.Info, "设置目录不存在，已创建: " + dir);
            }

            _path = Path.Combine(dir, "Settings.json");
            Load();
        }

        // ---------- Game.IsolationGameData ----------

        public static bool GetIsolationGameData()
        {
            return ReadBool("Game", "IsolationGameData", false);
        }

        public static void SetIsolationGameData(bool value)
        {
            WriteBool("Game", "IsolationGameData", value);
        }

        // ---------- Launcher.VersionListSource ----------
        // 版本列表数据源："auto"（默认，镜像优先、官方兜底）/ "mirror"（只用国内镜像）/ "official"（只用官方源）

        public static string GetVersionListSource()
        {
            return ReadString("Launcher", "VersionListSource", "auto");
        }

        public static void SetVersionListSource(string value)
        {
            if (string.IsNullOrEmpty(value)) value = "auto";
            WriteString("Launcher", "VersionListSource", value);
        }

        // ---------- 分项下载源优先设置（默认严格按产品要求） ----------
        private static string ReadDownloadSource(string name, string defaultValue)
        {
            string v = ReadString("Download", name, defaultValue);
            if (string.Equals(v, "official", StringComparison.OrdinalIgnoreCase)) return "official";
            if (string.Equals(v, "mirror", StringComparison.OrdinalIgnoreCase)) return "mirror";
            return "auto";
        }
        private static void WriteDownloadSource(string name, string value)
        {
            if (string.IsNullOrEmpty(value)) value = "auto";
            WriteString("Download", name, value);
        }
        public static string GetAssetSource() { return ReadDownloadSource("AssetSource", "auto"); }
        public static void SetAssetSource(string v) { WriteDownloadSource("AssetSource", v); }
        public static string GetLibrarySource() { return ReadDownloadSource("LibrarySource", "auto"); }
        public static void SetLibrarySource(string v) { WriteDownloadSource("LibrarySource", v); }
        public static string GetMinecraftVersionListSource() { return ReadDownloadSource("MinecraftVersionListSource", "auto"); }
        public static void SetMinecraftVersionListSource(string v) { WriteDownloadSource("MinecraftVersionListSource", v); }
        public static string GetLoaderVersionListSource() { return ReadDownloadSource("LoaderVersionListSource", "mirror"); }
        public static void SetLoaderVersionListSource(string v) { WriteDownloadSource("LoaderVersionListSource", v); }
        public static string GetLoaderInstallerSource() { return ReadDownloadSource("LoaderInstallerSource", "mirror"); }
        public static void SetLoaderInstallerSource(string v) { WriteDownloadSource("LoaderInstallerSource", v); }
        public static string GetLoaderLibrarySource() { return ReadDownloadSource("LoaderLibrarySource", "mirror"); }
        public static void SetLoaderLibrarySource(string v) { WriteDownloadSource("LoaderLibrarySource", v); }

        public static int GetDownloadThreadCount()
        {
            int v = ReadInt("Download", "ThreadCount", -1);
            if (v <= 0) v = DrivePerformanceDetector.IsGameDriveHardDisk() ? 16 : 48;
            if (v < 4) v = 4;
            if (v > 128) v = 128;
            return v;
        }
        public static void SetDownloadThreadCount(int value)
        {
            if (value < 4) value = 4;
            if (value > 128) value = 128;
            WriteInt("Download", "ThreadCount", value);
        }
        public static int GetDownloadSegmentSizeKB()
        {
            int v = ReadInt("Download", "SegmentSizeKB", -1);
            if (v <= 0) v = DrivePerformanceDetector.IsGameDriveHardDisk() ? 1024 : 256;
            if (v < 64) v = 64;
            if (v > 4096) v = 4096;
            return v;
        }
        public static void SetDownloadSegmentSizeKB(int value)
        {
            if (value < 64) value = 64;
            if (value > 4096) value = 4096;
            WriteInt("Download", "SegmentSizeKB", value);
        }

        // ---------- Launcher.DarkMode ----------

        public static bool GetDarkMode()
        {
            return ReadBool("Launcher", "DarkMode", false);
        }

        public static void SetDarkMode(bool value)
        {
            WriteBool("Launcher", "DarkMode", value);
        }

        // ---------- Launcher.TempCleanIntervalMinutes ----------
        // 启动器临时目录清理间隔（分钟）：默认 10；-1 表示永不清理

        public static int GetTempCleanInterval()
        {
            int v = ReadInt("Launcher", "TempCleanIntervalMinutes", 10);
            if (v == -1) return -1;
            if (v <= 0) return 10;
            return v;
        }

        public static void SetTempCleanInterval(int minutes)
        {
            if (minutes != -1 && minutes <= 0) minutes = 10;
            WriteInt("Launcher", "TempCleanIntervalMinutes", minutes);
        }

        // ---------- 通用读写 ----------

        private static void Load()
        {
            _root = new Dictionary<string, object>();

            if (!File.Exists(_path))
            {
                recordLog(LogLevel.Info, "设置文件不存在，使用默认设置: " + _path);
                return;
            }

            try
            {
                string json = File.ReadAllText(_path, Encoding.UTF8);
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var parsed = ser.Deserialize<Dictionary<string, object>>(json);

                if (parsed != null)
                {
                    _root = parsed;
                    recordLog(LogLevel.Info, "设置加载成功，共 " + _root.Count + " 个配置段: " + _path);
                }
                else
                {
                    recordLog(LogLevel.Warn, "设置文件解析结果为空，使用默认设置: " + _path);
                }
            }
            catch (Exception ex)
            {
                // 解析失败不抛，降级为默认设置，但要留痕
                recordLog(LogLevel.Error, "设置文件读取/解析失败，使用默认设置: " + ex.Message);
            }
        }

        public static void Save()
        {
            if (string.IsNullOrEmpty(_path))
            {
                recordLog(LogLevel.Warn, "SettingsManager 未初始化，跳过保存");
                return;
            }

            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                string json = ser.Serialize(_root);
                File.WriteAllText(_path, json, new UTF8Encoding(false));
                recordLog(LogLevel.Info, "设置已保存: " + _path);
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "设置保存失败: " + ex.Message);
            }
        }

        private static int ReadInt(string section, string key, int def)
        {
            var sec = JsonHelper.GetObject(_root, section);
            if (sec == null) return def;
            return JsonHelper.GetInt(sec, key, def);
        }

        private static void WriteInt(string section, string key, int value)
        {
            var sec = JsonHelper.GetObject(_root, section);
            if (sec == null)
            {
                sec = new Dictionary<string, object>();
                _root[section] = sec;
            }

            recordLog(LogLevel.Info, "修改设置: " + section + "." + key + " = " + value);

            sec[key] = value;
            Save();
            RaiseChanged();
        }

        private static bool ReadBool(string section, string key, bool def)
        {
            var sec = JsonHelper.GetObject(_root, section);
            if (sec == null) return def;
            return JsonHelper.GetBool(sec, key, def);
        }

        private static void WriteBool(string section, string key, bool value)
        {
            var sec = JsonHelper.GetObject(_root, section);
            if (sec == null)
            {
                sec = new Dictionary<string, object>();
                _root[section] = sec;
            }

            recordLog(LogLevel.Info, "修改设置: " + section + "." + key + " = " + value);

            sec[key] = value;
            Save();
            RaiseChanged();
        }

        private static void RaiseChanged()
        {
            var h = SettingsChanged;
            if (h == null) return;

            try
            {
                h();
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "SettingsChanged 订阅者异常: " + ex.Message);
                throw;
            }
        }

        // ---------- Launcher.Language ----------

        public static string GetLanguage()
        {
            return ReadString("Launcher", "Language", null);
        }

        public static void SetLanguage(string value)
        {
            WriteString("Launcher", "Language", value);
        }

        // ---------- 通用 ----------

        private static string ReadString(string section, string key, string def)
        {
            var sec = JsonHelper.GetObject(_root, section);
            if (sec == null) return def;
            var v = JsonHelper.GetString(sec, key);
            return v ?? def;
        }

        private static void WriteString(string section, string key, string value)
        {
            var sec = JsonHelper.GetObject(_root, section);
            if (sec == null)
            {
                sec = new Dictionary<string, object>();
                _root[section] = sec;
            }

            recordLog(LogLevel.Info, "修改设置: " + section + "." + key + " = " + (value ?? "(null)"));

            sec[key] = value;
            Save();
            RaiseChanged();
        }

        public static string GetFont()
        {
            return ReadString("Launcher", "Font", "Default");
        }

        // ---------- Java ----------

        public static List<string> GetJavaPaths()
        {
            var result = new List<string>();

            object rawJava;
            if (!_root.TryGetValue("Java", out rawJava) || rawJava == null)
                return result;

            // 兼容旧结构：Java 直接是数组
            if (!(rawJava is Dictionary<string, object>))
            {
                var seq = rawJava as IEnumerable;
                if (seq != null)
                {
                    foreach (var item in seq)
                    {
                        string s = item as string;
                        if (!string.IsNullOrEmpty(s)) result.Add(s);
                    }
                }
                return result;
            }

            // 新结构：Java.Path 是数组
            var javaSec = rawJava as Dictionary<string, object>;
            object rawPaths;
            if (!javaSec.TryGetValue("Path", out rawPaths) || rawPaths == null)
                return result;

            var pathSeq = rawPaths as IEnumerable;
            if (pathSeq == null) return result;

            foreach (var item in pathSeq)
            {
                string s = item as string;
                if (!string.IsNullOrEmpty(s)) result.Add(s);
            }
            return result;
        }

        public static void SetJavaPaths(List<string> paths)
        {
            var javaSec = JsonHelper.GetObject(_root, "Java");
            if (javaSec == null)
            {
                javaSec = new Dictionary<string, object>();
                _root["Java"] = javaSec;
            }

            var arr = new ArrayList();
            if (paths != null)
                foreach (var p in paths)
                    arr.Add(p);

            recordLog(LogLevel.Info, "修改设置: Java.Path（共 " + arr.Count + " 项）");
            javaSec["Path"] = arr;
            Save();
            RaiseChanged();
        }

        public static string GetJavaUse()
        {
            var javaSec = JsonHelper.GetObject(_root, "Java");
            if (javaSec == null) return "auto";

            var v = JsonHelper.GetString(javaSec, "use");
            return string.IsNullOrEmpty(v) ? "auto" : v;
        }

        public static void SetJavaUse(string value)
        {
            if (string.IsNullOrEmpty(value)) value = "auto";

            var javaSec = JsonHelper.GetObject(_root, "Java");
            if (javaSec == null)
            {
                javaSec = new Dictionary<string, object>();
                _root["Java"] = javaSec;
            }

            recordLog(LogLevel.Info, "修改设置: Java.use = " + value);
            javaSec["use"] = value;
            Save();
            RaiseChanged();
        }

        public static void SetFont(string value)
        {
            WriteString("Launcher", "Font", value);
        }

        // ---------- Game 游戏启动设置 ----------

        public static string GetExtraJvmArgs()
        {
            return ReadString("Game", "ExtraJvmArgs", "");
        }

        public static void SetExtraJvmArgs(string value)
        {
            WriteString("Game", "ExtraJvmArgs", value ?? "");
        }

        public static string GetProcessPriority()
        {
            return ReadString("Game", "ProcessPriority", "normal");
        }

        public static void SetProcessPriority(string value)
        {
            if (string.IsNullOrEmpty(value)) value = "normal";
            WriteString("Game", "ProcessPriority", value);
        }

        public static bool GetAutoSetLanguage()
        {
            return ReadBool("Game", "AutoSetLanguage", true);
        }

        public static void SetAutoSetLanguage(bool value)
        {
            WriteBool("Game", "AutoSetLanguage", value);
        }

        public static bool GetCompressGameAssets()
        {
            return ReadBool("Game", "CompressGameAssets", false);
        }

        public static void SetCompressGameAssets(bool value)
        {
            WriteBool("Game", "CompressGameAssets", value);
        }

        /// <summary>启动时是否跳过 libraries/assets 的文件资源完整性检查。</summary>
        public static bool GetSkipFileIntegrityCheck()
        {
            return ReadBool("Game", "SkipFileIntegrityCheck", false);
        }

        public static void SetSkipFileIntegrityCheck(bool value)
        {
            WriteBool("Game", "SkipFileIntegrityCheck", value);
        }

        /// <summary>检查文件时是否跳过 SHA-1 校验（仍检查文件存在与大小）。</summary>
        public static bool GetSkipFileSha1Check()
        {
            // 机械硬盘默认跳过已有文件的 SHA-1 全量复算（仍检查存在与大小），
            // 新下载文件仍会做 SHA-1 校验；用户显式保存过该选项时以保存值为准。
            return ReadBool("Game", "SkipFileSha1Check",
                DrivePerformanceDetector.IsGameDriveHardDisk());
        }

        public static void SetSkipFileSha1Check(bool value)
        {
            WriteBool("Game", "SkipFileSha1Check", value);
        }

        public static int GetWindowWidth()
        {
            int v = ReadInt("Game", "WindowWidth", 854);
            return v > 0 ? v : 854;
        }

        public static void SetWindowWidth(int value)
        {
            if (value <= 0) value = 854;
            WriteInt("Game", "WindowWidth", value);
        }

        public static int GetWindowHeight()
        {
            int v = ReadInt("Game", "WindowHeight", 480);
            return v > 0 ? v : 480;
        }

        public static void SetWindowHeight(int value)
        {
            if (value <= 0) value = 480;
            WriteInt("Game", "WindowHeight", value);
        }

        // ---------- Game.CurrentVersion ----------

        /// <summary>
        /// 上次选择的默认版本。没设置过返回 null。
        /// </summary>
        public static string GetCurrentVersion()
        {
            return ReadString("Game", "CurrentVersion", null);
        }

        /// <summary>
        /// 持久化默认版本。<paramref name="value"/> 为 null 时表示"无选中版本"。
        /// </summary>
        public static void SetCurrentVersion(string value)
        {
            WriteString("Game", "CurrentVersion", value);
        }

        // ---------- 基岩版 ----------

        /// <summary>主界面当前选择的版本类型："Java" 或 "Bedrock"。</summary>
        public static string GetCurrentEdition()
        {
            return ReadString("Game", "CurrentEdition", "Java");
        }

        public static void SetCurrentEdition(string value)
        {
            WriteString("Game", "CurrentEdition",
                string.Equals(value, "Bedrock", StringComparison.OrdinalIgnoreCase) ? "Bedrock" : "Java");
        }

        public static string GetCurrentBedrockInstancePath()
        {
            return ReadString("Game", "CurrentBedrockInstancePath", null);
        }

        public static void SetCurrentBedrockInstancePath(string value)
        {
            WriteString("Game", "CurrentBedrockInstancePath", value);
        }

        public static string GetBedrockIsolationPolicy()
        {
            return ReadString("Game", "BedrockIsolationPolicy", "Independence");
        }

        public static void SetBedrockIsolationPolicy(string value)
        {
            switch ((value ?? string.Empty).ToLowerInvariant())
            {
                case "none":
                case "native":
                    value = "Native";
                    break;
                case "shares":
                    value = "Shares";
                    break;
                case "portal":
                    value = "Portal";
                    break;
                default:
                    value = "Independence";
                    break;
            }
            WriteString("Game", "BedrockIsolationPolicy", value);
        }
    }
}
