using System;

namespace BannerlordAnimationRender
{
    public struct GameDirectorCameraGesture
    {
        public bool Orbit;
        public float PanX, PanY, Zoom;
    }

    // Pure policy shared by the input adapter and offline regression tests.
    public static class GameDirectorCameraPolicy
    {
        // MissionScreen's normal vertical field of view. A cinematic lens or a
        // borrowed zoomed combat view must never become the free editor lens.
        public const float EditorFovDegrees = 65f;
        public static float EditorFovRadians { get { return (float)(EditorFovDegrees * Math.PI / 180); } }

        // The native input backend uses 120 units per wheel notch. Fractional
        // steps also work with high resolution mice and precision trackpads.
        private static double WheelSteps(float delta)
        {
            if (float.IsNaN(delta) || float.IsInfinity(delta)) return 0;
            return Math.Max(-8, Math.Min(8, delta / 120.0));
        }

        public static float AdjustSpeed(float current, float wheelDelta, bool reset)
        {
            if (reset || float.IsNaN(current) || float.IsInfinity(current) || current <= 0) return 1;
            return (float)Math.Max(.0625, Math.Min(16, current * Math.Pow(1.25, WheelSteps(wheelDelta))));
        }

        public static float PanScale(float depth, float verticalFov, float pixelHeight)
        {
            if (!(depth > 0 && depth < float.PositiveInfinity && verticalFov > 0 && verticalFov < Math.PI &&
                pixelHeight > 0 && pixelHeight < float.PositiveInfinity)) return 0;
            return (float)(2 * Math.Min(depth, 200) * Math.Tan(verticalFov * .5) / pixelHeight);
        }

        public static float ZoomDistance(float depth, float wheelDelta)
        {
            if (!(depth > 0 && depth < float.PositiveInfinity)) return 0;
            double delta = Math.Min(depth, 200) * (1 - Math.Pow(.8, WheelSteps(wheelDelta)));
            // Stop short of the subject. Scrolling back must still work at the limit.
            return (float)Math.Max(-100, Math.Min(Math.Max(0, depth - .25), delta));
        }

        public static void Movement(bool forward, bool back, bool left, bool right, bool up, bool down,
            float speed, out float x, out float y, out float z)
        {
            x = (right ? 1 : 0) - (left ? 1 : 0);
            y = (forward ? 1 : 0) - (back ? 1 : 0);
            z = (up ? 1 : 0) - (down ? 1 : 0);
            float length = (float)Math.Sqrt(x * x + y * y + z * z);
            // Settings allow 30 m/s and an 8x boost. Normalize the direction,
            // not the final speed, so Shift still works above 12 m/s.
            float scale = float.IsNaN(speed) || float.IsInfinity(speed) ? 0 : Math.Max(0, Math.Min(240, speed));
            if (length > 1) scale /= length;
            x *= scale; y *= scale; z *= scale;
        }

        public static string[] PlayerSpawnTags(string kind, bool siege, bool daylight)
        {
            if (siege) return new[] { "attacker_infantry", "defender_infantry", "spawnpoint_player" };
            if (kind == "town" || kind == "castle")
                return daylight ? new[] { "spawnpoint_player_outside", "spawnpoint_player" }
                    : new[] { "spawnpoint_player", "spawnpoint_player_outside" };
            // Arena practice uses this explicit player entry; other interiors
            // simply do not contain it and fall through to the standard tag.
            return new[] { "sp_player_near_arena_master", "spawnpoint_player" };
        }
    }
}
