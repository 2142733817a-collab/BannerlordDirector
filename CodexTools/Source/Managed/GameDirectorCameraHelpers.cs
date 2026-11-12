using System;
using System.Collections.Generic;
using System.Linq;

namespace BannerlordAnimationRender
{
    // Data sampled from the recording bank's own evaluated camera frame. No
    // actors, entities, debug meshes or textures are added to the borrowed scene.
    public sealed class GameDirectorCameraHelperSnapshot
    {
        public int Id;
        public string Name;
        public float[] Origin, Forward, Right, Up;
        public double VerticalFov;
        public int Width, Height;
    }
    public sealed class GameDirectorCameraHelperLine
    {
        public float[] A, B;
        public GameDirectorCameraHelperLine(float[] a, float[] b) { A = a; B = b; }
    }
    public static class GameDirectorCameraHelperGeometry
    {
        // This finite drawing length is a display aid, not the capture far plane
        // (2000m), an occlusion result, or a claim every object inside is visible.
        public const float DisplayLength = 10;
        public static bool Point(float[] p)
        { return p != null && p.Length == 3 && p.All(v => !float.IsNaN(v) && !float.IsInfinity(v) && Math.Abs(v) <= 1000000); }
        public static GameDirectorCameraHelperLine[] Build(GameDirectorCameraHelperSnapshot shot)
        {
            if (shot == null || !Point(shot.Origin) || !Unit(shot.Forward) || !Unit(shot.Right) || !Unit(shot.Up)
                || Math.Abs(Dot(shot.Forward, shot.Right)) > .001 || Math.Abs(Dot(shot.Forward, shot.Up)) > .001 || Math.Abs(Dot(shot.Up, shot.Right)) > .001
                || double.IsNaN(shot.VerticalFov) || double.IsInfinity(shot.VerticalFov) || shot.VerticalFov < 10 || shot.VerticalFov > 120
                || shot.Width < 1 || shot.Height < 1 || shot.Width > 3840 || shot.Height > 2160) return new GameDirectorCameraHelperLine[0];
            float halfHeight = (float)(Math.Tan(shot.VerticalFov * Math.PI / 360) * DisplayLength);
            float halfWidth = halfHeight * shot.Width / shot.Height;
            var far = Corners(shot, DisplayLength, halfWidth, halfHeight);
            var bodyFront = Corners(shot, -.12f, .28f, .18f);
            var bodyBack = Corners(shot, -.7f, .28f, .18f);
            var result = new List<GameDirectorCameraHelperLine>();
            for (int i = 0; i < 4; i++)
            {
                int next = (i + 1) % 4;
                result.Add(new GameDirectorCameraHelperLine(shot.Origin, far[i]));
                result.Add(new GameDirectorCameraHelperLine(far[i], far[next]));
                result.Add(new GameDirectorCameraHelperLine(bodyFront[i], bodyFront[next]));
                result.Add(new GameDirectorCameraHelperLine(bodyBack[i], bodyBack[next]));
                result.Add(new GameDirectorCameraHelperLine(bodyFront[i], bodyBack[i]));
            }
            // An asymmetric top triangle makes the camera's roll/up visible.
            float[] left = Offset(shot, -.4f, -.28f, .18f), right = Offset(shot, -.4f, .28f, .18f), top = Offset(shot, -.4f, 0, .48f);
            result.Add(new GameDirectorCameraHelperLine(left, top)); result.Add(new GameDirectorCameraHelperLine(top, right));
            result.Add(new GameDirectorCameraHelperLine(right, left));
            return result.ToArray();
        }
        private static float[][] Corners(GameDirectorCameraHelperSnapshot s, float depth, float halfWidth, float halfHeight)
        { return new[] { Offset(s, depth, -halfWidth, halfHeight), Offset(s, depth, halfWidth, halfHeight), Offset(s, depth, halfWidth, -halfHeight), Offset(s, depth, -halfWidth, -halfHeight) }; }
        private static float[] Offset(GameDirectorCameraHelperSnapshot s, float f, float r, float u)
        { return new[] { s.Origin[0] + s.Forward[0]*f + s.Right[0]*r + s.Up[0]*u, s.Origin[1] + s.Forward[1]*f + s.Right[1]*r + s.Up[1]*u, s.Origin[2] + s.Forward[2]*f + s.Right[2]*r + s.Up[2]*u }; }
        private static bool Unit(float[] p) { return Point(p) && Math.Abs(Dot(p,p)-1) < .001; }
        private static float Dot(float[] a, float[] b) { return a[0]*b[0]+a[1]*b[1]+a[2]*b[2]; }
        public static bool ClipNearPlane(ref float[] a, ref float[] b, float[] origin, float[] forward)
        {
            if (!Point(a) || !Point(b) || !Point(origin) || !Unit(forward)) return false;
            const float near = .06f;
            float da = (a[0]-origin[0])*forward[0]+(a[1]-origin[1])*forward[1]+(a[2]-origin[2])*forward[2];
            float db = (b[0]-origin[0])*forward[0]+(b[1]-origin[1])*forward[1]+(b[2]-origin[2])*forward[2];
            if (da < near && db < near) return false;
            if (da < near || db < near)
            {
                float t = (near-da)/(db-da);
                var cut = new[] { a[0]+(b[0]-a[0])*t, a[1]+(b[1]-a[1])*t, a[2]+(b[2]-a[2])*t };
                if (da < near) a = cut; else b = cut;
            }
            return true;
        }
    }
}
