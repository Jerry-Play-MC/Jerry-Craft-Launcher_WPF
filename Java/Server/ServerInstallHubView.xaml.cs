using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 统一的服务器下载与安装入口：原版服、插件服、Mod 服共用同一个页面。
    /// 插件服与 Mod 服只作为同一实例的互斥类型，不能同时安装到一个目录。
    /// </summary>
    public partial class ServerInstallHubView : UserControl
    {
        private bool _uiReady;
        private bool _pluginOpened;
        private ServerKind _currentKind = ServerKind.Vanilla;
        private List<ServerInfo> _servers;
        private ServerInfo _selected;

        public event EventHandler BackRequested;
        public event EventHandler InstallFinished;

        public ServerInstallHubView()
        {
            InitializeComponent();
            ModInstallPanel.SetEmbeddedMode(true);
            PluginInstallPanel.SetEmbeddedMode(true);
            _uiReady = true;
            UpdateTabStates();
        }

        /// <summary>由服务器页调用，打开统一的下载/安装页面。</summary>
        public void Open(List<ServerInfo> servers, ServerInfo selected)
        {
            _servers = servers;
            _selected = selected;
            _pluginOpened = false;
            ModInstallPanel.ResetServerNameDefault();

            ServerKind kind = _currentKind;
            if (kind != ServerKind.Vanilla && kind != ServerKind.Plugin && kind != ServerKind.Mod)
                kind = ServerKind.Vanilla;

            // 程序设置选中项时也会触发 Checked，这里只同步视觉状态，随后手动加载表单。
            _uiReady = false;
            try
            {
                SetTabChecked(kind);
            }
            finally
            {
                _uiReady = true;
            }

            Visibility = Visibility.Visible;
            ApplyKind(kind);
        }

        private void SetTabChecked(ServerKind kind)
        {
            VanillaTab.IsChecked = kind == ServerKind.Vanilla;
            PluginTab.IsChecked = kind == ServerKind.Plugin;
            ModTab.IsChecked = kind == ServerKind.Mod;
        }

        private void KindTab_Checked(object sender, RoutedEventArgs e)
        {
            if (!_uiReady) return;
            if (ReferenceEquals(sender, PluginTab)) _currentKind = ServerKind.Plugin;
            else if (ReferenceEquals(sender, ModTab)) _currentKind = ServerKind.Mod;
            else _currentKind = ServerKind.Vanilla;
            ApplyKind(_currentKind);
        }

        private void ApplyKind(ServerKind kind)
        {
            if (kind == ServerKind.Plugin)
            {
                ModInstallPanel.Visibility = Visibility.Collapsed;
                if (!_pluginOpened)
                {
                    _pluginOpened = true;
                    PluginInstallPanel.Open(_servers, _selected);
                }
                else
                {
                    PluginInstallPanel.Visibility = Visibility.Visible;
                }
            }
            else
            {
                PluginInstallPanel.Visibility = Visibility.Collapsed;
                ModInstallPanel.ConfigureCategory(kind);
                ModInstallPanel.Visibility = Visibility.Visible;
            }
            UpdateTabStates();
        }

        private void UpdateTabStates()
        {
            bool downloading = PluginInstallPanel != null && PluginInstallPanel.IsDownloading;
            // 下载过程中只能取消或等待，不能切换类型或返回，避免把下载面板隐藏到后台。
            if (VanillaTab != null) VanillaTab.IsEnabled = !downloading;
            if (ModTab != null) ModTab.IsEnabled = !downloading;
            if (BackButton != null) BackButton.IsEnabled = !downloading;
        }

        private void PluginPanel_DownloadStateChanged(object sender, EventArgs e)
        {
            UpdateTabStates();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (PluginInstallPanel != null && PluginInstallPanel.IsDownloading) return;
            RaiseBackRequested();
        }

        private void ChildPanel_BackRequested(object sender, EventArgs e)
        {
            if (PluginInstallPanel != null && PluginInstallPanel.IsDownloading) return;
            RaiseBackRequested();
        }

        private void ChildPanel_InstallFinished(object sender, EventArgs e)
        {
            var handler = InstallFinished;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void RaiseBackRequested()
        {
            var handler = BackRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
