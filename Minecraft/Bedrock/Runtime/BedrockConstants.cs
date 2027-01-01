namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// 基岩版 GDK 相关常量。数值与 Portal 的实现保持一致，便于两边对照排查。
    /// </summary>
    public static class BedrockConstants
    {
        /// <summary>MCAPPX 版本库（Portal 使用同一个源）。</summary>
        public const string VersionDatabaseUrl = "https://data.mcappx.com/v2/bedrock.json";

        /// <summary>MCAPPX 要求的数据源 UA，缺失可能被拒。</summary>
        public const string VersionDatabaseUserAgent = "mcappx_developer";

        /// <summary>下载 UA，可自行替换。</summary>
        public const string DownloadUserAgent = "JerryCraft Bedrock GDK Downloader";

        public const int DownloadConcurrency = 8;
        public const int DownloadBufferSize = 256 * 1024;
        public const int SourceProbeBytes = 1024 * 1024;
        public const int RetainedPackageCount = 2;

        /// <summary>离线包缓存扩展名（Portal 的叫法，实际是 MSIXVC/XVD 容器）。</summary>
        public const string PackageExtension = ".insPack";

        public const string GameExecutableName = "Minecraft.Windows.exe";

        /// <summary>实例内 Portal 配置目录（相对实例根）。</summary>
        public const string PortalConfigFolder = @"config\Portal";

        /// <summary>原版可执行文件备份名（与 Portal 一致，便于将来互换）。</summary>
        public const string OriginalExecutableName = "Minecraft.Windows.portal-original.exe";
    }
}
