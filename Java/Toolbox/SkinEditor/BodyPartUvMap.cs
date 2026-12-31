using System;
using System.Collections.Generic;
using System.Windows;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    public enum SkinModelKind { Classic = 0, Slim = 1 }

    public sealed class SkinPartUv
    {
        public string Name;
        public double Width, Height, Depth;
        public double PivotX, PivotY, PivotZ;
        public bool ExtendsUp;
        public Dictionary<string, Rect> InnerFaces;
        public Dictionary<string, Rect> OuterFaces;
    }

    /// <summary>集中式 Minecraft 64x64 皮肤/披风 UV 表；所有坐标单位均为纹理像素。</summary>
    public static class BodyPartUvMap
    {
        public const int SkinWidth = 64, SkinHeight = 64, CapeWidth = 64, CapeHeight = 32;
        // 26.3 PlayerCapeModel: texOffs(0,0).addBox(-5,0,-1,10,16,1) —— 披风是 10×16×1 的六面薄盒。
        // BoxUv(w=10, d=1, h=16) 展开区域落在纹理左上角 22×17 内。
        public static readonly Dictionary<string, Rect> CapeFaces = new Dictionary<string, Rect>
        {
            { "top", new Rect(1, 0, 10, 1) },
            { "bottom", new Rect(11, 0, 10, 1) },
            { "right", new Rect(0, 1, 1, 16) },
            { "front", new Rect(1, 1, 10, 16) },
            { "left", new Rect(11, 1, 1, 16) },
            { "back", new Rect(12, 1, 10, 16) }
        };
        public static Rect CapeFrontUv { get { return CapeFaces["front"]; } }
        public static Rect CapeBackUv { get { return CapeFaces["back"]; } }

        private static Dictionary<string, Rect> BoxUv(double ox, double oy, double w, double d, double h)
        {
            return new Dictionary<string, Rect>
            {
                { "top", new Rect(ox + d, oy, w, d) },
                { "bottom", new Rect(ox + d + w, oy, w, d) },
                { "right", new Rect(ox, oy + d, d, h) },
                { "front", new Rect(ox + d, oy + d, w, h) },
                { "left", new Rect(ox + d + w, oy + d, d, h) },
                { "back", new Rect(ox + d + w + d, oy + d, w, h) }
            };
        }

        private static SkinPartUv Part(string name, double w, double h, double d,
            double pivotX, double pivotY, double pivotZ, bool up,
            double ox, double oy, double outerOx, double outerOy)
        {
            return new SkinPartUv
            {
                Name = name, Width = w, Height = h, Depth = d,
                PivotX = pivotX, PivotY = pivotY, PivotZ = pivotZ, ExtendsUp = up,
                InnerFaces = BoxUv(ox, oy, w, d, h),
                OuterFaces = BoxUv(outerOx, outerOy, w, d, h)
            };
        }

        public static List<SkinPartUv> ForModel(SkinModelKind kind)
        {
            double arm = kind == SkinModelKind.Slim ? 3.0 : 4.0;
            double armX = 4.0 + arm / 2.0;
            return new List<SkinPartUv>
            {
                Part("Head", 8, 8, 8, 0, 8, 0, true, 0, 0, 32, 0),
                Part("Body", 8, 12, 4, 0, 8, 0, false, 16, 16, 16, 32),
                // 角色面向 +Z（镜头在 +Z）：角色右臂位于 -X（画面左侧）。
                Part("RightArm", arm, 12, 4, -armX, 8, 0, false, 40, 16, 40, 32),
                Part("LeftArm", arm, 12, 4, armX, 8, 0, false, 32, 48, 48, 48),
                Part("RightLeg", 4, 12, 4, -2, -4, 0, false, 0, 16, 0, 32),
                Part("LeftLeg", 4, 12, 4, 2, -4, 0, false, 16, 48, 0, 48)
            };
        }
    }
}
