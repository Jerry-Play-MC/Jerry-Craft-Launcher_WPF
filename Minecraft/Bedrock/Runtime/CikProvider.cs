using System;
using System.Collections.Generic;
using System.IO;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// CIK 来源解析。优先级：
    ///   1. 调用方显式传入（命令行 --cik / API 参数）
    ///   2. 环境变量 JERRYCRAFT_GDK_CIK（临时覆盖），其次 PRE_MC_KEY / REL_MC_KEY（与 Portal 同名）
    ///   3. 程序目录或工作目录下的 keys.local.txt（"PRE_MC_KEY=..."/"REL_MC_KEY=..." 两行）
    ///   4. 都没有 → 返回 null，由调用方给出明确错误
    ///
    /// 之所以不把 48 字节直接写死进源码：这玩意跟版本强绑定、随时可能换，
    /// 放在外部文件里换 key 不用重编译，也便于把密钥排除在版本库之外。
    /// </summary>
    public static class CikProvider
    {
        public const string FileName = "keys.local.txt";
        public const string OverrideEnvironmentVariable = "JERRYCRAFT_GDK_CIK";
        public const string PreviewEnvironmentVariable = "PRE_MC_KEY";
        public const string ReleaseEnvironmentVariable = "REL_MC_KEY";

        public static Cik Resolve(bool preview, string explicitHex, string searchDirectory, ILog log = null)
        {
            log = log ?? NullLog.Instance;

            if (!string.IsNullOrWhiteSpace(explicitHex))
                return Cik.FromHex(explicitHex);

            string overrideValue = ReadEnvironment(OverrideEnvironmentVariable);
            if (!string.IsNullOrEmpty(overrideValue))
            {
                log.Info("使用环境变量 " + OverrideEnvironmentVariable + " 中的 CIK");
                return Cik.FromHex(overrideValue);
            }

            string channelVariable = preview ? PreviewEnvironmentVariable : ReleaseEnvironmentVariable;
            string channelValue = ReadEnvironment(channelVariable);
            if (!string.IsNullOrEmpty(channelValue))
            {
                log.Info("使用环境变量 " + channelVariable + " 中的 CIK");
                return Cik.FromHex(channelValue);
            }

            var file = FindFile(searchDirectory);
            if (file != null)
            {
                var map = ReadFile(file);
                string key;
                if (map.TryGetValue(OverrideEnvironmentVariable, out key) && !string.IsNullOrEmpty(key))
                {
                    log.Info("使用 " + file + " 中的 CIK");
                    return Cik.FromHex(key);
                }
                if (map.TryGetValue(channelVariable, out key) && !string.IsNullOrEmpty(key))
                {
                    log.Info("使用 " + file + " 中的 " + channelVariable);
                    return Cik.FromHex(key);
                }
            }

            return null;
        }

        private static string ReadEnvironment(string name)
        {
            string value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(value) ? null : value.Trim();
        }

        private static string FindFile(string searchDirectory)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrEmpty(searchDirectory))
                candidates.Add(Path.Combine(searchDirectory, FileName));

            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDirectory))
                candidates.Add(Path.Combine(baseDirectory, FileName));

            // 发布版只允许显式传入、环境变量、程序目录或调用方指定目录，避免从当前工作目录
            // 意外读到开发机上的临时密钥文件。

            foreach (string candidate in candidates)
            {
                try
                {
                    if (File.Exists(candidate)) return candidate;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            return null;
        }

        private static Dictionary<string, string> ReadFile(string path)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#') continue;

                int separator = line.IndexOf('=');
                if (separator <= 0) continue;

                string name = line.Substring(0, separator).Trim();
                string value = line.Substring(separator + 1).Trim();
                if (value.Length > 0) result[name] = value;
            }
            return result;
        }
    }
}
