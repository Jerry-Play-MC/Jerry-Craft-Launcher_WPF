using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Media;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public enum ModProjectType
    {
        Mod = 0,
        Modpack = 1,
        DataPack = 2,
        ResourcePack = 3,
        Shader = 4
    }

    public class ModrinthMod : INotifyPropertyChanged
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string IconUrl { get; set; }
        public int Downloads { get; set; }
        public string Author { get; set; }
        public string ProjectType { get; set; }

        // ====== 新增：中文支持 ======
        public string TitleZh { get; set; }
        public string DescriptionZh { get; set; }

        /// <summary>
        /// 优先展示中文，如果有中文且与英文不同，则拼接展示：中文 (英文)
        /// </summary>
        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrEmpty(TitleZh) && TitleZh != Title)
                    return $"{TitleZh} ({Title})";
                return Title;
            }
        }

        /// <summary>
        /// 优先展示中文描述
        /// </summary>
        public string DisplayDescription
        {
            get
            {
                return !string.IsNullOrEmpty(DescriptionZh) ? DescriptionZh : Description;
            }
        }
        // ============================

        private ImageSource _icon;
        public ImageSource Icon
        {
            get { return _icon; }
            set { _icon = value; Raise("Icon"); }
        }

        public string DownloadsText
        {
            get { return "⬇ " + Downloads.ToString("N0") + " 下载"; }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string p)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(p));
        }
    }

    public class ModVersion
    {
        public string Id { get; set; }
        public string ProjectId { get; set; }
        public string VersionNumber { get; set; }
        public string Changelog { get; set; }
        public DateTime DatePublished { get; set; }
        public int Downloads { get; set; }
        public string VersionType { get; set; }
        public bool Featured { get; set; }
        public List<string> GameVersions { get; set; }
        public List<string> Loaders { get; set; }
        public List<ModFile> Files { get; set; }
        public List<ModDependency> Dependencies { get; set; }
        public string Status { get; set; }
        public string RequestedStatus { get; set; }

        public string GameVersionsText
        {
            get { return GameVersions == null ? "" : string.Join(", ", GameVersions.ToArray()); }
        }
        public string LoadersText
        {
            get { return Loaders == null ? "" : string.Join(", ", Loaders.ToArray()); }
        }
        public string DateText
        {
            get { return DatePublished.ToString("yyyy-MM-dd"); }
        }
        public string DownloadsText
        {
            get { return Downloads.ToString("N0"); }
        }
    }

    /// <summary>Modrinth 版本的前置依赖。</summary>
    public class ModDependency
    {
        public string VersionId { get; set; }
        public string ProjectId { get; set; }
        public string FileName { get; set; }
        public string DependencyType { get; set; }   // required / optional / incompatible / embedded

        public bool IsRequired =>
            string.Equals(DependencyType, "required", StringComparison.OrdinalIgnoreCase);

        public bool IsOptional =>
            string.Equals(DependencyType, "optional", StringComparison.OrdinalIgnoreCase);
    }

    public class ModFile
    {        public string Url { get; set; }
        public string Filename { get; set; }
        public bool Primary { get; set; }
        public long Size { get; set; }
        public string Sha1 { get; set; }
        public string Sha512 { get; set; }
        public List<string> GameVersions { get; set; }
        public List<string> Loaders { get; set; }
    }
}