using System;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    internal static class SkinTextureSampler
    {
        /// <summary>放大并混合：t=0 严格最近邻硬边，t=1 双线性渐变。</summary>
        public static byte[] Scale(byte[] src, int sw, int sh, int scale, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            int dw = sw * scale, dh = sh * scale;
            byte[] dst = new byte[dw * dh * 4];
            for (int dy = 0; dy < dh; dy++)
                for (int dx = 0; dx < dw; dx++)
                {
                    int nx = Math.Min(sw - 1, dx / scale), ny = Math.Min(sh - 1, dy / scale);
                    int ni = (ny * sw + nx) * 4;
                    double sx = (dx + 0.5) / scale - 0.5, sy = (dy + 0.5) / scale - 0.5;
                    int x0 = (int)Math.Floor(sx), y0 = (int)Math.Floor(sy);
                    double fx = sx - x0, fy = sy - y0;
                    int xa = Math.Max(0, Math.Min(sw - 1, x0)), xb = Math.Max(0, Math.Min(sw - 1, x0 + 1));
                    int ya = Math.Max(0, Math.Min(sh - 1, y0)), yb = Math.Max(0, Math.Min(sh - 1, y0 + 1));
                    int i00 = (ya * sw + xa) * 4, i10 = (ya * sw + xb) * 4, i01 = (yb * sw + xa) * 4, i11 = (yb * sw + xb) * 4;
                    int di = (dy * dw + dx) * 4;
                    for (int c = 0; c < 4; c++)
                    {
                        double top = src[i00 + c] * (1 - fx) + src[i10 + c] * fx;
                        double bottom = src[i01 + c] * (1 - fx) + src[i11 + c] * fx;
                        double bilinear = top * (1 - fy) + bottom * fy;
                        dst[di + c] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(src[ni + c] * (1 - t) + bilinear * t)));
                    }
                }
            return dst;
        }
    }
}
