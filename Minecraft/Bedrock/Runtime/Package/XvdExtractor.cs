using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// MSIXVC 解包。核心循环与 Portal 的 MsiXVDStream.ExtractPart 一一对应：
    /// 数据页按 4 KiB 走，每页的 tweak 低 4 字节来自哈希树条目、[4,8) 是区域 ID、[8,16) 是 VdUid 前 8 字节；
    /// 哈希树条目每 170 个后面跳过 16 字节页头；两张 1 MiB 缓冲各自滚动续读。
    /// </summary>
    public sealed partial class XvdPackage
    {
        private const int WorkBufferSize = 1024 * 1024;
        private const int HashEntriesPerPage = 170;
        private const int HashPageHeaderSize = 16;
        private const int HashEntrySize = 24;

        /// <summary>
        /// 把包解到 destination。加密包必须传 cik。
        /// maxSegments / onlyEncryptedRegions 用于"只解几个文件"的校验场景（见 CLI 的 verify 命令）。
        /// </summary>
        public void Extract(string destination, Cik cik, IProgress<InstallProgress> progress,
            CancellationToken cancellationToken, int maxSegments = int.MaxValue, bool onlyEncryptedRegions = false)
        {
            if (string.IsNullOrEmpty(destination)) throw new ArgumentException("destination 不能为空", "destination");
            if (Header.IsEncrypted && cik == null)
                throw new InvalidOperationException("该 MSIXVC 已加密，必须提供 48 字节 CIK 才能解包");

            string outputRoot = Path.GetFullPath(destination);
            Directory.CreateDirectory(outputRoot);

            var regions = GetExtractionRegions();
            if (regions.Count == 0)
                throw new InvalidDataException("没有可解包的数据区域（包结构可能已变化）");

            XtsAes128 decryptor = Header.IsEncrypted ? new XtsAes128(cik.TKey, cik.DKey) : null;
            int written = 0;
            try
            {
                foreach (var region in regions)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    bool shouldDecrypt = Header.IsEncrypted && region.UsesEncryptionKey;
                    if (onlyEncryptedRegions && !shouldDecrypt) continue;

                    ExtractRegion(region, outputRoot, shouldDecrypt ? decryptor : null, progress, cancellationToken,
                        ref written, maxSegments);
                    if (written >= maxSegments) break;
                }
            }
            finally
            {
                if (decryptor != null) decryptor.Dispose();
            }

            if (progress != null)
                progress.Report(new InstallProgress(InstallState.Completed, Segments.Count, Segments.Count,
                    string.Empty, 0, null));
        }

        private void ExtractRegion(XvcRegion region, string outputRoot, XtsAes128 decryptor,
            IProgress<InstallProgress> progress, CancellationToken cancellationToken, ref int written, int maxSegments)
        {
            bool shouldDecrypt = decryptor != null;

            // tweak 的 [4,8) 固定为区域 ID，[8,16) 固定为 VdUid 的前 8 字节；
            // [0,4) 每页从哈希树条目里取，见下面的循环。
            var tweak = new byte[16];
            if (shouldDecrypt)
            {
                WriteUInt32LittleEndian(tweak, 4, region.Id);
                Buffer.BlockCopy(Header.VdUid, 0, tweak, 8, 8);
            }

            var dataBuffer = new byte[WorkBufferSize];
            var hashBuffer = new byte[WorkBufferSize];

            bool dataBufferStale = true;
            long dataFileOffset = (long)region.Offset;
            int dataBufferOffset = 0;

            bool hashBufferStale = Header.HasDataIntegrity;
            long hashFileOffset = 0;
            int hashBufferOffset = 0;
            ulong hashEntryId = 0;

            if (Header.HasDataIntegrity)
            {
                long relative = (long)region.Offset - Layout.UserDataOffset;
                if (relative < 0) relative = 0;
                hashFileOffset = CalculateHashBlockOffset(XvdMath.OffsetToPage((ulong)relative), out hashEntryId);
                hashBufferOffset = (int)(hashEntryId * HashEntrySize);
            }

            int segmentIndex = (int)region.FirstSegmentIndex;
            long pagesConsumed = 0;
            long regionPages = (long)XvdMath.OffsetToPage(region.Length);

            while (segmentIndex < Segments.Count && pagesConsumed < regionPages && written < maxSegments)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var segment = Segments[segmentIndex];
                string relativePath = segment.Path
                    .Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);

                string fullPath = Path.GetFullPath(Path.Combine(outputRoot, relativePath));
                StringComparison comparison = Path.DirectorySeparatorChar == '\\'
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
                if (!string.Equals(fullPath, outputRoot, comparison) &&
                    !fullPath.StartsWith(outputRoot + Path.DirectorySeparatorChar, comparison))
                    throw new InvalidDataException("包内路径越过了目标目录：" + segment.Path);

                string directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                long remaining = (long)segment.FileSize;
                using (var output = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None,
                           64 * 1024, false))
                {
                    // 注意：这里是 do/while 而不是 while —— 长度为 0 的段同样要占用一个数据页，
                    // 否则后续所有段的页偏移会整体错位（实测表现：文件内容变成"隔壁文件"的一段）。
                    do
                    {
                        if (hashBufferStale)
                        {
                            _stream.Position = hashFileOffset;
                            ReadExactly(_stream, hashBuffer, 0, hashBuffer.Length);
                            hashBufferStale = false;
                        }

                        if (dataBufferStale)
                        {
                            int want = (int)Math.Min(dataBuffer.Length, (regionPages - pagesConsumed) * XvdMath.PageSize);
                            _stream.Position = dataFileOffset;
                            ReadExactly(_stream, dataBuffer, 0, want);
                            dataBufferStale = false;
                        }

                        if (Header.HasDataIntegrity)
                        {
                            // 加密时哈希条目只有 20 字节有效，紧随其后的 4 字节是这一页的 tweak 低 32 位。
                            if (shouldDecrypt)
                            {
                                uint tweakLow = XvdHeader.ReadUInt32(hashBuffer, hashBufferOffset + HashEntryLength);
                                WriteUInt32LittleEndian(tweak, 0, tweakLow);
                            }

                            hashBufferOffset += HashEntrySize;
                            hashEntryId++;
                            if (hashEntryId == HashEntriesPerPage)
                            {
                                hashEntryId = 0;
                                hashBufferOffset += HashPageHeaderSize;
                            }

                            if (hashBufferOffset >= hashBuffer.Length)
                            {
                                hashFileOffset += hashBufferOffset;
                                hashBufferOffset = 0;
                                hashEntryId = 0;
                                hashBufferStale = true;
                            }
                        }

                        if (shouldDecrypt)
                            decryptor.Decrypt(dataBuffer, dataBufferOffset, XvdMath.PageSize, tweak);

                        int pageWrite = (int)Math.Min(remaining, XvdMath.PageSize);
                        output.Write(dataBuffer, dataBufferOffset, pageWrite);
                        remaining -= pageWrite;

                        dataBufferOffset += XvdMath.PageSize;
                        if (dataBufferOffset >= dataBuffer.Length)
                        {
                            dataFileOffset += dataBufferOffset;
                            dataBufferOffset = 0;
                            dataBufferStale = true;
                        }

                        pagesConsumed++;
                        if (progress != null && (pagesConsumed & 31) == 0)
                        {
                            progress.Report(new InstallProgress(InstallState.Extracting, segmentIndex,
                                Segments.Count, segment.Path, 0, null));
                        }
                    } while (remaining > 0);
                }

                written++;
                segmentIndex++;
            }
        }

        /// <summary>数据块号 → 哈希树里对应的块页在文件中的偏移。</summary>
        private long CalculateHashBlockOffset(ulong dataBlockIndex, out ulong entryIndex)
        {
            ulong pageIndex = HashTree.ComputeHashBlockPageIndex(
                Header.Kind, Layout.HashTreeLevels, Header.NumberOfHashedPages,
                dataBlockIndex, 0, out entryIndex, Header.IsResilient);

            return Layout.HashTreeOffset + (long)XvdMath.PageToOffset(pageIndex);
        }

        private static void WriteUInt32LittleEndian(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        /// <summary>解包结果里最关键的文件是否齐了。</summary>
        public IList<string> FindMissingCriticalFiles()
        {
            var required = new[] { BedrockConstants.GameExecutableName };
            var missing = new List<string>();
            foreach (string name in required)
            {
                if (!Segments.AnySegment(name)) missing.Add(name);
            }
            return missing;
        }
    }

    internal static class SegmentExtensions
    {
        public static bool AnySegment(this IList<XvdSegment> segments, string fileName)
        {
            if (segments == null) return false;
            foreach (var segment in segments)
            {
                if (segment.Path != null &&
                    segment.Path.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
