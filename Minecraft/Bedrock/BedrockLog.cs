using JerryCraft.Bedrock.Gdk;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>下载页里基岩版版本列表的展示项。</summary>
    public sealed class BedrockVersionListItem
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Channel { get; set; }
        public string Detail { get; set; }
        public BedrockVersion Version { get; set; }
    }
}
