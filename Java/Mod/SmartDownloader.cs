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
        private const int MaxSegmentsPerFile = 64;          // 慢分片继续拆分时的上限
        private const int MaxSplitDepth = 4;
        private const int MaxRetryPerPart = 3;
        private const double SlowSpeedBytesPerSecond = 8 * 1024;   // 单段低于 8KB/s 持续一段时间就取消重下
        private const int SlowCheckSeconds = 8;
        private const double TailSlowSpeedBytesPerSecond = 128 * 1024;
        private const int TailSlowCheckSeconds = 3;
        private static volatile bool _tailMode;
        public static void SetTailMode(bool value) { _tailMode = value; }
        private sealed class TailSlowException : TimeoutException
        {
            public TailSlowException(string message) : base(message) { }
        }

        private static int ThreadLimit { get { return SettingsManager.GetDownloadThreadCount(); } }
        private static int MaxThreadsPerFile { get { return Math.Max(2, Math.Min(64, ThreadLimit / 2)); } }
        private static long MinPartSize { get { return SettingsManager.GetDownloadSegmentSizeKB() * 1024L; } }
        private static long MinSizeForSplit { get { return MinPartSize; } }

        private static readonly DynamicConcurrencyGate GlobalSlots = new DynamicConcurrencyGate();
        private static readonly SemaphoreSlim BmclSlots = new SemaphoreSlim(8, 8);
        private static bool IsBmclUrl(string url)
        {
            return !string.IsNullOrEmpty(url) &&
                   (url.IndexOf("bmclapi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    url.IndexOf("bangbang93", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private sealed class DynamicConcurrencyGate
        {
            private readonly object _lock = new object();
            private readonly Queue<Waiter> _waiters = new Queue<Waiter>();
            private int _active;
            private sealed class Waiter { public TaskCompletionSource<bool> Tcs = new TaskCompletionSource<bool>(); }
            public async Task WaitAsync(CancellationToken ct)
            {
                ct.ThrowIfCancellationRequested();
                Waiter waiter = null;
                lock (_lock)
                {
                    if (_active < SettingsManager.GetDownloadThreadCount()) { _active++; return; }
                    waiter = new Waiter();
                    _waiters.Enqueue(waiter);
                }
                using (var reg = ct.Register(() => waiter.Tcs.TrySetCanceled()))
                {
                    try { await waiter.Tcs.Task.ConfigureAwait(false); }
                    catch { throw; }
                }
            }
            public void Release()
            {
                List<TaskCompletionSource<bool>> wake = null;
                lock (_lock)
                {
                    if (_active > 0) _active--;
                    int limit = SettingsManager.GetDownloadThreadCount();
                    while (_waiters.Count > 0 && _active < limit)
                    {
                        var w = _waiters.Dequeue();
                        if (w.Tcs.Task.IsCompleted) continue;
                        _active++;
                        if (wake == null) wake = new List<TaskCompletionSource<bool>>();
                        wake.Add(w.Tcs);
                    }
                }
                if (wake != null)
                    foreach (var tcs in wake) tcs.TrySetResult(true);
            }
        }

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
                        Math.Max(2, size / MinPartSize));
                    if (IsBmclUrl(url))
                        parts = Math.Min(parts, Math.Max(2, Math.Min(4, ThreadLimit / 8)));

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
                    using (var resp = await SendWithHeaderTimeoutAsync(req, timeout.Token))
                    {
                        if (!resp.IsSuccessStatusCode) return false;

                    long total = resp.Content.Headers.ContentLength ?? -1;

                    string dir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    long received = 0;
                    var lastCheck = Stopwatch.StartNew();
                    var lastReport = Stopwatch.StartNew();
                    long lastBytes = 0;

                    using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write,
                                                   FileShare.None, 81920, true))
                    using (var stream = await resp.Content.ReadAsStreamAsync())
                    {
                        byte[] buffer = new byte[81920];
                        while (true)
                        {
                            int read;
                            // 单流模式下如果连接完全不再返回数据，15 秒后主动取消并换源。
                            using (var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
                            {
                                readTimeout.CancelAfter(TimeSpan.FromSeconds(15));
                                try
                                {
                                    read = await stream.ReadAsync(buffer, 0, buffer.Length, readTimeout.Token);
                                }
                                catch (OperationCanceledException)
                                {
                                    if (timeout.IsCancellationRequested) throw;
                                    throw new TimeoutException("单线程下载连接 15 秒无数据，已取消以重试");
                                }
                            }
                            if (read <= 0) break;
                            fs.Write(buffer, 0, read);
                            received += read;

                            if (total > 0 && progress != null && lastReport.ElapsedMilliseconds >= 500)
                            {
                                lastReport.Restart();
                                progress((double)received / total);
                            }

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

        private sealed class DownloadSegment
        {
            public long Start;
            public long End;
            public int Depth;
            public int Id;
            public long Length { get { return End - Start + 1; } }
        }

        private sealed class SegmentContext
        {
            public int NextId = 0;
        }

        private sealed class SegmentTracker
        {
            private int _remaining;
            private readonly object _lock = new object();
            public SegmentTracker(int count) { _remaining = count; }
            public bool IsDone { get { return Volatile.Read(ref _remaining) <= 0; } }
            public void Add(int count)
            {
                lock (_lock) { _remaining += count; }
            }
            public void Signal()
            {
                lock (_lock) { if (_remaining > 0) _remaining--; }
            }
        }

        /// <summary>
        /// 参考主流启动器的分段调度：直接写入预分配临时文件的偏移位置，
        /// 某个分片持续低速时取消它的请求，把剩余范围拆成更小分段重新排队，
        /// 而不是一直等最后几条慢连接拖到底。
        /// </summary>
        private static async Task<bool> DownloadPartsAsync(string url, string dest, long size,
            int parts, Action<double> progress, CancellationToken ct)
        {
            var queue = new System.Collections.Concurrent.ConcurrentQueue<DownloadSegment>();
            long initialPart = size / parts;
            int segmentsCreated = 0;
            for (int i = 0; i < parts; i++)
            {
                long start = i * initialPart;
                long end = (i == parts - 1) ? size - 1 : (start + initialPart - 1);
                queue.Enqueue(new DownloadSegment { Start = start, End = end, Id = segmentsCreated++, Depth = 0 });
            }

            var pending = new SegmentTracker(parts);
            var segmentContext = new SegmentContext { NextId = segmentsCreated };
            long receivedTotal = 0;
            double displayedTotal = 0;
            var progressLock = new object();
            var lastReport = Stopwatch.StartNew();
            int failed = 0;
            using (var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                try
                {
                    string dir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    // 预分配后每个分段用独立 FileStream 写自己的偏移区间。
                    using (var pre = new FileStream(dest, FileMode.Create, FileAccess.Write,
                                                    FileShare.ReadWrite, 81920, true))
                        pre.SetLength(size);

                    var workers = new List<Task>();
                    int workerCount = Math.Min(parts, MaxThreadsPerFile);
                    for (int w = 0; w < workerCount; w++)
                    {
                        workers.Add(Task.Run(async () =>
                        {
                            while (!runCts.IsCancellationRequested)
                            {
                                if (pending.IsDone) break;
                                DownloadSegment seg;
                                if (!queue.TryDequeue(out seg))
                                {
                                    try { await Task.Delay(20, runCts.Token); }
                                    catch (OperationCanceledException) { break; }
                                    continue;
                                }
                                await ProcessSegmentAsync(url, dest, seg, queue, pending,
                                    segmentContext, runCts.Token, pt =>
                                    {
                                        lock (progressLock)
                                        {
                                            receivedTotal += pt;
                                            if (progress == null || size <= 0 ||
                                                lastReport.ElapsedMilliseconds < 500) return;
                                            lastReport.Restart();
                                            double frac = Math.Min(1.0, (double)receivedTotal / size);
                                            if (frac < displayedTotal) frac = displayedTotal;
                                            displayedTotal = frac;
                                            progress(frac);
                                        }
                                    }, () =>
                                    {
                                        Interlocked.Exchange(ref failed, 1);
                                        runCts.Cancel();
                                    });
                            }
                        }, runCts.Token));
                    }
                    await Task.WhenAll(workers);
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    return false;
                }
                catch (Exception ex)
                {
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                        "[SmartDownloader] 分段下载异常: " + url + " -> " + dest + " | " + ex.Message);
                    return false;
                }
            }

            if (failed != 0) { TryDelete(dest); return false; }
            try
            {
                if (new FileInfo(dest).Length != size) { TryDelete(dest); return false; }
            }
            catch { TryDelete(dest); return false; }
            if (progress != null) progress(1);
            return true;
        }

        private static async Task ProcessSegmentAsync(string url, string dest, DownloadSegment seg,
            System.Collections.Concurrent.ConcurrentQueue<DownloadSegment> queue,
            SegmentTracker pending, SegmentContext segmentContext, CancellationToken ct, Action<long> onBytes,
            Action markFailed)
        {
            for (int attempt = 1; attempt <= MaxRetryPerPart; attempt++)
            {
                try
                {
                    await DownloadSegmentOnceAsync(url, dest, seg, onBytes, ct);
                    pending.Signal();
                    return;
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    // 慢速中断或单段超时，按失败重试/拆分处理。
                }
                catch (TailSlowException ex)
                {
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                        $"[SmartDownloader] 收尾高速模式：分段 {seg.Start}-{seg.End} 低于 128KB/s，重新请求（不计重试）: {ex.Message}");
                    attempt--;
                    try { await Task.Delay(150, ct); }
                    catch (OperationCanceledException) { throw; }
                    continue;
                }
                catch (Exception ex)
                {
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                        $"[SmartDownloader] 分段 {seg.Start}-{seg.End} 下载失败（第 {attempt}/{MaxRetryPerPart} 次）: {ex.Message}");
                }

                // 慢分片不要原样一直重试：把范围拆成更多小段，让空闲连接去下载。
                if (attempt < MaxRetryPerPart && seg.Length > MinPartSize && seg.Depth < MaxSplitDepth)
                {
                    int next = Interlocked.Add(ref segmentContext.NextId, 2);
                    if (next <= MaxSegmentsPerFile)
                    {
                        long middle = seg.Start + seg.Length / 2;
                        var left = new DownloadSegment { Start = seg.Start, End = middle - 1, Depth = seg.Depth + 1, Id = next - 2 };
                        var right = new DownloadSegment { Start = middle, End = seg.End, Depth = seg.Depth + 1, Id = next - 1 };
                        queue.Enqueue(left);
                        queue.Enqueue(right);
                        pending.Add(2);
                        pending.Signal();
                        return;
                    }
                }
                if (attempt < MaxRetryPerPart)
                {
                    try { await Task.Delay(250 * attempt, ct); }
                    catch (OperationCanceledException) { throw; }
                }
            }
            markFailed();
            pending.Signal();
        }

        private static async Task DownloadSegmentOnceAsync(string url, string dest, DownloadSegment seg,
            Action<long> onBytes, CancellationToken ct)
        {
            bool bmcl = IsBmclUrl(url);
            if (bmcl) await BmclSlots.WaitAsync(ct);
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
                        req.Headers.Range = new RangeHeaderValue(seg.Start, seg.End);
                        using (var resp = await SendWithHeaderTimeoutAsync(req, timeout.Token))
                        {
                            if (resp.StatusCode != HttpStatusCode.PartialContent)
                                throw new IOException("服务器未返回 206 Partial Content: " + resp.StatusCode);
                            using (var fs = new FileStream(dest, FileMode.Open, FileAccess.Write,
                                                           FileShare.ReadWrite, 81920, true))
                            using (var stream = await resp.Content.ReadAsStreamAsync())
                            {
                                fs.Seek(seg.Start, SeekOrigin.Begin);
                                byte[] buffer = new byte[81920];
                                long received = 0;
                                long lastBytes = 0;
                                var lastCheck = Stopwatch.StartNew();
                                int read;
                                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, timeout.Token)) > 0)
                                {
                                    fs.Write(buffer, 0, read);
                                    received += read;
                                    onBytes(read);
                                    double checkSeconds = _tailMode ? TailSlowCheckSeconds : SlowCheckSeconds;
                                    if (lastCheck.Elapsed.TotalSeconds >= checkSeconds)
                                    {
                                        double speed = (received - lastBytes) / lastCheck.Elapsed.TotalSeconds;
                                        lastBytes = received;
                                        lastCheck.Restart();
                                        double minSpeed = _tailMode ? TailSlowSpeedBytesPerSecond : SlowSpeedBytesPerSecond;
                                        if (received < seg.Length && speed < minSpeed)
                                        {
                                            if (_tailMode) throw new TailSlowException("收尾阶段分片低于最低速度");
                                            throw new TimeoutException("分片速度过慢，取消并重新分段下载");
                                        }
                                    }
                                }
                                if (received != seg.Length)
                                    throw new IOException("分片长度不完整: " + received + "/" + seg.Length);
                            }
                        }
                    }
                }
                }
                finally
                {
                    GlobalSlots.Release();
                }
            }
            finally
            {
                if (bmcl) BmclSlots.Release();
            }
        }

        // ===================== 工具 =====================

        private static async Task<long> GetSizeAsync(string url, CancellationToken ct)
        {
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Head, url))
                using (var resp = await SendWithHeaderTimeoutAsync(req, ct, 8))
                {
                    if (resp.IsSuccessStatusCode && resp.Content.Headers.ContentLength.HasValue)
                        return resp.Content.Headers.ContentLength.Value;
                }
            }
            catch (Exception __jclEx) {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[SmartDownloader] HEAD 大小探测失败: " + __jclEx.Message);
            }

            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Range = new RangeHeaderValue(0, 0);

                    using (var resp = await SendWithHeaderTimeoutAsync(req, ct, 8))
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
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[SmartDownloader] Range 大小探测失败: " + __jclEx.Message);
            }

            return -1;
        }

        /// <summary>只给建立连接/接收响应头设短超时；响应体读取仍由各下载流程的慢速检测控制。</summary>
        private static async Task<HttpResponseMessage> SendWithHeaderTimeoutAsync(HttpRequestMessage req,
            CancellationToken ct, int timeoutSeconds = 15)
        {
            using (var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                headerCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                try
                {
                    return await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, headerCts.Token);
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    throw new TimeoutException("下载响应头超时（" + timeoutSeconds + " 秒），已切换重试");
                }
            }
        }

        private static bool SupportsSplit(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;

            string u = url.ToLowerInvariant();

            // BMCLAPI 也允许分段，但上面会把单文件分片数压到 4，并用 BmclSlots 限制全局
            // 同时最多 8 个 BMCL 请求，避免再次触发 429；其它不支持 Range 的代理保持单线程。
            if (u.Contains("gh-proxy") || u.Contains("pcl2-server") ||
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
