using System;

namespace BannerlordAnimationRender
{
    // Engine-free values: a missing/not-yet-loaded MCM instance uses these defaults.
    public sealed class GameDirectorDefaultValues
    {
        public bool EnableMissionEntry { get; set; }
        public bool DiagnosticLogging { get; set; }
        public float FreeCameraSpeed { get; set; }
        public float FastCameraMultiplier { get; set; }
        public int DefaultFieldOfView { get; set; }
        public float DefaultRouteStepSeconds { get; set; }
        public float DefaultWalkSpeed { get; set; }
        public float FollowDistance { get; set; }

        public GameDirectorDefaultValues()
        {
            EnableMissionEntry = true;
            DiagnosticLogging = true;
            FreeCameraSpeed = 4f;
            FastCameraMultiplier = 3f;
            DefaultFieldOfView = 60;
            DefaultRouteStepSeconds = 3f;
            DefaultWalkSpeed = 1.5f;
            FollowDistance = 2.5f;
        }
    }

    public static class GameDirectorSettingsPolicy
    {
        public static GameDirectorDefaultValues Normalize(GameDirectorDefaultValues values)
        {
            var source = values ?? new GameDirectorDefaultValues();
            return new GameDirectorDefaultValues
            {
                EnableMissionEntry = source.EnableMissionEntry,
                DiagnosticLogging = source.DiagnosticLogging,
                FreeCameraSpeed = FiniteClamp(source.FreeCameraSpeed, 0.25f, 30f, 4f),
                FastCameraMultiplier = FiniteClamp(source.FastCameraMultiplier, 1f, 8f, 3f),
                DefaultFieldOfView = Math.Max(25, Math.Min(100, source.DefaultFieldOfView)),
                DefaultRouteStepSeconds = FiniteClamp(source.DefaultRouteStepSeconds, 0.1f, 120f, 3f),
                DefaultWalkSpeed = FiniteClamp(source.DefaultWalkSpeed, 0.25f, 8f, 1.5f),
                FollowDistance = FiniteClamp(source.FollowDistance, 0.5f, 12f, 2.5f)
            };
        }

        private static float FiniteClamp(float value, float minimum, float maximum, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Math.Max(minimum, Math.Min(maximum, value));
        }
    }
}
