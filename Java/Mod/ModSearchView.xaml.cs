using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public partial class ModSearchView : UserControl
    {
        private const int PageSize = 20;

        private int _currentPage = 1;
        private int _totalHits = 0;
        private string _currentKeyword = "";
        private ModProjectType _currentType = ModProjectType.Mod;
        private bool _loading;

        public ModSearchView()
        {
            InitializeComponent();
            TypeBox.SelectedIndex = 0;

            Loaded += (s, e) =>
            {
                if (ModList.Items.Count == 0)
                    _ = SearchAsync();
            };
        }

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (e.Key == Key.Enter)
            {
                _currentKeyword = (SearchBox.Text ?? "").Trim();
                _currentPage = 1;
                _ = SearchAsync();
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModSearchView.xaml.cs:34 SearchBox_KeyDown");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModSearchView.xaml.cs:34 SearchBox_KeyDown");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModSearchView.xaml.cs:34 SearchBox_KeyDown");
        }
    }
}

        private void Search_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            _currentKeyword = (SearchBox.Text ?? "").Trim();
            _currentPage = 1;
            _ = SearchAsync();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModSearchView.xaml.cs:44 Search_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModSearchView.xaml.cs:44 Search_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModSearchView.xaml.cs:44 Search_Click");
        }
    }
}

        private void TypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (TypeBox == null) return;
            _currentType = (ModProjectType)Math.Max(0, TypeBox.SelectedIndex);
            _currentPage = 1;
            if (IsLoaded) _ = SearchAsync();
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModSearchView.xaml.cs:51 TypeBox_SelectionChanged");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModSearchView.xaml.cs:51 TypeBox_SelectionChanged");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModSearchView.xaml.cs:51 TypeBox_SelectionChanged");
        }
    }
}

        private void Prev_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            if (_currentPage > 1) { _currentPage--; _ = SearchAsync(); }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModSearchView.xaml.cs:59 Prev_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModSearchView.xaml.cs:59 Prev_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModSearchView.xaml.cs:59 Prev_Click");
        }
    }
}

        private void Next_Click(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            int totalPages = _totalHits == 0
                ? 1 : (int)Math.Ceiling((double)_totalHits / PageSize);
            if (_currentPage < totalPages) { _currentPage++; _ = SearchAsync(); }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModSearchView.xaml.cs:64 Next_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModSearchView.xaml.cs:64 Next_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModSearchView.xaml.cs:64 Next_Click");
        }
    }
}

        /// <summary>
        /// 单击列表项直接打开版本列表（不用双击）。
        /// 占位项（加载中/空结果）的 Id 为空，不会误开窗口。
        /// </summary>
        private void ModItem_Click(object sender, MouseButtonEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var fe = sender as FrameworkElement;
            var mod = fe != null ? fe.DataContext as ModrinthMod : null;
            if (mod == null || string.IsNullOrEmpty(mod.Id)) return;

            if (VersionsHost == null) return;

            _modStack.Clear();
            _modStack.Add(new ModPageState
            {
                ModId = mod.Id,
                Title = mod.Title,
                IconUrl = mod.IconUrl,
                Description = mod.DisplayDescription,
                Type = _currentType,
            });
            ShowModPage(_modStack[_modStack.Count - 1]);
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Mod/ModSearchView.xaml.cs:75 ModItem_Click");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Mod/ModSearchView.xaml.cs:75 ModItem_Click");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Mod/ModSearchView.xaml.cs:75 ModItem_Click");
        }
    }
}

        private void ShowModPage(ModPageState state)
        {
            if (VersionsHost == null || state == null) return;

            // 嵌在主窗口里：清掉当前页，挂上新的版本/详情页
            VersionsHost.Children.Clear();
            var view = new ModVersionsWindow(state.ModId, state.Type, state.Title,
                state.IconUrl, state.Description);
            view.BackRequested += ModVersions_BackRequested;
            view.OpenModRequested += ModVersions_OpenModRequested;
            VersionsHost.Children.Add(view);
            VersionsHost.Visibility = Visibility.Visible;
        }

        private void ModVersions_OpenModRequested(object sender, ModVersionsWindow.OpenModEventArgs e)
        {
            if (e == null || string.IsNullOrEmpty(e.ModId)) return;

            _modStack.Add(new ModPageState
            {
                ModId = e.ModId,
                Title = e.Title,
                IconUrl = e.IconUrl,
                Description = e.Description,
                Type = e.Type,
            });
            ShowModPage(_modStack[_modStack.Count - 1]);
        }

        private void ModVersions_BackRequested(object sender, EventArgs e)
        {
            // 返回上一级：还停在前置页面就退回去，否则收起整个面板
            if (_modStack.Count > 1)
            {
                _modStack.RemoveAt(_modStack.Count - 1);
                ShowModPage(_modStack[_modStack.Count - 1]);
                return;
            }

            _modStack.Clear();
            CloseVersionsPanel();
        }

        private class ModPageState
        {
            public string ModId;
            public string Title;
            public string IconUrl;
            public string Description;
            public ModProjectType Type;
        }

        private readonly List<ModPageState> _modStack = new List<ModPageState>();

        private void CloseVersionsPanel()
        {
            if (VersionsHost == null) return;
            VersionsHost.Children.Clear();
            VersionsHost.Visibility = Visibility.Collapsed;
        }

        private async Task SearchAsync()
        {
            if (_loading) return;
            _loading = true;

            SearchButton.IsEnabled = false;
            PrevButton.IsEnabled = false;
            NextButton.IsEnabled = false;

            // 修复：用 List<ModrinthMod> 占位，防止模板数据类型不匹配导致 UI 空白
            ModList.ItemsSource = new List<ModrinthMod> {
                new ModrinthMod { Title = LanguageManager.Get("ModSearch.Loading") }
            };

            try
            {
                var result = await Task.Run(() =>
                {
                    int total;
                    // 智能搜索：英文直搜，中文走译名表翻译 + 多候选合并
                    var list = ModApiService.SearchModsSmart(
                        _currentKeyword, _currentPage, PageSize, _currentType, out total);
                    return Tuple.Create(list, total);
                });

                _totalHits = result.Item2;
                var mods = result.Item1;

                if (mods == null || mods.Count == 0)
                {
                    // 修复：同样用 ModrinthMod 占位
                    ModList.ItemsSource = new List<ModrinthMod> {
                        new ModrinthMod { Title = LanguageManager.Get("ModSearch.NoResult") }
                    };
                    PageInfoText.Text = string.Format(
                        LanguageManager.Get("ModSearch.PageInfo"), 1, 1, 0);
                    return;
                }

                ModList.ItemsSource = mods;

                foreach (var mod in mods)
                    if (!string.IsNullOrEmpty(mod.IconUrl))
                        _ = LoadIconAsync(mod);

                int totalPages = Math.Max(1,
                    (int)Math.Ceiling((double)_totalHits / PageSize));
                PageInfoText.Text = string.Format(
                    LanguageManager.Get("ModSearch.PageInfo"),
                    _currentPage, totalPages, _totalHits);
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Mod/ModSearchView.xaml.cs:207");

                ModList.ItemsSource = new List<ModrinthMod> {
                    new ModrinthMod { Title = LanguageManager.Get("Download.Failure") + "：" + ex.Message }
                };
                PageInfoText.Text = string.Format(
                    LanguageManager.Get("ModSearch.PageInfo"), 1, 1, 0);
            }
            finally
            {
                _loading = false;
                SearchButton.IsEnabled = true;

                int totalPages = Math.Max(1,
                    (int)Math.Ceiling((double)_totalHits / PageSize));
                PrevButton.IsEnabled = _currentPage > 1;
                NextButton.IsEnabled = _currentPage < totalPages;
            }
        }

        private static async Task LoadIconAsync(ModrinthMod mod)
        {
            try
            {
                string url = mod.IconUrl;
                if (string.IsNullOrEmpty(url)) return;

                byte[] data = await Task.Run(() =>
                {
                    using (var wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "JerryStudioLauncher/1.0");
                        return wc.DownloadData(url);
                    }
                });

                if (data == null || data.Length == 0) return;

                var bmp = WebPHelper.DecodeToBitmapSource(data, null);
                if (bmp != null) mod.Icon = bmp;
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/Mod/ModSearchView.xaml.cs:248");

                System.Diagnostics.Debug.WriteLine("[ModSearch] 图标失败：" + ex.Message);
            }
        }
    }
}