using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class TaskCenter : ObservableObject
    {
        public static TaskCenter Instance { get; } = new TaskCenter();
        private TaskCenter() { }

        public ObservableCollection<TaskGroup> Groups { get; } = new ObservableCollection<TaskGroup>();

        private bool _isPanelOpen;
        public bool IsPanelOpen
        {
            get => _isPanelOpen;
            set => Set(ref _isPanelOpen, value);
        }

        public bool IsBusy => Groups.Any(g =>
            g.State == TaskState.Running || g.State == TaskState.Pending);

        public bool HasFailure => Groups.Any(g => g.State == TaskState.Failed);

        public TaskGroup CreateGroup(string name)
        {
            var g = new TaskGroup
            {
                Id = Guid.NewGuid().ToString("N"),
                GroupName = name,
                State = TaskState.Pending,
                OnExpanded = CollapseOthers,
            };
            Groups.Insert(0, g);
            g.IsExpanded = true;
            NotifyStateChanged();
            return g;
        }

        public void RemoveGroup(TaskGroup g)
        {
            if (g == null) return;

            var app = System.Windows.Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(new Action(() => RemoveGroup(g)));
                return;
            }

            // 删除运行中的任务视为取消任务，先通知后台流程停止再移除。
            if (g.State == TaskState.Running || g.State == TaskState.Pending)
            {
                try { g.Cancel(); } catch { }
            }
            if (Groups.Remove(g))
                NotifyStateChanged();
        }

        /// <summary>
        /// 成功完成后延时移除。延时期间如果状态又变回 Running（还有阶段要加），就不移除。
        /// </summary>
        public void ScheduleAutoRemove(TaskGroup g)
        {
            if (g == null) return;

            var app = System.Windows.Application.Current;
            if (app == null) return;

            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                var timer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(900)
                };

                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    if (g.State == TaskState.Success)
                        RemoveGroup(g);
                };

                timer.Start();
            }));
        }

        public void ClearFinished()
        {
            foreach (var g in Groups
                .Where(x => x.State == TaskState.Success || x.State == TaskState.Failed)
                .ToList())
                Groups.Remove(g);
            NotifyStateChanged();
        }

        private void CollapseOthers(TaskGroup target)
        {
            foreach (var g in Groups)
                if (!ReferenceEquals(g, target)) g.IsExpanded = false;
        }

        public void NotifyStateChanged()
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(HasFailure));
        }
    }
}
