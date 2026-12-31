using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    /// <summary>官方 Minecraft 26.3 原版皮肤库（根目录 Skins\26.3\wide|slim，作为 WPF Resource 内嵌）。</summary>
    internal static class DefaultSteveSkin
    {
        public const string ResourceRoot = "pack://application:,,,/Skins/26.3/";
        private const int Size = 64;

        public static void Apply(SkinProject project)
        {
            ApplyOfficial(project, "wide/steve.png", SkinModelKind.Classic);
        }

        public static void ApplyOfficial(SkinProject project, string relativeResource, SkinModelKind kind)
        {
            byte[] source = LoadPixels(ResourceRoot + relativeResource);
            // Minecraft 皮肤文件本身就是一张单层 64×64 纹理，内层和外层 3D 区域都在同一张图上。
            project.Skin = source;
            Array.Clear(project.Cape, 0, project.Cape.Length);
            project.History.Clear();
            project.ModelKind = kind;
            project.OuterVisible = true;
            project.CapeVisible = true;
        }

        public static byte[] LoadPixels(string resourceUri)
        {
            var info = Application.GetResourceStream(new Uri(resourceUri, UriKind.Absolute));
            if (info == null) throw new InvalidOperationException("内嵌官方皮肤资源不存在: " + resourceUri);
            using (var stream = info.Stream)
            {
                var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames[0];
                if (frame.PixelWidth != Size || frame.PixelHeight != Size)
                    throw new InvalidDataException("官方皮肤尺寸不是 64×64: " + resourceUri);
                var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                byte[] pixels = new byte[Size * Size * 4];
                converted.CopyPixels(pixels, Size * 4, 0);
                return pixels;
            }
        }

    }
}
