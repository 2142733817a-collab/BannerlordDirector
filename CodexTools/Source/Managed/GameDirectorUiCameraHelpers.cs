using System;
using System.Globalization;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        [DataSourceProperty] public MBBindingList<GameDirectorRouteOverlayVM> CameraHelpers { get; private set; } = new MBBindingList<GameDirectorRouteOverlayVM>();
        [DataSourceProperty] public string CameraHelperHint { get { return "线框按镜头比例显示，长 10 米，不表示遮挡或可见距离。按 H 隐藏。"; } }
        public void ClearCameraHelpers() { if (CameraHelpers.Count != 0) CameraHelpers.Clear(); }
        public void RefreshCameraHelpers(GameDirectorCameraHelperSnapshot[] shots, Func<float[], float[]> project,
            float width, float height, float inverseScale, float[] viewerOrigin, float[] viewerForward)
        {
            if (shots == null || project == null || !FinitePositive(width) || !FinitePositive(height) || !FinitePositive(inverseScale)
                || PickerVisible || OutputVisible || CharacterComposerVisible || (_state != null && _state.RecordingActive))
            { ClearCameraHelpers(); return; }
            int used = 0;
            for (int i = 0; i < Math.Min(shots.Length, 8); i++)
            {
                var shot = shots[i]; var lines = GameDirectorCameraHelperGeometry.Build(shot);
                foreach (var line in lines)
                {
                    float[] a = line.A, b = line.B;
                    if (!GameDirectorCameraHelperGeometry.ClipNearPlane(ref a, ref b, viewerOrigin, viewerForward)) continue;
                    float[] pa = project(a), pb = project(b);
                    if (!ValidRoutePoint(pa) || !ValidRoutePoint(pb) || pa[2] <= .05f || pb[2] <= .05f) continue;
                    float x0 = pa[0], y0 = pa[1], x1 = pb[0], y1 = pb[1];
                    if (!ClipLine(ref x0, ref y0, ref x1, ref y1, width, height)) continue;
                    float dx = x1-x0, dy = y1-y0, length = (float)Math.Sqrt(dx*dx+dy*dy);
                    if (length < 1) continue;
                    PutCameraHelper(ref used, x0*inverseScale, y0*inverseScale, length*inverseScale, 2*inverseScale,
                        (float)(Math.Atan2(dy,dx)*180/Math.PI), "");
                }
                if (lines.Length == 0) continue;
                float[] p = project(shot.Origin);
                if (!ValidRoutePoint(p) || p[2] <= .05f || p[0] < 4 || p[1] < 12/inverseScale || p[0] > width-248/inverseScale || p[1] > height-12/inverseScale) continue;
                string name = (shot.Id == _studioCameraId ? "当前 " : "") + (string.IsNullOrWhiteSpace(shot.Name) ? "镜头 " + shot.Id : shot.Name);
                if (name.Length > 12) name = name.Substring(0,11) + "…";
                PutCameraHelper(ref used, p[0]*inverseScale+8, p[1]*inverseScale-12, 240, 24, 0,
                    name + " [" + shot.VerticalFov.ToString("0.#",CultureInfo.InvariantCulture) + "°]");
            }
            while (CameraHelpers.Count > used) CameraHelpers.RemoveAt(CameraHelpers.Count-1);
        }
        private void PutCameraHelper(ref int index, float x, float y, float width, float height, float angle, string label)
        {
            if (index == CameraHelpers.Count) CameraHelpers.Add(new GameDirectorRouteOverlayVM());
            CameraHelpers[index++].Update(x,y,width,height,angle,label);
        }
    }
}
