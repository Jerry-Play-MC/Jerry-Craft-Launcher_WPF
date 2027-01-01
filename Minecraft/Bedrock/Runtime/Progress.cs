using System;

namespace JerryCraft.Bedrock.Gdk
{
    public enum InstallState
    {
        Preparing,
        Downloading,
        Verifying,
        Extracting,
        Completed
    }

    /// <summary>
    /// 安装进度。字段语义与 Portal 的 BedrockInstallProgress 对齐（Current/Total/Item/State + 速度/剩余）。
    /// 之所以不用枚举当 State，是因为 Portal 用字符串状态，将来对接 UI 时不用再翻译一遍。
    /// </summary>
    public sealed class InstallProgress
    {
        public InstallProgress(InstallState state, long current, long total, string item, double bytesPerSecond, TimeSpan? remaining)
        {
            State = state;
            Current = current;
            Total = total;
            Item = item ?? string.Empty;
            BytesPerSecond = bytesPerSecond;
            Remaining = remaining;
        }

        public InstallState State { get; private set; }
        public long Current { get; private set; }
        public long Total { get; private set; }
        public string Item { get; private set; }
        public double BytesPerSecond { get; private set; }
        public TimeSpan? Remaining { get; private set; }

        public double Fraction
        {
            get { return Total > 0 ? Math.Max(0d, Math.Min(1d, (double)Current / Total)) : 0d; }
        }

        public override string ToString()
        {
            return State + " " + Fraction.ToString("P0") + " " + Item;
        }
    }
}
