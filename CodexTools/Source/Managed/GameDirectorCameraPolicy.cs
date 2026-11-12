using System;

namespace BannerlordAnimationRender
{
    // Pure policy shared by the input adapter and offline regression tests.
    public static class GameDirectorCameraPolicy
    {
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
