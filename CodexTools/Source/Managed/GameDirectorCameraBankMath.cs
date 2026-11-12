using System;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public static class GameDirectorCameraMath
    {
        // Arc-length sampling avoids speed jumps when manually placed waypoints
        // have very different spacing. The final camera retains its last heading.
        public static float[] SamplePath(float[][] points, double progress)
        {
            if (points == null || points.Length < 2 || !GameDirectorCameraDefinition.Range(progress, -1e9, 1e9)) throw new ArgumentException("镜头路线无效。");
            double total = 0; var lengths = new double[points.Length - 1];
            for (int i = 0; i < points.Length; i++) if (!GameDirectorCameraDefinition.Point(points[i])) throw new ArgumentException("路线坐标无效。");
            for (int i = 0; i < lengths.Length; i++) total += lengths[i] = Math.Sqrt(GameDirectorCameraDefinition.DistanceSquared(points[i], points[i + 1]));
            if (total < .000001) return (float[])points[0].Clone();
            double remaining = Math.Max(0, Math.Min(1, progress)) * total;
            for (int i = 0; i < lengths.Length; i++)
            {
                if (remaining <= lengths[i] || i == lengths.Length - 1)
                {
                    double t = lengths[i] <= .000001 ? 0 : remaining / lengths[i];
                    return new float[] { (float)(points[i][0] + (points[i+1][0] - points[i][0])*t), (float)(points[i][1] + (points[i+1][1] - points[i][1])*t), (float)(points[i][2] + (points[i+1][2] - points[i][2])*t) };
                }
                remaining -= lengths[i];
            }
            return (float[])points[points.Length - 1].Clone();
        }
        public static MatrixFrame LookAt(Vec3 position, Vec3 target)
        {
            Vec3 forward = target - position;
            if (forward.LengthSquared < .000001f) throw new ArgumentException("镜头位置与目标重合。");
            forward.Normalize(); Vec3 up = Math.Abs(forward.z) > .999f ? new Vec3(0, 1, 0) : Vec3.Up;
            Vec3 right = Vec3.CrossProduct(forward, up); right.Normalize(); Vec3 trueUp = Vec3.CrossProduct(right, forward); trueUp.Normalize();
            // Bannerlord Camera.Direction = -Frame.rotation.u; rotation.f is up.
            return new MatrixFrame(new Mat3(right, trueUp, -forward), position);
        }
    }
}
