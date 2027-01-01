using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace JerryCraft.Bedrock.Gdk
{
    [Flags]
    public enum XvdVolumeAttributes : uint
    {
        ReadOnly = 1,
        EncryptionDisabled = 2,
        DataIntegrityDisabled = 4,
        LegacySectorSize = 8,
        ResiliencyEnabled = 0x10,
        SraReadOnly = 0x20,
        RegionIdInXts = 0x40,
        EraSpecific = 0x80
    }

    public enum XvdKind : uint
    {
        Fixed = 0,
        Dynamic = 1
    }

    [Flags]
    public enum XvcRegionFlags : uint
    {
        Resident = 1,
        InitialPlay = 2,
        Preview = 4,
        FileSystemMetadata = 8,
        Present = 0x10,
        OnDemand = 0x20,
        Available = 0x40
    }

    /// <summary>MSIXVC 页/偏移换算（固定 4 KiB 页）。</summary>
    public static class XvdMath
    {
        public const int PageSize = 4096;

        /// <summary>XVD 头（含 512 字节签名）区域的固定长度；数据从 12288 之后开始。</summary>
        public const int HeaderInclSignatureSize = 12288;

        public static ulong BytesToPages(ulong bytes) { return (bytes + (ulong)PageSize - 1) / (ulong)PageSize; }
        public static ulong PageToOffset(ulong pages) { return pages * (ulong)PageSize; }
        public static ulong OffsetToPage(ulong offset) { return offset / (ulong)PageSize; }
    }

    /// <summary>
    /// XVD（MSIXVC）文件头，固定 4096 字节、Pack=1。字段偏移已用真实 Minecraft 1.26.7003 包逐字节核对：
    ///   512  magic "msft-xvd"   520 volumes   536 driveSize   544 vdUid
    ///   640  kind   644 category 648..664 各段长度   1136 mutableDataPageCount
    /// </summary>
    public sealed class XvdHeader
    {
        public const int Size = 4096;

        public string Magic { get; internal set; }
        public XvdVolumeAttributes Volumes { get; internal set; }
        public uint FormatVersion { get; internal set; }
        public long FileTimeCreated { get; internal set; }
        public ulong DriveSize { get; internal set; }
        public byte[] VdUid { get; internal set; }
        public XvdKind Kind { get; internal set; }
        public uint Category { get; internal set; }
        public uint EmbeddedXvdLength { get; internal set; }
        public uint UserDataLength { get; internal set; }
        public uint XvcDataLength { get; internal set; }
        public uint DynamicHeaderLength { get; internal set; }
        public uint BlockSize { get; internal set; }
        public ushort PackageVersion1 { get; internal set; }
        public ushort PackageVersion2 { get; internal set; }
        public ushort PackageVersion3 { get; internal set; }
        public ushort PackageVersion4 { get; internal set; }
        public byte MutableDataPageCount { get; internal set; }
        public ulong ResilientDataOffset { get; internal set; }
        public uint ResilientDataLength { get; internal set; }

        public bool IsEncrypted { get { return (Volumes & XvdVolumeAttributes.EncryptionDisabled) == 0; } }
        public bool HasDataIntegrity { get { return (Volumes & XvdVolumeAttributes.DataIntegrityDisabled) == 0; } }
        public bool IsResilient { get { return (Volumes & XvdVolumeAttributes.ResiliencyEnabled) != 0; } }
        public bool HasRegionIdInXts { get { return (Volumes & XvdVolumeAttributes.RegionIdInXts) != 0; } }

        public ulong MutableDataLength { get { return XvdMath.PageToOffset(MutableDataPageCount); } }
        public ulong EmbeddedXvdPageCount { get { return XvdMath.BytesToPages(EmbeddedXvdLength); } }
        public ulong UserDataPageCount { get { return XvdMath.BytesToPages(UserDataLength); } }
        public ulong XvcInfoPageCount { get { return XvdMath.BytesToPages(XvcDataLength); } }
        public ulong DynamicHeaderPageCount { get { return XvdMath.BytesToPages(DynamicHeaderLength); } }
        public ulong DrivePageCount { get { return XvdMath.BytesToPages(DriveSize); } }

        public ulong NumberOfHashedPages
        {
            get { return DrivePageCount + UserDataPageCount + XvcInfoPageCount + DynamicHeaderPageCount; }
        }

        public ulong NumberOfMetadataPages
        {
            get { return UserDataPageCount + XvcInfoPageCount + DynamicHeaderPageCount; }
        }

        /// <summary>从 4096 字节的头缓冲解析。</summary>
        public static XvdHeader Parse(byte[] buffer)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            if (buffer.Length < Size)
                throw new InvalidDataException("XVD 头不足 " + Size + " 字节，实际 " + buffer.Length);

            var header = new XvdHeader
            {
                Magic = Encoding.ASCII.GetString(buffer, 512, 8).TrimEnd('\0'),
                Volumes = (XvdVolumeAttributes)ReadUInt32(buffer, 520),
                FormatVersion = ReadUInt32(buffer, 524),
                FileTimeCreated = ReadInt64(buffer, 528),
                DriveSize = ReadUInt64(buffer, 536),
                VdUid = Slice(buffer, 544, 16),
                Kind = (XvdKind)ReadUInt32(buffer, 640),
                Category = ReadUInt32(buffer, 644),
                EmbeddedXvdLength = ReadUInt32(buffer, 648),
                UserDataLength = ReadUInt32(buffer, 652),
                XvcDataLength = ReadUInt32(buffer, 656),
                DynamicHeaderLength = ReadUInt32(buffer, 660),
                BlockSize = ReadUInt32(buffer, 664),
                PackageVersion1 = ReadUInt16(buffer, 956),
                PackageVersion2 = ReadUInt16(buffer, 958),
                PackageVersion3 = ReadUInt16(buffer, 960),
                PackageVersion4 = ReadUInt16(buffer, 962),
                MutableDataPageCount = buffer[1136],
                ResilientDataOffset = ReadUInt64(buffer, 4084),
                ResilientDataLength = ReadUInt32(buffer, 4092)
            };

            if (header.Magic != "msft-xvd")
                throw new InvalidDataException("不是 MSIXVC/XVD 包（magic = '" + header.Magic + "'）");

            return header;
        }

        /// <summary>版本四段在文件里是 (Revision, Build, Minor, Major)，转成常规写法。</summary>
        public string PackageVersion
        {
            get { return PackageVersion4 + "." + PackageVersion3 + "." + PackageVersion2 + "." + PackageVersion1; }
        }

        internal static byte[] Slice(byte[] source, int offset, int count)
        {
            var result = new byte[count];
            Buffer.BlockCopy(source, offset, result, 0, count);
            return result;
        }

        internal static ushort ReadUInt16(byte[] b, int o) { return (ushort)(b[o] | (b[o + 1] << 8)); }
        internal static uint ReadUInt32(byte[] b, int o)
        {
            return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        }
        internal static ulong ReadUInt64(byte[] b, int o)
        {
            ulong low = ReadUInt32(b, o);
            ulong high = ReadUInt32(b, o + 4);
            return low | (high << 32);
        }
        internal static long ReadInt64(byte[] b, int o) { return (long)ReadUInt64(b, o); }
    }

    /// <summary>XVC 元信息（位于用户数据之后）。字段偏移已实测核对，总长 3496。</summary>
    public sealed class XvcInfo
    {
        public byte[] ContentId { get; internal set; }
        public IList<Guid> EncryptionKeyIds { get; internal set; }
        public string Description { get; internal set; }
        public uint Version { get; internal set; }
        public uint RegionCount { get; internal set; }
        public uint Flags { get; internal set; }
        public ushort KeyCount { get; internal set; }
        public uint InitialPlayRegionId { get; internal set; }
        public ulong InitialPlayOffset { get; internal set; }
        public long FileTimeCreated { get; internal set; }
        public uint PreviewRegionId { get; internal set; }
        public uint UpdateSegmentCount { get; internal set; }
        public ulong PreviewOffset { get; internal set; }
        public ulong UnusedSpace { get; internal set; }
        public uint RegionSpecifierCount { get; internal set; }

        public const int SerializedSize = 3496;

        public static XvcInfo Parse(byte[] buffer)
        {
            if (buffer.Length < SerializedSize) throw new InvalidDataException("XVC 元信息不完整");

            var keys = new List<Guid>();
            for (int i = 0; i < 192; i++)
            {
                var bytes = XvdHeader.Slice(buffer, 16 + i * 16, 16);
                keys.Add(new Guid(bytes));
            }

            return new XvcInfo
            {
                ContentId = XvdHeader.Slice(buffer, 0, 16),
                EncryptionKeyIds = keys,
                Description = ReadUtf16(buffer, 3088, 256),
                Version = XvdHeader.ReadUInt32(buffer, 3344),
                RegionCount = XvdHeader.ReadUInt32(buffer, 3348),
                Flags = XvdHeader.ReadUInt32(buffer, 3352),
                KeyCount = XvdHeader.ReadUInt16(buffer, 3358),
                InitialPlayRegionId = XvdHeader.ReadUInt32(buffer, 3364),
                InitialPlayOffset = XvdHeader.ReadUInt64(buffer, 3368),
                FileTimeCreated = XvdHeader.ReadInt64(buffer, 3376),
                PreviewRegionId = XvdHeader.ReadUInt32(buffer, 3384),
                UpdateSegmentCount = XvdHeader.ReadUInt32(buffer, 3388),
                PreviewOffset = XvdHeader.ReadUInt64(buffer, 3392),
                UnusedSpace = XvdHeader.ReadUInt64(buffer, 3400),
                RegionSpecifierCount = XvdHeader.ReadUInt32(buffer, 3408)
            };
        }

        internal static string ReadUtf16(byte[] buffer, int offset, int byteCount)
        {
            string text = Encoding.Unicode.GetString(buffer, offset, byteCount);
            int zero = text.IndexOf('\0');
            return zero >= 0 ? text.Substring(0, zero) : text;
        }
    }

    /// <summary>XVC 区域头，固定 128 字节。</summary>
    public sealed class XvcRegion
    {
        public const int Size = 128;

        public uint Id { get; internal set; }
        public ushort KeyId { get; internal set; }
        public XvcRegionFlags Flags { get; internal set; }
        public uint FirstSegmentIndex { get; internal set; }
        public string Description { get; internal set; }
        public ulong Offset { get; internal set; }
        public ulong Length { get; internal set; }
        public ulong Hash { get; internal set; }

        public bool UsesEncryptionKey { get { return KeyId != 0xFFFF; } }

        public static XvcRegion Parse(byte[] buffer, int offset)
        {
            return new XvcRegion
            {
                Id = XvdHeader.ReadUInt32(buffer, offset),
                KeyId = XvdHeader.ReadUInt16(buffer, offset + 4),
                Flags = (XvcRegionFlags)XvdHeader.ReadUInt32(buffer, offset + 8),
                FirstSegmentIndex = XvdHeader.ReadUInt32(buffer, offset + 12),
                Description = XvcInfo.ReadUtf16(buffer, offset + 16, 64),
                Offset = XvdHeader.ReadUInt64(buffer, offset + 80),
                Length = XvdHeader.ReadUInt64(buffer, offset + 88),
                Hash = XvdHeader.ReadUInt64(buffer, offset + 96)
            };
        }
    }

    /// <summary>XVC 更新段，固定 12 字节（Pack=1：uint pageNum + ulong hash）。实测步长 12。</summary>
    public sealed class XvcUpdateSegment
    {
        public const int Size = 12;

        public uint PageNum { get; internal set; }
        public ulong Hash { get; internal set; }

        public static XvcUpdateSegment Parse(byte[] buffer, int offset)
        {
            return new XvcUpdateSegment
            {
                PageNum = XvdHeader.ReadUInt32(buffer, offset),
                Hash = XvdHeader.ReadUInt64(buffer, offset + 4)
            };
        }
    }

    /// <summary>SegmentMetadata.bin 中的一条文件段。</summary>
    public sealed class XvdSegment
    {
        public ushort Flags { get; internal set; }
        public string Path { get; internal set; }
        public ulong FileSize { get; internal set; }
    }

    /// <summary>用户数据区里的打包文件（AppxManifest.xml / SegmentMetadata.bin 等）。</summary>
    public sealed class PackageFileEntry
    {
        public string Path { get; internal set; }
        public uint Size { get; internal set; }
        public uint Offset { get; internal set; }
        public byte[] Content { get; internal set; }
    }
}
