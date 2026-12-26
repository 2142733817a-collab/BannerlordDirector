using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    // Projected Gauntlet geometry: it follows the world route, accepts no mouse
    // events, and never enters the SceneView used for clean camera recordings.
    public sealed class GameDirectorRouteOverlayVM : ViewModel
    {
        private float _x, _y, _width, _height, _rotation;
        private bool _isPoint;
        private string _label = "";
        [DataSourceProperty] public float X { get { return _x; } }
        [DataSourceProperty] public float Y { get { return _y; } }
        [DataSourceProperty] public float Width { get { return _width; } }
        [DataSourceProperty] public float Height { get { return _height; } }
        [DataSourceProperty] public float Rotation { get { return _rotation; } }
        [DataSourceProperty] public bool IsPoint { get { return _isPoint; } }
        [DataSourceProperty] public bool IsLine { get { return !_isPoint; } }
        [DataSourceProperty] public string Label { get { return _label; } }
        internal void Update(float x, float y, float width, float height, float rotation, string label)
        {
            Set(ref _x, x, "X"); Set(ref _y, y, "Y"); Set(ref _width, width, "Width");
            Set(ref _height, height, "Height"); Set(ref _rotation, rotation, "Rotation");
            bool point = !string.IsNullOrEmpty(label);
            if (_isPoint != point) { _isPoint = point; OnPropertyChanged("IsPoint"); OnPropertyChanged("IsLine"); }
            if (_label != label) { _label = label; OnPropertyChanged("Label"); }
        }
        private void Set(ref float field, float value, string name) { if (Math.Abs(field - value) > .01f) { field = value; OnPropertyChanged(name); } }
    }

    public sealed partial class GameDirectorUiVM
    {
        private float[][] _beforeDrawingPoints;
        private bool _drawingCameraRoute;
        private bool ShowingCameraRoute { get { return _drawingRoute ? _drawingCameraRoute : CameraPage || RecordingPage; } }
        private List<float[]> DrawingPoints { get { return ShowingCameraRoute ? _studioCameraPoints : _points; } }
        private string _beforeDrawingPath, _beforeDrawingPathName;
        [DataSourceProperty] public MBBindingList<GameDirectorRouteOverlayVM> RouteOverlay { get; private set; } = new MBBindingList<GameDirectorRouteOverlayVM>();
        [DataSourceProperty] public int RoutePointCount { get { return DrawingPoints.Count; } }
        [DataSourceProperty] public string RouteDrawingHint
        {
            get { return DrawingRoute ? (_drawingCameraRoute ? "镜头路线 " : "人物路线 ") + DrawingPoints.Count + "/64 · 左键加点 · Ctrl+Z 或 Backspace 撤点 · 空格或 Enter 完成 · Esc 取消"
                : (ShowingCameraRoute ? "镜头路线 " : "人物路线 ") + DrawingPoints.Count + "/64 个点"; }
        }
        public void ExecuteDrawRoute() { BeginRouteDrawing(false, false); }
        public void ExecuteContinueRoute() { BeginRouteDrawing(true, false); }
        public void ExecuteDrawCameraRoute() { BeginRouteDrawing(false, true); }
        public void ExecuteContinueCameraRoute() { BeginRouteDrawing(true, true); }
        private void BeginRouteDrawing(bool append, bool cameraRoute)
        {
            if (_drawingRoute && _drawingCameraRoute == cameraRoute) { Status = RouteDrawingHint; return; }
            if (_drawingRoute) ExecuteCancelRoute();
            if (cameraRoute && !CameraPage) ExecuteCameraPage();
            if (!cameraRoute && !RoutePage) ExecuteRoutePage();
            Send(new GameDirectorCommand { Op = "cancel_tool" });
            if (!HelpersVisible) ExecuteToggleEditorHelpers();
            _drawingCameraRoute = cameraRoute; _drawingRoute = true; MarkScenePointerHandled();
            _beforeDrawingPoints = DrawingPoints.Select(p => (float[])p.Clone()).ToArray(); _beforeDrawingPath = Id("path");
            _beforeDrawingPathName = Name("path", "点画地面路线");
            if (!append) DrawingPoints.Clear();
            if (!cameraRoute) { _ids["path"] = ""; _names.Remove("path"); }
            RefreshControls(); NotifyRouteDrawing(); Status = RouteDrawingHint;
        }
        public void AddGroundPoint(float[] point)
        {
            if (!_drawingRoute || !ValidRoutePoint(point)) return;
            if (DrawingPoints.Count >= 64) { Status = "路线最多 64 个点；可撤销末点或完成当前路线。"; return; }
            if (DrawingPoints.Count > 0 && DrawingPoints.Last().Zip(point, (a, b) => (double)(a - b) * (a - b)).Sum() < .0001)
            { Status = "这个位置已有路线点，请点击下一个位置。"; return; }
            DrawingPoints.Add((float[])point.Clone()); NotifyRouteDrawing(); Status = RouteDrawingHint;
        }
        public void ExecuteUndoRoutePoint()
        {
            if (!_drawingRoute) return;
            if (DrawingPoints.Count > 0) DrawingPoints.RemoveAt(DrawingPoints.Count - 1);
            NotifyRouteDrawing(); Status = RouteDrawingHint;
        }
        public void ExecuteFinishRoute()
        {
            if (!_drawingRoute) return;
            if (DrawingPoints.Count < 2) { Status = "至少放置两个不同的路线点，再按 Enter 完成；Esc 可取消。"; return; }
            int completedPointCount = DrawingPoints.Count;
            _drawingRoute = false; _beforeDrawingPoints = null; _beforeDrawingPath = null; _beforeDrawingPathName = null;
            if (_drawingCameraRoute) { _ids["shot_mode"] = "path"; RefreshStudioControls(); }
            NotifyRouteDrawing(); Status = _drawingCameraRoute ? "镜头路线已完成；保存或更新镜头后生效。" : "人物路线已完成，共 " + completedPointCount + " 个点；可续画，或添加行走片段后播放。";
        }
        public void FinishDrawing() { ExecuteFinishRoute(); }
        public void ExecuteCancelRoute()
        {
            if (!_drawingRoute) return;
            DrawingPoints.Clear(); if (_beforeDrawingPoints != null) DrawingPoints.AddRange(_beforeDrawingPoints.Select(p => (float[])p.Clone()));
            if (!_drawingCameraRoute) { _ids["path"] = _beforeDrawingPath ?? ""; _names["path"] = _beforeDrawingPathName ?? "点画地面路线"; }
            _drawingRoute = false; _beforeDrawingPoints = null; _beforeDrawingPath = null; _beforeDrawingPathName = null;
            RefreshControls(); NotifyRouteDrawing(); Status = "已取消本次画线，恢复之前的路线。";
        }
        private void NotifyRouteDrawing()
        { OnPropertyChanged("DrawingRoute"); OnPropertyChanged("RoutePointCount"); OnPropertyChanged("RouteDrawingHint"); OnPropertyChanged("CameraRouteSummary"); NotifySceneTool(); NotifyWorkflow(); }
        private static bool ValidRoutePoint(float[] p)
        { return p != null && p.Length == 3 && p.All(v => !float.IsNaN(v) && !float.IsInfinity(v) && Math.Abs(v) <= 1000000); }
        public void ClearRouteOverlay() { if (RouteOverlay.Count != 0) RouteOverlay.Clear(); }

        // project returns pixel X/Y and positive depth for points in front of
        // the camera. Projection itself stays in MissionView on the game thread.
        public void RefreshRouteOverlay(Func<float[], float[]> project, float width, float height, float inverseScale)
        {
            if (project == null || !FinitePositive(width) || !FinitePositive(height) || !FinitePositive(inverseScale)
                || (!_drawingRoute && !RoutePage && !(CameraPage && CameraUsesPath))
                || PickerVisible || OutputVisible || CharacterComposerVisible || (!ShowingCameraRoute && !string.IsNullOrEmpty(Id("path"))))
            { ClearRouteOverlay(); return; }
            var projected = DrawingPoints.Select(p => project(p)).ToArray(); int used = 0;
            for (int i = 1; i < projected.Length; i++)
            {
                float[] a = projected[i - 1], b = projected[i];
                if (!ValidRoutePoint(a) || !ValidRoutePoint(b) || a[2] <= .05f || b[2] <= .05f) continue;
                float x0 = a[0], y0 = a[1], x1 = b[0], y1 = b[1];
                if (!ClipLine(ref x0, ref y0, ref x1, ref y1, width, height)) continue;
                float dx = x1 - x0, dy = y1 - y0, length = (float)Math.Sqrt(dx * dx + dy * dy);
                if (length < 1) continue;
                PutOverlay(ref used, x0 * inverseScale, y0 * inverseScale, length * inverseScale, 3 * inverseScale,
                    (float)(Math.Atan2(dy, dx) * 180 / Math.PI), "");
            }
            for (int i = 0; i < projected.Length; i++)
            {
                float[] p = projected[i];
                float markerMargin = 12 / inverseScale;
                if (!ValidRoutePoint(p) || p[2] <= .05f || p[0] < markerMargin || p[0] > width - markerMargin || p[1] < markerMargin || p[1] > height - markerMargin) continue;
                // Labels use the normal UI font scale; keep their box in the
                // same units so two-digit labels still fit at high DPI.
                PutOverlay(ref used, p[0] * inverseScale - 12, p[1] * inverseScale - 12,
                    24, 24, 0, (i + 1).ToString(CultureInfo.InvariantCulture));
            }
            while (RouteOverlay.Count > used) RouteOverlay.RemoveAt(RouteOverlay.Count - 1);
        }
        private void PutOverlay(ref int index, float x, float y, float width, float height, float angle, string label)
        {
            if (index == RouteOverlay.Count) RouteOverlay.Add(new GameDirectorRouteOverlayVM());
            RouteOverlay[index++].Update(x, y, width, height, angle, label);
        }
        private static bool FinitePositive(float value) { return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0; }
        private static bool ClipLine(ref float x0, ref float y0, ref float x1, ref float y1, float width, float height)
        {
            if (width < 8 || height < 8) return false;
            float dx = x1 - x0, dy = y1 - y0, t0 = 0, t1 = 1;
            if (!ClipEdge(-dx, x0 - 4, ref t0, ref t1) || !ClipEdge(dx, width - 4 - x0, ref t0, ref t1)
                || !ClipEdge(-dy, y0 - 4, ref t0, ref t1) || !ClipEdge(dy, height - 4 - y0, ref t0, ref t1)) return false;
            x1 = x0 + t1 * dx; y1 = y0 + t1 * dy; x0 += t0 * dx; y0 += t0 * dy; return true;
        }
        private static bool ClipEdge(float p, float q, ref float begin, ref float end)
        {
            if (Math.Abs(p) < .000001f) return q >= 0;
            float ratio = q / p;
            if (p < 0) { if (ratio > end) return false; if (ratio > begin) begin = ratio; }
            else { if (ratio < begin) return false; if (ratio < end) end = ratio; }
            return true;
        }
    }
}
