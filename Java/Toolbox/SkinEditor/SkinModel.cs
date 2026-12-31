using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.IO;
using System.Windows.Media;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    public static class SkinColorUtil
    {
        public static void RgbToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            v = max; s = max <= 0 ? 0 : (max - min) / max;
            if (max == min) { h = 0; return; }
            if (max == r) h = 60 * (((g - b) / (max - min)) % 6);
            else if (max == g) h = 60 * ((b - r) / (max - min) + 2);
            else h = 60 * ((r - g) / (max - min) + 4);
            if (h < 0) h += 360;
        }

        public static Color HsvToRgb(double h, double s, double v, byte a)
        {
            h = ((h % 360) + 360) % 360;
            s = Math.Max(0, Math.Min(1, s)); v = Math.Max(0, Math.Min(1, v));
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; } else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromArgb(a, (byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }

        public static bool TryParseHex(string text, out Color color, out string error)
        {
            color = Colors.White; error = null;
            string s = (text ?? "").Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if ((s.Length != 6 && s.Length != 8) || s.Any(ch => !Uri.IsHexDigit(ch)))
            { error = "Hex 必须为 #RRGGBB 或 #AARRGGBB"; return false; }
            try
            {
                if (s.Length == 6)
                    color = Color.FromRgb(Convert.ToByte(s.Substring(0, 2), 16), Convert.ToByte(s.Substring(2, 2), 16), Convert.ToByte(s.Substring(4, 2), 16));
                else
                    color = Color.FromArgb(Convert.ToByte(s.Substring(0, 2), 16), Convert.ToByte(s.Substring(2, 2), 16), Convert.ToByte(s.Substring(4, 2), 16), Convert.ToByte(s.Substring(6, 2), 16));
                return true;
            }
            catch { error = "无法解析 Hex 颜色"; return false; }
        }

        public static string ToHex(Color c)
        {
            return c.A == 255 ? string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B)
                : string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", c.A, c.R, c.G, c.B);
        }
    }

    public sealed class PixelCommand
    {
        public int Layer, X, Y, Width, Height;
        public byte[] OldPixels, NewPixels;
    }

    public sealed class PixelHistory
    {
        private readonly Stack<PixelCommand> _undo = new Stack<PixelCommand>();
        private readonly Stack<PixelCommand> _redo = new Stack<PixelCommand>();
        private readonly int _limit;
        public PixelHistory(int limit = 100) { _limit = limit; }
        public bool CanUndo { get { return _undo.Count > 0; } }
        public bool CanRedo { get { return _redo.Count > 0; } }
        public int UndoCount { get { return _undo.Count; } }
        public void Push(PixelCommand c) { _undo.Push(c); _redo.Clear(); while (_undo.Count > _limit) _undo.Pop(); }
        public void Undo(SkinProject p) { if (!CanUndo) return; var c = _undo.Pop(); p.WriteRegion(c.Layer, c.X, c.Y, c.Width, c.Height, c.OldPixels); _redo.Push(c); }
        public void Redo(SkinProject p) { if (!CanRedo) return; var c = _redo.Pop(); p.WriteRegion(c.Layer, c.X, c.Y, c.Width, c.Height, c.NewPixels); _undo.Push(c); }
        public void Clear() { _undo.Clear(); _redo.Clear(); }
    }

    [DataContract]
    public sealed class SkinProjectDto
    {
        [DataMember] public int FormatVersion { get; set; }
        // 皮肤文件是一张完整的 64×64 单层纹理：内层与 3D 外层只是同一张图中不同的 UV 区域。
        // SkinBase 保留旧字段名以兼容已有项目文件；SkinOuter 仅用于读取旧的拆分格式。
        [DataMember] public string SkinBase { get; set; }
        [DataMember] public string SkinOuter { get; set; }
        [DataMember] public string Cape { get; set; }
        [DataMember] public int ModelKind { get; set; }
        [DataMember] public bool OuterVisible { get; set; }
        [DataMember] public bool CapeVisible { get; set; }
        [DataMember] public int Smoothing { get; set; }
        [DataMember] public List<string> Palette { get; set; }
        [DataMember] public List<string> RecentColors { get; set; }
    }

    public sealed class SkinProject
    {
        public const int SkinW = 64, SkinH = 64, CapeW = 64, CapeH = 32;
        /// <summary>完整的 64×64 皮肤纹理，包含内层 UV 区域和 3D 外层 UV 区域。</summary>
        public byte[] Skin = new byte[SkinW * SkinH * 4];
        public byte[] Cape = new byte[CapeW * CapeH * 4];
        public SkinModelKind ModelKind = SkinModelKind.Classic;
        public bool OuterVisible = true, CapeVisible = true;
        public int Smoothing = 0;
        public PixelHistory History = new PixelHistory(100);
        public List<Color> Palette = new List<Color>();
        public List<Color> RecentColors = new List<Color>();

        public SkinProject()
        {
            DefaultSteveSkin.Apply(this);
            foreach (string hex in new[] { "#000000", "#FFFFFF", "#7F7F7F", "#C3C3C3", "#880015", "#ED1C24", "#FF7F27", "#FFF200", "#22B14C", "#00A2E8", "#3F48CC", "#A349A4", "#B97A57", "#FFD6C8", "#C8FFC8", "#C8D8FF", "#FFC8E8", "#8B5A2B", "#4F46E5", "#10B981", "#F59E0B", "#EF4444", "#8B5CF6", "#111827" })
            {
                Color c; string e; if (SkinColorUtil.TryParseHex(hex, out c, out e)) Palette.Add(c);
            }
        }

        public void ResetTransparent()
        {
            Array.Clear(Skin, 0, Skin.Length);
            Array.Clear(Cape, 0, Cape.Length);
            History.Clear();
        }

        /// <summary>索引 0/1 都指向同一张皮肤纹理（兼容旧的“内层/外层”调用），索引 2 为披风。</summary>
        public byte[] Layer(int index) { return index == 2 ? Cape : Skin; }
        public int LayerWidth(int index) { return index == 2 ? CapeW : SkinW; }
        public int LayerHeight(int index) { return index == 2 ? CapeH : SkinH; }
        public byte[] ReadRegion(int layer, int x, int y, int w, int h)
        {
            byte[] data = Layer(layer); int lw = LayerWidth(layer), lh = LayerHeight(layer);
            var result = new byte[w * h * 4];
            for (int row = 0; row < h; row++)
                Buffer.BlockCopy(data, ((y + row) * lw + x) * 4, result, row * w * 4, w * 4);
            return result;
        }
        public void WriteRegion(int layer, int x, int y, int w, int h, byte[] pixels)
        {
            byte[] data = Layer(layer); int lw = LayerWidth(layer), lh = LayerHeight(layer);
            if (x < 0 || y < 0 || x + w > lw || y + h > lh || pixels.Length != w * h * 4) throw new ArgumentOutOfRangeException();
            for (int row = 0; row < h; row++)
                Buffer.BlockCopy(pixels, row * w * 4, data, ((y + row) * lw + x) * 4, w * 4);
        }
        public void PutPixel(int layer, int x, int y, Color c)
        {
            byte[] data = Layer(layer); int w = LayerWidth(layer), h = LayerHeight(layer);
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int i = (y * w + x) * 4;
            data[i] = c.B; data[i + 1] = c.G; data[i + 2] = c.R; data[i + 3] = c.A;
        }
        public Color GetPixel(int layer, int x, int y)
        {
            byte[] data = Layer(layer); int w = LayerWidth(layer), h = LayerHeight(layer);
            if (x < 0 || y < 0 || x >= w || y >= h) return Colors.Transparent;
            int i = (y * w + x) * 4;
            return Color.FromArgb(data[i + 3], data[i + 2], data[i + 1], data[i]);
        }
        public void PushCommand(int layer, int x, int y, int w, int h, byte[] oldPixels, byte[] newPixels)
        {
            History.Push(new PixelCommand { Layer = layer, X = x, Y = y, Width = w, Height = h, OldPixels = oldPixels, NewPixels = newPixels });
        }
        public SkinProjectDto ToDto()
        {
            return new SkinProjectDto
            {
                FormatVersion = 2, SkinBase = Convert.ToBase64String(Skin),
                SkinOuter = null, Cape = Convert.ToBase64String(Cape),
                ModelKind = (int)ModelKind, OuterVisible = OuterVisible, CapeVisible = CapeVisible, Smoothing = Smoothing,
                Palette = Palette.Select(SkinColorUtil.ToHex).ToList(),
                RecentColors = RecentColors.Select(SkinColorUtil.ToHex).ToList()
            };
        }
        public static SkinProject FromDto(SkinProjectDto d)
        {
            if (d == null) throw new InvalidDataException("项目文件为空");
            var p = new SkinProject();
            p.Skin = Convert.FromBase64String(d.SkinBase ?? "");
            p.Cape = Convert.FromBase64String(d.Cape ?? "");
            if (p.Skin.Length != SkinW * SkinH * 4 || p.Cape.Length != CapeW * CapeH * 4)
                throw new InvalidDataException("项目文件中的图层尺寸不正确");
            // 兼容旧版拆分格式：旧项目的 SkinBase 只含内层 UV 区域、SkinOuter 只含外层 UV 区域，
            // 两者实际属于同一张 64×64 皮肤纹理；读取时合并回单张纹理。
            if (!string.IsNullOrEmpty(d.SkinOuter))
            {
                byte[] oldOuter = Convert.FromBase64String(d.SkinOuter);
                if (oldOuter.Length == p.Skin.Length)
                {
                    for (int i = 0; i + 3 < oldOuter.Length; i += 4)
                        if (oldOuter[i + 3] > 0) Buffer.BlockCopy(oldOuter, i, p.Skin, i, 4);
                }
            }
            p.ModelKind = (SkinModelKind)Math.Max(0, Math.Min(1, d.ModelKind));
            p.OuterVisible = d.OuterVisible; p.CapeVisible = d.CapeVisible;
            p.Smoothing = Math.Max(0, Math.Min(100, d.Smoothing));
            p.Palette = (d.Palette ?? new List<string>()).Select(h => { Color c; string e; return SkinColorUtil.TryParseHex(h, out c, out e) ? c : (Color?)null; }).Where(c => c.HasValue).Select(c => c.Value).ToList();
            p.RecentColors = (d.RecentColors ?? new List<string>()).Select(h => { Color c; string e; return SkinColorUtil.TryParseHex(h, out c, out e) ? c : (Color?)null; }).Where(c => c.HasValue).Select(c => c.Value).ToList();
            return p;
        }
        public string SaveJson()
        {
            var ser = new DataContractJsonSerializer(typeof(SkinProjectDto));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, ToDto()); return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }
        public static SkinProject LoadJson(string json)
        {
            var ser = new DataContractJsonSerializer(typeof(SkinProjectDto));
            using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                return FromDto((SkinProjectDto)ser.ReadObject(ms));
        }
    }
}
