using System;
using System.Security.Cryptography;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// XTS-AES-128 单页解密（MSIXVC 的数据页加密方式）。
    ///
    /// 每 4096 字节为一页，页内按 16 字节分组：
    ///     IV      = AES-ECB(TKey, tweak)                 // tweak 16 字节，每页变化
    ///     C_i     = AES-ECB^-1(P_i xor IV_i) xor IV_i    // IV_0 = IV，IV_{i+1} = GF(2^128) 乘 2
    ///
    /// 实现上把整页分成三步：生成 256 个 IV → 一次整页 ECB 解密 → 再异或回去。
    /// 这样每页只调用一次 ICryptoTransform，而不是 256 次。
    /// </summary>
    public sealed class XtsAes128 : IDisposable
    {
        private readonly ICryptoTransform _tweakEncryptor;
        private readonly ICryptoTransform _dataDecryptor;
        private readonly Aes _tweakAes;
        private readonly Aes _dataAes;

        private byte[] _chain = new byte[16];
        private byte[] _tweaks = new byte[4096];
        private byte[] _scrambled = new byte[4096];
        private byte[] _decrypted = new byte[4096];

        public XtsAes128(byte[] tKey, byte[] dKey)
        {
            if (tKey == null || tKey.Length != 16) throw new ArgumentException("TKey 必须是 16 字节", "tKey");
            if (dKey == null || dKey.Length != 16) throw new ArgumentException("DKey 必须是 16 字节", "dKey");

            _tweakAes = CreateAes(tKey);
            _dataAes = CreateAes(dKey);
            _tweakEncryptor = _tweakAes.CreateEncryptor();
            _dataDecryptor = _dataAes.CreateDecryptor();
        }

        private static Aes CreateAes(byte[] key)
        {
            var aes = Aes.Create();
            aes.KeySize = 128;
            aes.BlockSize = 128;
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            aes.Key = key;
            return aes;
        }

        /// <summary>就地解密一段数据（长度必须是 16 的倍数，tweak 16 字节）。</summary>
        public void Decrypt(byte[] buffer, int offset, int count, byte[] tweak)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            if (tweak == null || tweak.Length < 16) throw new ArgumentException("tweak 必须至少 16 字节", "tweak");
            if (count <= 0 || count % 16 != 0) throw new ArgumentException("长度必须是 16 的正整数倍", "count");
            if (offset < 0 || offset + count > buffer.Length) throw new ArgumentOutOfRangeException("offset");

            EnsureCapacity(count);

            // 1) IV_0 = AES(TKey, tweak)，然后链式生成 IV_0..IV_{n-1}
            _tweakEncryptor.TransformBlock(tweak, 0, 16, _chain, 0);
            for (int i = 0; i < count; i += 16)
            {
                Buffer.BlockCopy(_chain, 0, _tweaks, i, 16);
                MultiplyByX(_chain);
            }

            // 2) 先异或 IV，再整页做一次 ECB 解密
            for (int i = 0; i < count; i++)
                _scrambled[i] = (byte)(buffer[offset + i] ^ _tweaks[i]);

            _dataDecryptor.TransformBlock(_scrambled, 0, count, _decrypted, 0);

            // 3) 再异或 IV 得到明文
            for (int i = 0; i < count; i++)
                buffer[offset + i] = (byte)(_decrypted[i] ^ _tweaks[i]);
        }

        private void EnsureCapacity(int count)
        {
            if (_tweaks.Length >= count) return;
            _tweaks = new byte[count];
            _scrambled = new byte[count];
            _decrypted = new byte[count];
        }

        /// <summary>GF(2^128) 上乘以 x（小端字节序，多项式 0x87）。</summary>
        internal static void MultiplyByX(byte[] iv)
        {
            int carryOut = (iv[15] >> 7) & 1;
            int carryIn = (iv[7] >> 7) & 1;

            for (int i = 7; i > 0; i--)
                iv[i] = (byte)((iv[i] << 1) | (iv[i - 1] >> 7));
            iv[0] <<= 1;

            for (int i = 15; i > 8; i--)
                iv[i] = (byte)((iv[i] << 1) | (iv[i - 1] >> 7));
            iv[8] <<= 1;

            if (carryIn != 0) iv[8] ^= 1;
            if (carryOut != 0) iv[0] ^= 135;
        }

        public void Dispose()
        {
            _tweakEncryptor.Dispose();
            _dataDecryptor.Dispose();
            _tweakAes.Dispose();
            _dataAes.Dispose();
        }
    }
}
