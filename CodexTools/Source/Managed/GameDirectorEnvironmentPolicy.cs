using System;

namespace BannerlordAnimationRender
{
    // The adapter is deliberately small: tests exercise state transitions without
    // loading the engine, while production delegates every write to Scene.
    internal interface IGameDirectorEnvironmentScene
    {
        bool IsIndoor { get; }
        float TimeOfDay { get; set; }
        void SetAtmosphere(string name);
        void SetWinter(float factor);
        void SetDryness(float factor);
        void SetForcedSnow(bool enabled);
    }

    internal static class GameDirectorEnvironmentPolicy
    {
        internal static float Winter(int season) { ValidateSeason(season); return season == 3 ? 1f : 0f; }
        internal static float Dryness(int season) { ValidateSeason(season); return season == 2 ? .65f : season == 1 ? .2f : 0f; }

        internal static string Apply(IGameDirectorEnvironmentScene scene, float hour, int season, bool standalone, string atmosphereName)
        {
            if (scene == null) throw new ArgumentNullException("scene");
            if (float.IsNaN(hour) || float.IsInfinity(hour) || hour < 0 || hour >= 24) throw new ArgumentOutOfRangeException("hour");
            ValidateSeason(season);
            if (!standalone)
            {
                // Scene exposes neither a complete atmosphere getter nor a
                // snapshot/restore API. Replacing an existing mission's sky and
                // later guessing its old preset would damage its authored light.
                if (Math.Abs(hour - scene.TimeOfDay) > .001f)
                    throw new InvalidOperationException("当前为原版游戏任务，时间与季节保持原样。请从主菜单进入独立导演场景后调整环境。");
                return "当前原版任务的时间与季节保持不变。";
            }

            bool indoor = scene.IsIndoor;
            if (!indoor)
            {
                if (string.IsNullOrWhiteSpace(atmosphereName)) throw new ArgumentException("未找到当前时段的原版天空与光照预设。");
                // TimeOfDay alone changes a number, not the authored sky, sun,
                // fog and exposure. Loading the atmosphere applies those values.
                scene.SetAtmosphere(atmosphereName);
            }
            // Loading an atmosphere also loads its time/season defaults. Apply
            // the user's values AFTER that operation, not before it.
            scene.TimeOfDay = hour;
            scene.SetWinter(Winter(season));
            scene.SetDryness(Dryness(season));
            scene.SetForcedSnow(season == 3);
            return indoor
                ? "已更新场景时间与季节材质。这是室内光照场景，室内灯光及烘焙光照不会随日夜变化。"
                : "已切换原版时段的天空、光照与季节材质。积雪与干燥程度可变化；植被模型和烘焙阴影不会重新生成。";
        }

        private static void ValidateSeason(int season)
        {
            if (season < 0 || season > 3) throw new ArgumentOutOfRangeException("season");
        }
    }
}
