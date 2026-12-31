using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.OfficialApiTools
{
    public partial class OfficialApiToolsView : UserControl
    {
        public OfficialApiToolsView()
        {
            InitializeComponent();
        }

        private async void DownloadSkin_Click(object sender, RoutedEventArgs e)
        {
            string input = (SkinIdBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(input))
            {
                ShowMessage(IdTypeCombo.SelectedIndex == 1 ? "请输入玩家名" : "请输入 UUID");
                return;
            }
            PlayerIdentifierType idType = IdTypeCombo.SelectedIndex == 1 ? PlayerIdentifierType.Name : PlayerIdentifierType.Uuid;
            PlayerAssetType assetType = AssetTypeCombo.SelectedIndex == 1 ? PlayerAssetType.Cape : PlayerAssetType.Skin;
            bool isCape = assetType == PlayerAssetType.Cape;

            DownloadSkinButton.IsEnabled = false;
            DownloadProgress.Visibility = Visibility.Visible;
            DownloadStatusText.Foreground = System.Windows.Media.Brushes.Gray;
            DownloadStatusText.Text = "正在查询 Mojang 官方档案...";
            PlayerSkinResult result = null;
            try
            {
                result = await Task.Run(() => SkinDownloadService.Fetch(input, idType, assetType));
                string model = result.Model == "slim" ? "细模型（苗条）" : "粗模型（默认/经典）";
                DownloadStatusText.Text = "已查询到 " + result.PlayerName + "，正在等待选择保存位置...";
                var dlg = new SaveFileDialog
                {
                    Title = isCape ? "保存正版玩家披风" : "保存正版玩家皮肤",
                    Filter = isCape ? "Minecraft 披风 PNG (*.png)|*.png" : "Minecraft 皮肤 PNG (*.png)|*.png",
                    FileName = result.SuggestedFileName,
                    DefaultExt = ".png",
                    AddExtension = true,
                    OverwritePrompt = true
                };
                if (dlg.ShowDialog() != true)
                {
                    DownloadStatusText.Text = "已取消保存";
                    return;
                }
                File.Copy(result.TempPath, dlg.FileName, true);
                DownloadStatusText.Foreground = System.Windows.Media.Brushes.ForestGreen;
                DownloadStatusText.Text = isCape
                    ? "已保存披风：" + dlg.FileName
                    : "已保存皮肤：" + dlg.FileName + "（" + model + "）";
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[OfficialApiTools] 已下载玩家" + (isCape ? "披风" : "皮肤") +
                    ": " + result.PlayerName + " UUID=" + result.Uuid + " -> " + dlg.FileName);
            }
            catch (PlayerNotFoundByUuidException ex) { ShowMessage(ex.Message); DownloadStatusText.Text = ex.Message; }
            catch (PlayerNotFoundByNameException ex) { ShowMessage(ex.Message); DownloadStatusText.Text = ex.Message; }
            catch (PlayerAssetMissingException ex) { ShowMessage(ex.Message); DownloadStatusText.Text = ex.Message; }
            catch (NetworkUnavailableException) { ShowMessage("网络不畅，请检查链接"); DownloadStatusText.Text = "网络不畅，请检查链接"; }
            catch (InvalidDataException ex) { ShowMessage(ex.Message); DownloadStatusText.Text = ex.Message; }
            catch (Exception ex)
            {
                ShowMessage("下载失败：" + ex.Message);
                DownloadStatusText.Foreground = System.Windows.Media.Brushes.IndianRed;
                DownloadStatusText.Text = "下载失败：" + ex.Message;
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[OfficialApiTools] 下载玩家纹理失败: " + ex.Message);
            }
            finally
            {
                if (result != null && !string.IsNullOrEmpty(result.TempPath))
                { try { if (File.Exists(result.TempPath)) File.Delete(result.TempPath); } catch { } }
                DownloadProgress.Visibility = Visibility.Collapsed;
                DownloadSkinButton.IsEnabled = true;
            }
        }

        private void ShowMessage(string message)
        {
            EmbeddedDialogHost.ShowMessage("官启API工具", message);
        }
    }
}
