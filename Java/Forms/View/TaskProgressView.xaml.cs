using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Java.Forms.View
{
    public partial class TaskProgressView : UserControl
    {
        public TaskProgressView()
        {
            InitializeComponent();
            DataContext = TaskCenter.Instance;
        }

        // ===================== 任务右键菜单 =====================
        // 目前有「取消」「删除任务」两项；以后要加自定义项：
        //   1) 在上面的 ContextMenu 里加 <MenuItem Tag="xxx" .../>；
        //   2) 在 TaskMenu_Opened 里根据任务状态设置 IsEnabled；
        //   3) 加一个 Click 处理（参考下面两个）。

        private void TaskMenu_Opened(object sender, RoutedEventArgs e)
        {
    // __jclUiGuard: 事件/异步入口统一保护，避免未捕获异常导致进程退出或静默失效
    try
    {

            var menu = sender as ContextMenu;
            var group = menu != null ? menu.DataContext as TaskGroup : null;
            if (menu == null || group == null) return;

            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                string tag = item.Tag as string;

                if (tag == "cancel")
                {
                    item.IsEnabled = group.CanCancel;
                }
                else if (tag == "remove")
                {
                    bool running = group.State == TaskState.Running || group.State == TaskState.Pending;
                    item.IsEnabled = !running;
                }
            }
        
    }
    catch (System.OperationCanceledException __jclCancel)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclCancel, "UI操作取消: Java/Forms/View/TaskProgressView.xaml.cs:21 TaskMenu_Opened");
    }
    catch (System.Exception __jclHandlerEx)
    {
        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclHandlerEx, "UI事件异常: Java/Forms/View/TaskProgressView.xaml.cs:21 TaskMenu_Opened");
        try
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.EmbeddedDialogHost.ShowMessage(
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages.LanguageManager.Get("Dialog.Error"),
                __jclHandlerEx.GetType().Name + ": " + __jclHandlerEx.Message);
        }
        catch (System.Exception __jclShowEx)
        {
            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclShowEx, "UI错误提示显示失败: Java/Forms/View/TaskProgressView.xaml.cs:21 TaskMenu_Opened");
        }
    }
}

        private void TaskMenu_CancelClick(object sender, RoutedEventArgs e)
        {
            var menuItem = sender as MenuItem;
            var group = menuItem != null ? menuItem.DataContext as TaskGroup : null;
            if (group == null || !group.CanCancel) return;

            group.Cancel();
        }

        private void TaskMenu_RemoveClick(object sender, RoutedEventArgs e)
        {
            var menuItem = sender as MenuItem;
            var group = menuItem != null ? menuItem.DataContext as TaskGroup : null;
            if (group != null)
                TaskCenter.Instance.RemoveGroup(group);
        }
    }
}
