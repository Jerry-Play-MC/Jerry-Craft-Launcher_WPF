using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// MSIXVC 离线包下载器。
    ///
    /// 与 Portal 的 BedrockInstaller 下载段等价：
    ///  - 先按 MD5 命中缓存；
    ///  - GDK 包在 xboxlive CDN 上有多组等价域名，逐个测速选最快；
    ///  - 支持 Range 时 8 线程分片写入同一文件，否则退化为单流；
    ///  - 每个候选都要 MD5 通过才算成功，否则删掉换下一个；
    ///  - 只保留最近 2 个包。
    /// </summary>
    public sealed class PackageDownloader
    {
        private readonly HttpClient _client;

        public PackageDownloader(HttpClient client)
        {
            _client = client ?? Net.CreateClient();
        }

        /// <summary>
        /// 下载并校验一个包，返回本地路径。命中缓存时直接返回。
        /// </summary>
        public async Task<string> DownloadAsync(string url, string cacheDirectory, string fileName,
            string expectedMd5, IProgress<InstallProgress> progress, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(url)) throw new ArgumentException("url 不能为空", "url");
            if (string.IsNullOrEmpty(expectedMd5)) throw new ArgumentException("expectedMd5 不能为空", "expectedMd5");

            Directory.CreateDirectory(cacheDirectory);
            string packagePath = Path.Combine(cacheDirectory, fileName);

            if (File.Exists(packagePath) && Md5Matches(packagePath, expectedMd5))
            {
                Touch(packagePath);
                Report(progress, new InstallProgress(InstallState.Preparing, 1, 1, Path.GetFileName(packagePath), 0, null));
                return packagePath;
            }

            if (File.Exists(packagePath)) File.Delete(packagePath);

            var candidates = BuildMirrorCandidates(url);
            string fastest = candidates.Count > 1
                ? await SelectFastestSourceAsync(candidates, cancellationToken).ConfigureAwait(false)
                : null;

            var ordered = fastest == null
                ? candidates
                : new[] { fastest }.Concat(candidates.Where(c => !string.Equals(c, fastest, StringComparison.OrdinalIgnoreCase))).ToArray();

            Exception lastError = null;
            foreach (string candidate in ordered)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    Report(progress, new InstallProgress(InstallState.Downloading, 0, 0, Path.GetFileName(packagePath), 0, null));
                    await DownloadCoreAsync(candidate, packagePath, progress, cancellationToken).ConfigureAwait(false);

                    Report(progress, new InstallProgress(InstallState.Verifying, 1, 1, Path.GetFileName(packagePath), 0, null));
                    if (Md5Matches(packagePath, expectedMd5))
                    {
                        Touch(packagePath);
                        CleanupCache(cacheDirectory, packagePath);
                        return packagePath;
                    }

                    lastError = new InvalidOperationException("下载完成但 MD5 不匹配：" + candidate);
                }
                catch (OperationCanceledException)
                {
                    if (File.Exists(packagePath)) TryDelete(packagePath);
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }

                if (File.Exists(packagePath)) TryDelete(packagePath);
            }

            throw new InvalidOperationException(
                "所有下载源都失败或校验不通过：" + url, lastError);
        }

        /// <summary>只下载一段字节（用于探测文件头）。</summary>
        public async Task<byte[]> DownloadRangeAsync(string url, long start, long end, CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Range = new RangeHeaderValue(start, end);
                using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead,
                           cancellationToken).ConfigureAwait(false))
                {
                    if (response.StatusCode != HttpStatusCode.PartialContent)
                        throw new InvalidOperationException("该源不支持 Range 请求（HTTP " + (int)response.StatusCode + "）：" + url);
                    return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                }
            }
        }

        /// <summary>把 xboxlive CDN 的 URL 展开成多镜像候选（与 Portal 的 GetGdkDownloadUrls 一致）。</summary>
        public static IList<string> BuildMirrorCandidates(string url)
        {
            var result = new List<string> { url };
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return result;
            if (uri.Host.IndexOf("xboxlive", StringComparison.OrdinalIgnoreCase) < 0) return result;

            string[] hosts =
            {
                "assets1.xboxlive.cn", "assets2.xboxlive.cn",
                "assets1.xboxlive.com", "assets2.xboxlive.com",
                "xvcf1.xboxlive.com", "xvcf2.xboxlive.com",
                "d1.xboxlive.cn", "d2.xboxlive.cn",
                "d1.xboxlive.com", "d2.xboxlive.com"
            };

            foreach (string host in hosts)
            {
                var builder = new UriBuilder(uri) { Host = host };
                string candidate = builder.Uri.AbsoluteUri;
                if (!result.Contains(candidate, StringComparer.OrdinalIgnoreCase)) result.Add(candidate);
            }

            return result;
        }

        // ---------------- 内部实现 ----------------

        private struct ProbeResult
        {
            public string Url;
            public double Speed;
        }

        private async Task<string> SelectFastestSourceAsync(IList<string> candidates, CancellationToken cancellationToken)
        {
            var tasks = candidates.Select(c => ProbeAsync(c, cancellationToken)).ToArray();
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            return results.Where(r => r.Speed > 0)
                .OrderByDescending(r => r.Speed)
                .Select(r => r.Url)
                .FirstOrDefault();
        }

        private async Task<ProbeResult> ProbeAsync(string url, CancellationToken cancellationToken)
        {
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(12));
                    using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                    {
                        request.Headers.Range = new RangeHeaderValue(0, BedrockConstants.SourceProbeBytes - 1);
                        var stopwatch = Stopwatch.StartNew();
                        using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                                   timeout.Token).ConfigureAwait(false))
                        {
                            if (response.StatusCode != HttpStatusCode.PartialContent)
                                return new ProbeResult { Url = url, Speed = 0 };

                            using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            {
                                var buffer = new byte[BedrockConstants.DownloadBufferSize];
                                long total = 0;
                                while (total < BedrockConstants.SourceProbeBytes)
                                {
                                    int want = (int)Math.Min(buffer.Length, BedrockConstants.SourceProbeBytes - total);
                                    int read = await stream.ReadAsync(buffer, 0, want, timeout.Token).ConfigureAwait(false);
                                    if (read <= 0) break;
                                    total += read;
                                }

                                stopwatch.Stop();
                                bool complete = total == BedrockConstants.SourceProbeBytes;
                                return new ProbeResult
                                {
                                    Url = url,
                                    Speed = complete && stopwatch.Elapsed.TotalSeconds > 0
                                        ? total / stopwatch.Elapsed.TotalSeconds
                                        : 0
                                };
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested) throw;
                return new ProbeResult { Url = url, Speed = 0 };
            }
            catch (Exception)
            {
                return new ProbeResult { Url = url, Speed = 0 };
            }
        }

        private struct ContentInfo
        {
            public bool SupportsRange;
            public long Total;
        }

        private async Task DownloadCoreAsync(string url, string path, IProgress<InstallProgress> progress,
            CancellationToken cancellationToken)
        {
            var info = await TryGetContentInfoAsync(url, cancellationToken).ConfigureAwait(false);
            if (!info.SupportsRange || info.Total <= 0)
            {
                await DownloadSingleStreamAsync(url, path, progress, cancellationToken).ConfigureAwait(false);
                return;
            }

            await DownloadMultipartAsync(url, path, info.Total, progress, cancellationToken).ConfigureAwait(false);
        }

        private async Task<ContentInfo> TryGetContentInfoAsync(string url, CancellationToken cancellationToken)
        {
            var info = new ContentInfo();
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Range = new RangeHeaderValue(0, 0);
                using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                           cancellationToken).ConfigureAwait(false))
                {
                    if (response.StatusCode != HttpStatusCode.PartialContent)
                    {
                        // 有些镜像对 Range 返回 200 并给全长，此时退化为单流。
                        var length = response.Content.Headers.ContentLength;
                        info.Total = length.HasValue ? length.Value : 0;
                        return info;
                    }

                    var range = response.Content.Headers.ContentRange;
                    if (range != null && range.Length.HasValue && range.Length.Value > 0)
                    {
                        info.Total = range.Length.Value;
                        info.SupportsRange = true;
                    }

                    return info;
                }
            }
        }

        private async Task DownloadMultipartAsync(string url, string path, long total,
            IProgress<InstallProgress> progress, CancellationToken cancellationToken)
        {
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Write, 4096, true))
            {
                file.SetLength(total);
            }

            var counter = new long[1];
            var stopwatch = Stopwatch.StartNew();
            string item = Path.GetFileName(path);

            using (var progressCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                var progressTask = ReportLoopAsync(total, counter, stopwatch, progress, item, progressCts.Token);
                try
                {
                    int concurrency = BedrockConstants.DownloadConcurrency;
                    long segmentSize = (total + concurrency - 1) / concurrency;
                    var tasks = new List<Task>(concurrency);
                    for (int index = 0; index < concurrency; index++)
                    {
                        long start = index * segmentSize;
                        if (start >= total) break;
                        long end = Math.Min(start + segmentSize, total) - 1;
                        tasks.Add(DownloadRangeToFileAsync(url, path, start, end, counter, cancellationToken));
                    }

                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }
                finally
                {
                    progressCts.Cancel();
                    try { await progressTask.ConfigureAwait(false); }
                    catch (OperationCanceledException) { }
                }
            }

            Report(progress, new InstallProgress(InstallState.Downloading, total, total, item, 0, TimeSpan.Zero));
        }

        private async Task DownloadRangeToFileAsync(string url, string path, long start, long end, long[] counter,
            CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Range = new RangeHeaderValue(start, end);
                using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                           cancellationToken).ConfigureAwait(false))
                {
                    if (response.StatusCode != HttpStatusCode.PartialContent)
                        throw new HttpRequestException("下载源不支持分片下载：" + url);

                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Write,
                               BedrockConstants.DownloadBufferSize, true))
                    {
                        output.Seek(start, SeekOrigin.Begin);
                        var buffer = new byte[BedrockConstants.DownloadBufferSize];
                        int read;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, cancellationToken)
                                   .ConfigureAwait(false)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                            Interlocked.Add(ref counter[0], read);
                        }
                    }
                }
            }
        }

        private async Task DownloadSingleStreamAsync(string url, string path,
            IProgress<InstallProgress> progress, CancellationToken cancellationToken)
        {
            var counter = new long[1];
            var stopwatch = Stopwatch.StartNew();
            string item = Path.GetFileName(path);

            using (var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead,
                       cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? 0;

                using (var progressCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    var progressTask = ReportLoopAsync(total, counter, stopwatch, progress, item, progressCts.Token);
                    try
                    {
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
                                   BedrockConstants.DownloadBufferSize, true))
                        {
                            var buffer = new byte[BedrockConstants.DownloadBufferSize];
                            int read;
                            while ((read = await input.ReadAsync(buffer, 0, buffer.Length, cancellationToken)
                                       .ConfigureAwait(false)) > 0)
                            {
                                await output.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                                Interlocked.Add(ref counter[0], read);
                            }
                        }
                    }
                    finally
                    {
                        progressCts.Cancel();
                        try { await progressTask.ConfigureAwait(false); }
                        catch (OperationCanceledException) { }
                    }
                }
            }

            Report(progress, new InstallProgress(InstallState.Downloading, counter[0], counter[0], item, 0, TimeSpan.Zero));
        }

        private static async Task ReportLoopAsync(long total, long[] counter, Stopwatch stopwatch,
            IProgress<InstallProgress> progress, string item, CancellationToken cancellationToken)
        {
            if (progress == null)
            {
                // 没有订阅者也要保持计时器行为一致，直接等待取消即可。
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                return;
            }

            long lastBytes = 0;
            double lastSeconds = 0;
            while (true)
            {
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                long current = Interlocked.Read(ref counter[0]);
                double seconds = stopwatch.Elapsed.TotalSeconds;
                double speed = seconds > lastSeconds ? (current - lastBytes) / (seconds - lastSeconds) : 0;
                TimeSpan? remaining = speed > 0 && total > 0
                    ? TimeSpan.FromSeconds(Math.Max(0, (total - current) / speed))
                    : (TimeSpan?)null;

                progress.Report(new InstallProgress(InstallState.Downloading, current, total, item, speed, remaining));
                lastBytes = current;
                lastSeconds = seconds;
            }
        }

        private static void Report(IProgress<InstallProgress> progress, InstallProgress value)
        {
            if (progress != null) progress.Report(value);
        }

        public static string ComputeMd5(string path)
        {
            using (var md5 = MD5.Create())
            using (var stream = File.OpenRead(path))
            {
                return ToHex(md5.ComputeHash(stream));
            }
        }

        private static bool Md5Matches(string path, string expectedMd5)
        {
            try
            {
                return string.Equals(ComputeMd5(path), expectedMd5, StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static string ToHex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static void Touch(string path)
        {
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>只保留最近 N 个包，正在使用的那个永远保留。</summary>
        public static void CleanupCache(string cacheDirectory, string activePackagePath)
        {
            try
            {
                var stale = new DirectoryInfo(cacheDirectory)
                    .EnumerateFiles("*" + BedrockConstants.PackageExtension)
                    .Where(f => !string.Equals(f.FullName, activePackagePath, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Skip(BedrockConstants.RetainedPackageCount)
                    .ToList();

                foreach (var file in stale) TryDelete(file.FullName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
