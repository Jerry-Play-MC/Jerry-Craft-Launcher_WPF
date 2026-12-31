using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class OnlineView : UserControl
    {
        private TerracottaManager.ReleaseInfo _latestTerracotta;
        private DispatcherTimer _terracottaPollTimer;
        private bool _terracottaPollBusy;
        private string _roomCode;
        private string _guestUrl;

        public OnlineView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            RefreshTerracotta();
            try
            {
                if (string.IsNullOrWhiteSpace(PlayerNameBox.Text))
                    PlayerNameBox.Text = RoleManager.Current != null && !string.IsNullOrEmpty(RoleManager.Current.Username)
                        ? RoleManager.Current.Username : Environment.UserName;
            }
            catch { }
            if (_terracottaPollTimer == null)
            {
                _terracottaPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                _terracottaPollTimer.Tick += (s, a) => PollTerracottaState();
            }
            _terracottaPollTimer.Start();
            if (TerracottaClient.IsRunning) PollTerracottaState();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_terracottaPollTimer != null) _terracottaPollTimer.Stop();
        }

        private void RefreshTerracotta()
        {
            try
            {
                TerracottaPathText.Text = "目录：" + TerracottaManager.RootDir;
                string installed = TerracottaManager.GetInstalledVersion();
                if (TerracottaManager.IsInstalled())
                {
                    TerracottaStatusText.Text = "陶瓦 " + installed + " 已安装";
                    TerracottaStatusText.Foreground = System.Windows.Media.Brushes.ForestGreen;
                    if (_latestTerracotta != null && string.CompareOrdinal(_latestTerracotta.Version, installed) > 0)
                    {
                        TerracottaStatusText.Text = "已安装 " + installed + "，发现新版本 " + _latestTerracotta.Version;
                        DownloadTerracottaButton.Content = "下载新版";
                    }
                    else DownloadTerracottaButton.Content = "重新下载";
                }
                else
                {
                    TerracottaStatusText.Text = "尚未安装陶瓦，点击下载";
                    TerracottaStatusText.Foreground = System.Windows.Media.Brushes.Gray;
                    DownloadTerracottaButton.Content = "下载陶瓦";
                }
                DownloadTerracottaButton.IsEnabled = true;
                CheckTerracottaUpdateButton.IsEnabled = true;
                bool installedOk = TerracottaManager.IsInstalled();
                HostTerracottaButton.IsEnabled = installedOk && !TerracottaClient.IsRunning;
                JoinTerracottaButton.IsEnabled = installedOk && !TerracottaClient.IsRunning;
                ExitTerracottaButton.IsEnabled = TerracottaClient.IsRunning;
                ResetTerracottaButton.IsEnabled = TerracottaClient.IsRunning;
                if (!installedOk)
                    TerracottaStateText.Text = "请先下载陶瓦安装包；下载完成后点击「创建房间」或「加入房间」";
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "OnlineView.RefreshTerracotta"); }
        }

        private async void CheckTerracottaUpdate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CheckTerracottaUpdateButton.IsEnabled = false;
                TerracottaStatusText.Foreground = System.Windows.Media.Brushes.Gray;
                TerracottaStatusText.Text = "正在检查陶瓦更新...";
                var latest = await TerracottaManager.CheckLatestAsync();
                _latestTerracotta = latest;
                string installed = TerracottaManager.GetInstalledVersion();
                if (string.IsNullOrEmpty(installed))
                {
                    TerracottaStatusText.Text = "发现陶瓦 " + latest.Version + "（尚未安装）";
                    DownloadTerracottaButton.Content = "下载陶瓦";
                }
                else if (string.CompareOrdinal(latest.Version, installed) > 0)
                {
                    TerracottaStatusText.Text = "已安装 " + installed + "，发现新版本 " + latest.Version;
                    DownloadTerracottaButton.Content = "下载新版";
                }
                else
                {
                    TerracottaStatusText.Text = "陶瓦 " + installed + " 已是最新版本";
                }
                CheckTerracottaUpdateButton.IsEnabled = true;
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[Terracotta] 检查更新失败: " + ex.Message);
                TerracottaStatusText.Foreground = System.Windows.Media.Brushes.IndianRed;
                TerracottaStatusText.Text = "检查更新失败（不影响已安装版本）";
                CheckTerracottaUpdateButton.IsEnabled = true;
            }
        }

        private async void DownloadTerracotta_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DownloadTerracottaButton.IsEnabled = false;
                TerracottaProgress.Visibility = Visibility.Visible;
                TerracottaProgress.Value = 0;
                TerracottaStatusText.Text = "正在下载陶瓦...";
                await TerracottaManager.InstallAsync(p => Dispatcher.Invoke(() =>
                {
                    TerracottaProgress.Value = p;
                    TerracottaStatusText.Text = p >= 100 ? "陶瓦安装完成" : "正在下载陶瓦... " + p + "%";
                }), default(System.Threading.CancellationToken), _latestTerracotta);
                RefreshTerracotta();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "OnlineView.DownloadTerracotta");
                TerracottaStatusText.Foreground = System.Windows.Media.Brushes.IndianRed;
                TerracottaStatusText.Text = "陶瓦下载失败：" + ex.Message;
                DownloadTerracottaButton.IsEnabled = true;
            }
        }

        private async void HostTerracotta_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                HostTerracottaButton.IsEnabled = false;
                JoinTerracottaButton.IsEnabled = false;
                TerracottaStateText.Foreground = System.Windows.Media.Brushes.DarkOrange;
                TerracottaStateText.Text = "正在启动陶瓦并准备扫描局域网世界...";
                await TerracottaClient.HostAsync(PlayerNameBox.Text);
                TerracottaStateText.Text = "已发送开房请求，正在等待扫描到 Minecraft 局域网世界...";
                PollTerracottaState();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "OnlineView.HostTerracotta");
                TerracottaStateText.Foreground = System.Windows.Media.Brushes.IndianRed;
                TerracottaStateText.Text = "创建房间失败：" + ex.Message;
                HostTerracottaButton.IsEnabled = true;
                JoinTerracottaButton.IsEnabled = true;
            }
        }

        private async void JoinTerracotta_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string room = (RoomCodeBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(room))
                {
                    TerracottaStateText.Foreground = System.Windows.Media.Brushes.DarkOrange;
                    TerracottaStateText.Text = "请输入朋友发给你的房间邀请码";
                    return;
                }
                HostTerracottaButton.IsEnabled = false;
                JoinTerracottaButton.IsEnabled = false;
                TerracottaStateText.Foreground = System.Windows.Media.Brushes.DarkOrange;
                TerracottaStateText.Text = "正在启动陶瓦并加入房间...";
                await TerracottaClient.JoinAsync(room, PlayerNameBox.Text);
                TerracottaStateText.Text = "已发送加入请求，正在连接房间...";
                PollTerracottaState();
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "OnlineView.JoinTerracotta");
                TerracottaStateText.Foreground = System.Windows.Media.Brushes.IndianRed;
                TerracottaStateText.Text = "加入房间失败：" + ex.Message;
                HostTerracottaButton.IsEnabled = true;
                JoinTerracottaButton.IsEnabled = true;
            }
        }

        private async void ResetTerracotta_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await TerracottaClient.ResetAsync();
                _roomCode = ""; _guestUrl = "";
                RoomCodeText.Text = "—";
                CopyRoomCodeButton.IsEnabled = false;
                CopyGuestUrlButton.Visibility = Visibility.Collapsed;
                GuestUrlText.Text = "";
                ProfilesText.Text = "";
                TerracottaStateText.Foreground = System.Windows.Media.Brushes.Gray;
                TerracottaStateText.Text = "已返回待机状态，可以创建或加入另一个房间";
                HostTerracottaButton.IsEnabled = true;
                JoinTerracottaButton.IsEnabled = true;
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "OnlineView.ResetTerracotta"); }
        }

        private async void ExitTerracotta_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await TerracottaClient.ShutdownAsync();
                _roomCode = ""; _guestUrl = "";
                RoomCodeText.Text = "—"; ProfilesText.Text = ""; GuestUrlText.Text = "";
                CopyRoomCodeButton.IsEnabled = false;
                CopyGuestUrlButton.Visibility = Visibility.Collapsed;
                ExitTerracottaButton.IsEnabled = false;
                ResetTerracottaButton.IsEnabled = false;
                HostTerracottaButton.IsEnabled = TerracottaManager.IsInstalled();
                JoinTerracottaButton.IsEnabled = TerracottaManager.IsInstalled();
                TerracottaStateText.Text = "陶瓦已退出";
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "OnlineView.ExitTerracotta"); }
        }

        private async void PollTerracottaState()
        {
            if (_terracottaPollBusy || !TerracottaClient.IsRunning) return;
            _terracottaPollBusy = true;
            try
            {
                var s = await TerracottaClient.GetStateAsync();
                if (s != null) UpdateTerracottaState(s);
            }
            finally { _terracottaPollBusy = false; }
        }

        private void UpdateTerracottaState(TerracottaClient.State s)
        {
            bool waiting = s.Name == "waiting";
            HostTerracottaButton.IsEnabled = waiting;
            JoinTerracottaButton.IsEnabled = waiting;
            ResetTerracottaButton.IsEnabled = !waiting;
            ExitTerracottaButton.IsEnabled = true;
            _roomCode = s.Room ?? "";
            RoomCodeText.Text = string.IsNullOrEmpty(_roomCode) ? "—" : _roomCode;
            CopyRoomCodeButton.IsEnabled = !string.IsNullOrEmpty(_roomCode);
            ProfilesText.Text = s.Profiles.Count > 0 ? "房间成员：" + string.Join("、", s.Profiles) : "";
            _guestUrl = s.Url ?? "";
            GuestUrlText.Text = string.IsNullOrEmpty(_guestUrl) ? "" : "备用直连地址：" + _guestUrl;
            CopyGuestUrlButton.Visibility = string.IsNullOrEmpty(_guestUrl) ? Visibility.Collapsed : Visibility.Visible;

            string text; var color = System.Windows.Media.Brushes.RoyalBlue;
            switch (s.Name)
            {
                case "waiting": text = "待机：选择「创建房间」或输入邀请码「加入房间」"; color = System.Windows.Media.Brushes.Gray; break;
                case "host-scanning": text = "正在扫描本机局域网世界：请在 Minecraft 中进入存档，按 Esc →「对局域网开放」"; color = System.Windows.Media.Brushes.DarkOrange; break;
                case "host-starting": text = "已扫描到局域网世界，正在创建联机房间..."; break;
                case "host-ok": text = "房间已创建：把房间邀请码发给朋友即可加入"; color = System.Windows.Media.Brushes.ForestGreen; break;
                case "guest-connecting": text = "正在连接房主..."; break;
                case "guest-starting": text = "正在建立联机通道" + (string.IsNullOrEmpty(s.Difficulty) ? "" : "（NAT 难度：" + s.Difficulty + "）") + "..."; break;
                case "guest-ok": text = "已加入房间：多人游戏列表中应出现「陶瓦联机大厅」"; color = System.Windows.Media.Brushes.ForestGreen; break;
                case "exception": text = "联机异常：" + ExceptionText(s.ErrorType) + "。点击「返回待机」后可重试"; color = System.Windows.Media.Brushes.IndianRed; break;
                default: text = "陶瓦状态：" + s.Name; break;
            }
            TerracottaStateText.Foreground = color;
            TerracottaStateText.Text = text;
        }

        private static string ExceptionText(int type)
        {
            switch (type)
            {
                case 0: return "无法连接房主（房间已关闭或网络不稳定）";
                case 1: return "与房主的连接中断";
                case 2: return "加入方 EasyTier 崩溃";
                case 3: return "房主 EasyTier 崩溃";
                case 4: return "房主端 Minecraft 服务器失联（房主退出存档）";
                case 5: return "脚手架协议错误";
                default: return "未知错误";
            }
        }

        private void CopyRoomCode_Click(object sender, RoutedEventArgs e)
        {
            try { if (!string.IsNullOrEmpty(_roomCode)) Clipboard.SetText(_roomCode); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "OnlineView.CopyRoomCode"); }
        }

        private void CopyGuestUrl_Click(object sender, RoutedEventArgs e)
        {
            try { if (!string.IsNullOrEmpty(_guestUrl)) Clipboard.SetText(_guestUrl); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "OnlineView.CopyGuestUrl"); }
        }
    }
}
