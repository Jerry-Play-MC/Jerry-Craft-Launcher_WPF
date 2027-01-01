using System;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// 内容加密密钥（CIK）。48 字节 = KeyId(16, GUID) + TKey(16) + DKey(16)。
    ///
    /// 这是 GDK 安装链路里唯一"拿不到就没法安装"的东西：MSIXVC 用 XTS-AES-128 加密，
    /// TKey 派生 tweak、DKey 负责数据块，而这两把钥匙由微软在发布时绑定到内容 ID。
    /// Portal 把它作为构建期秘密注入（环境变量 PRE_MC_KEY / REL_MC_KEY），本工程同样走注入。
    /// </summary>
    public sealed class Cik
    {
        public const int RawSize = 48;

        private Cik(Guid keyId, byte[] tKey, byte[] dKey)
        {
            KeyId = keyId;
            TKey = tKey;
            DKey = dKey;
        }

        public Guid KeyId { get; private set; }
        public byte[] TKey { get; private set; }
        public byte[] DKey { get; private set; }

        /// <summary>接受 96 位十六进制（可带 0x / 空格 / 连字符）。</summary>
        public static Cik FromHex(string text)
        {
            if (string.IsNullOrEmpty(text))
                throw new ArgumentException("CIK 为空", "text");

            string normalized = text.Trim()
                .Replace("0x", string.Empty)
                .Replace("0X", string.Empty)
                .Replace(" ", string.Empty)
                .Replace("-", string.Empty);

            if (normalized.Length != RawSize * 2)
                throw new ArgumentException(
                    "CIK 必须是 " + (RawSize * 2) + " 个十六进制字符（48 字节），当前 " + normalized.Length + " 个", "text");

            var raw = new byte[RawSize];
            for (int i = 0; i < RawSize; i++)
            {
                int high = HexValue(normalized[i * 2]);
                int low = HexValue(normalized[i * 2 + 1]);
                if (high < 0 || low < 0) throw new ArgumentException("CIK 含非十六进制字符", "text");
                raw[i] = (byte)((high << 4) | low);
            }

            return FromBytes(raw);
        }

        public static Cik FromBytes(byte[] raw)
        {
            if (raw == null) throw new ArgumentNullException("raw");
            if (raw.Length != RawSize)
                throw new ArgumentException("CIK 必须正好 " + RawSize + " 字节，当前 " + raw.Length + " 字节", "raw");

            var keyId = new Guid(XvdHeader.Slice(raw, 0, 16));
            var tKey = XvdHeader.Slice(raw, 16, 16);
            var dKey = XvdHeader.Slice(raw, 32, 16);
            return new Cik(keyId, tKey, dKey);
        }

        private static int HexValue(char ch)
        {
            if (ch >= '0' && ch <= '9') return ch - '0';
            if (ch >= 'a' && ch <= 'f') return ch - 'a' + 10;
            if (ch >= 'A' && ch <= 'F') return ch - 'A' + 10;
            return -1;
        }
    }
}
