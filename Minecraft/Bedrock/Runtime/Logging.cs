using System;

namespace JerryCraft.Bedrock.Gdk
{
    public interface ILog
    {
        void Info(string message);
        void Warn(string message);
        void Error(string message);
    }

    public sealed class NullLog : ILog
    {
        public static readonly NullLog Instance = new NullLog();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
    }

    public sealed class ConsoleLog : ILog
    {
        private readonly object _gate = new object();

        public void Info(string message) { Write("INFO ", message); }
        public void Warn(string message) { Write("WARN ", message); }
        public void Error(string message) { Write("ERROR", message); }

        private void Write(string level, string message)
        {
            lock (_gate)
            {
                Console.WriteLine("[" + level + "] " + message);
            }
        }
    }
}
