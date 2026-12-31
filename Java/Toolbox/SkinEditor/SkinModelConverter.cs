using System;
using System.Windows;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    internal static class SkinModelConverter
    {
        /// <summary>
        /// 粗（经典 4px 手臂）与细（苗条 3px）模型的手臂 UV 区域互转。
        /// 内层与外层 3D 手臂区域都在同一张 64×64 皮肤纹理中，需要一起转换。
        /// </summary>
        public static byte[] ConvertSkin(byte[] source, SkinModelKind from, SkinModelKind to)
        {
            if (from == to) return (byte[])source.Clone();
            byte[] result = (byte[])source.Clone();
            var fromParts = BodyPartUvMap.ForModel(from);
            var toParts = BodyPartUvMap.ForModel(to);
            for (int i = 0; i < fromParts.Count; i++)
            {
                if (fromParts[i].Name != "RightArm" && fromParts[i].Name != "LeftArm") continue;
                foreach (string face in new[] { "front", "back", "left", "right", "top", "bottom" })
                {
                    Resample(source, fromParts[i].InnerFaces[face], result, toParts[i].InnerFaces[face]);
                    Resample(source, fromParts[i].OuterFaces[face], result, toParts[i].OuterFaces[face]);
                }
            }
            return result;
        }

        private static void Resample(byte[] source, Rect sr, byte[] target, Rect dr)
        {
            int sw = (int)sr.Width, sh = (int)sr.Height, dw = (int)dr.Width, dh = (int)dr.Height;
            for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                {
                    int sx = Math.Min(sw - 1, x * sw / dw), sy = Math.Min(sh - 1, y * sh / dh);
                    int si = ((int)sr.Y + sy) * 64 * 4 + ((int)sr.X + sx) * 4;
                    int di = ((int)dr.Y + y) * 64 * 4 + ((int)dr.X + x) * 4;
                    Buffer.BlockCopy(source, si, target, di, 4);
                }
        }

    }
}
