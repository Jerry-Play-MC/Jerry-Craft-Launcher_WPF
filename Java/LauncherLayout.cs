using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 某一套目录布局在指定启动器根目录下的实际路径快照。
    /// 布局版本变化时只调整布局定义，业务代码继续按逻辑名称取目录。
    /// </summary>
    public sealed class LauncherLayoutPaths
    {
        public string Root { get; private set; }
        public string JavaRoot { get; private set; }
        public string JavaClient { get; private set; }
        public string JavaServer { get; private set; }
        public string BedrockRoot { get; private set; }
        public string BedrockClient { get; private set; }
        public string BedrockServer { get; private set; }
        public string SettingDirectory { get; private set; }
        public string Logs { get; private set; }
        public string Roles { get; private set; }
        public string JavaRuntime { get; private set; }
        public string Cache { get; private set; }
        public string Natives { get; private set; }
        public string Temp { get; private set; }
        public string AzureCache { get; private set; }
        public string LayoutStateFile { get; private set; }
        public string LayoutJournalFile { get; private set; }

        public LauncherLayoutPaths(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
                throw new ArgumentException("启动器根目录不能为空", "root");

            Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            JavaRoot = Path.Combine(Root, "JavaEdition");
            JavaClient = Path.Combine(JavaRoot, "Client");
            JavaServer = Path.Combine(JavaRoot, "Server");
            BedrockRoot = Path.Combine(Root, "BedrockEdition");
            BedrockClient = Path.Combine(BedrockRoot, "Client");
            BedrockServer = Path.Combine(BedrockRoot, "Server");
            SettingDirectory = Path.Combine(Root, "Launcher Setting");
            Logs = Path.Combine(SettingDirectory, "Logs");
            Roles = Path.Combine(SettingDirectory, "Roles");
            JavaRuntime = Path.Combine(SettingDirectory, "Java");
            Cache = Path.Combine(SettingDirectory, "Cache");
            Natives = Path.Combine(SettingDirectory, "Natives");
            Temp = Path.Combine(SettingDirectory, "Temp");
            AzureCache = Path.Combine(SettingDirectory, "AzureCache");
            LayoutStateFile = Path.Combine(SettingDirectory, "LauncherLayout.json");
            LayoutJournalFile = Path.Combine(SettingDirectory, "LauncherLayoutMigration.json");
        }
    }

    /// <summary>
    /// 启动器唯一的目录布局入口。
    /// 注意：Launcher Setting 是布局版本状态和迁移事务日志的固定锚点，
    /// 后续迁移不得移动该目录；迁移只调整 Java/Bedrock 等业务数据目录。
    /// </summary>
    public static class LauncherLayout
    {
        /// <summary>没有任何布局状态文件时，视为最初的目录布局。</summary>
        public const int BaselineVersion = 1;

        /// <summary>当前启动器代码期望的目录布局版本。</summary>
        public const int CurrentVersion = 2;

        public static readonly LauncherLayoutPaths Current =
            new LauncherLayoutPaths(AppDomain.CurrentDomain.BaseDirectory);

        public static LauncherLayoutPaths ForRoot(string root)
        {
            return new LauncherLayoutPaths(root);
        }

        /// <summary>迁移完成后创建当前布局的四个业务目录，方便用户直接找到数据位置。</summary>
        public static void EnsureBusinessDirectories()
        {
            EnsureBusinessDirectories(Current);
        }

        public static void EnsureBusinessDirectories(LauncherLayoutPaths paths)
        {
            if (paths == null) throw new ArgumentNullException("paths");
            string[] directories =
            {
                paths.JavaClient,
                paths.JavaServer,
                paths.BedrockClient,
                paths.BedrockServer,
            };
            foreach (string directory in directories)
                Directory.CreateDirectory(directory);
        }
    }

    public sealed class LauncherLayoutState
    {
        public int LayoutVersion { get; set; }
        public string LastMigration { get; set; }
        public string UpdatedUtc { get; set; }
    }

    public static class LauncherLayoutStateStore
    {
        public static LauncherLayoutState ReadOrBaseline(string stateFile)
        {
            if (string.IsNullOrEmpty(stateFile)) throw new ArgumentException("布局状态文件路径不能为空", "stateFile");
            if (!File.Exists(stateFile))
                return new LauncherLayoutState { LayoutVersion = LauncherLayout.BaselineVersion };

            try
            {
                string json = File.ReadAllText(stateFile);
                var state = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .Deserialize<LauncherLayoutState>(json);
                if (state == null || state.LayoutVersion <= 0)
                    throw new InvalidDataException("布局状态文件内容无效");
                return state;
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("无法读取布局状态文件：" + stateFile, ex);
            }
        }

        public static void Write(string stateFile, LauncherLayoutState state)
        {
            if (string.IsNullOrEmpty(stateFile)) throw new ArgumentException("布局状态文件路径不能为空", "stateFile");
            if (state == null) throw new ArgumentNullException("state");

            string directory = Path.GetDirectoryName(stateFile);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string json = new JavaScriptSerializer().Serialize(state);
            string temporary = stateFile + ".tmp";
            File.WriteAllText(temporary, json, new System.Text.UTF8Encoding(false));
            if (File.Exists(stateFile)) File.Delete(stateFile);
            File.Move(temporary, stateFile);
        }

        public static LauncherLayoutState CreateCurrentState(string migrationId)
        {
            return CreateCurrentState(LauncherLayout.CurrentVersion, migrationId);
        }

        public static LauncherLayoutState CreateCurrentState(int layoutVersion, string migrationId)
        {
            return new LauncherLayoutState
            {
                LayoutVersion = layoutVersion,
                LastMigration = migrationId ?? "",
                UpdatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            };
        }
    }
}
