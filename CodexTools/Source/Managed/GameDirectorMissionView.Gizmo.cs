using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using RawInput = TaleWorlds.InputSystem.Input;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorMissionView
    {
        private sealed class GizmoSegment
        {
            internal int Handle;
            internal float Ax, Ay, Bx, By;
            internal float[] WorldA, WorldB;
            internal string Color;
            internal bool TipVisible;
        }
        private struct GizmoViewport
        {
            internal float Left, Top, Right, Bottom;
            internal bool Contains(float x, float y) { return x >= Left && x <= Right && y >= Top && y <= Bottom; }
        }
        private readonly List<GizmoSegment> _gizmoSegments = new List<GizmoSegment>();
        private bool _gizmoCapture, _gizmoSuppressLeftUntilRelease, _gizmoReleaseGuard;
        private int _gizmoActorId, _gizmoHandle = -1, _gizmoHoverHandle = -1;
        private bool _gizmoWasRotate;
        private const int YawRing = 3, HorizontalPlane = 4, OnGround = 5;
        private float[] _gizmoInitialPosition, _gizmoDragPivot, _gizmoDragAxis, _gizmoPlaneAnchor;
        private float _gizmoInitialYaw, _gizmoAnchorScalar, _gizmoPreviousAngle, _gizmoAccumulatedAngle;
        private bool GizmoInputCaptured { get { return _gizmoCapture || _gizmoSuppressLeftUntilRelease || _gizmoReleaseGuard; } }

        private void BeginGizmoInputFrame()
        {
            // Gauntlet can process the released button later in this same frame.
            // Keep the workspace disabled through release; unlock next tick.
            if (_gizmoReleaseGuard)
            {
                _gizmoReleaseGuard = false;
                if (!_gizmoCapture && !_gizmoSuppressLeftUntilRelease && _vm != null) _vm.SetGizmoDragging(false);
            }
        }
        private void CancelGizmoCapture(bool swallowLeft)
        {
            bool wasCaptured = _gizmoCapture || (_runtime != null && _runtime.IsGizmoDragging);
            try { if (_runtime != null && _runtime.IsGizmoDragging) _runtime.CancelGizmoDrag(); }
            catch (Exception error) { SubModule.Log("Gizmo cancellation failed: " + error); }
            finally
            {
                _gizmoCapture = false; _gizmoActorId = 0; _gizmoHandle = -1; _gizmoHoverHandle = -1;
                _gizmoInitialPosition = null; _gizmoDragPivot = null; _cameraDragging = false; _panning = false;
                if (swallowLeft && (wasCaptured || _gizmoSuppressLeftUntilRelease))
                {
                    _gizmoSuppressLeftUntilRelease = RawInput.IsKeyDown(InputKey.LeftMouseButton);
                    _gizmoReleaseGuard = !_gizmoSuppressLeftUntilRelease;
                    if (_vm != null) _vm.SetGizmoDragging(true);
                }
                else if (!swallowLeft)
                {
                    _gizmoSuppressLeftUntilRelease = false; _gizmoReleaseGuard = false;
                    if (_vm != null) { _vm.SetGizmoDragging(false); _vm.ClearGizmoOverlay(); }
                }
            }
        }
        public override void OnFocusChangeOnGameWindow(bool focusGained)
        {
            base.OnFocusChangeOnGameWindow(focusGained);
            if (!focusGained) { CancelGizmoCapture(true); if (_vm != null) _vm.ClearGizmoOverlay(); }
        }
        private bool TryGizmoViewport(out GizmoViewport viewport)
        {
            viewport = new GizmoViewport();
            if (_movie == null || _movie.Movie == null) return false;
            Widget widget = FindGizmoViewport(_movie.Movie.RootWidget);
            if (widget == null || !widget.IsVisible) return false;
            var bounds = ReadUiHitState(widget);
            viewport.Left = Math.Max(0, bounds.Left); viewport.Top = Math.Max(0, bounds.Top);
            viewport.Right = Math.Min(Screen.RealScreenResolutionWidth, bounds.Right);
            viewport.Bottom = Math.Min(Screen.RealScreenResolutionHeight, bounds.Bottom);
            return GameDirectorGizmoMath.IsFinite(viewport.Left) && GameDirectorGizmoMath.IsFinite(viewport.Top)
                && GameDirectorGizmoMath.IsFinite(viewport.Right) && GameDirectorGizmoMath.IsFinite(viewport.Bottom)
                && viewport.Right - viewport.Left > 4 && viewport.Bottom - viewport.Top > 4;
        }
        private static Widget FindGizmoViewport(Widget root)
        {
            if (root == null || !root.IsVisible) return null;
            if (root.Id == "SceneViewport") return root;
            for (int i = 0; i < root.ChildCount; i++) { Widget found = FindGizmoViewport(root.GetChild(i)); if (found != null) return found; }
            return null;
        }
        private bool IsInsideSceneViewport(Vec2 normalized)
        {
            GizmoViewport viewport;
            return TryGizmoViewport(out viewport) && viewport.Contains(normalized.x * Screen.RealScreenResolutionWidth, normalized.y * Screen.RealScreenResolutionHeight);
        }
        private static float[] GizmoPoint(Vec3 point) { return new[] { point.x, point.y, point.z }; }
        private static Vec3 GizmoVector(float[] point) { return new Vec3(point[0], point[1], point[2]); }
        private bool TryGizmoRay(Vec2 mouse, out float[] origin, out float[] direction)
        {
            origin = direction = null;
            if (MissionScreen == null || MissionScreen.SceneView == null || !GameDirectorGizmoMath.IsFinite(mouse.x) || !GameDirectorGizmoMath.IsFinite(mouse.y)
                || mouse.x < 0 || mouse.x > 1 || mouse.y < 0 || mouse.y > 1) return false;
            var camera = MissionScreen.CustomCamera ?? MissionScreen.CombatCamera;
            if (camera == null) return false;
            Vec3 begin = Vec3.Invalid, end = Vec3.Invalid;
            camera.ViewportPointToWorldRay(ref begin, ref end, MissionScreen.SceneView.ScreenPointToViewportPoint(mouse));
            origin = GizmoPoint(begin); direction = GizmoPoint(end - begin);
            return GameDirectorGizmoMath.IsFinitePoint(origin) && GameDirectorGizmoMath.IsFinitePoint(direction);
        }
        private bool TryProjectGizmo(float[] world, out float x, out float y)
        {
            x = y = 0;
            if (!GameDirectorGizmoMath.IsFinitePoint(world) || MissionScreen == null || MissionScreen.SceneView == null) return false;
            var camera = MissionScreen.CustomCamera ?? MissionScreen.CombatCamera;
            if (camera == null) return false;
            Vec3 point = GizmoVector(world);
            if (Vec3.DotProduct(point - camera.Frame.origin, camera.Direction) <= .05f) return false;
            Vec2 projected = MissionScreen.SceneView.WorldPointToScreenPoint(point);
            x = projected.x * Screen.RealScreenResolutionWidth; y = projected.y * Screen.RealScreenResolutionHeight;
            return GameDirectorGizmoMath.IsFinite(x) && GameDirectorGizmoMath.IsFinite(y);
        }
        private static float[] ReadGizmoPivot(GameDirectorGizmoTarget target)
        {
            var pivot = (float[])target.Position.Clone();
            // Lift only the visual handle above ground. Actor XYZ and drag
            // deltas remain exact; the lift avoids terrain self-occlusion.
            pivot[2] += .12f; return pivot;
        }
        private float GizmoWorldScale(float[] pivot, float inverseScale)
        {
            float x, y, rx, ry;
            if (!TryProjectGizmo(pivot, out x, out y)) return 0;
            var camera = MissionScreen.CustomCamera ?? MissionScreen.CombatCamera;
            Vec3 rightPoint = GizmoVector(pivot) + camera.Frame.rotation.s;
            if (!TryProjectGizmo(GizmoPoint(rightPoint), out rx, out ry)) return 0;
            double pixels = Math.Sqrt((rx - x) * (double)(rx - x) + (ry - y) * (double)(ry - y));
            if (pixels < .001 || inverseScale <= 0) return 0;
            return (float)Math.Max(.001, Math.Min(1000, 90 / (pixels * inverseScale)));
        }
        private void BuildGizmoSegments(GameDirectorGizmoTarget target, GizmoViewport viewport, float inverseScale)
        {
            _gizmoSegments.Clear();
            if (target == null || !GameDirectorGizmoMath.IsFinitePoint(target.Position)) return;
            float[] pivot = ReadGizmoPivot(target); float worldScale = GizmoWorldScale(pivot, inverseScale);
            if (worldScale <= 0) return;
            viewport = InsetGizmoViewport(viewport, 3 / inverseScale + 1);
            if (target.Rotate)
            {
                float radius = worldScale * .8f;
                for (int i = 0; i < 64; i++)
                {
                    double a = i * Math.PI / 32, b = (i + 1) * Math.PI / 32;
                    AddGizmoSegment(3, new[] { pivot[0] + radius * (float)Math.Cos(a), pivot[1] + radius * (float)Math.Sin(a), pivot[2] },
                        new[] { pivot[0] + radius * (float)Math.Cos(b), pivot[1] + radius * (float)Math.Sin(b), pivot[2] }, "#5E9FFFFF", viewport);
                }
            }
            else
            {
                string[] colors = { "#E85C5CFF", "#62D78BFF", "#5E9FFFFF" };
                for (int axis = 0; axis < 3; axis++)
                {
                    var direction = GameDirectorGizmoMath.TranslationAxis(axis, _vm.LocalAxes, target.Yaw);
                    if (direction == null) continue;
                    var end = (float[])pivot.Clone();
                    for (int i = 0; i < 3; i++) end[i] += direction[i] * worldScale;
                    AddGizmoSegment(axis, pivot, end, colors[axis], viewport);
                }
            }
        }
        private void AddGizmoSegment(int handle, float[] a, float[] b, string color, GizmoViewport viewport)
        {
            float ax, ay, bx, by;
            if (!TryProjectGizmo(a, out ax, out ay) || !TryProjectGizmo(b, out bx, out by)) return;
            // Keep world endpoints paired with the clipped screen segment for
            // occlusion. Perspective correction is applied in hit interpolation.
            float start, finish;
            if (!ClipGizmoLine(ax, ay, bx, by, viewport, out start, out finish)) return;
            _gizmoSegments.Add(new GizmoSegment { Handle = handle, Ax = ax + (bx - ax) * start, Ay = ay + (by - ay) * start,
                Bx = ax + (bx - ax) * finish, By = ay + (by - ay) * finish,
                WorldA = PerspectiveGizmoPoint(a, b, start), WorldB = PerspectiveGizmoPoint(a, b, finish), Color = color, TipVisible = finish >= .999999f });
        }
        private float[] PerspectiveGizmoPoint(float[] a, float[] b, float screenFraction)
        {
            var camera = MissionScreen.CustomCamera ?? MissionScreen.CombatCamera;
            float depthA = Vec3.DotProduct(GizmoVector(a) - camera.Frame.origin, camera.Direction), depthB = Vec3.DotProduct(GizmoVector(b) - camera.Frame.origin, camera.Direction);
            float fraction;
            if (!GameDirectorGizmoMath.TryPerspectiveFraction(screenFraction, depthA, depthB, out fraction)) throw new InvalidOperationException("操纵器投影深度无效。");
            return new[] { (float)(a[0] + ((double)b[0] - a[0]) * fraction), (float)(a[1] + ((double)b[1] - a[1]) * fraction), (float)(a[2] + ((double)b[2] - a[2]) * fraction) };
        }
        private int HitGizmo(Vec2 mouse, GizmoViewport viewport, float inverseScale)
        {
            float px = mouse.x * Screen.RealScreenResolutionWidth, py = mouse.y * Screen.RealScreenResolutionHeight;
            if (!viewport.Contains(px, py)) return -1;
            float best = 8 / inverseScale; int handle = -1;
            foreach (var segment in _gizmoSegments)
            {
                float fraction; float distance = GameDirectorGizmoMath.DistanceToSegment(px, py, segment.Ax, segment.Ay, segment.Bx, segment.By, out fraction);
                if (distance > best) continue;
                var point = PerspectiveGizmoPoint(segment.WorldA, segment.WorldB, fraction);
                if (!GizmoPointVisible(point)) continue;
                best = distance; handle = segment.Handle;
            }
            return handle;
        }
        private bool GizmoPointVisible(float[] point)
        {
            var camera = MissionScreen.CustomCamera ?? MissionScreen.CombatCamera;
            if (camera == null || Mission == null || Mission.Scene == null) return false;
            Vec3 start = camera.Frame.origin, end = GizmoVector(point), hit; float distance;
            float requested = (end - start).Length;
            if (requested <= .05f) return false;
            return !Mission.Scene.RayCastForClosestEntityOrTerrain(start, end, out distance, out hit) || distance + .035f >= requested;
        }
        // Returns true whenever this frame's LMB belongs to the gizmo, including
        // release and cancelled captures. Ground selection must not see it.
        private bool HandleGizmoInput(Vec2 mouse, bool insideScene, bool overUi, bool modal, bool editingText, bool scenePointerHandled, bool rightDown)
        {
            bool leftDown = RawInput.IsKeyDown(InputKey.LeftMouseButton);
            if (_gizmoSuppressLeftUntilRelease)
            {
                if (!leftDown) { _gizmoSuppressLeftUntilRelease = false; _gizmoReleaseGuard = true; }
                return true;
            }
            if (_gizmoReleaseGuard) return true;
            bool pressed = RawInput.IsKeyPressed(InputKey.LeftMouseButton);
            int constraint = -1;
            if (pressed && !_gizmoCapture && !_runtime.AwaitingGroundPlacement)
            {
                if (RawInput.IsKeyDown(InputKey.G)) constraint = HorizontalPlane;
                else if (RawInput.IsKeyDown(InputKey.N)) constraint = 2;
                else if (RawInput.IsKeyDown(InputKey.P)) constraint = OnGround;
            }
            GameDirectorGizmoTarget target = _runtime.ReadGizmoTarget(constraint >= 0);
            if (_gizmoCapture)
            {
                if (!_runtime.IsGizmoDragging || target == null || target.ActorId != _gizmoActorId || target.Rotate != _gizmoWasRotate || modal || _vm.DrawingRoute)
                { CancelGizmoCapture(true); return true; }
                if (!leftDown)
                {
                    try { SampleGizmoDrag(mouse); _runtime.CommitGizmoDrag(); _vm.RefreshSelection(); }
                    finally { _gizmoCapture = false; _gizmoActorId = 0; _gizmoHandle = -1; _gizmoReleaseGuard = true; _cameraDragging = false; }
                    return true;
                }
                SampleGizmoDrag(mouse); return true;
            }
            _gizmoHoverHandle = -1;
            if (target == null || modal || editingText || _vm.DrawingRoute || overUi || !insideScene || rightDown || _cameraDragging || scenePointerHandled) return false;
            GizmoViewport viewport; if (!TryGizmoViewport(out viewport)) return false;
            float inverseScale = _layer.UIContext.CustomInverseScale;
            if (!GameDirectorGizmoMath.IsFinite(inverseScale) || inverseScale <= 0) return false;
            if (constraint >= 0) _gizmoHoverHandle = constraint;
            else
            {
                BuildGizmoSegments(target, viewport, inverseScale);
                _gizmoHoverHandle = HitGizmo(mouse, viewport, inverseScale);
            }
            if (_gizmoHoverHandle < 0 || !pressed) return false;
            float[] rayOrigin, rayDirection; if (!TryGizmoRay(mouse, out rayOrigin, out rayDirection)) return true;
            var pivot = ReadGizmoPivot(target); float anchor = 0;
            bool valid;
            switch (_gizmoHoverHandle)
            {
                case YawRing:
                    valid = GameDirectorGizmoMath.TryRingAngle(rayOrigin, rayDirection, pivot, out anchor);
                    break;
                case HorizontalPlane:
                    valid = GameDirectorGizmoMath.TryHorizontalPoint(rayOrigin, rayDirection, pivot[2], out _gizmoPlaneAnchor);
                    break;
                case OnGround:
                    valid = _runtime.TryReadGroundPosition(MissionScreen, mouse, out _);
                    break;
                default:
                    _gizmoDragAxis = GameDirectorGizmoMath.TranslationAxis(_gizmoHoverHandle, _vm.LocalAxes, target.Yaw);
                    valid = GameDirectorGizmoMath.TryAxisParameter(rayOrigin, rayDirection, pivot, _gizmoDragAxis, out anchor);
                    break;
            }
            if (!valid) { _vm.ShowError("未能确定拖动位置，请调整视角或选择可见地面。"); return true; }
            _runtime.BeginGizmoDrag(target.ActorId);
            _gizmoActorId = target.ActorId; _gizmoWasRotate = target.Rotate; _gizmoHandle = _gizmoHoverHandle;
            _gizmoInitialPosition = (float[])target.Position.Clone(); _gizmoInitialYaw = target.Yaw; _gizmoDragPivot = pivot;
            _gizmoAnchorScalar = anchor; _gizmoPreviousAngle = anchor; _gizmoAccumulatedAngle = 0;
            _gizmoCapture = true; _cameraDragging = false; _vm.SetGizmoDragging(true); return true;
        }
        private void SampleGizmoDrag(Vec2 mouse)
        {
            float[] origin, direction;
            if (!TryGizmoRay(mouse, out origin, out direction)) return;
            bool snap = RawInput.IsKeyDown(InputKey.LeftControl) || RawInput.IsKeyDown(InputKey.RightControl);
            var position = (float[])_gizmoInitialPosition.Clone(); float yaw = _gizmoInitialYaw;
            if (_gizmoHandle == YawRing)
            {
                float angle;
                if (!GameDirectorGizmoMath.TryRingAngle(origin, direction, _gizmoDragPivot, out angle)) return;
                _gizmoAccumulatedAngle += GameDirectorGizmoMath.SignedAngleDelta(angle, _gizmoPreviousAngle); _gizmoPreviousAngle = angle;
                float degrees = _gizmoAccumulatedAngle * (float)(180 / Math.PI);
                yaw += snap ? GameDirectorGizmoMath.Snap(degrees, 15) : degrees;
            }
            else if (_gizmoHandle == HorizontalPlane)
            {
                float[] point;
                if (!GameDirectorGizmoMath.TryHorizontalPoint(origin, direction, _gizmoDragPivot[2], out point)) return;
                for (int i = 0; i < 2; i++)
                    position[i] += GameDirectorGizmoMath.Snap(point[i] - _gizmoPlaneAnchor[i], snap ? .1f : 0);
            }
            else if (_gizmoHandle == OnGround)
            {
                if (!_runtime.TryReadGroundPosition(MissionScreen, mouse, out position)) return;
            }
            else
            {
                float scalar;
                if (!GameDirectorGizmoMath.TryAxisParameter(origin, direction, _gizmoDragPivot, _gizmoDragAxis, out scalar)) return;
                float delta = GameDirectorGizmoMath.Snap(scalar - _gizmoAnchorScalar, snap ? .1f : 0);
                for (int i = 0; i < 3; i++) position[i] += _gizmoDragAxis[i] * delta;
            }
            _runtime.PreviewGizmoDrag(position, yaw);
        }
        private void RefreshGizmoOverlay(Vec2 mouse)
        {
            if (_runtime == null || _layer == null || _layer.UIContext == null || _vm.PickerVisible || _vm.OutputVisible || _vm.CharacterComposerVisible || _vm.DrawingRoute) { _vm.ClearGizmoOverlay(); return; }
            var target = _runtime.ReadGizmoTarget(); GizmoViewport viewport;
            if (target == null || !TryGizmoViewport(out viewport)) { _vm.ClearGizmoOverlay(); return; }
            float inverseScale = _layer.UIContext.CustomInverseScale;
            if (!GameDirectorGizmoMath.IsFinite(inverseScale) || inverseScale <= 0) { _vm.ClearGizmoOverlay(); return; }
            BuildGizmoSegments(target, viewport, inverseScale);
            _vm.BeginGizmoOverlayFrame();
            foreach (var segment in _gizmoSegments)
            {
                string color = segment.Handle == (_gizmoCapture ? _gizmoHandle : _gizmoHoverHandle) ? "#FFE568FF" : segment.Color;
                AddGizmoScreenLine(segment.Ax, segment.Ay, segment.Bx, segment.By, color, viewport, inverseScale);
                if (!target.Rotate && segment.TipVisible)
                {
                    // Arrowheads are screen-space decorations on a real world
                    // axis, clipped to the same viewport as the shaft.
                    float dx = segment.Bx - segment.Ax, dy = segment.By - segment.Ay;
                    float length = (float)Math.Sqrt(dx * dx + dy * dy); if (length < 12 / inverseScale) continue;
                    float ux = dx / length, uy = dy / length, size = 9 / inverseScale;
                    AddGizmoScreenLine(segment.Bx, segment.By, segment.Bx - ux * size + uy * size * .5f, segment.By - uy * size - ux * size * .5f, color, viewport, inverseScale);
                    AddGizmoScreenLine(segment.Bx, segment.By, segment.Bx - ux * size - uy * size * .5f, segment.By - uy * size + ux * size * .5f, color, viewport, inverseScale);
                    AddGizmoLabel(segment.Bx + ux * 12 / inverseScale, segment.By + uy * 12 / inverseScale, new[] { "X", "Y", "Z" }[segment.Handle], color, viewport, inverseScale);
                }
            }
            if (target.Rotate)
            {
                float x, y;
                if (TryProjectGizmo(ReadGizmoPivot(target), out x, out y)) AddGizmoLabel(x, y, "Z", _gizmoCapture || _gizmoHoverHandle == 3 ? "#FFE568FF" : "#5E9FFFFF", viewport, inverseScale);
            }
            _vm.EndGizmoOverlayFrame();
        }
        private void AddGizmoLabel(float x, float y, string text, string color, GizmoViewport viewport, float inverseScale)
        {
            float halfWidth = 12 / inverseScale, halfHeight = 12 / inverseScale;
            if (!viewport.Contains(x - halfWidth, y - halfHeight) || !viewport.Contains(x + halfWidth, y + halfHeight)) return;
            _vm.PutGizmoOverlayItem(x * inverseScale - 12, y * inverseScale - 12, 24, 24, 0, color, text);
        }
        private void AddGizmoScreenLine(float ax, float ay, float bx, float by, string color, GizmoViewport viewport, float inverseScale)
        {
            viewport = InsetGizmoViewport(viewport, 3 / inverseScale + 1);
            float first, last; if (!ClipGizmoLine(ax, ay, bx, by, viewport, out first, out last)) return;
            float dx = bx - ax, dy = by - ay; bx = ax + dx * last; by = ay + dy * last; ax += dx * first; ay += dy * first;
            dx = bx - ax; dy = by - ay; float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < .5f) return;
            _vm.PutGizmoOverlayItem(ax * inverseScale, ay * inverseScale, length * inverseScale, 3,
                (float)(Math.Atan2(dy, dx) * 180 / Math.PI), color);
        }
        private static bool ClipGizmoLine(float ax, float ay, float bx, float by, GizmoViewport viewport, out float first, out float last)
        {
            return GameDirectorGizmoMath.TryClipSegmentToRect(ax, ay, bx, by, viewport.Left, viewport.Top, viewport.Right, viewport.Bottom, out first, out last);
        }
        private static GizmoViewport InsetGizmoViewport(GizmoViewport viewport, float padding)
        {
            return new GizmoViewport { Left = viewport.Left + padding, Top = viewport.Top + padding, Right = viewport.Right - padding, Bottom = viewport.Bottom - padding };
        }
    }
}
