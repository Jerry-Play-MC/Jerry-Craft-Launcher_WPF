using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>由文件头推导出的各段绝对偏移。可用 16 KiB 的头片段单独计算，不需要完整包。</summary>
    public sealed class XvdLayout
    {
        public long MutableDataOffset { get; internal set; }
        public long HashTreeOffset { get; internal set; }
        public long UserDataOffset { get; internal set; }
        public long XvcInfoOffset { get; internal set; }
        public ulong HashTreePageCount { get; internal set; }
        public ulong HashTreeLevels { get; internal set; }
    }

    /// <summary>XVD 哈希树页数 / 数据块定位（与 Portal 的 CalculateNumberHashPages / ComputeHashBlockIndexForDataBlock 等价）。</summary>
    public static class HashTree
    {
        private static readonly ulong[] LevelMultiplier = { 1, 170, 170UL * 170, 170UL * 170 * 170, 170UL * 170 * 170 * 170 };

        /// <summary>
        /// 计算哈希树占用的页数。每页 170 条 × 24 字节 + 16 字节页头 = 4096。
        /// 逐层 170 倍递增，最多 4 层。
        /// </summary>
        public static ulong CalculateNumberHashPages(ulong hashedPages, bool resilient, out ulong levels)
        {
            ulong total = (hashedPages + 169) / 170;
            levels = 1;

            if (total > 1)
            {
                ulong current = 2;
                while (current > 1)
                {
                    ulong levelPages = levels >= 4 ? 0 : DivideRoundUp(hashedPages, LevelMultiplier[levels + 1]);
                    current = levelPages;
                    levels++;
                    total += levelPages;
                }
            }

            if (resilient) total *= 2;
            return total;
        }

        /// <summary>给定数据块号，返回它所在哈希树块的页索引，并输出树内条目序号（0..169）。</summary>
        public static ulong ComputeHashBlockPageIndex(XvdKind kind, ulong hashTreeLevels, ulong totalHashedPages,
            ulong dataBlockIndex, uint level, out ulong entryIndexInBlock, bool resilient = false)
        {
            entryIndexInBlock = 0;

            if ((uint)kind > 1 || level > 3) return 0xFFFF;

            entryIndexInBlock = level == 0
                ? dataBlockIndex % 170
                : (dataBlockIndex / LevelMultiplier[level]) % 170;

            if (level == 3) return 0;

            ulong depth = hashTreeLevels;
            ulong pageIndex = dataBlockIndex / LevelMultiplier[level + 1];

            if (depth > level) depth -= level + 1; else depth = 0;

            if (level == 0 && depth != 0)
            {
                pageIndex += DivideRoundUp(totalHashedPages, LevelMultiplier[2]);
                depth--;
            }

            if ((level == 0 || level == 1) && depth != 0)
            {
                pageIndex += DivideRoundUp(totalHashedPages, LevelMultiplier[3]);
                depth--;
            }

            if (depth != 0)
            {
                pageIndex += DivideRoundUp(totalHashedPages, LevelMultiplier[4]);
            }

            if (resilient) pageIndex *= 2;
            return pageIndex;
        }

        private static ulong DivideRoundUp(ulong value, ulong divisor)
        {
            return (value + divisor - 1) / divisor;
        }
    }

    /// <summary>
    /// MSIXVC（XVD）离线包。只负责"读 + 解析 + 解包"，不含下载与注册。
    ///
    /// 布局（实测 1.26.7003）：
    ///   [0, 4096)            XVD 头（含 512 字节签名）
    ///   [4096, 12288)        保留/对齐
    ///   [12288, +可变数据)    MutableData（1 页）
    ///   [16384, +哈希树)      HashTree，170 条/页
    ///   [+哈希树, +用户数据)  用户数据（含 AppxManifest.xml / SegmentMetadata.bin 等）
    ///   [+用户数据, +XVC)     XvcInfo + Region 表 + UpdateSegment 表
    ///   [区域 Offset, +Length) 实际文件数据，按 XVC 区域切分，可加密
    /// </summary>
    public sealed partial class XvdPackage : IDisposable
    {
        private readonly FileStream _stream;

        private XvdPackage(FileStream stream)
        {
            _stream = stream;
        }

        public XvdHeader Header { get; private set; }
        public XvdLayout Layout { get; private set; }
        public XvcInfo Info { get; private set; }

        public string PackageFullName { get; private set; }
        public IList<PackageFileEntry> PackageFiles { get; private set; }
        public IList<XvdSegment> Segments { get; private set; }
        public IList<XvcRegion> Regions { get; private set; }
        public IList<XvcUpdateSegment> UpdateSegments { get; private set; }

        public long PackageSize { get { return _stream.Length; } }

        /// <summary>加密时每条哈希记录 20 字节，明文 24 字节。</summary>
        public int HashEntryLength { get { return Header.IsEncrypted ? 20 : 24; } }

        public static XvdPackage Open(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path 不能为空", "path");
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                var package = new XvdPackage(stream);
                package.Parse();
                return package;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        /// <summary>只读文件头（用于下载前的 16 KiB 探测）。</summary>
        public static XvdHeader ReadHeader(Stream stream)
        {
            var buffer = new byte[XvdHeader.Size];
            stream.Position = 0;
            ReadExactly(stream, buffer, 0, buffer.Length);
            return XvdHeader.Parse(buffer);
        }

        /// <summary>只用文件头就能算出的偏移布局。</summary>
        public static XvdLayout ComputeLayout(XvdHeader header)
        {
            ulong levels;
            ulong hashTreePages = HashTree.CalculateNumberHashPages(header.NumberOfHashedPages, header.IsResilient, out levels);

            long mutableDataOffset = (long)XvdMath.PageToOffset(header.EmbeddedXvdPageCount) + XvdMath.HeaderInclSignatureSize;
            long hashTreeOffset = (long)header.MutableDataLength + mutableDataOffset;
            long userDataOffset = (header.HasDataIntegrity ? (long)XvdMath.PageToOffset(hashTreePages) : 0) + hashTreeOffset;
            long xvcInfoOffset = userDataOffset + (long)XvdMath.PageToOffset(header.UserDataPageCount);

            return new XvdLayout
            {
                MutableDataOffset = mutableDataOffset,
                HashTreeOffset = hashTreeOffset,
                UserDataOffset = userDataOffset,
                XvcInfoOffset = xvcInfoOffset,
                HashTreePageCount = hashTreePages,
                HashTreeLevels = levels
            };
        }

        private void Parse()
        {
            Header = ReadHeader(_stream);
            Layout = ComputeLayout(Header);

            if (Layout.XvcInfoOffset + Header.XvcDataLength > _stream.Length)
                throw new InvalidDataException(
                    "文件长度不足：期望至少 " + (Layout.XvcInfoOffset + Header.XvcDataLength) +
                    " 字节，实际 " + _stream.Length + " 字节（可能下载不完整）");

            ParseUserData();
            ParseSegmentMetadata();
            ParseXvcArea();
        }

        private void ParseUserData()
        {
            if (Header.UserDataLength == 0 || Header.UserDataLength > 256 * 1024 * 1024)
                throw new InvalidDataException("用户数据长度异常：" + Header.UserDataLength);

            var userData = new byte[Header.UserDataLength];
            _stream.Position = Layout.UserDataOffset;
            ReadExactly(_stream, userData, 0, userData.Length);

            uint headerLength = XvdHeader.ReadUInt32(userData, 0);
            uint headerVersion = XvdHeader.ReadUInt32(userData, 4);
            uint headerType = XvdHeader.ReadUInt32(userData, 8);

            PackageFiles = new List<PackageFileEntry>();
            if (headerType != 0) return; // 只认识 PackageFiles(0)
            if (headerLength == 0 || headerLength > (uint)userData.Length) return;

            int position = (int)headerLength;
            if (position + 4 + 520 + 4 > userData.Length) return;

            uint packageVersion = XvdHeader.ReadUInt32(userData, position);
            PackageFullName = XvcInfo.ReadUtf16(userData, position + 4, 520);
            uint fileCount = XvdHeader.ReadUInt32(userData, position + 4 + 520);

            const int entrySize = 520 + 4 + 4;
            long entryBase = position + 4 + 520 + 4;
            if (entryBase + (long)entryCountSafe(fileCount) * entrySize > userData.Length)
                throw new InvalidDataException("用户数据文件表越界（fileCount=" + fileCount + "）");

            for (int i = 0; i < fileCount; i++)
            {
                int entryOffset = (int)(entryBase + (long)i * entrySize);
                string filePath = XvcInfo.ReadUtf16(userData, entryOffset, 520);
                uint size = XvdHeader.ReadUInt32(userData, entryOffset + 520);
                uint offset = XvdHeader.ReadUInt32(userData, entryOffset + 524);

                long contentOffset = (long)position + offset;
                if (contentOffset < 0 || contentOffset + size > userData.Length) continue;

                var content = new byte[size];
                Buffer.BlockCopy(userData, (int)contentOffset, content, 0, (int)size);

                PackageFiles.Add(new PackageFileEntry
                {
                    Path = filePath,
                    Size = size,
                    Offset = offset,
                    Content = content
                });
            }

            _ = headerVersion;
            _ = packageVersion;
        }

        private static int entryCountSafe(uint count)
        {
            return count > 100000 ? 100000 : (int)count;
        }

        private void ParseSegmentMetadata()
        {
            Segments = new List<XvdSegment>();

            var metadataFile = PackageFiles.FirstOrDefault(
                f => string.Equals(f.Path, "SegmentMetadata.bin", StringComparison.OrdinalIgnoreCase));
            if (metadataFile == null || metadataFile.Content == null) return;

            var data = metadataFile.Content;
            if (data.Length < 100) return;

            uint headerLength = XvdHeader.ReadUInt32(data, 12);
            uint segmentCount = XvdHeader.ReadUInt32(data, 16);
            if (segmentCount > 1000000) throw new InvalidDataException("段数量异常：" + segmentCount);

            long tableBase = 100; // SegmentMetadataHeader 结构体固定 100 字节
            long pathsBase = (long)headerLength + (long)segmentCount * 16;
            if (tableBase + (long)segmentCount * 16 > data.Length)
                throw new InvalidDataException("段表越界");
            if (pathsBase > data.Length)
                throw new InvalidDataException("段路径区越界");

            for (int i = 0; i < segmentCount; i++)
            {
                int entryOffset = (int)(tableBase + (long)i * 16);
                ushort flags = XvdHeader.ReadUInt16(data, entryOffset);
                ushort pathLength = XvdHeader.ReadUInt16(data, entryOffset + 2);
                uint pathOffset = XvdHeader.ReadUInt32(data, entryOffset + 4);
                ulong fileSize = XvdHeader.ReadUInt64(data, entryOffset + 8);

                long pathPosition = pathsBase + pathOffset;
                if (pathPosition < 0 || pathPosition + pathLength * 2 > data.Length)
                    throw new InvalidDataException("段路径越界（index=" + i + "）");

                Segments.Add(new XvdSegment
                {
                    Flags = flags,
                    Path = System.Text.Encoding.Unicode.GetString(data, (int)pathPosition, pathLength * 2),
                    FileSize = fileSize
                });
            }
        }

        private void ParseXvcArea()
        {
            if (Header.XvcDataLength < XvcInfo.SerializedSize)
                throw new InvalidDataException("XVC 元信息长度不足：" + Header.XvcDataLength);

            var buffer = new byte[Header.XvcDataLength];
            _stream.Position = Layout.XvcInfoOffset;
            ReadExactly(_stream, buffer, 0, buffer.Length);

            Info = XvcInfo.Parse(buffer);

            Regions = new List<XvcRegion>();
            UpdateSegments = new List<XvcUpdateSegment>();

            int position = XvcInfo.SerializedSize;

            if (Info.Version >= 1)
            {
                long regionBytes = (long)Info.RegionCount * XvcRegion.Size;
                if (regionBytes > 0 && position + regionBytes <= buffer.Length)
                {
                    for (int i = 0; i < Info.RegionCount; i++)
                        Regions.Add(XvcRegion.Parse(buffer, position + i * XvcRegion.Size));
                    position += (int)regionBytes;
                }

                long segmentBytes = (long)Info.UpdateSegmentCount * XvcUpdateSegment.Size;
                if (segmentBytes > 0 && position + segmentBytes <= buffer.Length)
                {
                    for (int i = 0; i < Info.UpdateSegmentCount; i++)
                        UpdateSegments.Add(XvcUpdateSegment.Parse(buffer, position + i * XvcUpdateSegment.Size));
                    position += (int)segmentBytes;
                }
                // Version >= 2 还有 RegionSpecifier 数组；当前 Minecraft 包里计数为 0，按需跳过。
            }

            foreach (var region in Regions)
            {
                if (region.Offset + region.Length > (ulong)_stream.Length)
                    throw new InvalidDataException(string.Format(
                        "区域 0x{0:X8} 越界：offset={1} length={2} fileSize={3}",
                        region.Id, region.Offset, region.Length, _stream.Length));
            }
        }

        /// <summary>
        /// 需要解包的区域。与 Portal 的过滤条件一致：
        /// 首段索引非 0（真正的文件数据区），或起点正好等于第一个更新段所在页。
        /// </summary>
        public IList<XvcRegion> GetExtractionRegions()
        {
            ulong firstSegmentOffset = UpdateSegments.Count > 0
                ? XvdMath.PageToOffset(UpdateSegments[0].PageNum)
                : 0UL;

            return Regions
                .Where(r => r.FirstSegmentIndex != 0 || firstSegmentOffset == r.Offset)
                .ToList();
        }

        /// <summary>包里可见的加密密钥 ID（非全零项）。</summary>
        public IList<Guid> GetEncryptionKeyIds()
        {
            if (Info == null) return new List<Guid>();
            return Info.EncryptionKeyIds
                .Where(g => g != Guid.Empty)
                .Take(Math.Max(1, (int)Info.KeyCount))
                .ToList();
        }

        internal static void ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int got = stream.Read(buffer, offset + read, count - read);
                if (got <= 0) throw new EndOfStreamException("读取越过了文件末尾");
                read += got;
            }
        }

        public void Dispose()
        {
            _stream.Dispose();
        }
    }
}
