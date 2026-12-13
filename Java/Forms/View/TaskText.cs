using System;
using System.Collections.Generic;
using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 任务栏文案：把安装器里写死的英文阶段名 / 状态名翻成当前界面语言。
    /// 缺翻译时原样返回英文，不影响功能。
    /// </summary>
    public static class TaskText
    {
        /// <summary>安装器阶段名（英文）→ 资源键。</summary>
        private static readonly Dictionary<string, string> StageKeys =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // 原版
            { "Fetch version manifest", "Task.Stage.FetchManifest" },
            { "Download version JSON", "Task.Stage.VersionJson" },
            { "Download client.jar", "Task.Stage.ClientJar" },
            { "Download asset index", "Task.Stage.AssetIndex" },
            { "Download log config", "Task.Stage.LogConfig" },
            { "Download libraries", "Task.Stage.Libraries" },
            { "Download assets", "Task.Stage.Assets" },
            { "Build virtual assets", "Task.Stage.VirtualAssets" },

            // Forge / NeoForge
            { "Download Forge installer", "Task.Stage.DownloadForgeInstaller" },
            { "Parse Forge installer", "Task.Stage.ParseForgeInstaller" },
            { "Download Forge libraries", "Task.Stage.DownloadForgeLibraries" },
            { "Run Forge processors", "Task.Stage.RunForgeProcessors" },
            { "Download NeoForge installer", "Task.Stage.DownloadNeoForgeInstaller" },
            { "Parse NeoForge installer", "Task.Stage.ParseNeoForgeInstaller" },
            { "Download NeoForge libraries", "Task.Stage.DownloadNeoForgeLibraries" },
            { "Run NeoForge processors", "Task.Stage.RunNeoForgeProcessors" },

            // Fabric / LegacyFabric / Quilt
            { "Fetch loader profile", "Task.Stage.FetchLoaderProfile" },
            { "Download loader libraries", "Task.Stage.DownloadLoaderLibraries" },
            { "Copy client.jar", "Task.Stage.CopyClientJar" },
            { "Fetch LegacyFabric profile", "Task.Stage.FetchLegacyFabricProfile" },
            { "Download LegacyFabric libraries", "Task.Stage.DownloadLegacyFabricLibraries" },
            { "Fetch Quilt profile", "Task.Stage.FetchQuiltProfile" },
            { "Download Quilt libraries", "Task.Stage.DownloadQuiltLibraries" },

            // LabyMod
            { "Fetch LabyMod manifest", "Task.Stage.FetchLabyModManifest" },
            { "Download LabyMod core", "Task.Stage.DownloadLabyModCore" },
            { "Download LabyMod libraries", "Task.Stage.DownloadLabyModLibraries" },
            { "Download LabyMod assets", "Task.Stage.DownloadLabyModAssets" },

            // OptiFine / LiteLoader
            { "Download OptiFine installer", "Task.Stage.DownloadOptifineInstaller" },
            { "Download OptiFine libraries", "Task.Stage.DownloadOptifineLibraries" },
            { "Run OptiFine installer", "Task.Stage.RunOptifineInstaller" },
            { "Install LiteLoader", "Task.Stage.InstallLiteLoader" },
        };

        /// <summary>把安装器阶段名翻成当前语言；没有对应翻译就原样返回。</summary>
        public static string Stage(string englishName)
        {
            if (string.IsNullOrEmpty(englishName)) return englishName;

            string name = englishName.Trim();

            string key;
            if (!StageKeys.TryGetValue(name, out key)) return name;

            string text = LanguageManager.Get(key);
            return string.Equals(text, key, StringComparison.Ordinal) ? name : text;
        }

        /// <summary>任务组的总体状态文字（进行中 / 完成 / 失败）。</summary>
        public static string Summary(TaskState state)
        {
            switch (state)
            {
                case TaskState.Running: return Get("Task.Status.Running", "Running");
                case TaskState.Success: return Get("Task.Status.Done", "Done");
                case TaskState.Failed: return Get("Task.Status.Failed", "Failed");
                case TaskState.Canceled: return Get("Task.Status.Canceled", "Canceled");
                default: return "";
            }
        }

        /// <summary>取翻译；资源里没有这个键时用 fallback。</summary>
        public static string Get(string key, string fallback)
        {
            string text = LanguageManager.Get(key);
            return string.Equals(text, key, StringComparison.Ordinal) ? fallback : text;
        }

        /// <summary>把 "OK" / "Exists" / "Failed" 这类内部状态词翻成界面语言；其它文字原样返回。</summary>
        public static string StatusValue(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw;

            switch (raw)
            {
                case "OK": return Get("Task.Status.Ok", "OK");
                case "Exists": return Get("Task.Status.Exists", "Exists");
                case "Failed": return Get("Task.Status.Failed", "Failed");
                case "Canceled": return Get("Task.Status.Canceled", "Canceled");
                default: return raw;
            }
        }
    }
}
