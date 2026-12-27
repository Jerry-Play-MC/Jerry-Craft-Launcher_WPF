using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class TaskGroup : ObservableObject
    {
        private string _id;
        private string _groupName;
        private string _summaryText;
        private string _currentAction;
        private double _overallProgress;
        private TaskState _state;
        private bool _isExpanded;
        private bool _isIndeterminate;

        public string Id { get => _id; set => Set(ref _id, value); }
        public string GroupName { get => _groupName; set => Set(ref _groupName, value); }
        public string SummaryText { get => _summaryText; set => Set(ref _summaryText, value); }
        public string CurrentAction { get => _currentAction; set => Set(ref _currentAction, value); }
        public double OverallProgress { get => _overallProgress; set => Set(ref _overallProgress, value); }
        public bool IsIndeterminate { get => _isIndeterminate; set => Set(ref _isIndeterminate, value); }

        /// <summary>
        /// 任务结束自动处理：成功 → 延迟 0.9 秒后从任务页移除（让人看到 100%）；
        /// 取消 → 立刻移除；失败 → 保留，等用户右键删除。
        /// </summary>
        public TaskState State
        {
            get => _state;
            set
            {
                if (!Set(ref _state, value)) return;

                if (value == TaskState.Success)
                    TaskCenter.Instance.ScheduleAutoRemove(this);
                else if (value == TaskState.Canceled)
                    TaskCenter.Instance.RemoveGroup(this);
            }
        }

        /// <summary>创建任务时把 CancellationTokenSource 挂到这里，右键「取消」才有东西可取消。</summary>
        public System.Threading.CancellationTokenSource Cancellation { get; set; }

        public bool CanCancel =>
            (State == TaskState.Running || State == TaskState.Pending) &&
            Cancellation != null;

        /// <summary>请求取消：停掉后台流、把未完成的阶段标成已取消。</summary>
        public void Cancel()
        {
            var cts = Cancellation;
            if (cts == null) return;

            try { cts.Cancel(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Forms/View/TaskGroup.cs:58");
 }

            Dispatch(() =>
            {
                foreach (var c in Children)
                {
                    if (c.State == TaskState.Pending || c.State == TaskState.Running)
                    {
                        c.State = TaskState.Canceled;
                        c.StatusText = TaskText.StatusValue("Canceled");
                    }
                }

                CurrentAction = TaskText.Get("Task.Status.Canceled", "Canceled");
                SummaryText = TaskText.Summary(TaskState.Canceled);
                State = TaskState.Canceled;
                TaskCenter.Instance.NotifyStateChanged();
            });
        }

        public Action<TaskGroup> OnExpanded { get; set; }

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (!Set(ref _isExpanded, value)) return;
                if (value) OnExpanded?.Invoke(this);
            }
        }

        public ObservableCollection<SubTaskItem> Children { get; } = new ObservableCollection<SubTaskItem>();
        public ObservableCollection<string> LogLines { get; } = new ObservableCollection<string>();

        private sealed class PendingStageUpdate
        {
            public double Progress;
            public string Status;
        }

        private readonly Dictionary<SubTaskItem, PendingStageUpdate> _pendingStageUpdates =
            new Dictionary<SubTaskItem, PendingStageUpdate>();
        private readonly object _pendingUpdateLock = new object();
        private bool _stageUpdateDispatchScheduled;

        // ============ UI 线程辅助 ============
        private static void Dispatch(Action action)
        {
            var app = Application.Current;
            if (app == null || app.Dispatcher.CheckAccess()) action();
            else app.Dispatcher.BeginInvoke(action);
        }

        // ============ 阶段管理（线程安全） ============

        public SubTaskItem AddStage(string name, double weight = 1.0)
        {
            var item = new SubTaskItem
            {
                Name = TaskText.Stage(name),
                Weight = weight,
                State = TaskState.Pending,
                Progress = 0,
            };
            Dispatch(() =>
            {
                Children.Add(item);
                RecomputeInternal();
            });
            return item;
        }

        public void UpdateStage(SubTaskItem stage, double progress, string status = null)
        {
            if (stage == null) return;
            double p = Math.Max(0, Math.Min(1, progress));
            var app = Application.Current;
            if (app == null || app.Dispatcher.CheckAccess())
            {
                ApplyStageUpdate(stage, p, status);
                RecomputeInternal();
                return;
            }

            // 后台下载器可能每秒上报几十次进度。合并成一次 Dispatcher 更新，
            // 避免 UI 线程被大量 BeginInvoke/Recompute 淹没造成莫名卡顿。
            lock (_pendingUpdateLock)
            {
                PendingStageUpdate pending;
                if (!_pendingStageUpdates.TryGetValue(stage, out pending))
                {
                    pending = new PendingStageUpdate();
                    _pendingStageUpdates[stage] = pending;
                }
                pending.Progress = p;
                if (status != null) pending.Status = status;
                if (_stageUpdateDispatchScheduled) return;
                _stageUpdateDispatchScheduled = true;
            }
            app.Dispatcher.BeginInvoke(new Action(FlushStageUpdates), DispatcherPriority.Normal);
        }

        private void FlushStageUpdates()
        {
            List<KeyValuePair<SubTaskItem, PendingStageUpdate>> batch;
            lock (_pendingUpdateLock)
            {
                batch = _pendingStageUpdates.ToList();
                _pendingStageUpdates.Clear();
                _stageUpdateDispatchScheduled = false;
            }
            foreach (var kv in batch)
            {
                var stage = kv.Key;
                if (stage.State == TaskState.Success || stage.State == TaskState.Skipped ||
                    stage.State == TaskState.Failed || stage.State == TaskState.Canceled)
                    continue;
                ApplyStageUpdate(stage, kv.Value.Progress, kv.Value.Status);
            }
            RecomputeInternal();
        }

        private void ApplyStageUpdate(SubTaskItem stage, double progress, string status)
        {
            if (stage.State == TaskState.Pending) stage.State = TaskState.Running;
            stage.Progress = progress;
            if (status != null) stage.StatusText = status;

            // 让任务组头部/安装页也能看到"当前正在做什么"
            CurrentAction = string.IsNullOrEmpty(stage.StatusText)
                ? stage.Name
                : stage.Name + " · " + stage.StatusText;
        }

        public void CompleteStage(SubTaskItem stage)
        {
            if (stage == null) return;
            Dispatch(() =>
            {
                stage.Progress = 1;
                stage.State = TaskState.Success;
                stage.StatusText = TaskText.StatusValue("OK");
                RecomputeInternal();
            });
        }

        public void SkipStage(SubTaskItem stage, string reason = "Exists")
        {
            if (stage == null) return;
            Dispatch(() =>
            {
                stage.Progress = 1;
                stage.State = TaskState.Skipped;
                stage.StatusText = TaskText.StatusValue(
                    string.IsNullOrEmpty(reason) ? "Exists" : reason);
                RecomputeInternal();
            });
        }

        public void FailStage(SubTaskItem stage, string message = "Failed")
        {
            if (stage == null) return;
            Dispatch(() =>
            {
                stage.State = TaskState.Failed;
                stage.StatusText = TaskText.StatusValue(
                    string.IsNullOrEmpty(message) ? "Failed" : message);
                RecomputeInternal();
            });
        }

        private void RecomputeInternal()
        {
            if (Children.Count == 0) return;

            double totalWeight = 0, weighted = 0;
            int ok = 0, failed = 0;
            foreach (var c in Children)
            {
                double w = c.Weight > 0 ? c.Weight : 1.0;
                totalWeight += w;
                weighted += c.Progress * w;
                if (c.State == TaskState.Success || c.State == TaskState.Skipped) ok++;
                if (c.State == TaskState.Failed) failed++;
            }

            OverallProgress = totalWeight > 0 ? weighted / totalWeight : 0;
            // 一旦拿到真实进度，就让进度条进入确定模式；否则永远停在无限滚动样式。
            if (_isIndeterminate && OverallProgress > 0) IsIndeterminate = false;
            SummaryText = failed > 0
                ? $"{ok}/{Children.Count} ({failed} failed)"
                : $"{ok}/{Children.Count}";

            if (failed > 0) State = TaskState.Failed;
            else if (State == TaskState.Pending) State = TaskState.Running;

            // 注意：这里不再自动置 Success —— 由真正跑完任务的代码显式设置，
            // 避免中途"所有阶段刚好都完成"被误判成任务结束（会自动从任务页消失）。

            TaskCenter.Instance.NotifyStateChanged();
        }

        public void AppendLogs(System.Collections.Generic.IEnumerable<string> lines)
        {
            if (lines == null) return;
            Dispatch(() =>
            {
                foreach (var l in lines)
                {
                    if (string.IsNullOrEmpty(l)) continue;
                    LogLines.Add(l);
                    CurrentAction = l;
                }
                const int MaxLines = 2000;
                int excess = LogLines.Count - MaxLines;
                for (int i = 0; i < excess; i++) LogLines.RemoveAt(0);
            });
        }
    }
}
