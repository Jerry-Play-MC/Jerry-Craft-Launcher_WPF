using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace JerryCraft.Bedrock.Gdk
{
    public sealed class InstallResult
    {
        public string Destination { get; internal set; }
        public string PackagePath { get; internal set; }
        public long PackageSize { get; internal set; }
        public XvdHeader Header { get; internal set; }
        public IList<XvcRegion> ExtractedRegions { get; internal set; }
    }

    /// <summary>
    /// GDK 安装器：版本库 → 解析直链 → 下载校验 → MSIXVC 解包 → 落地实例目录。
    ///
    /// 与 Portal 的 BedrockInstaller.InstallAsync 的 GDK 分支等价，差别只有两点：
    ///  1. 不做 UWP 注册（GDK 版本本来就不需要）；
    ///  2. 不安装 VC++ / GameInput 依赖（那属于启动前检查，见 README）。
    /// </summary>
    public sealed class GdkInstaller
    {
        private readonly ILog _log;
        private readonly PackageDownloader _downloader;
        private readonly VersionCatalog _catalog;

        public GdkInstaller(string cacheDirectory, ILog log = null, HttpClient client = null)
        {
            _log = log ?? NullLog.Instance;
            var http = client ?? Net.CreateClient();
            _downloader = new PackageDownloader(http);
            _catalog = new VersionCatalog(http);

            CacheDirectory = string.IsNullOrEmpty(cacheDirectory)
                ? DefaultCacheDirectory
                : Path.GetFullPath(cacheDirectory);
        }

        public string CacheDirectory { get; private set; }

        public static string DefaultCacheDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(root, "JerryCraft", "Bedrock", "Cache");
            }
        }

        public Task<IList<BedrockVersion>> GetVersionsAsync(bool refresh, CancellationToken cancellationToken)
        {
            return _catalog.GetVersionsAsync(refresh, cancellationToken);
        }

        /// <summary>安装一个 GDK 版本到 destination（必须是尚不存在的目录）。</summary>
        public async Task<InstallResult> InstallAsync(BedrockVersion version, string destination, Cik cik,
            IProgress<InstallProgress> progress, CancellationToken cancellationToken)
        {
            if (version == null) throw new ArgumentNullException("version");
            if (string.IsNullOrEmpty(version.PackageUrl))
                throw new ArgumentException("该版本没有可用的下载地址", "version");

            string target = Path.GetFullPath(destination);
            if (Directory.Exists(target))
                throw new IOException("目标目录已存在：" + target);

            string fileName = version.Id + "-" + version.BuildLabel + BedrockConstants.PackageExtension;
            _log.Info("开始安装 " + version.DisplayName + "（" + version.Id + "）→ " + target);

            string packagePath = await _downloader.DownloadAsync(version.PackageUrl, CacheDirectory, fileName,
                version.PackageMd5, progress, cancellationToken).ConfigureAwait(false);

            _log.Info("离线包就绪：" + packagePath);

            XvdHeader header;
            IList<XvcRegion> extracted;
            using (var package = XvdPackage.Open(packagePath))
            {
                header = package.Header;
                _log.Info(string.Format("容器：{0} ver{1} 加密={2} 完整性={3} 区域={4} 段={5}",
                    header.Magic, header.FormatVersion, header.IsEncrypted, header.HasDataIntegrity,
                    package.Regions.Count, package.Segments.Count));

                if (header.IsEncrypted && cik == null)
                {
                    throw new InvalidOperationException(
                        "该版本的 MSIXVC 是加密的，必须提供 CIK（48 字节，环境变量 JERRYCRAFT_GDK_CIK 或 --cik 参数）。" +
                        "预览版与正式版使用不同的 CIK。");
                }

                if (cik != null && header.IsEncrypted)
                {
                    var keyIds = package.GetEncryptionKeyIds();
                    if (keyIds.Count > 0 && !keyIds.Contains(cik.KeyId))
                        _log.Warn("CIK 的 KeyId(" + cik.KeyId + ") 与包内记录不一致，解包很可能失败。");
                }

                extracted = package.GetExtractionRegions();
                package.Extract(target, cik, progress, cancellationToken);
            }

            string executable = Path.Combine(target, BedrockConstants.GameExecutableName);
            if (!File.Exists(executable))
            {
                throw new InvalidDataException(
                    "解包完成但没有找到 " + BedrockConstants.GameExecutableName +
                    "，可能 CIK 不匹配或包结构已变化。目录：" + target);
            }

            _log.Info("安装完成：" + target);

            return new InstallResult
            {
                Destination = target,
                PackagePath = packagePath,
                PackageSize = new FileInfo(packagePath).Length,
                Header = header,
                ExtractedRegions = extracted
            };
        }

        /// <summary>
        /// 只下载文件头并解析结构（不需要 CIK，也不需要完整包）。用于下载前确认包是否可用。
        /// </summary>
        public async Task<XvdHeader> ProbeHeaderAsync(string url, CancellationToken cancellationToken)
        {
            byte[] head = await _downloader.DownloadRangeAsync(url, 0, XvdHeader.Size - 1, cancellationToken)
                .ConfigureAwait(false);
            return XvdHeader.Parse(head);
        }
    }
}
