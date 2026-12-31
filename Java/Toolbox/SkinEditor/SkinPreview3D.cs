using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    public enum SkinAnimationKind { Stand = 0, Walk = 1, Run = 2, Wave = 3, Jump = 4, Rotate = 5 }

    /// <summary>WPF 3D 皮肤/披风预览；模型网格只创建一次，编辑时只更新 WriteableBitmap。</summary>
    public sealed class SkinPreview3D : Grid
    {
        private sealed class Bone
        {
            public Transform3DGroup Group = new Transform3DGroup();
            public AxisAngleRotation3D RotX = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
            public AxisAngleRotation3D RotZ = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
            public Transform3DGroup Combined = new Transform3DGroup();
            public RotateTransform3D Tx, Tz;
            public Bone()
            {
                Tx = new RotateTransform3D(RotX);
                Tz = new RotateTransform3D(RotZ);
            }
        }

        private readonly Viewport3D _viewport = new Viewport3D();
        private readonly PerspectiveCamera _camera = new PerspectiveCamera();
        private readonly Model3DGroup _innerGroup = new Model3DGroup();
        private readonly Model3DGroup _outerGroup = new Model3DGroup();
        private readonly Model3DGroup _capeGroup = new Model3DGroup();
        private readonly ModelVisual3D _innerVisual = new ModelVisual3D();
        private readonly ModelVisual3D _outerVisual = new ModelVisual3D();
        private readonly ModelVisual3D _capeVisual = new ModelVisual3D();
        private readonly Dictionary<string, Bone> _bones = new Dictionary<string, Bone>();
        private readonly Transform3DGroup _rootTransform = new Transform3DGroup();
        private readonly AxisAngleRotation3D _rootRotateY = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        private readonly RotateTransform3D _rootRotateYTransform;
        private readonly TranslateTransform3D _rootTranslate = new TranslateTransform3D();
        private readonly AxisAngleRotation3D _capeRotateX = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 10);
        private readonly RotateTransform3D _capeRotateXTransform;
        private readonly Transform3DGroup _capeTransform = new Transform3DGroup();
        // 内层与 3D 外层共用同一张 64×64 皮肤纹理（Minecraft 存储就是单张图，只是 UV 区域不同）。
        private WriteableBitmap _skinBitmap, _capeBitmap;
        private ImageBrush _skinBrush, _capeBrush;
        private int _smoothing;
        private SkinProject _project;
        private SkinModelKind? _builtKind;
        private double _yaw, _pitch = 0.08, _radius = 68;
        private Point _lastDrag;
        private bool _dragging;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private TimeSpan _lastTick;
        private double _phase;

        public SkinAnimationKind Animation { get; set; }
        public double AnimationSpeed = 1.0;

        public SkinPreview3D()
        {
            Background = Brushes.Transparent;
            _viewport.IsHitTestVisible = false;
            Children.Add(_viewport);
            _camera.FieldOfView = 42;
            _viewport.Camera = _camera;
            _viewport.Children.Add(new ModelVisual3D { Content = new AmbientLight(Color.FromRgb(220, 220, 220)) });
            _viewport.Children.Add(new ModelVisual3D { Content = new DirectionalLight(Colors.White, new Vector3D(-0.5, -1, -0.8)) });
            _viewport.Children.Add(new ModelVisual3D { Content = new DirectionalLight(Color.FromRgb(150, 150, 170), new Vector3D(0.8, 0.2, 1)) });
            _rootRotateYTransform = new RotateTransform3D(_rootRotateY);
            _capeRotateXTransform = new RotateTransform3D(_capeRotateX);
            _rootTransform.Children.Add(_rootRotateYTransform);
            _rootTransform.Children.Add(_rootTranslate);
            _skinBitmap = new WriteableBitmap(256, 256, 96, 96, PixelFormats.Bgra32, null);
            _capeBitmap = new WriteableBitmap(256, 128, 96, 96, PixelFormats.Bgra32, null);
            // WPF 3D 必须用绝对 Viewport，否则 TileBrush 会把整张纹理映射到每个部件自己的 UV 包围盒。
            _skinBrush = CreateTextureBrush(_skinBitmap);
            _capeBrush = CreateTextureBrush(_capeBitmap);
            _innerVisual.Content = _innerGroup; _outerVisual.Content = _outerGroup; _capeVisual.Content = _capeGroup;
            _viewport.Children.Add(_innerVisual); _viewport.Children.Add(_outerVisual); _viewport.Children.Add(_capeVisual);
            _capeTransform.Children.Add(_capeRotateXTransform);
            _capeTransform.Children.Add(new TranslateTransform3D(0, 8, -2.15));
            SizeChanged += (s, e) => { if (ActualWidth > 0 && ActualHeight > 0) ApplyCamera(); };
            MouseLeftButtonDown += Down; MouseMove += Move; MouseLeftButtonUp += Up;
            MouseWheel += Wheel;
            CompositionTarget.Rendering += RenderTick;
            ResetView();
        }

        private ImageBrush CreateTextureBrush(WriteableBitmap bitmap)
        {
            var brush = new ImageBrush(bitmap)
            {
                Stretch = Stretch.Fill, TileMode = TileMode.None,
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1)
            };
            RenderOptions.SetBitmapScalingMode(brush,
                _smoothing == 0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
            return brush;
        }

        public void AttachProject(SkinProject project)
        {
            if (project == null) return;
            _project = project;
            _smoothing = Math.Max(0, Math.Min(100, project.Smoothing));
            RenderOptions.SetBitmapScalingMode(_skinBrush, _smoothing == 0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
            if (_builtKind != project.ModelKind) BuildModel(project.ModelKind);
            UpdateTextures();
        }

        public void SetSmoothing(int value)
        {
            value = Math.Max(0, Math.Min(100, value));
            if (_smoothing == value) return;
            _smoothing = value;
            RenderOptions.SetBitmapScalingMode(_skinBrush, _smoothing == 0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
            UpdateTextures();
        }

        public void UpdateTextures()
        {
            if (_project == null) return;
            double t = _smoothing / 100.0;
            // WPF 3D 会缓存 ImageBrush 的纹理；原地 WritePixels 不一定会重新上传纹理。
            // 每次使用新的 WriteableBitmap、ImageBrush、DiffuseMaterial，并重新挂载三个模型组。
            bool outerVisible = _project.OuterVisible;
            bool capeVisible = _project.CapeVisible;
            _innerVisual.Content = null;
            _outerVisual.Content = null;
            _capeVisual.Content = null;
            _skinBitmap = new WriteableBitmap(256, 256, 96, 96, PixelFormats.Bgra32, null);
            _skinBitmap.WritePixels(new Int32Rect(0, 0, 256, 256),
                SkinTextureSampler.Scale(_project.Skin, 64, 64, 4, t), 256 * 4, 0);
            _capeBitmap = new WriteableBitmap(256, 128, 96, 96, PixelFormats.Bgra32, null);
            _capeBitmap.WritePixels(new Int32Rect(0, 0, 256, 128),
                SkinTextureSampler.Scale(_project.Cape, 64, 32, 4, t), 256 * 4, 0);
            _skinBrush = CreateTextureBrush(_skinBitmap);
            _capeBrush = CreateTextureBrush(_capeBitmap);
            // 重新替换材质，避免 WPF 3D 复用旧材质的纹理缓存。
            var skinMat = new DiffuseMaterial(_skinBrush);
            var capeMat = new DiffuseMaterial(_capeBrush);
            foreach (var model in _innerGroup.Children)
            {
                var gm = model as GeometryModel3D;
                if (gm != null) { gm.Material = skinMat; gm.BackMaterial = skinMat; }
            }
            foreach (var model in _outerGroup.Children)
            {
                var gm = model as GeometryModel3D;
                if (gm != null) { gm.Material = skinMat; gm.BackMaterial = skinMat; }
            }
            foreach (var model in _capeGroup.Children)
            {
                var gm = model as GeometryModel3D;
                if (gm != null) { gm.Material = capeMat; gm.BackMaterial = capeMat; }
            }
            _innerVisual.Content = _innerGroup;
            _outerVisual.Content = outerVisible ? _outerGroup : null;
            _capeVisual.Content = capeVisible ? _capeGroup : null;
            _viewport.InvalidateVisual();
        }

        public void ResetView()
        {
            _yaw = 0.0; _pitch = 0.08; _radius = 68; ApplyCamera();
        }

        private void ApplyCamera()
        {
            double cp = Math.Cos(_pitch);
            var pos = new Point3D(_radius * Math.Sin(_yaw) * cp, _radius * Math.Sin(_pitch), _radius * Math.Cos(_yaw) * cp);
            _camera.Position = pos;
            _camera.LookDirection = new Vector3D(-pos.X, -pos.Y, -pos.Z);
            _camera.UpDirection = new Vector3D(0, 1, 0);
        }

        private void Down(object sender, MouseButtonEventArgs e)
        {
            _dragging = true; _lastDrag = e.GetPosition(this); CaptureMouse(); e.Handled = true;
        }
        private void Move(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            Point p = e.GetPosition(this);
            _yaw -= (p.X - _lastDrag.X) * 0.01;
            _pitch = Math.Max(-1.2, Math.Min(1.2, _pitch + (p.Y - _lastDrag.Y) * 0.01));
            _lastDrag = p; ApplyCamera();
        }
        private void Up(object sender, MouseButtonEventArgs e) { _dragging = false; ReleaseMouseCapture(); e.Handled = true; }
        private void Wheel(object sender, MouseWheelEventArgs e)
        {
            _radius = Math.Max(28, Math.Min(150, _radius - (e.Delta > 0 ? 5 : -5))); ApplyCamera(); e.Handled = true;
        }

        private void BuildModel(SkinModelKind kind)
        {
            _builtKind = kind;
            _innerGroup.Children.Clear(); _outerGroup.Children.Clear(); _capeGroup.Children.Clear(); _bones.Clear();
            var skinMat = new DiffuseMaterial(_skinBrush);
            foreach (var part in BodyPartUvMap.ForModel(kind))
            {
                var bone = new Bone();
                bone.Group.Children.Add(bone.Tx); bone.Group.Children.Add(bone.Tz);
                // 把静止姿态的部件位置直接烘焙到网格顶点；动画旋转围绕关节 pivot。
                bone.Tx.CenterX = part.PivotX; bone.Tx.CenterY = part.PivotY; bone.Tx.CenterZ = part.PivotZ;
                bone.Tz.CenterX = part.PivotX; bone.Tz.CenterY = part.PivotY; bone.Tz.CenterZ = part.PivotZ;
                bone.Combined.Children.Add(bone.Group); bone.Combined.Children.Add(_rootTransform);
                _bones[part.Name] = bone;
                _innerGroup.Children.Add(new GeometryModel3D(MakeBox(part, false), skinMat)
                { BackMaterial = skinMat, Transform = bone.Combined });
                _outerGroup.Children.Add(new GeometryModel3D(MakeBox(part, true), skinMat)
                { BackMaterial = skinMat, Transform = bone.Combined });
            }
            // 披风为背部双面薄片，挂点位于肩背，独立于身体部件做摆动。
            // 26.3 PlayerCapeModel：10×16×1 六面薄盒，texOffs(0,0)。
            var capeMesh = MakeCapeBox();
            var capeMat = new DiffuseMaterial(_capeBrush);
            var cape = new GeometryModel3D(capeMesh, capeMat) { BackMaterial = capeMat };
            var combined = new Transform3DGroup(); combined.Children.Add(_capeTransform); combined.Children.Add(_rootTransform);
            cape.Transform = combined;
            _capeGroup.Children.Add(cape);
        }

        private static MeshGeometry3D MakeCapeBox()
        {
            var mesh = new MeshGeometry3D();
            double x0 = -5, x1 = 5, y0 = -16, y1 = 0, z0 = -0.5, z1 = 0.5;
            var f = BodyPartUvMap.CapeFaces;
            AddCapeFace(mesh, f["front"], new[] { new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1) });
            AddCapeFace(mesh, f["back"], new[] { new Point3D(x1, y0, z0), new Point3D(x0, y0, z0), new Point3D(x0, y1, z0), new Point3D(x1, y1, z0) });
            AddCapeFace(mesh, f["left"], new[] { new Point3D(x1, y0, z1), new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x1, y1, z1) });
            AddCapeFace(mesh, f["right"], new[] { new Point3D(x0, y0, z0), new Point3D(x0, y0, z1), new Point3D(x0, y1, z1), new Point3D(x0, y1, z0) });
            AddCapeFace(mesh, f["top"], new[] { new Point3D(x0, y1, z1), new Point3D(x1, y1, z1), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0) });
            AddCapeFace(mesh, f["bottom"], new[] { new Point3D(x0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y0, z1), new Point3D(x0, y0, z1) });
            return mesh;
        }

        private static void AddCapeFace(MeshGeometry3D mesh, Rect r, Point3D[] v)
        {
            int b = mesh.Positions.Count;
            foreach (var p in v) mesh.Positions.Add(p);
            mesh.TextureCoordinates.Add(new Point(r.X / 64.0, (r.Y + r.Height) / 32.0));
            mesh.TextureCoordinates.Add(new Point((r.X + r.Width) / 64.0, (r.Y + r.Height) / 32.0));
            mesh.TextureCoordinates.Add(new Point((r.X + r.Width) / 64.0, r.Y / 32.0));
            mesh.TextureCoordinates.Add(new Point(r.X / 64.0, r.Y / 32.0));
            mesh.TriangleIndices.Add(b); mesh.TriangleIndices.Add(b + 1); mesh.TriangleIndices.Add(b + 2);
            mesh.TriangleIndices.Add(b); mesh.TriangleIndices.Add(b + 2); mesh.TriangleIndices.Add(b + 3);
        }

        private MeshGeometry3D MakeBox(SkinPartUv part, bool outer)
        {
            var mesh = new MeshGeometry3D();
            double ex = outer ? 0.5 : 0, ey = outer ? 0.5 : 0;
            double x0 = part.PivotX - (part.Width + ex * 2) / 2, x1 = part.PivotX + (part.Width + ex * 2) / 2;
            double z0 = part.PivotZ - (part.Depth + ex * 2) / 2, z1 = part.PivotZ + (part.Depth + ex * 2) / 2;
            double y0 = part.PivotY + (part.ExtendsUp ? (outer ? -ey : 0) : -(part.Height + ey));
            double y1 = part.PivotY + (part.ExtendsUp ? part.Height + ey : (outer ? ey : 0));
            var faces = outer ? part.OuterFaces : part.InnerFaces;
            AddFace(mesh, faces["front"], new[] { new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1) });
            AddFace(mesh, faces["back"], new[] { new Point3D(x1, y0, z0), new Point3D(x0, y0, z0), new Point3D(x0, y1, z0), new Point3D(x1, y1, z0) });
            // 角色面向 +Z 时：+X 是角色自己的左侧，-X 是角色自己的右侧。
            AddFace(mesh, faces["left"], new[] { new Point3D(x1, y0, z1), new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x1, y1, z1) });
            AddFace(mesh, faces["right"], new[] { new Point3D(x0, y0, z0), new Point3D(x0, y0, z1), new Point3D(x0, y1, z1), new Point3D(x0, y1, z0) });
            AddFace(mesh, faces["top"], new[] { new Point3D(x0, y1, z1), new Point3D(x1, y1, z1), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0) });
            AddFace(mesh, faces["bottom"], new[] { new Point3D(x0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y0, z1), new Point3D(x0, y0, z1) });
            return mesh;
        }

        private static void AddFace(MeshGeometry3D mesh, Rect r, Point3D[] v)
        {
            int baseIndex = mesh.Positions.Count;
            foreach (var p in v) mesh.Positions.Add(p);
            // WPF 3D 的 ImageBrush 纹理原点在图像左上角，V 向下增长。
            mesh.TextureCoordinates.Add(new Point(r.X / 64.0, (r.Y + r.Height) / 64.0));
            mesh.TextureCoordinates.Add(new Point((r.X + r.Width) / 64.0, (r.Y + r.Height) / 64.0));
            mesh.TextureCoordinates.Add(new Point((r.X + r.Width) / 64.0, r.Y / 64.0));
            mesh.TextureCoordinates.Add(new Point(r.X / 64.0, r.Y / 64.0));
            mesh.TriangleIndices.Add(baseIndex); mesh.TriangleIndices.Add(baseIndex + 1); mesh.TriangleIndices.Add(baseIndex + 2);
            mesh.TriangleIndices.Add(baseIndex); mesh.TriangleIndices.Add(baseIndex + 2); mesh.TriangleIndices.Add(baseIndex + 3);
        }

        private void RenderTick(object sender, EventArgs e)
        {
            if (_project == null || !IsVisible) { _lastTick = TimeSpan.Zero; return; }
            var now = _clock.Elapsed;
            if (_lastTick == TimeSpan.Zero) { _lastTick = now; return; }
            double dt = Math.Min(0.05, (now - _lastTick).TotalSeconds); _lastTick = now;
            double speed = Math.Max(0.1, AnimationSpeed);
            double rate = Animation == SkinAnimationKind.Run ? 10.0 : Animation == SkinAnimationKind.Walk ? 5.3 : 2.0;
            _phase += dt * rate * speed;
            ApplyPose(Animation);
            _capeRotateX.Angle = 8 + Math.Sin(_phase * 1.8) * (Animation == SkinAnimationKind.Stand ? 2.5 : 6.0);
        }

        private void SetBone(string name, double rotX, double rotZ)
        {
            Bone b; if (_bones.TryGetValue(name, out b)) { b.RotX.Angle = rotX * 180.0 / Math.PI; b.RotZ.Angle = rotZ * 180.0 / Math.PI; }
        }
        private void ApplyPose(SkinAnimationKind kind)
        {
            foreach (var b in _bones.Values) { b.RotX.Angle = 0; b.RotZ.Angle = 0; }
            _rootTranslate.OffsetY = 0; _rootTranslate.OffsetX = 0; _rootRotateY.Angle = 0;
            double s = Math.Sin(_phase);
            if (kind == SkinAnimationKind.Walk || kind == SkinAnimationKind.Run)
            {
                double a = kind == SkinAnimationKind.Run ? 1.05 : 0.55;
                SetBone("LeftLeg", s * a, 0); SetBone("RightLeg", -s * a, 0);
                SetBone("LeftArm", -s * a * 0.9, 0); SetBone("RightArm", s * a * 0.9, 0);
                SetBone("Head", 0, 0);
                _rootTranslate.OffsetY = Math.Abs(Math.Sin(_phase * 2)) * (kind == SkinAnimationKind.Run ? 0.8 : 0.35);
            }
            else if (kind == SkinAnimationKind.Wave)
            {
                // RightArm 位于 -X（角色自己的右臂），负向 Z 旋转才会向外抬起。
                SetBone("RightArm", 0, -2.15 - Math.Sin(_phase * 2) * 0.22);
                SetBone("Head", 0, Math.Sin(_phase) * 0.08);
            }
            else if (kind == SkinAnimationKind.Jump)
            {
                double jump = Math.Max(0, Math.Sin(_phase * 1.6));
                _rootTranslate.OffsetY = jump * 2.6;
                SetBone("LeftLeg", -jump * 0.25, 0); SetBone("RightLeg", jump * 0.25, 0);
                SetBone("LeftArm", -jump * 0.9, -0.15); SetBone("RightArm", -jump * 0.9, 0.15);
            }
            else if (kind == SkinAnimationKind.Rotate) _rootRotateY.Angle = (_phase * 45) % 360;
        }
    }
}
