using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    public partial class SkinEditorView : UserControl
    {
        private SkinProject _project = new SkinProject();
        private Color _foreColor = Colors.Black;
        private bool _isUpdating = true;

        public SkinEditorView()
        {
            InitializeComponent();
            SkinLibraryCombo.Items.Clear();
            for (int i = 0; i < OfficialSkinLibrary.Items.Count; i++)
                SkinLibraryCombo.Items.Add(new ComboBoxItem
                {
                    Content = OfficialSkinLibrary.Items[i].DisplayName,
                    Tag = i.ToString()
                });
            for (int i = 0; i < OfficialSkinLibrary.Items.Count; i++)
                if (OfficialSkinLibrary.Items[i].RelativeResource == "wide/steve.png")
                { SkinLibraryCombo.SelectedIndex = i; break; }
            Canvas.Project = _project;
            Canvas.PixelHover += OnPixelHover;
            Canvas.ColorPicked += c => { SetForeColor(c, true); StatusText.Text = "吸管：已取当前图层颜色 " + SkinColorUtil.ToHex(c); };
            Canvas.Changed += OnCanvasChanged;
            Canvas.ViewChanged += RefreshStatus;
            Canvas.Tool = 0;
            Canvas.Zoom = 4;
            Canvas.ActiveLayer = 0;
            Preview3D.AttachProject(_project);
            _isUpdating = false;
            BuildSwatches();
            SetForeColor(_foreColor, false);
            Preview3D.AnimationSpeed = 1;
            Canvas.SetSmoothing(_project.Smoothing);
            Preview3D.SetSmoothing(_project.Smoothing);
            RefreshStatus();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private Window _hookedWindow;
        private bool _themeSubscribed;
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _hookedWindow = Window.GetWindow(this);
            if (_hookedWindow != null) _hookedWindow.PreviewKeyDown += OnWindowPreviewKeyDown;
            if (!_themeSubscribed) { SettingsManager.SettingsChanged += OnSettingsChanged; _themeSubscribed = true; }
            Dispatcher.BeginInvoke(new Action(ApplyThemeRefresh));
            Canvas.RefreshFromProject(true);
        }
        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_hookedWindow != null) { _hookedWindow.PreviewKeyDown -= OnWindowPreviewKeyDown; _hookedWindow = null; }
            if (_themeSubscribed) { SettingsManager.SettingsChanged -= OnSettingsChanged; _themeSubscribed = false; }
        }
        private void OnSettingsChanged()
        {
            if (!IsLoaded) return;
            Dispatcher.BeginInvoke(new Action(ApplyThemeRefresh));
        }
        private void ApplyThemeRefresh()
        {
            try
            {
                Canvas.InvalidateVisual();
                // ThemeManager 会把浅色画刷映射成深色；颜色预览与调色板色块必须保持真实颜色。
                SetForeColor(_foreColor, false);
                BuildSwatches();
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "SkinEditorView.ApplyThemeRefresh"); }
        }
        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsVisible) return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                (e.Key == Key.Z || e.Key == Key.Y))
            {
                if (e.Key == Key.Z) Undo(); else Redo();
                e.Handled = true;
            }
        }

        private void RefreshStatus()
        {
            if (Canvas == null) return;
            ZoomText.Text = "缩放：" + Canvas.Zoom + "×";
            HistoryText.Text = "撤销：" + _project.History.UndoCount + (_project.History.CanRedo ? " / 可重做" : " / 无重做");
            UndoButton.IsEnabled = _project.History.CanUndo;
            RedoButton.IsEnabled = _project.History.CanRedo;
        }
        private void OnPixelHover(int x, int y)
        {
            if (x < 0 || y < 0) { CoordText.Text = "像素：-"; PixelColorText.Text = "取样：-"; return; }
            CoordText.Text = "像素：" + x + ", " + y;
            PixelColorText.Text = "取样：" + SkinColorUtil.ToHex(_project.GetPixel(Canvas.ActiveLayer, x, y));
        }
        private void OnCanvasChanged()
        {
            Preview3D.UpdateTextures();
            RefreshStatus();
            OnPixelHover(-1, -1);
        }
        private void Undo() { _project.History.Undo(_project); Canvas.RefreshFromProject(); Preview3D.UpdateTextures(); RefreshStatus(); StatusText.Text = "已撤销"; }
        private void Redo() { _project.History.Redo(_project); Canvas.RefreshFromProject(); Preview3D.UpdateTextures(); RefreshStatus(); StatusText.Text = "已重做"; }
        private void Undo_Click(object sender, RoutedEventArgs e) { Undo(); }
        private void Redo_Click(object sender, RoutedEventArgs e) { Redo(); }

        private void SetForeColor(Color c, bool remember)
        {
            _isUpdating = true;
            _foreColor = c;
            if (Canvas != null) Canvas.ForeColor = c;
            ColorSwatch.Background = new SolidColorBrush(c);
            HexBox.Text = SkinColorUtil.ToHex(c);
            RSlider.Value = c.R; GSlider.Value = c.G; BSlider.Value = c.B; ASlider.Value = c.A;
            RBox.Text = c.R.ToString(); GBox.Text = c.G.ToString(); BBox.Text = c.B.ToString(); ABox.Text = c.A.ToString();
            double h, s, v; SkinColorUtil.RgbToHsv(c, out h, out s, out v);
            HSlider.Value = h; SSlider.Value = s * 100; VSlider.Value = v * 100;
            HValue.Text = ((int)Math.Round(h)) + "°"; SValue.Text = ((int)Math.Round(s * 100)) + "%"; VValue.Text = ((int)Math.Round(v * 100)) + "%";
            _isUpdating = false;
            if (remember) AddRecent(c);
        }
        private void AddRecent(Color c)
        {
            if (_project.RecentColors.Count > 0 && _project.RecentColors[0] == c) return;
            _project.RecentColors.Remove(c); _project.RecentColors.Insert(0, c);
            while (_project.RecentColors.Count > 16) _project.RecentColors.RemoveAt(_project.RecentColors.Count - 1);
            BuildSwatches();
        }
        private void BuildSwatches()
        {
            if (PalettePanel == null) return;
            PalettePanel.Children.Clear(); RecentPanel.Children.Clear();
            foreach (Color c in _project.Palette) PalettePanel.Children.Add(MakeSwatch(c));
            foreach (Color c in _project.RecentColors) RecentPanel.Children.Add(MakeSwatch(c));
        }
        private Button MakeSwatch(Color c)
        {
            var b = new Button { Width = 19, Height = 19, Margin = new Thickness(0, 0, 3, 3), Padding = new Thickness(0), Background = new SolidColorBrush(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Tag = c, ToolTip = SkinColorUtil.ToHex(c) };
            b.Click += (s, e) => { var cc = (Color)((Button)s).Tag; SetForeColor(cc, true); _project.Palette.Remove(cc); _project.Palette.Add(cc); };
            return b;
        }
        private void ColorSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdating || Canvas == null) return;
            SetForeColor(Color.FromArgb((byte)ASlider.Value, (byte)RSlider.Value, (byte)GSlider.Value, (byte)BSlider.Value), true);
        }
        private void ColorBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || Canvas == null) return;
            int r, g, b, a;
            if (!int.TryParse(RBox.Text, out r) || !int.TryParse(GBox.Text, out g) || !int.TryParse(BBox.Text, out b) || !int.TryParse(ABox.Text, out a) ||
                r < 0 || r > 255 || g < 0 || g > 255 || b < 0 || b > 255 || a < 0 || a > 255)
            {
                StatusText.Text = "RGB/Alpha 必须为 0-255 的整数，已恢复";
                SetForeColor(_foreColor, false); return;
            }
            SetForeColor(Color.FromArgb((byte)a, (byte)r, (byte)g, (byte)b), true);
        }
        private void HexBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdating || Canvas == null) return;
            Color c; string error;
            if (!SkinColorUtil.TryParseHex(HexBox.Text, out c, out error))
            { StatusText.Text = error + "，已恢复原颜色"; SetForeColor(_foreColor, false); return; }
            SetForeColor(Color.FromArgb(c.A, c.R, c.G, c.B), true);
        }
        private void HexBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { HexBox_LostFocus(sender, e); Keyboard.ClearFocus(); e.Handled = true; }
        }
        private void TransparentColor_Click(object sender, RoutedEventArgs e)
        {
            SetForeColor(Color.FromArgb(0, 0, 0, 0), true);
            StatusText.Text = "已选择透明色：用矩形选框填色可批量擦除";
        }
        private void HsvSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdating || Canvas == null) return;
            SetForeColor(SkinColorUtil.HsvToRgb(HSlider.Value, SSlider.Value / 100.0, VSlider.Value / 100.0, (byte)ASlider.Value), true);
        }

        private void ToolCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (Canvas == null) return; Canvas.Tool = Math.Max(0, ToolCombo.SelectedIndex);
        }
        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (Canvas == null || FaceTabButton == null || FaceSelectPanel == null || CapeFaceTabButton == null || _isUpdating) return;
            bool skinFace = FaceTabButton.IsChecked == true;
            bool capeUv = CapeTabButton.IsChecked == true;
            bool capeFace = CapeFaceTabButton.IsChecked == true;
            _isUpdating = true;
            FaceSelectPanel.Visibility = skinFace ? Visibility.Visible : Visibility.Collapsed;
            CapeFaceSelectPanel.Visibility = capeFace ? Visibility.Visible : Visibility.Collapsed;
            CapeFaceInfoText.Visibility = capeFace ? Visibility.Visible : Visibility.Collapsed;
            if (capeUv)
            {
                Canvas.FaceMode = false; Canvas.CapeTab = true;
                Canvas.ActiveLayer = 2;
            }
            else if (capeFace)
            {
                Canvas.CapeTab = false; Canvas.FaceMode = true;
                Canvas.ActiveLayer = 2;
            }
            else if (skinFace)
            {
                Canvas.CapeTab = false; Canvas.FaceMode = true; Canvas.ActiveLayer = 0;
                if (FaceLayerCombo.SelectedIndex < 0) FaceLayerCombo.SelectedIndex = 0;
            }
            else
            {
                Canvas.FaceMode = false; Canvas.CapeTab = false; Canvas.ActiveLayer = 0;
            }
            _isUpdating = false;
            if (capeFace)
            {
                ConfigureCapeFaceView();
            }
            else if (skinFace) ConfigureFaceView();
            else Canvas.RefreshFromProject(true);
            OnPixelHover(-1, -1); RefreshStatus();
        }
        private void FaceSelection_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (Canvas == null || _isUpdating) return;
            if (Canvas.FaceMode && FaceTabButton.IsChecked == true) ConfigureFaceView();
        }
        private void FaceLayer_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (Canvas == null || _isUpdating || !Canvas.FaceMode) return;
            if (FaceTabButton.IsChecked != true) return;
            ConfigureFaceView();
        }
        private void ConfigureFaceView()
        {
            if (Canvas == null || FacePartCombo == null || FaceSideCombo == null) return;
            if (FaceTabButton == null || FaceTabButton.IsChecked != true) return;
            int partIndex = FacePartCombo.SelectedIndex;
            var parts = BodyPartUvMap.ForModel(_project.ModelKind);
            if (partIndex < 0 || partIndex >= parts.Count) return;
            _isUpdating = true;
            FaceLayerCombo.IsEnabled = true; FaceSideCombo.IsEnabled = true;
            _isUpdating = false;
            var item = FaceSideCombo.SelectedItem as ComboBoxItem;
            string faceKey = item != null ? Convert.ToString(item.Tag) : "front";
            bool outer = FaceLayerCombo.SelectedIndex == 1;
            var faces = outer ? parts[partIndex].OuterFaces : parts[partIndex].InnerFaces;
            Rect rect;
            if (!faces.TryGetValue(faceKey, out rect)) return;
            // 皮肤始终是同一张 64×64 纹理；“内层/外层 3D”只决定当前显示哪块 UV 区域。
            Canvas.ActiveLayer = 0;
            Canvas.SetFaceRegion((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
            FaceInfoText.Text = parts[partIndex].Name + " / " + faceKey + " · " +
                                (int)rect.Width + "×" + (int)rect.Height + " · " +
                                (outer ? "外层 3D 区域（同一张皮肤）" : "内层区域");
            OnPixelHover(-1, -1); RefreshStatus();
        }
        private void CapeFaceCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || Canvas == null || CapeFaceTabButton == null || CapeFaceTabButton.IsChecked != true) return;
            ConfigureCapeFaceView();
        }
        private void ConfigureCapeFaceView()
        {
            if (Canvas == null || CapeFaceCombo == null) return;
            var item = CapeFaceCombo.SelectedItem as ComboBoxItem;
            string key = item != null ? Convert.ToString(item.Tag) : "front";
            Rect rect;
            if (!BodyPartUvMap.CapeFaces.TryGetValue(key, out rect)) rect = BodyPartUvMap.CapeFaces["front"];
            Canvas.ActiveLayer = 2;
            Canvas.SetFaceRegion((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
            CapeFaceInfoText.Text = "披风 / " + (item != null ? Convert.ToString(item.Content) : key) + " · " +
                                    (int)rect.Width + "×" + (int)rect.Height + " · 透明像素可在此绘制";
            OnPixelHover(-1, -1); RefreshStatus();
        }
        private void ClearLayer_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Canvas.ClearActiveLayer(); Preview3D.UpdateTextures(); RefreshStatus();
                StatusText.Text = Canvas.FaceMode ? "已清空当前区域（可撤销）" : "已清空当前纹理（可撤销）";
            }
            catch (Exception ex) { Report(ex, "清空图层"); }
        }
        private void ResetCanvasView_Click(object sender, RoutedEventArgs e) { Canvas.ResetView(); }
        private void ToggleLeftDrawer_Click(object sender, RoutedEventArgs e)
        {
            bool show = LeftDrawer.Visibility != Visibility.Visible;
            LeftDrawer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            LeftDrawerToggle.ToolTip = show ? "收起工具与颜色" : "展开工具与颜色";
            LeftDrawerArrow.Text = show ? "◀" : "▶";
        }
        private void ToggleRightDrawer_Click(object sender, RoutedEventArgs e)
        {
            bool show = RightDrawer.Visibility != Visibility.Visible;
            RightDrawer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            RightDrawerToggle.ToolTip = show ? "收起3D预览与动作" : "展开3D预览与动作";
            RightDrawerArrow.Text = show ? "▶" : "◀";
        }

        private void ModelCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_project == null || _isUpdating || ModelCombo == null) return;
            var item = ModelCombo.SelectedItem as ComboBoxItem;
            int kind = 0; if (item != null) int.TryParse(Convert.ToString(item.Tag), out kind);
            _project.ModelKind = kind == 1 ? SkinModelKind.Slim : SkinModelKind.Classic;
            Preview3D.AttachProject(_project);
            if (CapeFaceTabButton.IsChecked == true)
            {
                ConfigureCapeFaceView();
            }
            else if (Canvas.FaceMode) ConfigureFaceView();
            else Canvas.RefreshFromProject();
            StatusText.Text = "模型已切换为：" + (kind == 1 ? "苗条" : "经典");
        }
        private void DisplayOption_Changed(object sender, RoutedEventArgs e)
        {
            if (_project == null || _isUpdating || Canvas == null) return;
            _project.OuterVisible = OuterCheck.IsChecked == true;
            _project.CapeVisible = CapeCheck.IsChecked == true;
            Canvas.ShowGrid = GridCheck.IsChecked == true;
            Canvas.HighlightOuter = HighlightCheck.IsChecked == true;
            Canvas.RefreshFromProject(); Preview3D.UpdateTextures(); RefreshStatus();
        }
        private void Animation_Click(object sender, RoutedEventArgs e)
        {
            var b = sender as Button; int v;
            if (b != null && int.TryParse(Convert.ToString(b.Tag), out v))
            { Preview3D.Animation = (SkinAnimationKind)v; StatusText.Text = "动作预览：" + b.Content; }
        }
        private void SpeedSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Preview3D != null) Preview3D.AnimationSpeed = SpeedSlider.Value;
            if (SpeedValue != null) SpeedValue.Text = SpeedSlider.Value.ToString("0.00");
        }
        private void SmoothingSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Canvas == null || Preview3D == null || _isUpdating) return;
            int value = (int)Math.Round(SmoothingSlider.Value);
            _project.Smoothing = value;
            Canvas.SetSmoothing(value); Preview3D.SetSmoothing(value);
            if (SmoothingValue != null) SmoothingValue.Text = value.ToString();
        }
        private void ResetView_Click(object sender, RoutedEventArgs e) { Preview3D.ResetView(); }

        private static byte[] LoadPng(string path, out int w, out int h)
        {
            var dec = BitmapDecoder.Create(new Uri(path, UriKind.Absolute), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = dec.Frames[0]; w = frame.PixelWidth; h = frame.PixelHeight;
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            byte[] pixels = new byte[w * h * 4]; converted.CopyPixels(pixels, w * 4, 0); return pixels;
        }
        private static void SavePng(string path, byte[] pixels, int w, int h)
        {
            if (pixels == null || pixels.Length != w * h * 4) throw new InvalidDataException("PNG 像素缓冲区尺寸不正确");
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(path)) enc.Save(fs);
        }
        private void ImportSkin_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new OpenFileDialog { Filter = "Minecraft 皮肤 PNG (*.png)|*.png", Title = "导入皮肤" };
                if (dlg.ShowDialog() != true) return;
                int w, h; byte[] data = LoadPng(dlg.FileName, out w, out h);
                if (w == 64 && h == 64) _project.Skin = data;
                else if (w == 64 && h == 32)
                {
                    var converted = new byte[64 * 64 * 4]; Buffer.BlockCopy(data, 0, converted, 0, data.Length);
                    _project.Skin = converted;
                    EmbeddedDialogHost.ShowMessage("导入皮肤", "检测到旧版 64×32 皮肤，已导入为兼容布局并转换为 64×64 项目；建议使用现代 64×64 皮肤。");
                }
                else throw new InvalidDataException("皮肤 PNG 必须为 64×64（当前 " + w + "×" + h + "）");
                _project.History.Clear(); _isUpdating = true; _project.ModelKind = ModelCombo.SelectedIndex == 1 ? SkinModelKind.Slim : SkinModelKind.Classic; _isUpdating = false;
                Canvas.RefreshFromProject(true); Preview3D.AttachProject(_project); RefreshStatus();
                StatusText.Text = "皮肤导入成功：" + w + "×" + h;
            }
            catch (Exception ex) { Report(ex, "导入皮肤"); }
        }
        private void SkinLibraryCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdating || Canvas == null || SkinLibraryCombo.SelectedIndex < 0) return;
            LoadLibrarySkinByIndex(SkinLibraryCombo.SelectedIndex);
        }

        private void LoadLibrarySkinByIndex(int index)
        {
            try
            {
                if (index < 0 || index >= OfficialSkinLibrary.Items.Count) return;
                var option = OfficialSkinLibrary.Items[index];
                DefaultSteveSkin.ApplyOfficial(_project, option.RelativeResource, option.ModelKind);
                _isUpdating = true;
                ModelCombo.SelectedIndex = option.ModelKind == SkinModelKind.Slim ? 1 : 0;
                OuterCheck.IsChecked = true; CapeCheck.IsChecked = true;
                _isUpdating = false;
                if (CapeFaceTabButton.IsChecked == true)
                {
                    ConfigureCapeFaceView();
                }
                else if (Canvas.FaceMode) ConfigureFaceView();
                else Canvas.RefreshFromProject(true);
                Preview3D.AttachProject(_project); RefreshStatus();
                StatusText.Text = "已加载官方皮肤库：" + option.DisplayName;
            }
            catch (Exception ex) { Report(ex, "加载官方皮肤库"); }
        }

        private void ExportSkin_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                SkinModelKind targetModel = _project.ModelKind;
                if (ExportModelCombo.SelectedIndex == 1) targetModel = SkinModelKind.Classic;
                else if (ExportModelCombo.SelectedIndex == 2) targetModel = SkinModelKind.Slim;
                byte[] pixels = _project.Skin;
                if (targetModel != _project.ModelKind)
                    pixels = SkinModelConverter.ConvertSkin(_project.Skin, _project.ModelKind, targetModel);
                string invalid = SkinExportValidator.ValidateSkin(pixels, targetModel);
                if (invalid != null)
                {
                    StatusText.Text = invalid;
                    EmbeddedDialogHost.ShowMessage("无法导出皮肤", invalid);
                    return;
                }
                if (pixels.Length != 64 * 64 * 4) throw new InvalidDataException("皮肤尺寸不是 64×64");
                var dlg = new SaveFileDialog { Filter = "Minecraft 皮肤 PNG (*.png)|*.png",
                    FileName = targetModel == SkinModelKind.Slim ? "skin-slim.png" : "skin-wide.png", Title = "导出皮肤" };
                if (dlg.ShowDialog() != true) return;
                SavePng(dlg.FileName, pixels, 64, 64);
                StatusText.Text = "皮肤已导出（" + (targetModel == SkinModelKind.Slim ? "细模型/苗条" : "粗模型/经典") + "）：" + Path.GetFileName(dlg.FileName);
            }
            catch (Exception ex) { Report(ex, "导出皮肤"); }
        }
        private void ImportCape_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new OpenFileDialog { Filter = "Minecraft 披风 PNG (*.png)|*.png", Title = "导入披风" };
                if (dlg.ShowDialog() != true) return;
                int w, h; byte[] data = LoadPng(dlg.FileName, out w, out h);
                if (w != 64 || h != 32) throw new InvalidDataException("披风 PNG 必须为 64×32（当前 " + w + "×" + h + "）");
                _project.Cape = data; _project.History.Clear();
                Canvas.RefreshFromProject(); Preview3D.AttachProject(_project); RefreshStatus();
                StatusText.Text = "披风导入成功：64×32";
            }
            catch (Exception ex) { Report(ex, "导入披风"); }
        }
        private void ExportCape_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string invalid = SkinExportValidator.ValidateCape(_project);
                if (invalid != null)
                {
                    StatusText.Text = invalid;
                    EmbeddedDialogHost.ShowMessage("无法导出披风", invalid);
                    return;
                }
                if (_project.Cape.Length != 64 * 32 * 4) throw new InvalidDataException("披风尺寸不是 64×32");
                var dlg = new SaveFileDialog { Filter = "Minecraft 披风 PNG (*.png)|*.png", FileName = "cape.png", Title = "导出披风" };
                if (dlg.ShowDialog() != true) return;
                SavePng(dlg.FileName, _project.Cape, 64, 32); StatusText.Text = "披风已导出：" + Path.GetFileName(dlg.FileName);
            }
            catch (Exception ex) { Report(ex, "导出披风"); }
        }
        private void SaveProject_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new SaveFileDialog { Filter = "Jerry 皮肤项目 (*.jclskin)|*.jclskin|JSON 项目 (*.json)|*.json", FileName = "skin-project.jclskin", Title = "保存皮肤项目" };
                if (dlg.ShowDialog() != true) return;
                File.WriteAllText(dlg.FileName, _project.SaveJson(), System.Text.Encoding.UTF8);
                StatusText.Text = "项目已保存：" + Path.GetFileName(dlg.FileName);
            }
            catch (Exception ex) { Report(ex, "保存项目"); }
        }
        private void DefaultSteve_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DefaultSteveSkin.Apply(_project);
                _isUpdating = true;
                ModelCombo.SelectedIndex = 0; OuterCheck.IsChecked = true; CapeCheck.IsChecked = true;
                _isUpdating = false;
                Canvas.RefreshFromProject(true); Preview3D.AttachProject(_project); RefreshStatus();
                StatusText.Text = "已恢复默认史蒂夫皮肤";
            }
            catch (Exception ex) { Report(ex, "恢复默认史蒂夫"); }
        }
        private void OpenProject_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new OpenFileDialog { Filter = "Jerry 皮肤项目 (*.jclskin;*.json)|*.jclskin;*.json|所有文件 (*.*)|*.*", Title = "打开皮肤项目" };
                if (dlg.ShowDialog() != true) return;
                var loaded = SkinProject.LoadJson(File.ReadAllText(dlg.FileName, System.Text.Encoding.UTF8));
                _project = loaded; Canvas.Project = _project; _isUpdating = true;
                ModelCombo.SelectedIndex = (int)_project.ModelKind;
                OuterCheck.IsChecked = _project.OuterVisible; CapeCheck.IsChecked = _project.CapeVisible;
                SmoothingSlider.Value = _project.Smoothing; SmoothingValue.Text = _project.Smoothing.ToString();
                _isUpdating = false;
                if (CapeTabButton.IsChecked == true) { Canvas.FaceMode = false; Canvas.CapeTab = true; Canvas.ActiveLayer = 2; }
                else if (CapeFaceTabButton.IsChecked == true) { Canvas.CapeTab = false; Canvas.FaceMode = true; Canvas.ActiveLayer = 2; }
                else if (FaceTabButton.IsChecked == true) { Canvas.CapeTab = false; Canvas.FaceMode = true; Canvas.ActiveLayer = 0; }
                else { Canvas.FaceMode = false; Canvas.CapeTab = false; Canvas.ActiveLayer = 0; }
                Canvas.SetSmoothing(_project.Smoothing); Preview3D.AttachProject(_project);
                BuildSwatches(); SetForeColor(_foreColor, false);
                if (CapeFaceTabButton.IsChecked == true) ConfigureCapeFaceView();
                else if (FaceTabButton.IsChecked == true) ConfigureFaceView();
                else Canvas.RefreshFromProject(true);
                RefreshStatus();
                StatusText.Text = "项目已打开：" + Path.GetFileName(dlg.FileName);
            }
            catch (Exception ex) { Report(ex, "打开项目"); }
        }
        private void Report(Exception ex, string action)
        {
            App.AppLog.RecordCaught(ex, "SkinEditorView." + action);
            StatusText.Text = action + "失败：" + ex.Message;
            EmbeddedDialogHost.ShowMessage("皮肤编辑器", action + "失败：" + ex.Message);
        }
    }
}
