using System;
using BannerlordAnimationRender;

internal static class GizmoMathHarness
{
    private static int _checks;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); _checks++; Console.WriteLine("PASS: " + name); }
    private static bool Near(float actual, double expected, double epsilon = 1e-4) { return Math.Abs(actual - expected) < epsilon; }
    private static float[] V(float x, float y, float z) { return new[] { x, y, z }; }
    private static void Throws(Action action, string name) { bool thrown = false; try { action(); } catch (ArgumentOutOfRangeException) { thrown = true; } Check(thrown, name); }
    public static int Main()
    {
        try
        {
            float scalar, angle, t;
            var pivot = V(10, 20, 30);
            for (int axis = 0; axis < 3; axis++)
            foreach (float sign in new[] { -1f, 1f })
            {
                var origin = (float[])pivot.Clone(); var direction = V(0, 0, 0);
                origin[axis] += sign * 4; origin[(axis + 1) % 3] += sign * 10; direction[(axis + 1) % 3] = -sign * 7;
                Check(GameDirectorGizmoMath.TryAxisParameter(origin, direction, pivot, axis, out scalar) && Near(scalar, sign * 4), "Axis " + axis + " signed view " + sign + " returns signed parameter with unnormalized ray");
                direction[(axis + 1) % 3] *= -1;
                Check(!GameDirectorGizmoMath.TryAxisParameter(origin, direction, pivot, axis, out scalar), "Axis " + axis + " rejects closest point behind ray for view " + sign);
            }
            for (int axis = 0; axis < 3; axis++)
            {
                var target = (float[])pivot.Clone(); target[axis] -= 6;
                var origin = V(target[0] + 7, target[1] - 11, target[2] + 13);
                Check(GameDirectorGizmoMath.TryAxisParameter(origin, V(-14, 22, -26), pivot, axis, out scalar) && Near(scalar, -6), "Oblique perspective ray recovers axis " + axis + " coordinate");
            }
            Check(GameDirectorGizmoMath.TryAxisParameter(V(3, -10, 2), V(0, 100, 0), V(0, 0, 0), 0, out scalar) && Near(scalar, 3), "Skew ray returns nearest axis coordinate without requiring intersection");
            Check(GameDirectorGizmoMath.TryAxisParameter(V(3, -10, 0), V(0, 1e-30f, 0), V(0, 0, 0), 0, out scalar) && Near(scalar, 3), "Tiny nonzero unnormalized ray remains usable");
            Check(GameDirectorGizmoMath.TryAxisParameter(V(3, -10, 0), V(0, float.MaxValue, 0), V(0, 0, 0), 0, out scalar) && Near(scalar, 3), "Large finite unnormalized ray does not overflow");
            Check(!GameDirectorGizmoMath.TryAxisParameter(V(0, -1, 0), V(1, 0, 0), V(0, 0, 0), 0, out scalar), "Exactly parallel axis ray rejected");
            Check(!GameDirectorGizmoMath.TryAxisParameter(V(0, -1, 0), V(1, .00001f, 0), V(0, 0, 0), 0, out scalar), "Near-parallel axis ray rejected before unstable motion");
            Check(!GameDirectorGizmoMath.TryAxisParameter(V(0, 0, 0), V(0, 0, 0), pivot, 0, out scalar), "Zero ray direction rejected");
            Check(!GameDirectorGizmoMath.TryAxisParameter(null, V(1, 2, 3), pivot, 0, out scalar), "Null axis origin rejected");
            Check(!GameDirectorGizmoMath.TryAxisParameter(V(0, 0, 0), V(float.NaN, 0, 1), pivot, 0, out scalar), "Nonfinite axis ray rejected");
            Check(!GameDirectorGizmoMath.TryAxisParameter(V(0, 0, 0), V(1, 2, 3), pivot, 3, out scalar), "Out-of-range axis rejected");
            foreach (int heading in new[] { -180, -90, -45, 0, 37, 90, 180, 270, 450 })
            {
                var x = GameDirectorGizmoMath.TranslationAxis(0, true, heading);
                var y = GameDirectorGizmoMath.TranslationAxis(1, true, heading);
                var z = GameDirectorGizmoMath.TranslationAxis(2, true, heading);
                Check(Near(x[0]*y[0]+x[1]*y[1],0) && Near(x[0]*y[1]-x[1]*y[0],1) && z[2] == 1,
                    "local axes keep an orthonormal upright basis at " + heading);
                Check(Near(y[0], Math.Cos(heading*Math.PI/180)) && Near(y[1], Math.Sin(heading*Math.PI/180)),
                    "local green axis follows the stored actor heading at " + heading);
                var ray = V(pivot[0] - 2*y[0], pivot[1] - 2*y[1], pivot[2]+10);
                Check(GameDirectorGizmoMath.TryAxisParameter(ray,V(0,0,-1),pivot,y,out scalar) && Near(scalar,-2),
                    "oriented handle hit and drag use the same basis at " + heading);
            }
            Check(GameDirectorGizmoMath.TranslationAxis(0,false,37)[0] == 1, "world X ignores actor heading");
            Check(!GameDirectorGizmoMath.TryAxisParameter(pivot,V(1,1,0),pivot,V(1,1,0),out scalar), "near-parallel local axis refused");
            float[] plane;
            Check(GameDirectorGizmoMath.TryHorizontalPoint(V(1,2,7),V(3,4,-5),2,out plane) && Near(plane[0],4) && Near(plane[1],6) && plane[2]==2,
                "G plane maintains the authored height");
            Check(!GameDirectorGizmoMath.TryHorizontalPoint(V(1,2,7),V(3,4,0),2,out plane) &&
                !GameDirectorGizmoMath.TryHorizontalPoint(V(1,2,7),V(3,4,1),2,out plane), "unstable or behind-camera planes rejected");
            float anchor, current;
            GameDirectorGizmoMath.TryAxisParameter(V(13, 10, 30), V(0, 1, 0), pivot, 0, out anchor);
            GameDirectorGizmoMath.TryAxisParameter(V(13, 10, 30), V(0, 1, 0), pivot, 0, out current);
            Check(Near(pivot[0] + current - anchor, 10), "Mouse-down on offset axis handle leaves original actor position unchanged");
            GameDirectorGizmoMath.TryAxisParameter(V(15, 10, 30), V(0, 1, 0), pivot, 0, out current);
            Check(Near(pivot[0] + current - anchor, 12), "Axis drag applies delta from pressed handle instead of teleporting to it");
            Check(GameDirectorGizmoMath.TryRingAngle(V(11, 20, 40), V(0, 0, -8), pivot, out angle) && Near(angle, 0), "Yaw ring intersects from above using unnormalized ray");
            Check(GameDirectorGizmoMath.TryRingAngle(V(10, 21, 20), V(0, 0, 1000), pivot, out angle) && Near(angle, Math.PI / 2), "Yaw ring intersects from below with positive rotation direction");
            Check(GameDirectorGizmoMath.TryRingAngle(V(9, 20, 40), V(0, 0, -1), pivot, out angle) && Near(Math.Abs(angle), Math.PI), "Yaw ring negative X maps to pi");
            Check(GameDirectorGizmoMath.TryRingAngle(V(10, 19, 40), V(0, 0, -1), pivot, out angle) && Near(angle, -Math.PI / 2), "Yaw ring negative Y maps to negative half pi");
            Check(GameDirectorGizmoMath.TryRingAngle(V(17, 13, 40), V(-10, 20, -20), pivot, out angle) && Near(angle, Math.Atan2(3, 2)), "Oblique perspective ray resolves the ring-plane intersection angle");
            Check(!GameDirectorGizmoMath.TryRingAngle(V(11, 20, 40), V(0, 0, 1), pivot, out angle), "Yaw ring intersection behind ray rejected");
            Check(!GameDirectorGizmoMath.TryRingAngle(V(11, 20, 40), V(1, 0, 0), pivot, out angle), "Ray parallel to yaw plane rejected");
            Check(!GameDirectorGizmoMath.TryRingAngle(V(11, 20, 40), V(1, 0, -.00001f), pivot, out angle), "Near-parallel yaw-plane ray rejected");
            Check(!GameDirectorGizmoMath.TryRingAngle(V(10, 20, 40), V(0, 0, -1), pivot, out angle), "Yaw ring center rejected because it has no unique angle");
            Check(!GameDirectorGizmoMath.TryRingAngle(V(10, 20, 40), V(0, 0, 0), pivot, out angle), "Yaw ring zero direction rejected");
            Check(!GameDirectorGizmoMath.TryRingAngle(V(10, 20, 40), V(0, 0, -1), V(float.PositiveInfinity, 0, 0), out angle), "Yaw ring nonfinite pivot rejected");
            float degrees = (float)(Math.PI / 180);
            Check(Near(GameDirectorGizmoMath.SignedAngleDelta(-179 * degrees, 179 * degrees), 2 * degrees), "Positive rotation unwraps plus pi crossing");
            Check(Near(GameDirectorGizmoMath.SignedAngleDelta(179 * degrees, -179 * degrees), -2 * degrees), "Negative rotation unwraps minus pi crossing");
            float total = 0, previous = 170 * degrees;
            foreach (float nextDegrees in new[] { -170f, -90f, 0f, 90f, 170f, -170f }) { float next = nextDegrees * degrees; total += GameDirectorGizmoMath.SignedAngleDelta(next, previous); previous = next; }
            Check(Near(total, 380 * degrees, .00001), "Incremental yaw accumulator supports more than one full rotation");
            Check(Near(GameDirectorGizmoMath.SignedAngleDelta(1.25f, 1.25f), 0), "Initial yaw angle delta is zero without snapping the actor to ring angle");
            Throws(() => GameDirectorGizmoMath.SignedAngleDelta(float.NaN, 0), "Invalid yaw delta rejected");
            Check(Near(GameDirectorGizmoMath.Snap(1.24f, .5f), 1) && Near(GameDirectorGizmoMath.Snap(1.25f, .5f), 1.5), "Positive position snap uses expected midpoint");
            Check(Near(GameDirectorGizmoMath.Snap(-1.24f, .5f), -1) && Near(GameDirectorGizmoMath.Snap(-1.25f, .5f), -1.5), "Negative snap is symmetric around zero");
            Check(GameDirectorGizmoMath.Snap(1.2345f, 0) == 1.2345f, "Zero snap step disables snapping");
            Check(Near(GameDirectorGizmoMath.Snap(16 * degrees, 15 * degrees), 15 * degrees), "Yaw snapping accepts radians");
            Throws(() => GameDirectorGizmoMath.Snap(1, -1), "Negative snap step rejected");
            Throws(() => GameDirectorGizmoMath.Snap(float.PositiveInfinity, 1), "Nonfinite snap value rejected");
            Check(Near(GameDirectorGizmoMath.DistanceToSegment(5, 3, 0, 0, 10, 0, out t), 3) && Near(t, .5), "Projected line hit returns perpendicular distance and interior fraction");
            Check(Near(GameDirectorGizmoMath.DistanceToSegment(-3, 4, 0, 0, 10, 0, out t), 5) && Near(t, 0), "Segment hit clamps to first endpoint");
            Check(Near(GameDirectorGizmoMath.DistanceToSegment(13, 4, 0, 0, 10, 0, out t), 5) && Near(t, 1), "Segment hit clamps to final endpoint");
            Check(Near(GameDirectorGizmoMath.DistanceToSegment(3, 4, 0, 0, 0, 0, out t), 5) && Near(t, 0), "Zero-length screen handle uses point hit distance");
            foreach (float inverseScale in new[] { .5f, .75f, 1f, 1.25f, 2f })
            {
                float distance = GameDirectorGizmoMath.DistanceToSegment(50 * inverseScale, 6 * inverseScale, 0, 0, 100 * inverseScale, 0, out t);
                Check(Near(distance / inverseScale, 6) && distance <= 8 * inverseScale && Near(t, .5), "Hit geometry and tolerance agree at UI inverse scale " + inverseScale);
            }
            Check(float.IsPositiveInfinity(GameDirectorGizmoMath.DistanceToSegment(float.NaN, 0, 0, 0, 1, 1, out t)) && t == 0, "Invalid projected geometry cannot register a hit");
            Check(!GameDirectorGizmoMath.IsFinitePoint(new[] { 0f, 1f }) && !GameDirectorGizmoMath.IsFinitePoint(null) && GameDirectorGizmoMath.IsFinitePoint(pivot), "3D point validation requires exactly three finite coordinates");
            float first, last;
            Check(GameDirectorGizmoMath.TryClipSegmentToRect(-50, 100, 350, 100, 50, 50, 250, 150, out first, out last) && Near(first, .25) && Near(last, .75), "Viewport clips both horizontal boundaries and keeps original segment fractions");
            Check(GameDirectorGizmoMath.TryClipSegmentToRect(100, -50, 100, 250, 50, 50, 250, 150, out first, out last) && Near(first, 1.0 / 3) && Near(last, 2.0 / 3), "Viewport clips top and bottom boundaries");
            Check(GameDirectorGizmoMath.TryClipSegmentToRect(100, 100, 200, 100, 50, 50, 250, 150, out first, out last) && first == 0 && last == 1, "Inside viewport segment remains unchanged");
            Check(!GameDirectorGizmoMath.TryClipSegmentToRect(0, 0, 25, 25, 50, 50, 250, 150, out first, out last), "Outside viewport segment is rejected");
            Check(!GameDirectorGizmoMath.TryClipSegmentToRect(0, 0, 100, 100, 50, 50, 40, 150, out first, out last), "Collapsed viewport after line-width inset rejects geometry");
            Check(!GameDirectorGizmoMath.TryClipSegmentToRect(float.NaN, 0, 100, 100, 0, 0, 100, 100, out first, out last), "Nonfinite viewport segment is rejected");
            foreach (float inverseScale in new[] { .5f, .667f, 1f, 2f })
            {
                float padding = 3 / inverseScale + 1;
                Check(GameDirectorGizmoMath.TryClipSegmentToRect(0, 100, 300, 100, 50 + padding, 50 + padding, 250 - padding, 150 - padding, out first, out last)
                    && 300 * first - 3 / inverseScale >= 50 && 300 * last + 3 / inverseScale <= 250,
                    "Viewport inset contains full logical stroke width at scale " + inverseScale);
            }
            float fraction;
            Check(GameDirectorGizmoMath.TryPerspectiveFraction(.5f, 1, 10, out fraction) && Near(fraction, 1.0 / 11), "Perspective midpoint uses inverse-depth correction for occlusion sample");
            double worldX = 10 * fraction, worldDepth = 1 + 9 * fraction;
            Check(Math.Abs(worldX / worldDepth - .5) < .000001, "Corrected world hit reprojects to the intended screen midpoint");
            Check(GameDirectorGizmoMath.TryPerspectiveFraction(.5f, 10, 1, out fraction) && Near(fraction, 10.0 / 11), "Perspective interpolation handles reversed endpoint depth");
            Check(GameDirectorGizmoMath.TryPerspectiveFraction(.3f, 5, 5, out fraction) && Near(fraction, .3), "Equal depths reduce to linear interpolation");
            Check(GameDirectorGizmoMath.TryPerspectiveFraction(0, 1, 10, out fraction) && fraction == 0 && GameDirectorGizmoMath.TryPerspectiveFraction(1, 1, 10, out fraction) && fraction == 1, "Perspective interpolation preserves exact endpoints");
            Check(!GameDirectorGizmoMath.TryPerspectiveFraction(.5f, -1, 10, out fraction) && !GameDirectorGizmoMath.TryPerspectiveFraction(1.01f, 1, 10, out fraction), "Perspective hit rejects behind-camera depth and out-of-segment fractions");
            Console.WriteLine("Gizmo pure geometry checks passed: " + _checks + ". No engine, game, GUI or native calls."); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
