using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using Microsoft.Win32;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class RoleSkinSettingsView : UserControl
    {
        public event EventHandler BackRequested;

        private Role _role;

        public RoleSkinSettingsView()
        {
            InitializeComponent();
        }

        public void ShowRole(Role role)
        {
            _role = role;
            RefreshView();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                BackRequested?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "RoleSkinSettingsView.Back_Click");
            }
        }

        private void ChooseSkin_Click(object sender, RoutedEventArgs e)
        {
            ChooseImage(false);
        }

        private void ChooseCape_Click(object sender, RoutedEventArgs e)
        {
            ChooseImage(true);
        }

        private void ChooseImage(bool cape)
        {
            try
            {
                if (_role == null || _role.IsMicrosoft) return;

                var dialog = new OpenFileDialog
                {
                    Title = LanguageManager.Get(cape ? "RoleSkin.ChooseCape" : "RoleSkin.ChooseSkin"),
                    Filter = "PNG (*.png)|*.png",
                    CheckFileExists = true,
                    Multiselect = false
                };
                if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

                string error;
                if (!ImportImageFile(_role, cape, dialog.FileName, out error))
                {
                    EmbeddedDialogHost.ShowMessage(LanguageManager.Get("RoleSkin.Title"), error);
                    return;
                }
                RefreshView();

                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("RoleSkin.Title"),
                    LanguageManager.Get(cape ? "RoleSkin.CapeSaved" : "RoleSkin.SkinSaved"));
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "RoleSkinSettingsView.ChooseImage");
                EmbeddedDialogHost.ShowMessage(
                    LanguageManager.Get("Dialog.Error"),
                    LanguageManager.Get("RoleSkin.SaveFailed") + " " + ex.Message);
            }
        }

        /// <summary>
        /// 校验、复制并重命名所选 PNG 为 skin.png 或 cape.png，同时更新账号配置。
        /// 文件选择窗口由界面按钮负责；此方法可在界面之外测试。
        /// </summary>
        public bool ImportImageFile(Role role, bool cape, string sourcePath, out string error)
        {
            error = null;
            try
            {
                if (role == null)
                {
                    error = LanguageManager.Get("RoleSkin.SaveFailed");
                    return false;
                }
                if (role.IsMicrosoft ||
                    string.Equals(role.Type, "Bedrock", StringComparison.OrdinalIgnoreCase))
                {
                    error = LanguageManager.Get("RoleSkin.OnlineNotice");
                    return false;
                }
                if (!ValidatePng(sourcePath, cape, out error))
                    return false;

                Role liveRole = FindLiveRole(role);
                string roleDirectory = RoleManager.GetOfflineRoleDirectory(liveRole.Uuid);
                if (string.IsNullOrEmpty(roleDirectory))
                    throw new InvalidOperationException("找不到角色资源目录");
                Directory.CreateDirectory(roleDirectory);

                string fileName = cape ? "cape.png" : "skin.png";
                string destination = Path.Combine(roleDirectory, fileName);
                CopyFileAtomically(sourcePath, destination);

                if (cape) liveRole.CapePath = fileName;
                else liveRole.SkinPath = fileName;

                RoleManager.SaveRole(liveRole);
                _role = liveRole;
                RoleManager.NotifyCurrentChanged();
                return true;
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "RoleSkinSettingsView.ImportImageFile");
                error = LanguageManager.Get("RoleSkin.SaveFailed") + " " + ex.Message;
                return false;
            }
        }

        private static Role FindLiveRole(Role role)
        {
            if (role == null) return null;
            foreach (Role candidate in RoleManager.Roles)
            {
                if (candidate != null &&
                    string.Equals(candidate.Uuid, role.Uuid, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
            return role;
        }

        private void RefreshView()
        {
            try
            {
                Role role = _role;
                if (role == null)
                {
                    InitialText.Text = "?";
                    AccountNameText.Text = "";
                    AccountUuidText.Text = "";
                    AccountTypeText.Text = "";
                    ChooseSkinButton.IsEnabled = false;
                    ChooseCapeButton.IsEnabled = false;
                    SetEmptyPreview(SkinPreviewImage, SkinEmptyText, SkinFileText);
                    SetEmptyPreview(CapePreviewImage, CapeEmptyText, CapeFileText);
                    return;
                }

                bool editable = !role.IsMicrosoft &&
                                !string.Equals(role.Type, "Bedrock", StringComparison.OrdinalIgnoreCase);
                InitialText.Text = role.Initial;
                AccountNameText.Text = role.Username ?? "";
                AccountUuidText.Text = role.Uuid ?? "";
                AccountTypeText.Text = role.Type == "Offline"
                    ? LanguageManager.Get("Launch.RoleOffline")
                    : role.Type == "Microsoft"
                        ? LanguageManager.Get("Launch.RoleMicrosoft")
                        : (role.Type ?? "");

                OnlineNotice.Visibility = editable ? Visibility.Collapsed : Visibility.Visible;
                ChooseSkinButton.IsEnabled = editable;
                ChooseCapeButton.IsEnabled = editable;

                string skinPath = editable ? JavaAgentService.ResolveRoleSkinPath(role) : null;
                string capePath = editable ? JavaAgentService.ResolveRoleCapePath(role) : null;
                LoadPreview(SkinPreviewImage, SkinEmptyText, SkinFileText, role, skinPath);
                LoadPreview(CapePreviewImage, CapeEmptyText, CapeFileText, role, capePath);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "RoleSkinSettingsView.RefreshView");
            }
        }

        private static void SetEmptyPreview(Image image, TextBlock emptyText, TextBlock fileText)
        {
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
            emptyText.Visibility = Visibility.Visible;
            fileText.Text = "";
        }

        private static void LoadPreview(Image image, TextBlock emptyText, TextBlock fileText,
            Role role, string path)
        {
            SetEmptyPreview(image, emptyText, fileText);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            try
            {
                var bitmap = new BitmapImage();
                using (FileStream stream = File.OpenRead(path))
                {
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                }
                image.Source = bitmap;
                image.Visibility = Visibility.Visible;
                emptyText.Visibility = Visibility.Collapsed;
                fileText.Text = GetRelativeDisplayPath(role.Uuid, path);
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "RoleSkinSettingsView.LoadPreview");
            }
        }

        private static string GetRelativeDisplayPath(string uuid, string path)
        {
            try
            {
                string root = Path.GetFullPath(RoleManager.GetOfflineRoleDirectory(uuid))
                    .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(path);
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    return full.Substring(root.Length).Replace('\\', '/');
            }
            catch (Exception)
            {
            }
            return Path.GetFileName(path);
        }

        private static bool ValidatePng(string path, bool cape, out string error)
        {
            error = null;
            try
            {
                byte[] header = new byte[33];
                using (FileStream stream = File.OpenRead(path))
                {
                    if (stream.Read(header, 0, header.Length) != header.Length)
                        throw new InvalidDataException("PNG header is incomplete");
                }

                byte[] signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
                for (int i = 0; i < signature.Length; i++)
                {
                    if (header[i] != signature[i])
                    {
                        error = LanguageManager.Get("RoleSkin.InvalidPng");
                        return false;
                    }
                }
                if (header[12] != (byte)'I' || header[13] != (byte)'H' ||
                    header[14] != (byte)'D' || header[15] != (byte)'R')
                {
                    error = LanguageManager.Get("RoleSkin.InvalidPng");
                    return false;
                }

                uint width = ReadBigEndianUInt32(header, 16);
                uint height = ReadBigEndianUInt32(header, 20);
                byte bitDepth = header[24];
                byte colorType = header[25];
                byte interlace = header[28];
                bool supportedColor = colorType == 2 || colorType == 3 || colorType == 6;
                if (bitDepth != 8 || interlace != 0 || !supportedColor)
                {
                    error = LanguageManager.Get("RoleSkin.InvalidPng");
                    return false;
                }
                if (!cape && !((width == 64 && height == 64) || (width == 64 && height == 32)))
                {
                    error = LanguageManager.Get("RoleSkin.InvalidSkinSize");
                    return false;
                }

                using (FileStream stream = File.OpenRead(path))
                {
                    BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);
                }
                return true;
            }
            catch (Exception ex)
            {
                error = LanguageManager.Get("RoleSkin.InvalidPng") + " " + ex.Message;
                return false;
            }
        }

        private static uint ReadBigEndianUInt32(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) |
                   ((uint)data[offset + 2] << 8) | data[offset + 3];
        }

        private static void CopyFileAtomically(string source, string destination)
        {
            string fullSource = Path.GetFullPath(source);
            string fullDestination = Path.GetFullPath(destination);
            if (string.Equals(fullSource, fullDestination, StringComparison.OrdinalIgnoreCase))
                return;

            string directory = Path.GetDirectoryName(fullDestination);
            Directory.CreateDirectory(directory);
            string temp = Path.Combine(directory,
                "." + Path.GetFileName(fullDestination) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(fullSource, temp, true);
                if (File.Exists(fullDestination))
                {
                    try
                    {
                        File.Replace(temp, fullDestination, null);
                    }
                    catch (Exception)
                    {
                        File.Copy(temp, fullDestination, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, fullDestination);
                }
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            }
        }
    }
}
