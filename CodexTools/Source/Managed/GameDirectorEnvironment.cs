using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    internal static class GameDirectorEnvironment
    {
        internal static AtmosphereInfo CreateAtmosphere(GameDirectorScenarioOptions options)
        {
            if (options == null) throw new ArgumentNullException("options");
            var copy = options.Copy();
            var atmosphere = BannerlordMissions.CreateAtmosphereInfoForMission(
                GameDirectorScenarioPolicy.GetSeasonName(copy.Season),
                GameDirectorScenarioPolicy.ClosestAtmosphereHour(copy.TimeOfDay));
            if (!atmosphere.IsValid) throw new InvalidOperationException("当前时段没有可用的原版天空与光照预设。");
            atmosphere.TimeInfo.TimeOfDay = copy.TimeOfDay;
            atmosphere.TimeInfo.Season = copy.Season;
            atmosphere.TimeInfo.WinterTimeFactor = GameDirectorEnvironmentPolicy.Winter(copy.Season);
            atmosphere.TimeInfo.DrynessFactor = GameDirectorEnvironmentPolicy.Dryness(copy.Season);
            return atmosphere;
        }

        internal static string Apply(Scene scene, GameDirectorScenarioOptions options, bool standalone)
        {
            if (scene == null) throw new ArgumentNullException("scene");
            if (options == null) throw new ArgumentNullException("options");
            var copy = options.Copy();
            var atmosphere = CreateAtmosphere(copy);
            string result = GameDirectorEnvironmentPolicy.Apply(new NativeScene(scene), copy.TimeOfDay,
                copy.Season, standalone, atmosphere.AtmosphereName);
            SubModule.Log("Director environment apply: standalone=" + standalone + "; indoor=" + scene.IsAtmosphereIndoor +
                "; hour=" + copy.TimeOfDay + "; season=" + copy.Season + "; atmosphere=" + atmosphere.AtmosphereName);
            return result;
        }

        private sealed class NativeScene : IGameDirectorEnvironmentScene
        {
            private readonly Scene _scene;
            internal NativeScene(Scene scene) { _scene = scene; }
            public bool IsIndoor { get { return _scene.IsAtmosphereIndoor; } }
            public float TimeOfDay { get { return _scene.TimeOfDay; } set { _scene.TimeOfDay = value; } }
            public void SetAtmosphere(string name) { _scene.SetAtmosphereWithName(name); }
            public void SetWinter(float factor) { _scene.SetWinterTimeFactor(factor); }
            public void SetDryness(float factor) { _scene.SetDrynessFactor(factor); }
            public void SetForcedSnow(bool enabled) { _scene.SetForcedSnow(enabled); }
        }
    }
}
