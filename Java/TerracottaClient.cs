using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>陶瓦 0.4.2 本地 HTTP API 客户端与进程管理（HMCL 的 --hmcl 端口发现协议）。</summary>
    internal static class TerracottaClient
    {
        public sealed class State
        {
            public string Name = "";
            public int Index;
            public string Room = "";
            public string Url = "";
            public int ErrorType = -1;
            public string Difficulty = "";
            public List<string> Profiles = new List<string>();
        }

        private static int _port;
        private static Process _process;
        private static string _portFile;
        private static List<string> _nodes;
        public static bool IsRunning { get { return _port > 0; } }
        public static int ApiPort { get { return _port; } }

        public static async Task<int> EnsureStartedAsync()
        {
            if (_port > 0) return _port;
            if (!TerracottaManager.IsInstalled())
                throw new InvalidOperationException("陶瓦尚未安装，请先下载陶瓦");
            string tempDir = Path.Combine(Path.GetTempPath(), "jcl-terracotta");
            Directory.CreateDirectory(tempDir);
            _portFile = Path.Combine(tempDir, "http-" + Guid.NewGuid().ToString("N") + ".json");
            try { if (File.Exists(_portFile)) File.Delete(_portFile); } catch { }
            var psi = new ProcessStartInfo(TerracottaManager.ExePath, "--hmcl \"" + _portFile + "\"")
            {
                WorkingDirectory = TerracottaManager.RootDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            _process = Process.Start(psi);
            for (int i = 0; i < 160; i++)
            {
                if (File.Exists(_portFile))
                {
                    try
                    {
                        string text = File.ReadAllText(_portFile);
                        if (i == 0) { await Task.Delay(80); continue; }
                        var obj = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
                        object p; int port;
                        if (obj != null && obj.TryGetValue("port", out p) &&
                            int.TryParse(Convert.ToString(p), out port) && port > 0 && port < 65536)
                        {
                            _port = port;
                            App.AppLog.recordLog(App.AppLog.LogLevel.Info, "[Terracotta] 陶瓦已启动，本地 API 端口 " + port);
                            return port;
                        }
                    }
                    catch { /* 文件正在写入，继续等待 */ }
                }
                await Task.Delay(100);
            }
            throw new TimeoutException("陶瓦启动超时：未生成本地 API 端口文件");
        }

        public static async Task<State> GetStateAsync()
        {
            if (_port <= 0) return null;
            try
            {
                string json = await Task.Run(() => HttpGet("/state", 2500)).ConfigureAwait(false);
                var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return null;
                var s = new State();
                s.Name = Get(root, "state");
                int.TryParse(Get(root, "index"), out s.Index);
                s.Room = Get(root, "room");
                s.Url = Get(root, "url");
                s.Difficulty = Get(root, "difficulty");
                int.TryParse(Get(root, "type"), out s.ErrorType);
                var ps = root.ContainsKey("profiles") ? root["profiles"] as ArrayList : null;
                if (ps != null) foreach (var item in ps)
                {
                    var p = item as Dictionary<string, object>;
                    if (p != null) s.Profiles.Add(Get(p, "name"));
                }
                return s;
            }
            catch { return null; }
        }

        public static async Task HostAsync(string playerName)
        {
            await EnsureStartedAsync().ConfigureAwait(false);
            string query = "player=" + Uri.EscapeDataString(playerName ?? "");
            foreach (string node in await GetNodesAsync().ConfigureAwait(false))
                query += "&public_nodes=" + Uri.EscapeDataString(node);
            await Task.Run(() => HttpGet("/state/scanning?" + query, 15000)).ConfigureAwait(false);
        }

        public static async Task JoinAsync(string room, string playerName)
        {
            await EnsureStartedAsync().ConfigureAwait(false);
            room = (room ?? "").Trim();
            if (room.Length == 0) throw new ArgumentException("请输入房间邀请码");
            string query = "room=" + Uri.EscapeDataString(room) + "&player=" + Uri.EscapeDataString(playerName ?? "");
            foreach (string node in await GetNodesAsync().ConfigureAwait(false))
                query += "&public_nodes=" + Uri.EscapeDataString(node);
            await Task.Run(() => HttpGet("/state/guesting?" + query, 15000)).ConfigureAwait(false);
        }

        public static async Task ResetAsync()
        {
            if (_port > 0) await Task.Run(() => HttpGet("/state/ide", 3000)).ConfigureAwait(false);
        }

        public static async Task ShutdownAsync()
        {
            if (_port > 0)
            {
                try { await Task.Run(() => HttpGet("/panic?peaceful=true", 3000)).ConfigureAwait(false); }
                catch { }
            }
            _port = 0;
            try { if (_process != null) { _process.WaitForExit(2000); if (!_process.HasExited) _process.Kill(); } } catch { }
            _process = null;
            try { if (!string.IsNullOrEmpty(_portFile) && File.Exists(_portFile)) File.Delete(_portFile); } catch { }
        }

        private static async Task<List<string>> GetNodesAsync()
        {
            if (_nodes != null) return _nodes;
            _nodes = new List<string>();
            try
            {
                string json = await Task.Run(() => HttpGetUrl("https://terracotta.glavo.site/nodes", 6000)).ConfigureAwait(false);
                var arr = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as ArrayList;
                if (arr != null) foreach (var item in arr)
                {
                    var d = item as Dictionary<string, object>;
                    string url = d != null ? Get(d, "url") : null;
                    if (!string.IsNullOrEmpty(url)) _nodes.Add(url);
                }
            }
            catch { }
            return _nodes;
        }

        private static string HttpGet(string path, int timeout)
        {
            return HttpGetUrl("http://127.0.0.1:" + _port + path, timeout);
        }

        private static string HttpGetUrl(string url, int timeout)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = timeout; req.ReadWriteTimeout = timeout;
            req.UserAgent = "JerryCraftLauncher-Terracotta";
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream()))
                return reader.ReadToEnd();
        }

        private static string Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
        }
    }
}
