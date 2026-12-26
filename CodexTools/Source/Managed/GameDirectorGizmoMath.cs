using System;

namespace BannerlordAnimationRender
{
    // Pure geometry only. All coordinates are world units except the segment
    // helper, whose points must all use the same screen/UI coordinate space.
    public static class GameDirectorGizmoMath
    {
        // Squared sine of the angle between the mouse ray and a translation
        // axis. Avoid huge jumps when an axis points almost into the camera.
        private const double AxisParallelSinSquared = 1e-6;
        private const double RingParallelCosine = 1e-4;
        private const double RingCenterRadiusSquared = 1e-12;

        public static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        public static bool IsFinitePoint(float[] point)
        { return point != null && point.Length == 3 && IsFinite(point[0]) && IsFinite(point[1]) && IsFinite(point[2]); }

        // Actor heading is atan2(y, x). Local Y points forward, X to the
        // actor's right. The drawing and drag math share this same basis.
        public static float[] TranslationAxis(int axis, bool local, float yaw)
        {
            if (axis < 0 || axis > 2 || !IsFinite(yaw)) return null;
            if (!local || axis == 2) { var basis = new float[3]; basis[axis] = 1; return basis; }
            double angle = yaw * Math.PI / 180;
            float x = (float)Math.Cos(angle), y = (float)Math.Sin(angle);
            return axis == 0 ? new[] { y, -x, 0f } : new[] { x, y, 0f };
        }

        public static bool TryAxisParameter(float[] rayOrigin, float[] rayDirection, float[] pivot, int axis, out float scalar)
        {
            return TryAxisParameter(rayOrigin, rayDirection, pivot, TranslationAxis(axis, false, 0), out scalar);
        }

        public static bool TryAxisParameter(float[] rayOrigin, float[] rayDirection, float[] pivot, float[] axis, out float scalar)
        {
            scalar = 0;
            if (!IsFinitePoint(rayOrigin) || !IsFinitePoint(pivot)) return false;
            double x, y, z, ax, ay, az;
            if (!TryDirection(rayDirection, out x, out y, out z) || !TryDirection(axis, out ax, out ay, out az)) return false;
            double wx = (double)rayOrigin[0] - pivot[0], wy = (double)rayOrigin[1] - pivot[1], wz = (double)rayOrigin[2] - pivot[2];
            double axialDirection = ax * x + ay * y + az * z;
            double axialOrigin = ax * wx + ay * wy + az * wz;
            // Nearest point on the ray to the chosen line. Subtract the
            // projection before squaring to keep near-parallel drags stable.
            x -= ax * axialDirection; y -= ay * axialDirection; z -= az * axialDirection;
            double perpendicularSquared = x * x + y * y + z * z;
            if (perpendicularSquared <= AxisParallelSinSquared) return false;
            double rayDistance = -(x * wx + y * wy + z * wz) / perpendicularSquared;
            if (rayDistance < 0 || double.IsNaN(rayDistance) || double.IsInfinity(rayDistance)) return false;
            double parameter = axialOrigin + axialDirection * rayDistance;
            if (double.IsNaN(parameter) || double.IsInfinity(parameter) || Math.Abs(parameter) > float.MaxValue) return false;
            scalar = (float)parameter; return true;
        }

        public static bool TryHorizontalPoint(float[] origin, float[] direction, float height, out float[] point)
        {
            point = null;
            double x, y, z;
            if (!IsFinitePoint(origin) || !IsFinite(height) || !TryDirection(direction, out x, out y, out z) ||
                Math.Abs(z) <= RingParallelCosine) return false;
            double distance = ((double)height - origin[2]) / z;
            if (distance < 0) return false;
            var result = new[] { (float)(origin[0] + x * distance), (float)(origin[1] + y * distance), height };
            if (!IsFinitePoint(result)) return false;
            point = result; return true;
        }

        // Intersect the forward mouse ray with the horizontal yaw-ring plane
        // through pivot. The angle is atan2(Y, X), in radians around +Z.
        public static bool TryRingAngle(float[] rayOrigin, float[] rayDirection, float[] pivot, out float angleRadians)
        {
            angleRadians = 0;
            if (!IsFinitePoint(rayOrigin) || !IsFinitePoint(pivot)) return false;
            double x, y, z;
            if (!TryDirection(rayDirection, out x, out y, out z) || Math.Abs(z) <= RingParallelCosine) return false;
            double distance = ((double)pivot[2] - rayOrigin[2]) / z;
            if (distance < 0 || double.IsNaN(distance) || double.IsInfinity(distance)) return false;
            double dx = (double)rayOrigin[0] - pivot[0] + distance * x;
            double dy = (double)rayOrigin[1] - pivot[1] + distance * y;
            if (dx * dx + dy * dy <= RingCenterRadiusSquared) return false;
            angleRadians = (float)Math.Atan2(dy, dx); return IsFinite(angleRadians);
        }

