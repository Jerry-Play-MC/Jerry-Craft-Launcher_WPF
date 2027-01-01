using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace JerryCraft.Bedrock.Gdk
{
    public enum BedrockBuildType
    {
        GDK,
        UWP
    }

    public enum BedrockReleaseType
    {
        Release,
        Preview,
        Beta
    }

    /// <summary>
    /// 一个可安装的基岩版版本。Id 与 Portal 的目录名一致（例如 1.21.12021），
    /// DisplayName 是版本库里的可读键（例如 1.21.120.21）。
    /// </summary>
    public sealed class BedrockVersion
    {
        public BedrockVersion(string id, string displayName, DateTime releaseTime,
            BedrockReleaseType releaseType, BedrockBuildType buildType)
        {
            Id = id;
            DisplayName = string.IsNullOrEmpty(displayName) ? id : displayName;
            ReleaseTime = releaseTime;
            ReleaseType = releaseType;
            BuildType = buildType;
        }

        public string Id { get; private set; }
        public string DisplayName { get; private set; }
        public DateTime ReleaseTime { get; private set; }
        public BedrockReleaseType ReleaseType { get; private set; }
        public BedrockBuildType BuildType { get; private set; }

        /// <summary>x64 变体的直链（来自 MetaData）。</summary>
        public string PackageUrl { get; internal set; }

        /// <summary>x64 变体的 MD5（32 位十六进制，小写）。</summary>
        public string PackageMd5 { get; internal set; }

        public bool IsPreview { get { return ReleaseType == BedrockReleaseType.Preview; } }
        public string BuildLabel { get { return BuildType.ToString(); } }

        public override string ToString()
        {
            return DisplayName + " (" + Id + ", " + BuildType + ", " + ReleaseType + ", " +
                   ReleaseTime.ToString("yyyy-MM-dd") + ")";
        }
    }

    /// <summary>
    /// 版本库客户端。数据来源 https://data.mcappx.com/v2/bedrock.json。
    ///
    /// 数据形状（2026-12 实测）：
    /// {
    ///   "CreationTime": "2026-12-11T14:39:20+00:00",
    ///   "From_mcappx.com": {
    ///      "1.21.120.21": { "Type":"Preview", "BuildType":"GDK", "ID":"1.21.12021",
    ///                       "Date":"2025-09-09",
    ///                       "Variations":[{"Arch":"x64","ArchivalStatus":3,"OSbuild":"18362",
    ///                                      "MetaData":["http://assets1.xboxlive.cn/..."],
    ///                                      "MD5":"36b5..."}] },
    ///      ...
    ///   }
    /// }
    /// 解析时对顶层多一层分组对象做容错（Portal 同样用 ExtensionData 逐个展开）。
    /// </summary>
    public sealed class VersionCatalog
    {
        private static readonly SemaphoreSlim LoadGate = new SemaphoreSlim(1, 1);
        private static IList<BedrockVersion> _cache;

        private readonly HttpClient _client;

        public VersionCatalog(HttpClient client)
        {
            _client = client ?? Net.CreateClient();
        }

        public async Task<IList<BedrockVersion>> GetVersionsAsync(bool refresh, CancellationToken cancellationToken)
        {
            if (!refresh && _cache != null) return _cache;

            await LoadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!refresh && _cache != null) return _cache;

                using (var request = new HttpRequestMessage(HttpMethod.Get, BedrockConstants.VersionDatabaseUrl))
                {
                    request.Headers.UserAgent.ParseAdd(BedrockConstants.VersionDatabaseUserAgent);
                    using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead,
                               cancellationToken).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        _cache = ParseVersionDatabase(json);
                        return _cache;
                    }
                }
            }
            finally
            {
                LoadGate.Release();
            }
        }

        /// <summary>把版本库 JSON 转成 GDK 版本列表（x64 且带下载地址）。</summary>
        public static IList<BedrockVersion> ParseVersionDatabase(string json)
        {
            var root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new FormatException("版本库根节点不是 JSON 对象");

            var result = new List<BedrockVersion>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var groupEntry in root)
            {
                var group = groupEntry.Value as Dictionary<string, object>;
                if (group == null) continue; // CreationTime 之类

                foreach (var buildEntry in group)
                {
                    var build = buildEntry.Value as Dictionary<string, object>;
                    if (build == null) continue;
                    if (!build.ContainsKey("Variations")) continue; // 只认真正的构建节点

                    string id = GetString(build, "ID");
                    string buildTypeText = GetString(build, "BuildType");
                    string typeText = GetString(build, "Type");
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(buildTypeText)) continue;

                    BedrockBuildType buildType;
                    if (!TryParseBuildType(buildTypeText, out buildType)) continue;
                    if (buildType != BedrockBuildType.GDK) continue; // 本工程只做 GDK

                    BedrockReleaseType releaseType = ParseReleaseType(typeText);
                    if (releaseType == BedrockReleaseType.Beta) continue;

                    var variation = FindUsableX64Variation(build);
                    if (variation == null) continue;

                    string dedupeKey = id + "|" + buildType + "|" + releaseType;
                    if (!seen.Add(dedupeKey)) continue;

                    var version = new BedrockVersion(id, buildEntry.Key, ParseDate(GetString(build, "Date")),
                        releaseType, buildType)
                    {
                        PackageUrl = variation.Value.Value,
                        PackageMd5 = GetString(variation.Value.Key, "MD5")
                    };
                    result.Add(version);
                }
            }

            return result
                .OrderByDescending(v => v.ReleaseTime)
                .ThenByDescending(v => ParseVersion(v.Id))
                .ThenByDescending(v => v.Id, StringComparer.Ordinal)
                .ToList();
        }

        private static KeyValuePair<Dictionary<string, object>, string>? FindUsableX64Variation(
            Dictionary<string, object> build)
        {
            var variations = build.ContainsKey("Variations") ? build["Variations"] as List<object> : null;
            if (variations == null) return null;

            foreach (var item in variations)
            {
                var variation = item as Dictionary<string, object>;
                if (variation == null) continue;
                if (!IsX64(GetString(variation, "Arch"))) continue;

                var metaData = variation.ContainsKey("MetaData") ? variation["MetaData"] as List<object> : null;
                if (metaData == null || metaData.Count == 0) continue;

                string url = metaData[metaData.Count - 1] as string;
                if (string.IsNullOrEmpty(url)) continue;
                if (url.IndexOf("http", StringComparison.OrdinalIgnoreCase) != 0) continue; // 见 README「未实现项」

                return new KeyValuePair<Dictionary<string, object>, string>(variation, url);
            }

            return null;
        }

        private static bool IsX64(string arch)
        {
            if (string.IsNullOrEmpty(arch)) return false;
            return string.Equals(arch, "x64", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(arch, "amd64", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(arch, "x86_64", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryParseBuildType(string text, out BedrockBuildType type)
        {
            if (string.Equals(text, "GDK", StringComparison.OrdinalIgnoreCase)) { type = BedrockBuildType.GDK; return true; }
            if (string.Equals(text, "UWP", StringComparison.OrdinalIgnoreCase)) { type = BedrockBuildType.UWP; return true; }
            type = BedrockBuildType.GDK;
            return false;
        }

        private static BedrockReleaseType ParseReleaseType(string text)
        {
            if (string.Equals(text, "Preview", StringComparison.OrdinalIgnoreCase)) return BedrockReleaseType.Preview;
            if (string.Equals(text, "Beta", StringComparison.OrdinalIgnoreCase)) return BedrockReleaseType.Beta;
            return BedrockReleaseType.Release;
        }

        private static string GetString(Dictionary<string, object> map, string key)
        {
            object value;
            if (!map.TryGetValue(key, out value)) return null;
            var text = value as string;
            return text;
        }

        private static DateTime ParseDate(string text)
        {
            DateTime parsed;
            if (!string.IsNullOrEmpty(text) &&
                DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                return parsed;
            return DateTime.MinValue;
        }

        private static Version ParseVersion(string text)
        {
            Version parsed;
            return Version.TryParse(text, out parsed) ? parsed : new Version();
        }
    }

    /// <summary>统一的 HttpClient 工厂：TLS 1.2、代理、超时。</summary>
    internal static class Net
    {
        private static readonly object Gate = new object();
        private static HttpClient _client;
        private static bool _tlsConfigured;

        public static HttpClient CreateClient()
        {
            lock (Gate)
            {
                if (_client != null) return _client;

                EnsureTls12();
                // 注意两点（实测）：
                //  1. xboxlive CDN 对任何 User-Agent 都返回 403，只有"不带 UA"的请求才给 206。
                //     所以这里不设默认 UA，需要 UA 的请求（例如 MCAPPX 版本库）在请求上单独加。
                //  2. 不开 AutomaticDecompression：MSIXVC 已压缩，透明解压会让 Content-Length 与实际字节数不一致，
                //     既破坏分片偏移，也让 MD5 校验失败。
                var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = true,
                    MaxAutomaticRedirections = 5,
                    AutomaticDecompression = System.Net.DecompressionMethods.None
                };
                var client = new HttpClient(handler);
                client.Timeout = TimeSpan.FromMinutes(30);
                _client = client;
                return client;
            }
        }

        /// <summary>
        /// .NET Framework 4.5 默认只协商到 TLS 1.0，mcappx / xboxlive 都需要 TLS 1.2。
        /// </summary>
        public static void EnsureTls12()
        {
            if (_tlsConfigured) return;
            _tlsConfigured = true;
            try
            {
                const int Tls12Value = 3072;
                System.Net.ServicePointManager.SecurityProtocol =
                    System.Net.ServicePointManager.SecurityProtocol | (System.Net.SecurityProtocolType)Tls12Value;
            }
            catch (NotSupportedException)
            {
                // 极老系统装不上 TLS 1.2 补丁时会抛，忽略后由请求本身报错。
            }
        }
    }
}
