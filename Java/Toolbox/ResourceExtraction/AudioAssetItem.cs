using System.Windows.Media;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>资源提取功能的音效条目。</summary>
    public class AudioAssetItem
    {
        public string AssetKey { get; set; }
        public string DisplayName { get; set; }
        public string Category { get; set; }
        public string ObjectPath { get; set; }
        public bool Exists { get; set; }
        public string SizeText { get; set; }
        public string StatusText { get; set; }
        public Brush StatusBrush { get; set; }
    }
}