        // Add each incremental signed delta to a drag accumulator. Comparing
        // every sample to mouse-down alone would wrap rotations beyond 180 deg.
        public static float SignedAngleDelta(float current, float previous)
        {
            if (!IsFinite(current) || !IsFinite(previous)) throw new ArgumentOutOfRangeException("current", "Angles must be finite.");
            double delta = ((double)current - previous) % (2 * Math.PI);
            if (delta > Math.PI) delta -= 2 * Math.PI;
            else if (delta < -Math.PI) delta += 2 * Math.PI;
            return (float)delta;
        }

        // step=0 disables snapping. Midpoints snap symmetrically away from zero.
        // Snap the accumulated drag delta, then add the original actor pose.
        public static float Snap(float value, float step)
        {
            if (!IsFinite(value)) throw new ArgumentOutOfRangeException("value");
            if (!IsFinite(step) || step < 0) throw new ArgumentOutOfRangeException("step");
            if (step == 0) return value;
            double snapped = Math.Round((double)value / step, MidpointRounding.AwayFromZero) * step;
            if (snapped > float.MaxValue || snapped < -float.MaxValue) throw new ArgumentOutOfRangeException("value", "Snapped value exceeds finite float range.");
            return (float)snapped;
        }

        // Invalid geometry cannot become a mouse hit: return +Infinity and t=0.
        // A zero-length segment is a point, not an invalid direction vector.
        public static float DistanceToSegment(float px, float py, float ax, float ay, float bx, float by, out float t)
        {
            t = 0;
            if (!IsFinite(px) || !IsFinite(py) || !IsFinite(ax) || !IsFinite(ay) || !IsFinite(bx) || !IsFinite(by)) return float.PositiveInfinity;
            double dx = (double)bx - ax, dy = (double)by - ay;
            double lengthSquared = dx * dx + dy * dy;
            double fraction = lengthSquared == 0 ? 0 : Math.Max(0, Math.Min(1, (((double)px - ax) * dx + ((double)py - ay) * dy) / lengthSquared));
            double ex = (double)px - ax - fraction * dx, ey = (double)py - ay - fraction * dy;
            double distance = Math.Sqrt(ex * ex + ey * ey);
            t = (float)fraction; return distance > float.MaxValue ? float.PositiveInfinity : (float)distance;
        }

        // Liang-Barsky clipping. Fractions remain relative to the ORIGINAL
        // screen segment so callers can recover the matching world endpoints.
        public static bool TryClipSegmentToRect(float ax, float ay, float bx, float by, float left, float top, float right, float bottom, out float first, out float last)
        {
            first = 0; last = 1;
            if (!IsFinite(ax) || !IsFinite(ay) || !IsFinite(bx) || !IsFinite(by) || !IsFinite(left) || !IsFinite(top) || !IsFinite(right) || !IsFinite(bottom)
                || right <= left || bottom <= top) return false;
            double begin = 0, end = 1, dx = (double)bx - ax, dy = (double)by - ay;
            if (!ClipEdge(-dx, (double)ax - left, ref begin, ref end) || !ClipEdge(dx, (double)right - ax, ref begin, ref end)
                || !ClipEdge(-dy, (double)ay - top, ref begin, ref end) || !ClipEdge(dy, (double)bottom - ay, ref begin, ref end)) return false;
            first = (float)begin; last = (float)end; return true;
        }
        private static bool ClipEdge(double p, double q, ref double first, ref double last)
        {
            if (p == 0) return q >= 0;
            double ratio = q / p;
            if (p < 0) { if (ratio > last) return false; if (ratio > first) first = ratio; }
            else { if (ratio < first) return false; if (ratio < last) last = ratio; }
            return true;
        }

        // Screen-space interpolation is NOT world-space interpolation under
        // perspective projection. Use this correction before world occlusion.
        public static bool TryPerspectiveFraction(float screenFraction, float depthA, float depthB, out float worldFraction)
        {
            worldFraction = 0;
            if (!IsFinite(screenFraction) || screenFraction < 0 || screenFraction > 1 || !IsFinite(depthA) || !IsFinite(depthB) || depthA <= 0 || depthB <= 0) return false;
            double weightedA = (double)screenFraction * depthA;
            double denominator = (1 - (double)screenFraction) * depthB + weightedA;
            worldFraction = (float)(weightedA / denominator); return IsFinite(worldFraction);
        }

        private static bool TryDirection(float[] direction, out double x, out double y, out double z)
        {
            x = y = z = 0;
            if (!IsFinitePoint(direction)) return false;
            double length = Math.Sqrt((double)direction[0] * direction[0] + (double)direction[1] * direction[1] + (double)direction[2] * direction[2]);
            if (length == 0) return false;
            x = direction[0] / length; y = direction[1] / length; z = direction[2] / length; return true;
        }
    }
}
