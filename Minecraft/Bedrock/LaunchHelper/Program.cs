using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using JerryCraft.Bedrock.Gdk;

namespace JerryCraft.Bedrock.LaunchHelper
{
    internal sealed class StderrLog : ILog
    {
        public void Info(string message) { Console.Error.WriteLine("[BedrockHelper] " + message); }
        public void Warn(string message) { Console.Error.WriteLine("[BedrockHelper] 警告: " + message); }
        public void Error(string message) { Console.Error.WriteLine("[BedrockHelper] 错误: " + message); }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                string instancePath = null;
                string policyText = "Independence";
                string preloadPath = null;
                string hookPath = null;
                bool hasSession = false;

                for (int i = 0; i < args.Length; i++)
                {
                    string name = args[i];
                    if (string.Equals(name, "--session", StringComparison.OrdinalIgnoreCase))
                    {
                        hasSession = true;
                        continue;
                    }
                    if (i + 1 >= args.Length) throw new ArgumentException("缺少参数值：" + name);
                    string value = args[++i];
                    if (string.Equals(name, "--instance", StringComparison.OrdinalIgnoreCase))
                        instancePath = value;
                    else if (string.Equals(name, "--policy", StringComparison.OrdinalIgnoreCase))
                        policyText = value;
                    else if (string.Equals(name, "--preload", StringComparison.OrdinalIgnoreCase))
                        preloadPath = value;
                    else if (string.Equals(name, "--hook", StringComparison.OrdinalIgnoreCase))
                        hookPath = value;
                    else
                        throw new ArgumentException("未知参数：" + name);
                }

                if (string.IsNullOrWhiteSpace(instancePath))
                    throw new ArgumentException("缺少 --instance 参数");
                if (!Directory.Exists(instancePath))
                    throw new DirectoryNotFoundException("基岩版实例目录不存在：" + instancePath);

                BedrockFolderPolicy policy;
                if (!Enum.TryParse(policyText, true, out policy))
                    policy = BedrockFolderPolicy.Independence;

                byte[] sessionPayload = null;
                if (hasSession)
                {
                    string base64 = Console.In.ReadToEnd().Trim();
                    if (base64.Length > 0) sessionPayload = Convert.FromBase64String(base64);
                }

                BedrockInstance instance = BedrockInstance.Load(instancePath);
                var options = new LaunchOptions
                {
                    WritePortalConfig = true,
                    Isolation = new IsolationOptions
                    {
                        Policy = policy,
                        PreloadDllPath = string.IsNullOrWhiteSpace(preloadPath) ? null : preloadPath,
                    },
                    XUserHookDllPath = string.IsNullOrWhiteSpace(hookPath) ? null : hookPath,
                    AccountSessionPayload = sessionPayload,
                };

                Process process = GdkLauncher.Launch(instance, options, new StderrLog());
                int pid = process.Id;
                process.Dispose();
                Console.Out.WriteLine("PID=" + pid);
                Console.Out.Flush();
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[BedrockHelper] 启动失败: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }
    }
}
