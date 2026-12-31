using System.Collections.Generic;
using System.Windows;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    internal static class SkinExportValidator
    {
        public static string ValidateSkin(SkinProject project)
        {
            return ValidateSkin(project.Skin, project.ModelKind);
        }

        public static string ValidateSkin(byte[] skin, SkinModelKind modelKind)
        {
            var seen = new HashSet<Rect>();
            foreach (var part in BodyPartUvMap.ForModel(modelKind))
                foreach (var r in part.InnerFaces.Values)
                {
                    if (!seen.Add(r)) continue;
                    for (int y = 0; y < (int)r.Height; y++)
                        for (int x = 0; x < (int)r.Width; x++)
                            if (skin[((int)r.Y + y) * 64 * 4 + ((int)r.X + x) * 4 + 3] == 0)
                                return "皮肤内层仍有透明像素，无法导出透明皮肤。请先补全内层（可用洪水填充）后再导出。";
                }
            return null;
        }

        public static string ValidateCape(SkinProject project)
        {
            Rect r = BodyPartUvMap.CapeFrontUv;
            for (int y = 0; y < (int)r.Height; y++)
                for (int x = 0; x < (int)r.Width; x++)
                    if (project.GetPixel(2, (int)r.X + x, (int)r.Y + y).A == 0)
                        return "披风可见区域仍有透明像素，无法导出透明披风。请先补全披风纹理后再导出。";
            return null;
        }
    }
}
