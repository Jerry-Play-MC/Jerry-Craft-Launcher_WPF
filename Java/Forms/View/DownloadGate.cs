using System.Threading;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public static class DownloadGate
    {
        /// <summary>全进程共享的动态下载并发上限，实时读取设置里的下载线程数。</summary>
        public static readonly DynamicDownloadGate Global = new DynamicDownloadGate();
    }

    public sealed class DynamicDownloadGate
    {
        private readonly object _lock = new object();
        private int _active;
        public void Wait(CancellationToken ct)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                lock (_lock)
                {
                    int limit = SettingsManager.GetDownloadThreadCount();
                    if (_active < limit) { _active++; return; }
                }
                if (ct.WaitHandle.WaitOne(30)) ct.ThrowIfCancellationRequested();
            }
        }
        public void Release()
        {
            lock (_lock) { if (_active > 0) _active--; }
        }
    }
}
