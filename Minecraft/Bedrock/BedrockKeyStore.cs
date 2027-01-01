using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using JerryCraft.Bedrock.Gdk;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 基岩版 CIK 的本地保护存储。
    ///
    /// 密钥不放在源码目录、不复制进构建输出，也不写进普通 JSON：
    /// 由 Windows DPAPI（CurrentUser）加密后保存到 %LOCALAPPDATA%\JerryCraft\Launcher\Secrets\bedrock-cik.dat。
    /// 公开构建默认不带任何密钥；用户可在设置中导入自己有权使用的 keys.local.txt。
    /// 环境变量优先于这里保存的密钥。
    /// </summary>
    public static class BedrockKeyStore
    {
        private const string EntropyText = "JerryCraft.Launcher.Bedrock.Cik.v1";

        private sealed class KeyDocument
        {
            public string Release { get; set; }
            public string Preview { get; set; }
        }

        public static string StoreDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(root))
                    root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Launcher Setting");
                return Path.Combine(root, "JerryCraft", "Launcher", "Secrets");
            }
        }

        public static string StorePath
        {
            get { return Path.Combine(StoreDirectory, "bedrock-cik.dat"); }
        }

        public static bool HasStoredKey(bool preview)
        {
            string hex;
            return TryReadKey(preview, null, out hex);
        }

        public static bool HasEnvironmentKey(bool preview)
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(CikProvider.OverrideEnvironmentVariable)))
                return true;
            return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(
                preview ? CikProvider.PreviewEnvironmentVariable : CikProvider.ReleaseEnvironmentVariable));
        }

        /// <summary>
        /// 供 CikProvider 使用的显式十六进制密钥。环境变量存在时返回 null，
        /// 让 CikProvider 自己按原有优先级读取环境变量。
        /// </summary>
        public static string ResolveExplicitHex(bool preview, ILog log)
        {
            if (HasEnvironmentKey(preview)) return null;
            string hex;
            if (TryReadKey(preview, log, out hex)) return hex;
            return null;
        }

        /// <summary>把 keys.local.txt 导入 DPAPI 存储。只接受密钥，不复制源文件。</summary>
        public static bool ImportFile(string path, ILog log, out string message)
        {
            message = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                message = "找不到密钥文件。";
                return false;
            }

            try
            {
                var parsed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string rawLine in File.ReadAllLines(path))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    int separator = line.IndexOf('=');
                    if (separator <= 0) continue;
                    string name = line.Substring(0, separator).Trim();
                    string value = line.Substring(separator + 1).Trim();
                    if (value.Length > 0) parsed[name] = value;
                }

                string release;
                string preview;
                parsed.TryGetValue(CikProvider.ReleaseEnvironmentVariable, out release);
                parsed.TryGetValue(CikProvider.PreviewEnvironmentVariable, out preview);

                bool hasRelease = ValidateKey(release, "正式版");
                bool hasPreview = ValidateKey(preview, "预览版");
                if (!hasRelease && !hasPreview)
                {
                    message = "文件中没有可用的 REL_MC_KEY 或 PRE_MC_KEY（必须是 96 位十六进制）。";
                    return false;
                }

                string existingRelease = null;
                string existingPreview = null;
                KeyDocument document = ReadProtectedDocument();
                if (document != null)
                {
                    existingRelease = document.Release;
                    existingPreview = document.Preview;
                }

                string nextRelease = hasRelease ? release : existingRelease;
                string nextPreview = hasPreview ? preview : existingPreview;
                WriteDocument(new KeyDocument { Release = nextRelease, Preview = nextPreview });

                var imported = new List<string>();
                if (hasRelease) imported.Add("正式版");
                if (hasPreview) imported.Add("预览版");
                message = "已安全导入：" + string.Join("、", imported.ToArray()) +
                          "。密钥已由当前 Windows 用户的 DPAPI 保护，不会写入项目目录或构建输出。";
                return true;
            }
            catch (Exception ex)
            {
                message = "导入密钥失败：" + ex.Message;
                if (log != null) log.Error(message);
                return false;
            }
        }

        public static void ClearStoredKeys()
        {
            try
            {
                if (File.Exists(StorePath)) File.Delete(StorePath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static bool ValidateKey(string hex, string label)
        {
            if (string.IsNullOrWhiteSpace(hex)) return true; // 单通道文件可只有一把
            try
            {
                Cik.FromHex(hex.Trim());
                return true;
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(label + "密钥格式无效：" + ex.Message);
            }
        }

        private static bool TryReadKey(bool preview, ILog log, out string hex)
        {
            hex = null;
            try
            {
                if (!File.Exists(StorePath)) return false;
                KeyDocument document = ReadProtectedDocument();
                if (document == null) return false;
                hex = preview ? document.Preview : document.Release;
                if (string.IsNullOrWhiteSpace(hex))
                {
                    hex = null;
                    return false;
                }
                Cik.FromHex(hex);
                return true;
            }
            catch (Exception ex)
            {
                hex = null;
                if (log != null) log.Warn("读取本地保护密钥失败：" + ex.Message);
                return false;
            }
        }

        private static KeyDocument ReadProtectedDocument()
        {
            if (!File.Exists(StorePath)) return null;
            byte[] encrypted = File.ReadAllBytes(StorePath);
            byte[] plain = ProtectedData.Unprotect(encrypted, Entropy(), DataProtectionScope.CurrentUser);
            try
            {
                var document = new KeyDocument();
                foreach (string line in Encoding.UTF8.GetString(plain)
                             .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.IndexOf('=');
                    if (separator <= 0) continue;
                    string name = line.Substring(0, separator).Trim();
                    string value = line.Substring(separator + 1).Trim();
                    if (string.Equals(name, "Release", StringComparison.OrdinalIgnoreCase))
                        document.Release = value;
                    else if (string.Equals(name, "Preview", StringComparison.OrdinalIgnoreCase))
                        document.Preview = value;
                }
                return document;
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        private static void WriteDocument(KeyDocument document)
        {
            Directory.CreateDirectory(StoreDirectory);
            string text = "Release=" + (document.Release ?? string.Empty) + "\n" +
                          "Preview=" + (document.Preview ?? string.Empty) + "\n";
            byte[] plain = Encoding.UTF8.GetBytes(text);
            try
            {
                byte[] encrypted = ProtectedData.Protect(plain, Entropy(), DataProtectionScope.CurrentUser);
                string temporary = StorePath + ".tmp";
                File.WriteAllBytes(temporary, encrypted);
                if (File.Exists(StorePath)) File.Delete(StorePath);
                File.Move(temporary, StorePath);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        private static byte[] Entropy()
        {
            return Encoding.UTF8.GetBytes(EntropyText);
        }
    }
}
