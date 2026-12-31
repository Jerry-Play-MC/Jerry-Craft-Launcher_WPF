using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Updater
{
    /// <summary>
    /// 发现新版本时的内嵌提示 + 任务化更新流程。
    /// 不再使用独立 UpdateWindow，提示走 EmbeddedDialogHost，下载/应用走任务页。
    /// </summary>
    public static class UpdateFlow
    {
        /// <summary>弹出内嵌提示，返回用户是否选择“下载更新包并应用更新”。</summary>
        public static bool AskForUpdate(UpdateInfo info)
        {
            if (info == null) return false;

            var panel = new StackPanel { Width = 420 };

            var gray = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88));
            var dark = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));

            panel.Children.Add(new TextBlock
            {
                Text = string.Format(LanguageManager.Get("Update.CurrentVersionLine"), App.Version),
                FontSize = 12,
                Foreground = gray,
                Margin = new Thickness(0, 0, 0, 2),
            });

            panel.Children.Add(new TextBlock
            {
                Text = string.Format(LanguageManager.Get("Update.LatestVersionLine"), info.version),
                FontSize = 12,
                Foreground = dark,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 10),
            });

            string notes = NormalizeText(info.notes);
            if (!string.IsNullOrEmpty(notes))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = LanguageManager.Get("Update.Notes"),
                    FontSize = 11,
                    Foreground = gray,
                    Margin = new Thickness(0, 0, 0, 4),
                });

                var notesBlock = new TextBlock
                {
                    Text = notes,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
                    TextWrapping = TextWrapping.Wrap,
                };

                var scroll = new ScrollViewer
                {
                    MaxHeight = 220,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = notesBlock,
                };

                panel.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7)),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8),
                    Child = scroll,
                });
            }

            string okText = string.Format(LanguageManager.Get("Update.NowWithVersion"), info.version);

            var result = EmbeddedDialogHost.ShowContent(
                LanguageManager.Get("Update.Title"), panel,
                okText, LanguageManager.Get("Update.Later"));

            return result == true;
        }

        /// <summary>创建“下载更新包 x 并应用更新”任务。</summary>
        public static async Task RunAsync(UpdateInfo info)
        {
            if (info == null) return;

            // 下载/应用更新期间锁死导航，只允许看任务页
            if (MainWindow.Current != null)
                MainWindow.Current.LockToTasks();

            string taskName = string.Format(LanguageManager.Get("Update.TaskName"), info.version);

            var group = TaskCenter.Instance.CreateGroup(taskName);
            group.State = TaskState.Running;
            group.IsIndeterminate = false;
            group.SummaryText = TaskText.Summary(TaskState.Running);
            group.AppendLogs(new[] { "[Update] " + info.version });
            TaskCenter.Instance.NotifyStateChanged();

            var cts = new CancellationTokenSource();
            group.Cancellation = cts;

            try
            {
                var downloadStage = group.AddStage(
                    LanguageManager.Get("Update.StageDownload"), 1);
                group.UpdateStage(downloadStage, 0.01, null);

                var progress = new Progress<double>(p =>
                {
                    double normalized = Math.Max(0, Math.Min(1, p));
                    group.IsIndeterminate = false;
                    group.OverallProgress = normalized;
                    group.SummaryText = (int)(normalized * 100) + "%";
                    group.UpdateStage(downloadStage, normalized, (int)(normalized * 100) + "%");
                });

                string zipPath = await UpdateService.DownloadAsync(info, progress, cts.Token);
                group.CompleteStage(downloadStage);

                var applyStage = group.AddStage(
                    LanguageManager.Get("Update.StageApply"), 1);
                group.UpdateStage(applyStage, 0.2, null);

                string targetDir = AppDomain.CurrentDomain.BaseDirectory;
                UpdateService.ApplyUpdateAndRestart(zipPath, targetDir);

                group.CompleteStage(applyStage);
                group.OverallProgress = 1;
                group.State = TaskState.Success;
                group.SummaryText = TaskText.Summary(TaskState.Success);
                TaskCenter.Instance.NotifyStateChanged();

                await Task.Delay(600);
                Application.Current.Shutdown();
            }
            catch (OperationCanceledException __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Updates/UpdateFlow.cs:140");

                group.AppendLogs(new[] { "[Update] cancelled" });

                if (MainWindow.Current != null)
                    MainWindow.Current.UnlockNavigation();
            }
            catch (Exception ex)
            {
                group.State = TaskState.Failed;
                group.SummaryText = TaskText.Summary(TaskState.Failed);
                group.AppendLogs(new[] { "[Update] failed: " + ex.Message });
                TaskCenter.Instance.NotifyStateChanged();

                App.AppLog.recordLog(App.AppLog.LogLevel.Error, "[Update] " + ex);
                EmbeddedDialogHost.ShowMessage(LanguageManager.Get("Update.Failed"), ex.Message);

                if (MainWindow.Current != null)
                    MainWindow.Current.UnlockNavigation();
            }
        }

        /// <summary>
        /// 更新说明里可能是真正的换行，也可能是字面量 "\\n"，统一成真正的换行显示。
        /// </summary>
        private static string NormalizeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";

            return text
                .Replace("\\r\\n", "\n")
                .Replace("\\n", "\n")
                .Replace("\r\n", "\n")
                .Replace("\r", "\n");
        }
    }
}
