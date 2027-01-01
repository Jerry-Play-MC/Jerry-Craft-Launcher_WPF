using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>服务端实例的运行类型。插件服、Mod 服在同一实例中互斥。</summary>
    public enum ServerKind
    {
        Unknown,
        Vanilla,
        Plugin,
        Mod,
        Mixed,
    }

    public sealed class ServerKindDetection
    {
        public ServerKind Kind { get; set; }
        public bool HasPluginMarkers { get; set; }
        public bool HasModMarkers { get; set; }
        public string PluginDetail { get; set; }
        public string ModDetail { get; set; }
        public string Detail { get; set; }

        public bool IsPlugin { get { return Kind == ServerKind.Plugin; } }
        public bool IsMod { get { return Kind == ServerKind.Mod; } }
        public bool IsMixed { get { return Kind == ServerKind.Mixed; } }
    }

    /// <summary>
    /// 根据服务端根目录中的实际文件识别类型。
    /// Mod 服看 Fabric/Quilt 启动 jar、Forge/NeoForge 的 run.bat 和 libraries；
    /// 插件服看 plugins、Bukkit/Spigot/Paper 配置，以及 server.jar 中的 Paper/Spigot 特征。
    /// </summary>
    public static class ServerKindDetector
    {
        private sealed class JarKindCacheEntry
        {
            public long Length { get; set; }
            public long LastWriteTicks { get; set; }
            public string Detail { get; set; }
        }

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, JarKindCacheEntry> JarKindCache =
            new Dictionary<string, JarKindCacheEntry>(StringComparer.OrdinalIgnoreCase);

        public static ServerKindDetection Detect(string folder)
        {
            var result = new ServerKindDetection
            {
                Kind = ServerKind.Unknown,
                PluginDetail = "",
                ModDetail = "",
                Detail = "",
            };
            if (string.IsNullOrEmpty(folder)) return result;

            try
            {
                if (!Directory.Exists(folder))
                {
                    result.Kind = ServerKind.Unknown;
                    return result;
                }

                string[] pluginMarkerFiles =
                {
                    "bukkit.yml", "spigot.yml", "paper.yml",
                    "config\\paper-global.yml", "config\\paper-world-defaults.yml",
                };
                bool hasPluginMarkers = Directory.Exists(Path.Combine(folder, "plugins"));
                if (!hasPluginMarkers)
                {
                    foreach (string relative in pluginMarkerFiles)
                    {
                        if (File.Exists(Path.Combine(folder, relative)))
                        {
                            hasPluginMarkers = true;
                            break;
                        }
                    }
                }

                string jarDetail = ReadPluginDetailFromJar(Path.Combine(folder, "server.jar"));
                if (!string.IsNullOrEmpty(jarDetail))
                {
                    hasPluginMarkers = true;
                }
                else if (hasPluginMarkers)
                {
                    jarDetail = "Bukkit/Spigot";
                }

                bool hasForge = false;
                bool hasNeoForge = false;
                bool hasFabric = false;
                bool hasQuilt = false;

                string libraries = Path.Combine(folder, "libraries");
                if (Directory.Exists(Path.Combine(libraries, "net", "minecraftforge", "forge")))
                    hasForge = true;
                if (Directory.Exists(Path.Combine(libraries, "net", "neoforged", "neoforge")) ||
                    Directory.Exists(Path.Combine(libraries, "net", "neoforged", "forge")))
                    hasNeoForge = true;
                if (Directory.Exists(Path.Combine(libraries, "net", "fabricmc", "fabric-loader")))
                    hasFabric = true;
                if (Directory.Exists(Path.Combine(libraries, "org", "quiltmc", "quilt-loader")))
                    hasQuilt = true;

                if (File.Exists(Path.Combine(folder, "fabric-server-launch.jar")))
                    hasFabric = true;
                if (File.Exists(Path.Combine(folder, "quilt-server-launch.jar")))
                    hasQuilt = true;

                string runBat = Path.Combine(folder, "run.bat");
                if (File.Exists(runBat))
                {
                    try
                    {
                        string content = File.ReadAllText(runBat);
                        bool usesJvmArgs = content.IndexOf("user_jvm_args.txt",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                        if (usesJvmArgs)
                        {
                            if (content.IndexOf("neoforged", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                content.IndexOf("neoforge", StringComparison.OrdinalIgnoreCase) >= 0)
                                hasNeoForge = true;
                            if (content.IndexOf("minecraftforge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                content.IndexOf("forge-", StringComparison.OrdinalIgnoreCase) >= 0)
                                hasForge = true;
                        }
                    }
                    catch
                    {
                        // 启动脚本暂时无法读取时，仍按其他文件特征判断。
                    }
                }

                var modDetails = new List<string>();
                if (hasForge) modDetails.Add("Forge");
                if (hasNeoForge) modDetails.Add("NeoForge");
                if (hasFabric) modDetails.Add("Fabric");
                if (hasQuilt) modDetails.Add("Quilt");
                bool hasModMarkers = modDetails.Count > 0;

                result.HasPluginMarkers = hasPluginMarkers;
                result.HasModMarkers = hasModMarkers;
                result.PluginDetail = hasPluginMarkers ? jarDetail : "";
                result.ModDetail = string.Join(" / ", modDetails.ToArray());

                if (hasPluginMarkers && hasModMarkers)
                {
                    result.Kind = ServerKind.Mixed;
                    result.Detail = result.ModDetail + " + " + result.PluginDetail;
                }
                else if (hasPluginMarkers)
                {
                    result.Kind = ServerKind.Plugin;
                    result.Detail = result.PluginDetail;
                }
                else if (hasModMarkers)
                {
                    result.Kind = ServerKind.Mod;
                    result.Detail = result.ModDetail;
                }
                else
                {
                    result.Kind = ServerKind.Vanilla;
                    result.Detail = "";
                }
            }
            catch
            {
                result.Kind = ServerKind.Unknown;
            }

            return result;
        }

        /// <summary>
        /// 只读取 server.jar 的中央目录和清单，不加载类。结果按文件大小和修改时间缓存，
        /// 避免扫描器每两秒重复打开几十 MB 的核心 jar。
        /// </summary>
        private static string ReadPluginDetailFromJar(string jarPath)
        {
            if (string.IsNullOrEmpty(jarPath)) return "";

            try
            {
                if (!File.Exists(jarPath)) return "";
                var info = new FileInfo(jarPath);
                long length = info.Length;
                long ticks = info.LastWriteTimeUtc.Ticks;

                lock (CacheLock)
                {
                    JarKindCacheEntry cached;
                    if (JarKindCache.TryGetValue(jarPath, out cached) &&
                        cached.Length == length && cached.LastWriteTicks == ticks)
                        return cached.Detail ?? "";
                }

                string detail = "";
                var spigotFound = false;

                using (var stream = new FileStream(jarPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, false))
                {
                    var manifest = archive.GetEntry("META-INF/MANIFEST.MF");
                    if (manifest != null)
                    {
                        using (Stream manifestStream = manifest.Open())
                        using (var reader = new StreamReader(manifestStream, Encoding.UTF8))
                        {
                            string line;
                            while ((line = reader.ReadLine()) != null)
                            {
                                if (line.StartsWith("Main-Class:", StringComparison.OrdinalIgnoreCase))
                                {
                                    string mainClass = line.Substring("Main-Class:".Length).Trim();
                                    if (mainClass.IndexOf("paperclip", StringComparison.OrdinalIgnoreCase) >= 0)
                                        detail = "Paper";
                                }
                            }
                        }
                    }

                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string name = entry.FullName.Replace('\\', '/');
                        if (name.StartsWith("io/papermc/paperclip/", StringComparison.OrdinalIgnoreCase) ||
                            name.StartsWith("com/destroystokyo/paperclip/", StringComparison.OrdinalIgnoreCase) ||
                            name.StartsWith("io/papermc/paper/", StringComparison.OrdinalIgnoreCase))
                        {
                            detail = "Paper";
                        }
                        else if (name.StartsWith("org/spigotmc/", StringComparison.OrdinalIgnoreCase) ||
                                 name.StartsWith("org/bukkit/craftbukkit/", StringComparison.OrdinalIgnoreCase))
                        {
                            spigotFound = true;
                        }
                    }
                }

                if (detail != "Paper" && spigotFound) detail = "Spigot";

                lock (CacheLock)
                {
                    if (JarKindCache.Count > 512) JarKindCache.Clear();
                    JarKindCache[jarPath] = new JarKindCacheEntry
                    {
                        Length = length,
                        LastWriteTicks = ticks,
                        Detail = detail,
                    };
                }
                return detail;
            }
            catch
            {
                // 非法 jar、文件被占用等情况不影响目录中其他分类特征。
                return "";
            }
        }
    }
}
