using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.OfficialApiTools;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>正版玩家头像：官方皮肤头部正面 8×8 + 外层(3D)头部正面 8×8，缓存到 Launcher Setting\Cache\PlayerAvatars。</summary>
    internal static class PlayerAvatarService
    {
        private static string CacheDir
        {
            get { return Path.Combine(App.settingPath, "Cache", "PlayerAvatars"); }
        }

        public static async Task<string> GetAvatarFileAsync(string uuid)
        {
            if (string.IsNullOrEmpty(uuid)) return null;
            string normalized = uuid.Replace("-", "").Trim().ToLowerInvariant();
            if (normalized.Length != 32) return null;
            foreach (char c in normalized) if (!Uri.IsHexDigit(c)) return null;
            // v2: 旧缓存是内外层等尺寸直接叠图，不能体现 3D 外层边框，改用新文件名让缓存失效。
            string path = Path.Combine(CacheDir, normalized + "-hat-v2.png");
            if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
            return await Task.Run(() => BuildAvatar(normalized, path)).ConfigureAwait(false);
        }

        private static string BuildAvatar(string normalizedUuid, string cachePath)
        {
            PlayerSkinResult skin = null;
            try
            {
                skin = SkinDownloadService.Fetch(normalizedUuid, PlayerIdentifierType.Uuid, PlayerAssetType.Skin);
                var decoder = new PngBitmapDecoder(new Uri(skin.TempPath, UriKind.Absolute),
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames[0];
                var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                int sw = frame.PixelWidth, sh = frame.PixelHeight;
                byte[] source = new byte[sw * sh * 4];
                converted.CopyPixels(source, sw * 4, 0);
                byte[] baseFace = new byte[8 * 8 * 4];
                byte[] outerFace = new byte[8 * 8 * 4];
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        int baseIndex = ((8 + y) * sw + (8 + x)) * 4;
                        Buffer.BlockCopy(source, baseIndex, baseFace, (y * 8 + x) * 4, 4);
                        if (sh >= 64)
                        {
                            int outerIndex = ((8 + y) * sw + (40 + x)) * 4;
                            Buffer.BlockCopy(source, outerIndex, outerFace, (y * 8 + x) * 4, 4);
                        }
                    }
                bool hasOuter = false;
                for (int i = 3; i < outerFace.Length; i += 4) if (outerFace[i] > 0) { hasOuter = true; break; }
                byte[] avatar = new byte[64 * 64 * 4];
                // 与 PCL CE CreateHeadBitmap 一致：有外层时内层脸按 7/8 居中绘制，外层 3D 层画满 8/8，
                // 从而呈现 Minecraft 外层比内层大 0.5 像素的立体边缘；不在等尺寸直接叠加。
                const int innerSize = 56, innerOffset = 4;
                for (int dy = 0; dy < 64; dy++)
                    for (int dx = 0; dx < 64; dx++)
                    {
                        int di = (dy * 64 + dx) * 4;
                        int bx, by;
                        if (hasOuter)
                        {
                            if (dx < innerOffset || dx >= innerOffset + innerSize ||
                                dy < innerOffset || dy >= innerOffset + innerSize) goto drawOuter;
                            bx = (dx - innerOffset) * 8 / innerSize;
                            by = (dy - innerOffset) * 8 / innerSize;
                        }
                        else { bx = dx * 8 / 64; by = dy * 8 / 64; }
                        Buffer.BlockCopy(baseFace, (by * 8 + bx) * 4, avatar, di, 4);
                    drawOuter:
                        if (!hasOuter) continue;
                        int oi = ((dy * 8 / 64) * 8 + (dx * 8 / 64)) * 4;
                        int oa = outerFace[oi + 3];
                        if (oa <= 0) continue;
                        int da = avatar[di + 3];
                        int outA = oa + da * (255 - oa) / 255;
                        if (outA <= 0) continue;
                        for (int c = 0; c < 3; c++)
                            avatar[di + c] = (byte)((outerFace[oi + c] * oa + avatar[di + c] * da * (255 - oa) / 255) / outA);
                        avatar[di + 3] = (byte)outA;
                    }
                Directory.CreateDirectory(CacheDir);
                string temp = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    var bmp = BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, avatar, 64 * 4);
                    var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                    using (var fs = File.Create(temp)) enc.Save(fs);
                    File.Copy(temp, cachePath, true);
                }
                finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
                return cachePath;
            }
            catch (Exception ex)
            {
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn, "[Avatar] 获取正版玩家头像失败: " + normalizedUuid + " | " + ex.Message);
                return null;
            }
            finally
            {
                if (skin != null && !string.IsNullOrEmpty(skin.TempPath))
                { try { if (File.Exists(skin.TempPath)) File.Delete(skin.TempPath); } catch { } }
            }
        }

        public static ImageSource LoadBitmap(string path)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit(); bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }
    }
}
