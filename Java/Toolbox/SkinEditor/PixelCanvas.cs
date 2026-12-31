using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    public sealed class PixelCanvas : FrameworkElement
    {
        public SkinProject Project;
        public int ActiveLayer = 0;
        public bool CapeTab = false;
        public bool FaceMode = false;
        public int RegionX, RegionY, RegionW, RegionH;
        public int Tool = 0; // 0 pencil, 1 eraser, 2 eyedropper, 3 fill, 4 rectangle marquee fill
        public int BrushSize = 1;
        public Color ForeColor = Colors.Black;
        public bool ShowGrid = true;
        public bool HighlightOuter = true;
        public bool AutoFit = true;
        public int Smoothing = 0;
        public int Zoom = 4;
        public event Action<int, int> PixelHover;
        public event Action<Color> ColorPicked;
        public event Action Changed;
        public event Action ViewChanged;

        private double _offsetX, _offsetY;
        private bool _needCenter = true;
        private bool _drawing, _panning;
        private int _lastX, _lastY, _strokeStartX, _strokeStartY, _strokeEndX, _strokeEndY;
        private byte[] _strokeBefore;
        private Point _panStart;
        private double _panOffsetX, _panOffsetY;
        private WriteableBitmap _bitmap;
        private int _bitmapLayer = -1;
        private bool _bitmapOuter = true, _bitmapCape = true;
        private int _hoverX = -1, _hoverY = -1;
        private bool _rectDragging;
        private int _rectX0, _rectY0, _rectX1, _rectY1;

        public PixelCanvas()
        {
            ClipToBounds = true;
            Focusable = true;
            SnapsToDevicePixels = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        }

        public void SetSmoothing(int value)
        {
            Smoothing = Math.Max(0, Math.Min(100, value));
            RenderOptions.SetBitmapScalingMode(this,
                Smoothing == 0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
            RefreshFromProject();
        }

        public void RefreshFromProject(bool recenter = false)
        {
            if (recenter) _needCenter = true;
            RefreshBitmap();
            InvalidateVisual();
        }
        public void ResetView()
        {
            AutoFit = true; _needCenter = true; Zoom = CalculateFitZoom();
            InvalidateVisual(); if (ViewChanged != null) ViewChanged();
        }

        private int CalculateFitZoom()
        {
            if (ActualWidth <= 24 || ActualHeight <= 24) return 4;
            int z = (int)Math.Floor(Math.Min((ActualWidth - 20.0) / BmpW, (ActualHeight - 20.0) / BmpH));
            return Math.Max(1, Math.Min(40, z));
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (AutoFit)
            {
                _needCenter = true; Zoom = CalculateFitZoom(); InvalidateVisual();
                if (ViewChanged != null) ViewChanged();
            }
        }

        public void SetFaceRegion(int x, int y, int w, int h)
        {
            FaceMode = true; CapeTab = false; RegionX = x; RegionY = y; RegionW = Math.Max(1, w); RegionH = Math.Max(1, h);
            RefreshFromProject(true);
        }

        private int BmpW { get { return FaceMode ? RegionW : (CapeTab ? SkinProject.CapeW : SkinProject.SkinW); } }
        private int BmpH { get { return FaceMode ? RegionH : (CapeTab ? SkinProject.CapeH : SkinProject.SkinH); } }

        private void RefreshBitmap()
        {
            if (Project == null) return;
            int w = BmpW, h = BmpH;
            int scale = Smoothing > 0 ? 4 : 1;
            int bw = w * scale, bh = h * scale;
            // 每次提交都换一个新的 WriteableBitmap；复用的旧位图在自绘 DrawingContext 中
            // 可能继续显示缓存画面（矩形透明擦除后数据已变、画布仍是旧色块）。
            _bitmap = new WriteableBitmap(bw, bh, 96, 96, PixelFormats.Bgra32, null);
            _bitmapLayer = -1;
            byte[] pixels;
            if (FaceMode)
            {
                pixels = new byte[w * h * 4];
                byte[] src = Project.Layer(ActiveLayer); int sw = Project.LayerWidth(ActiveLayer);
                for (int row = 0; row < h; row++)
                    Buffer.BlockCopy(src, ((RegionY + row) * sw + RegionX) * 4, pixels, row * w * 4, w * 4);
            }
            else if (CapeTab) pixels = Project.Cape;
            else
            {
                // 皮肤是一张单层纹理：UV 展开图直接显示完整 64×64 图，内层和外层 3D 区域都在里面。
                // “显示外层”只影响显示：关闭时遮住外层 UV 区域，但不修改皮肤数据。
                if (Project.OuterVisible) pixels = Project.Skin;
                else
                {
                    pixels = (byte[])Project.Skin.Clone();
                    foreach (var part in BodyPartUvMap.ForModel(Project.ModelKind))
                        foreach (var r in part.OuterFaces.Values)
                            for (int yy = (int)r.Y; yy < (int)(r.Y + r.Height); yy++)
                                Array.Clear(pixels, (yy * w + (int)r.X) * 4, (int)r.Width * 4);
                }
            }
            if (scale > 1) pixels = SkinTextureSampler.Scale(pixels, w, h, scale, Smoothing / 100.0);
            if (!CapeTab) { _bitmapLayer = 0; _bitmapOuter = Project.OuterVisible; _bitmapCape = Project.CapeVisible; }
            _bitmap.WritePixels(new Int32Rect(0, 0, bw, bh), pixels, bw * 4, 0);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            bool dark = ThemeManager.IsDark;
            Color bgColor = dark ? Color.FromRgb(0x17, 0x1A, 0x21) : Colors.White;
            Color checkA = dark ? Color.FromRgb(0x25, 0x2B, 0x36) : Color.FromRgb(0xE9, 0xE9, 0xE9);
            Color checkB = dark ? Color.FromRgb(0x2E, 0x35, 0x44) : Colors.White;
            dc.DrawRectangle(new SolidColorBrush(bgColor), null, new Rect(0, 0, ActualWidth, ActualHeight));
            if (Project == null) return;
            int w = BmpW, h = BmpH;
            if (_needCenter)
            {
                if (AutoFit) Zoom = CalculateFitZoom();
                _offsetX = Math.Floor((ActualWidth - w * Zoom) / 2); _offsetY = Math.Floor((ActualHeight - h * Zoom) / 2);
                _needCenter = false;
            }
            if (_bitmap == null) RefreshBitmap();
            Rect area = new Rect(_offsetX, _offsetY, w * Zoom, h * Zoom);
            int tile = Math.Max(4, (int)Math.Round((double)Zoom));
            for (int yy = 0; yy < h; yy += 8) for (int xx = 0; xx < w; xx += 8)
                {
                    Brush b = new SolidColorBrush(((xx / 8 + yy / 8) & 1) == 0 ? checkA : checkB);
                    dc.DrawRectangle(b, null, new Rect(_offsetX + xx * Zoom, _offsetY + yy * Zoom, Math.Min(8, w - xx) * Zoom, Math.Min(8, h - yy) * Zoom));
                }
            dc.DrawImage(_bitmap, area);
            if (ShowGrid && Zoom >= 4)
            {
                var pen = new Pen(new SolidColorBrush(dark ? Color.FromArgb(70, 160, 170, 190) : Color.FromArgb(45, 80, 80, 80)), 1);
                for (int x = 0; x <= w; x++) dc.DrawLine(pen, new Point(_offsetX + x * Zoom, _offsetY), new Point(_offsetX + x * Zoom, _offsetY + h * Zoom));
                for (int y = 0; y <= h; y++) dc.DrawLine(pen, new Point(_offsetX, _offsetY + y * Zoom), new Point(_offsetX + w * Zoom, _offsetY + y * Zoom));
            }
            if (!CapeTab && !FaceMode && HighlightOuter && Project.OuterVisible)
            {
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(170, 0x8B, 0x5C, 0xF6)), 1.5);
                var seen = new HashSet<Rect>();
                foreach (var part in BodyPartUvMap.ForModel(Project.ModelKind))
                    foreach (var r in part.OuterFaces.Values)
                        if (seen.Add(r))
                            dc.DrawRectangle(null, pen, new Rect(_offsetX + r.X * Zoom, _offsetY + r.Y * Zoom, r.Width * Zoom, r.Height * Zoom));
            }
            dc.DrawRectangle(null, new Pen(new SolidColorBrush(dark ? Color.FromRgb(0x3D, 0x45, 0x54) : Color.FromRgb(0xD1, 0xD5, 0xDB)), 1), area);
            if (_hoverX >= 0 && _hoverX < w && _hoverY >= 0 && _hoverY < h)
            {
                Rect hover = new Rect(_offsetX + _hoverX * Zoom, _offsetY + _hoverY * Zoom, Zoom, Zoom);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(45, 0x4F, 0x46, 0xE5)),
                    new Pen(new SolidColorBrush(Color.FromRgb(0x4F, 0x46, 0xE5)), 2), hover);
            }
            if (_rectDragging && Tool == 4)
            {
                int rx = Math.Min(_rectX0, _rectX1), ry = Math.Min(_rectY0, _rectY1);
                int rw = Math.Abs(_rectX1 - _rectX0) + 1, rh = Math.Abs(_rectY1 - _rectY0) + 1;
                Rect preview = new Rect(_offsetX + rx * Zoom, _offsetY + ry * Zoom, rw * Zoom, rh * Zoom);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(55, 0x4F, 0x46, 0xE5)),
                    new Pen(new SolidColorBrush(Color.FromRgb(0x4F, 0x46, 0xE5)), 2), preview);
            }
        }

        private bool TryPixel(Point pos, out int x, out int y)
        {
            x = (int)Math.Floor((pos.X - _offsetX) / Zoom);
            y = (int)Math.Floor((pos.Y - _offsetY) / Zoom);
            return Project != null && x >= 0 && y >= 0 && x < BmpW && y < BmpH;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (Project == null) return;
            Focus();
            Point pos = e.GetPosition(this); int x, y;
            if (!TryPixel(pos, out x, out y)) return;
            int absX = FaceMode ? RegionX + x : x, absY = FaceMode ? RegionY + y : y;
            if (Tool == 4)
            {
                CaptureMouse();
                _rectDragging = true;
                _rectX0 = _rectX1 = x; _rectY0 = _rectY1 = y;
                InvalidateVisual();
                return;
            }
            if (Tool == 2)
            {
                Color c = Project.GetPixel(ActiveLayer, absX, absY);
                ForeColor = c;
                if (ColorPicked != null) ColorPicked(c);
                return;
            }
            if (Tool == 3) { FloodFill(x, y); return; }
            CaptureMouse();
            _drawing = true;
            _strokeBefore = (byte[])Project.Layer(ActiveLayer).Clone();
            _strokeStartX = _strokeEndX = _lastX = x; _strokeStartY = _strokeEndY = _lastY = y;
            Stamp(x, y);
            RefreshBitmap(); InvalidateVisual();
            if (Changed != null) Changed();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Project == null) return;
            Point pos = e.GetPosition(this);
            if (_rectDragging)
            {
                int rx = (int)Math.Floor((pos.X - _offsetX) / Zoom);
                int ry = (int)Math.Floor((pos.Y - _offsetY) / Zoom);
                _rectX1 = Math.Max(0, Math.Min(BmpW - 1, rx));
                _rectY1 = Math.Max(0, Math.Min(BmpH - 1, ry));
                InvalidateVisual();
                return;
            }
            if (_panning)
            {
                _offsetX = _panOffsetX + (pos.X - _panStart.X);
                _offsetY = _panOffsetY + (pos.Y - _panStart.Y);
                _needCenter = false; InvalidateVisual(); return;
            }
            int x, y;
            if (TryPixel(pos, out x, out y))
            {
                _hoverX = x; _hoverY = y; InvalidateVisual();
                if (PixelHover != null) PixelHover(x, y);
                if (_drawing)
                {
                    if (x != _lastX || y != _lastY)
                    {
                        // 像素风单格模式：只填鼠标当前所在的一个像素，不做笔刷连线。
                        Stamp(x, y);
                        _lastX = x; _lastY = y;
                        _strokeEndX = x; _strokeEndY = y;
                        RefreshBitmap(); InvalidateVisual();
                        if (Changed != null) Changed();
                    }
                }
            }
            else { _hoverX = -1; _hoverY = -1; InvalidateVisual(); if (PixelHover != null) PixelHover(-1, -1); }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_rectDragging)
            {
                _rectDragging = false; ReleaseMouseCapture();
                FillRectangle(_rectX0, _rectY0, _rectX1, _rectY1);
                return;
            }
            if (!_drawing) return;
            _drawing = false; ReleaseMouseCapture();
            CommitStroke(); RefreshBitmap(); InvalidateVisual();
            if (Changed != null) Changed();
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Right)
            {
                AutoFit = false;
                _panning = true; _panStart = e.GetPosition(this); _panOffsetX = _offsetX; _panOffsetY = _offsetY;
                CaptureMouse(); e.Handled = true;
            }
        }
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (_panning && (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Right))
            { _panning = false; ReleaseMouseCapture(); }
        }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Project == null) return;
            Point pos = e.GetPosition(this);
            double px = (pos.X - _offsetX) / Zoom, py = (pos.Y - _offsetY) / Zoom;
            int old = Zoom;
            Zoom = Math.Max(1, Math.Min(40, Zoom + (e.Delta > 0 ? 1 : -1)));
            if (old != Zoom) { AutoFit = false; _offsetX = pos.X - px * Zoom; _offsetY = pos.Y - py * Zoom; _needCenter = false; InvalidateVisual(); if (ViewChanged != null) ViewChanged(); }
            e.Handled = true;
        }

        public void ClearActiveLayer()
        {
            int layer = ActiveLayer; byte[] old = (byte[])Project.Layer(layer).Clone();
            int x = 0, y = 0, w = Project.LayerWidth(layer), h = Project.LayerHeight(layer);
            if (FaceMode)
            {
                // 分面绘制时“清空”只清空当前显示的面，避免误清整张皮肤。
                x = RegionX; y = RegionY; w = RegionW; h = RegionH;
                old = Project.ReadRegion(layer, x, y, w, h);
            }
            else Array.Clear(Project.Layer(layer), 0, Project.Layer(layer).Length);
            if (FaceMode) Project.WriteRegion(layer, x, y, w, h, new byte[w * h * 4]);
            Project.PushCommand(layer, x, y, w, h, old, new byte[w * h * 4]);
            RefreshFromProject(); if (Changed != null) Changed();
        }

        private void FillRectangle(int x0, int y0, int x1, int y1)
        {
            int layer = ActiveLayer;
            int left = Math.Max(0, Math.Min(x0, x1)), right = Math.Min(BmpW - 1, Math.Max(x0, x1));
            int top = Math.Max(0, Math.Min(y0, y1)), bottom = Math.Min(BmpH - 1, Math.Max(y0, y1));
            if (left > right || top > bottom) return;
            int absX = (FaceMode ? RegionX : 0) + left, absY = (FaceMode ? RegionY : 0) + top;
            int w = right - left + 1, h = bottom - top + 1;
            byte[] before = Project.ReadRegion(layer, absX, absY, w, h);
            Color c = NormalizeColor(ForeColor);
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                    Project.PutPixel(layer, (FaceMode ? RegionX : 0) + x, (FaceMode ? RegionY : 0) + y, c);
            byte[] after = Project.ReadRegion(layer, absX, absY, w, h);
            bool changed = false;
            for (int i = 0; i < before.Length; i++) if (before[i] != after[i]) { changed = true; break; }
            if (changed) Project.PushCommand(layer, absX, absY, w, h, before, after);
            RefreshFromProject();
            if (Changed != null) Changed();
        }

        private static Color NormalizeColor(Color c)
        {
            // 全透明像素统一写成 #00000000，避免透明色仍带着旧的 RGB 值。
            return c.A == 0 ? Color.FromArgb(0, 0, 0, 0) : c;
        }

        private void Stamp(int cx, int cy)
        {
            int layer = ActiveLayer;
            Color c = NormalizeColor(Tool == 1 ? Colors.Transparent : ForeColor);
            int b = Math.Max(1, BrushSize) - 1;
            int x0 = cx - b / 2, y0 = cy - b / 2;
            for (int dy = 0; dy <= b; dy++) for (int dx = 0; dx <= b; dx++)
                {
                    int x = x0 + dx, y = y0 + dy;
                    if (x < 0 || y < 0 || x >= BmpW || y >= BmpH) continue;
                    if (layer == 2 && y >= Project.LayerHeight(layer)) continue;
                    int ax = FaceMode ? RegionX + x : x, ay = FaceMode ? RegionY + y : y;
                    Project.PutPixel(layer, ax, ay, c);
                    if (x < _strokeStartX) _strokeStartX = x; if (x > _strokeEndX) _strokeEndX = x;
                    if (y < _strokeStartY) _strokeStartY = y; if (y > _strokeEndY) _strokeEndY = y;
                }
        }

        private void StampLine(int x0, int y0, int x1, int y1)
        {
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                Stamp(x0, y0);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        private void CommitStroke()
        {
            if (_strokeBefore == null || Project == null) return;
            int x0 = Math.Max(0, Math.Min(_strokeStartX, _strokeEndX));
            int y0 = Math.Max(0, Math.Min(_strokeStartY, _strokeEndY));
            int x1 = Math.Min(BmpW - 1, Math.Max(_strokeStartX, _strokeEndX));
            int y1 = Math.Min(BmpH - 1, Math.Max(_strokeStartY, _strokeEndY));
            if (x1 < x0 || y1 < y0) { _strokeBefore = null; return; }
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            int absX0 = (FaceMode ? RegionX : 0) + x0;
            int absY0 = (FaceMode ? RegionY : 0) + y0;
            byte[] oldP = new byte[w * h * 4], newP = new byte[w * h * 4];
            int lw = Project.LayerWidth(ActiveLayer);
            for (int row = 0; row < h; row++)
            {
                Buffer.BlockCopy(_strokeBefore, ((absY0 + row) * lw + absX0) * 4, oldP, row * w * 4, w * 4);
                Buffer.BlockCopy(Project.Layer(ActiveLayer), ((absY0 + row) * lw + absX0) * 4, newP, row * w * 4, w * 4);
            }
            bool changed = false; for (int i = 0; i < oldP.Length; i++) if (oldP[i] != newP[i]) { changed = true; break; }
            if (changed) Project.PushCommand(ActiveLayer, absX0, absY0, w, h, oldP, newP);
            _strokeBefore = null;
        }

        private void FloodFill(int sx, int sy)
        {
            int layer = ActiveLayer, w = Project.LayerWidth(layer), h = Project.LayerHeight(layer);
            int bx0 = FaceMode ? RegionX : 0, by0 = FaceMode ? RegionY : 0;
            int bx1 = bx0 + BmpW - 1, by1 = by0 + BmpH - 1;
            sx = FaceMode ? RegionX + sx : sx; sy = FaceMode ? RegionY + sy : sy;
            Color old = Project.GetPixel(layer, sx, sy), fill = NormalizeColor(ForeColor);
            if (old == fill) return;
            byte[] before = (byte[])Project.Layer(layer).Clone();
            var q = new Queue<Point>(); q.Enqueue(new Point(sx, sy));
            int minX = sx, maxX = sx, minY = sy, maxY = sy;
            while (q.Count > 0)
            {
                Point p = q.Dequeue(); int x = (int)p.X, y = (int)p.Y;
                if (x < bx0 || y < by0 || x > bx1 || y > by1 || x >= w || y >= h) continue;
                Color cur = Project.GetPixel(layer, x, y);
                if (cur.R != old.R || cur.G != old.G || cur.B != old.B || cur.A != old.A) continue;
                Project.PutPixel(layer, x, y, fill);
                if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y;
                q.Enqueue(new Point(x + 1, y)); q.Enqueue(new Point(x - 1, y)); q.Enqueue(new Point(x, y + 1)); q.Enqueue(new Point(x, y - 1));
            }
            int rw = maxX - minX + 1, rh = maxY - minY + 1;
            byte[] oldP = new byte[rw * rh * 4], newP = new byte[rw * rh * 4];
            for (int row = 0; row < rh; row++)
            {
                Buffer.BlockCopy(before, ((minY + row) * w + minX) * 4, oldP, row * rw * 4, rw * 4);
                Buffer.BlockCopy(Project.Layer(layer), ((minY + row) * w + minX) * 4, newP, row * rw * 4, rw * 4);
            }
            Project.PushCommand(layer, minX, minY, rw, rh, oldP, newP);
            RefreshFromProject(); if (Changed != null) Changed();
        }
    }
}
