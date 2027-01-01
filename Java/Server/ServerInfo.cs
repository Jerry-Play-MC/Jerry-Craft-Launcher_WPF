using System.ComponentModel;
using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class ServerInfo : INotifyPropertyChanged
    {
        public string Name { get; set; }
        public string FolderPath { get; set; }
        public string JarPath { get; set; }
        public string PropertiesPath { get; set; }

        private ServerKind _kind = ServerKind.Unknown;
        /// <summary>由目录特征识别出的服务端类型（原版服 / 插件服 / Mod 服 / 混合服）。</summary>
        public ServerKind Kind
        {
            get { return _kind; }
            set
            {
                _kind = value;
                // 即使类型没变也通知：语言切换后标签文案会随下一次扫描刷新。
                OnPropertyChanged("Kind");
                OnPropertyChanged("KindCode");
                OnPropertyChanged("KindLabel");
                OnPropertyChanged("KindToolTip");
            }
        }

        public string KindCode
        {
            get { return _kind.ToString(); }
        }

        public string KindLabel
        {
            get
            {
                switch (_kind)
                {
                    case ServerKind.Plugin: return LanguageManager.Get("Server.Kind.Plugin");
                    case ServerKind.Mod: return LanguageManager.Get("Server.Kind.Mod");
                    case ServerKind.Vanilla: return LanguageManager.Get("Server.Kind.Vanilla");
                    case ServerKind.Mixed: return LanguageManager.Get("Server.Kind.Mixed");
                    default: return LanguageManager.Get("Server.Kind.Unknown");
                }
            }
        }

        private string _kindDetail = "";
        /// <summary>类型细节，例如 Paper、Spigot、Forge、Fabric、Quilt。</summary>
        public string KindDetail
        {
            get { return _kindDetail; }
            set
            {
                _kindDetail = value ?? "";
                OnPropertyChanged("KindDetail");
                OnPropertyChanged("KindToolTip");
            }
        }

        public string KindToolTip
        {
            get
            {
                if (string.IsNullOrEmpty(_kindDetail)) return KindLabel;
                return KindLabel + " · " + _kindDetail;
            }
        }

        private string _motd = "";
        public string Motd
        {
            get { return _motd; }
            set
            {
                _motd = value;
                OnPropertyChanged("Motd");
                OnPropertyChanged("DisplayText");
            }
        }

        private string _status = "";
        /// <summary>启动过程中的状态文字。为空时 UI 显示 Motd</summary>
        public string Status
        {
            get { return _status; }
            set
            {
                _status = value;
                OnPropertyChanged("Status");
                OnPropertyChanged("DisplayText");
            }
        }

        private bool _isRunning;
        /// <summary>该服务器当前是否有活跃进程</summary>
        public bool IsRunning
        {
            get { return _isRunning; }
            set
            {
                _isRunning = value;
                OnPropertyChanged("IsRunning");
            }
        }

        /// <summary>UI 显示文字：状态优先，否则 Motd</summary>
        public string DisplayText
        {
            get
            {
                if (!string.IsNullOrEmpty(_status)) return _status;
                return _motd ?? "";
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        public override string ToString() { return Name; }
    }
}
