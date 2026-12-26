using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 参考 PCL 的分段下载思路：
    ///   - 单文件 1MB 以上尽量开多连接分段下载（全局最多 48 个连接）；
    ///   - 每个分段独立重试，失败会回退单线程；
    ///   - 速度过低（连续一段时间低于约 64KB/s）直接掐掉，交给调用方换下一个下载源；
    ///   - 对 bmclapi / gh-proxy 这类已知不爱支持 Range 的源强制单线程。
    /// </summary>
    internal static class SmartDownloader
    {
        private const long MinSizeForSplit = 1024 * 1024;   // 1MB 以下不分段
        private const int MaxThreadsPerFile = 16;
        private const long MinPartSize = 1024 * 1024;       // 每段至少 1MB
        private const int MaxRetryPerPart = 3;
        private const double SlowSpeedBytesPerSecond = 2 * 1024;   // 低于 2KB/s 且持续一段时间才算卡死
        private const int SlowCheckSeconds = 20;

        private static readonly SemaphoreSlim GlobalSlots = new SemaphoreSlim(48, 48);

        private static readonly HttpClient Client = CreateClient();

        private static HttpClient CreateClient()
        {
            ServicePointManager.DefaultConnectionLimit = 64;
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;

            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            };

            var client = new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };

            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.Accept.ParseAdd("*/*");

            return client;
        }

        public static async Task<bool> DownloadAsync(string url, string dest,
            Action<double> progress = null, CancellationToken ct = default(CancellationToken),
            string expectedSha256 = null, string expectedSha1 = null,
            string tempNamePrefix = null)
        {
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(dest)) return false;

            // 所有中间文件（分片、拼接后的完整临时文件）都放在启动器 tempPath 下，
            // 校验通过后才移动到最终位置；加载器下载会传入 loader 前缀按时间戳命名。
            string workDir;
            try
            {
                workDir = LoaderTempDirectory.Create(string.IsNullOrEmpty(tempNamePrefix)
                    ? "download" : tempNamePrefix);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:74");

                workDir = Path.Combine(App.tempPath, "Download_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(workDir);
            }
            string temp = Path.Combine(workDir, "download.tmp");
            var sw = Stopwatch.StartNew();
            App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                $"[SmartDownloader] 开始下载: {url} -> {dest} | 临时目录: {workDir}");

            try
            {
                Directory.CreateDirectory(workDir);

                long size = await GetSizeAsync(url, ct);
                bool canSplit = size >= MinSizeForSplit && SupportsSplit(url);
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    $"[SmartDownloader] 文件大小: {(size > 0 ? size.ToString() : "未知")} 字节 | 分段下载: {(canSplit ? "是" : "否")} | {url}");

                bool ok = false;

                if (canSplit)
                {
                    int parts = (int)Math.Min(MaxThreadsPerFile,
                        Math.Max(2, size / (2 * MinPartSize)));

                    if (parts >= 2)
                        ok = await DownloadPartsAsync(url, temp, size, parts, progress, ct);
                }

                if (!ok)
                {
                    if (canSplit)
                        App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[SmartDownloader] 分段下载未成功，回退单线程: " + url);
                    ok = await DownloadSingleAsync(url, temp, progress, ct);
                }

                if (!ok)
                {
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[SmartDownloader] 下载失败: " + url + " -> " + dest);
                    CleanupWorkDir(workDir);
                    return false;
                }

                // 拼接完成后先校验长度（有哈希时也校验哈希），通过后才移动到目标位置
                if (!VerifyCompleteFile(temp, size, expectedSha256, expectedSha1))
                {
                    CleanupWorkDir(workDir);
                    return false;
                }

                if (!MoveIntoPlace(temp, dest))
                {
                    CleanupWorkDir(workDir);
                    return false;
                }

                CleanupWorkDir(workDir);
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    $"[SmartDownloader] 下载完成: {dest} | 用时 {sw.Elapsed.TotalSeconds:F1}s");
                return true;
            }
            catch (Exception __jclEx) {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[SmartDownloader] 下载异常: " + url + " -> " + dest + " | " + __jclEx.GetType().Name + ": " + __jclEx.Message);

                CleanupWorkDir(workDir);
                return false;
            }
        }

        /// <summary>同步版本，给还在用同步下载的安装器调用。</summary>
        public static bool DownloadSync(string url, string dest,
            Action<double> progress = null, CancellationToken ct = default(CancellationToken),
            string expectedSha256 = null, string expectedSha1 = null,
            string tempNamePrefix = null)
        {
            return DownloadAsync(url, dest, progress, ct, expectedSha256, expectedSha1, tempNamePrefix)
                .GetAwaiter().GetResult();
        }

        // ===================== 校验 / 移动 / 清理 =====================

        private static bool VerifyCompleteFile(string file, long expectedSize,
            string expectedSha256, string expectedSha1)
        {
            try
            {
                if (!File.Exists(file)) return false;

                var info = new FileInfo(file);
                if (info.Length <= 0) return false;
                if (expectedSize >= 0 && info.Length != expectedSize) return false;

                if (!string.IsNullOrEmpty(expectedSha256))
                {
                    string actual = ComputeHash(file, SHA256.Create());
                    if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                        return false;
                }

                if (!string.IsNullOrEmpty(expectedSha1))
                {
                    string actual = ComputeHash(file, SHA1.Create());
                    if (!string.Equals(actual, expectedSha1, StringComparison.OrdinalIgnoreCase))
                        return false;
                }

                return true;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:170");
 return false; }
        }

        private static string ComputeHash(string file, HashAlgorithm algorithm)
        {
            using (algorithm)
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.SequentialScan))
            {
                byte[] hash = algorithm.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static bool MoveIntoPlace(string temp, string dest)
        {
            try
            {
                string dir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                if (File.Exists(dest)) File.Delete(dest);

                try
                {
                    File.Move(temp, dest);
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:200");

                    // 跨盘时退化为复制 + 删除临时文件
                    try { File.Copy(temp, dest, true); }
                    catch (Exception __jclInnerEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclInnerEx, "Java/Mod/SmartDownloader.cs:204");
 TryDelete(dest); return false; }
                    TryDelete(temp);
                }

                return File.Exists(dest);
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:210");

                return false;
            }
        }

        private static void CleanupWorkDir(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:218");
 }
        }

        // ===================== 单线程下载（带慢速检测） =====================

        private static async Task<bool> DownloadSingleAsync(string url, string dest,
            Action<double> progress, CancellationToken ct)
        {
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(TimeSpan.FromMinutes(30));

                    using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                    using (var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead,
                               timeout.Token))
                    {
                        if (!resp.IsSuccessStatusCode) return false;

                    long total = resp.Content.Headers.ContentLength ?? -1;

                    string dir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    long received = 0;
                    var lastCheck = Stopwatch.StartNew();
                    long lastBytes = 0;

                    using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write,
                                                   FileShare.None, 81920, true))
                    using (var stream = await resp.Content.ReadAsStreamAsync())
                    {
                        byte[] buffer = new byte[81920];
                        int read;

                        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, timeout.Token)) > 0)
                        {
                            fs.Write(buffer, 0, read);
                            received += read;

                            if (total > 0 && progress != null)
                                progress((double)received / total);

                            // 卡死检测：只有连续 SlowCheckSeconds 几乎没有数据才中断
                            if (lastCheck.Elapsed.TotalSeconds >= SlowCheckSeconds)
                            {
                                double speed = (received - lastBytes) / lastCheck.Elapsed.TotalSeconds;
                                lastCheck.Restart();
                                lastBytes = received;

                                if (speed < SlowSpeedBytesPerSecond)
                                {
                                    throw new TimeoutException("下载连接长时间无数据，已中断以尝试下一个源");
                                }
                            }
                        }
                    }

                    if (progress != null) progress(1);
                    return true;
                    }
                }
            }
            catch (Exception __jclEx) {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[SmartDownloader] 单线程下载失败: " + url + " -> " + dest + " | " + __jclEx.GetType().Name + ": " + __jclEx.Message);

                TryDelete(dest);
                return false;
            }
        }

        // ===================== 分段下载 =====================

        private static async Task<bool> DownloadPartsAsync(string url, string dest, long size,
            int parts, Action<double> progress, CancellationToken ct)
        {
            var partPaths = new List<string>();
            var tasks = new List<Task<bool>>();

            long receivedTotal = 0;
            var progressLock = new object();
            var lastReport = Stopwatch.StartNew();

            try
            {
                long partSize = size / parts;

                for (int i = 0; i < parts; i++)
                {
                    int index = i;

                    long start = index * partSize;
                    long end = (index == parts - 1) ? size - 1 : (start + partSize - 1);

                    string partPath = dest + ".part" + index;
                    partPaths.Add(partPath);
                    TryDelete(partPath);

                    tasks.Add(Task.Run(async () =>
                    {
                        bool ok = await DownloadPartWithRetryAsync(
                            url, partPath, start, end, index,
                            bytes =>
                            {
                                long total;
                                lock (progressLock)
                                {
                                    receivedTotal += bytes;
                                    total = receivedTotal;
                                }

                                if (progress != null && size > 0 && lastReport.ElapsedMilliseconds > 200)
                                {
                                    lastReport.Restart();
                                    progress(Math.Min(1.0, (double)total / size));
                                }
                            }, ct);

                        return ok;
                    }, ct));
                }

                bool[] results = await Task.WhenAll(tasks);
                foreach (var ok in results)
                {
                    if (!ok)
                    {
                        CleanupParts(partPaths);
                        return false;
                    }
                }

                // 合并
                string dir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                using (var output = new FileStream(dest, FileMode.Create, FileAccess.Write,
                                                   FileShare.None, 81920, true))
                {
                    foreach (var part in partPaths)
                    {
                        using (var input = new FileStream(part, FileMode.Open, FileAccess.Read,
                                                          FileShare.Read, 81920, true))
                        {
                            await input.CopyToAsync(output);
                        }
                    }
                }

                long finalLength = new FileInfo(dest).Length;
                if (finalLength != size)
                {
                    TryDelete(dest);
                    CleanupParts(partPaths);
                    return false;
                }

                if (progress != null) progress(1);
                CleanupParts(partPaths);
                return true;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:381");

                CleanupParts(partPaths);
                TryDelete(dest);
                return false;
            }
        }

        private static async Task<bool> DownloadPartWithRetryAsync(string url, string partPath,
            long start, long end, int index, Action<long> onBytes, CancellationToken ct)
        {
            for (int attempt = 1; attempt <= MaxRetryPerPart; attempt++)
            {
                try
                {
                    await GlobalSlots.WaitAsync(ct);
                    try
                    {
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            timeout.CancelAfter(TimeSpan.FromMinutes(15));

                            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                            {
                                req.Headers.Range = new RangeHeaderValue(start, end);

                                using (var resp = await Client.SendAsync(req,
                                           HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                                {
                                    if (resp.StatusCode != HttpStatusCode.PartialContent)
                                        return false;

                                    using (var fs = new FileStream(partPath, FileMode.Create,
                                                                   FileAccess.Write, FileShare.None, 81920, true))
                                    using (var stream = await resp.Content.ReadAsStreamAsync())
                                    {
                                        byte[] buffer = new byte[81920];
                                        int read;

                                        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length,
                                                   timeout.Token)) > 0)
                                        {
                                            fs.Write(buffer, 0, read);
                                            onBytes(read);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    finally
                    {
                        GlobalSlots.Release();
                    }

                    if (new FileInfo(partPath).Length == end - start + 1)
                        return true;

                    TryDelete(partPath);
                }
                catch (Exception __jclEx) {
                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:441");

                    TryDelete(partPath);
                }

                if (attempt < MaxRetryPerPart)
                    await Task.Delay(400 * attempt, ct);
            }

            return false;
        }

        // ===================== 工具 =====================

        private static async Task<long> GetSizeAsync(string url, CancellationToken ct)
        {
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Head, url))
                using (var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    if (resp.IsSuccessStatusCode && resp.Content.Headers.ContentLength.HasValue)
                        return resp.Content.Headers.ContentLength.Value;
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:466");
 }

            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Range = new RangeHeaderValue(0, 0);

                    using (var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        if (resp.StatusCode == HttpStatusCode.PartialContent &&
                            resp.Content.Headers.ContentRange != null &&
                            resp.Content.Headers.ContentRange.HasLength)
                        {
                            return resp.Content.Headers.ContentRange.Length.Value;
                        }
                    }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:485");
 }

            return -1;
        }

        private static bool SupportsSplit(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;

            string u = url.ToLowerInvariant();

            // 这些源对 Range 支持差，PCL 也是强制单线程
            if (u.Contains("bmclapi") || u.Contains("bangbang93") ||
                u.Contains("gh-proxy") || u.Contains("pcl2-server") ||
                u.Contains("meloong"))
            {
                return false;
            }

            return true;
        }

        private static void CleanupParts(List<string> parts)
        {
            foreach (var p in parts)
                TryDelete(p);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Mod/SmartDownloader.cs:515");
 }
        }
    }
}
