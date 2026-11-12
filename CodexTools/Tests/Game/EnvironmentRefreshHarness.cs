using System;
using System.Collections.Generic;
using BannerlordAnimationRender;

internal static class EnvironmentRefreshHarness
{
    private static int _checks;
    private sealed class FakeScene : IGameDirectorEnvironmentScene
    {
        internal readonly List<string> Writes = new List<string>();
        internal bool Indoor, ForcedSnow, FailAtmosphere;
        internal float Hour = 12, Winter, Dryness;
        internal string Atmosphere;
        public bool IsIndoor { get { return Indoor; } }
        public float TimeOfDay { get { return Hour; } set { Writes.Add("hour"); Hour = value; } }
        public void SetAtmosphere(string name)
        {
            if (FailAtmosphere) throw new InvalidOperationException("fake native failure");
            Writes.Add("atmosphere"); Atmosphere = name;
            // The authored preset carries its own defaults, as the native files do.
            Hour = 1; Winter = 0; Dryness = 0; ForcedSnow = false;
        }
        public void SetWinter(float factor) { Writes.Add("winter"); Winter = factor; }
        public void SetDryness(float factor) { Writes.Add("dryness"); Dryness = factor; }
        public void SetForcedSnow(bool enabled) { Writes.Add("snow"); ForcedSnow = enabled; }
    }
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        _checks++; Console.WriteLine("PASS: " + name);
    }
    private static void Reject(Action action, string name)
    {
        try { action(); } catch (ArgumentException) { Check(true, name); return; }
        catch (InvalidOperationException) { Check(true, name); return; }
        throw new Exception("Expected rejection: " + name);
    }
    public static int Main()
    {
        try
        {
            var outdoor = new FakeScene();
            string message = GameDirectorEnvironmentPolicy.Apply(outdoor, 22, 1, true, "TOD_01_00_SemiCloudy");
            Check(outdoor.Atmosphere == "TOD_01_00_SemiCloudy", "22-hour request loads a night atmosphere, not only a time number");
            Check(outdoor.Hour == 22, "requested hour survives atmosphere's authored default");
            Check(string.Join(",", outdoor.Writes) == "atmosphere,hour,winter,dryness,snow", "atmosphere is loaded before user time and seasonal values");
            Check(!outdoor.ForcedSnow && outdoor.Winter == 0 && outdoor.Dryness == .2f, "summer updates seasonal material inputs");
            Check(message.Contains("天空") && message.Contains("不会重新生成"), "outdoor feedback distinguishes applied sky from unchanged baked geometry");
            GameDirectorEnvironmentPolicy.Apply(outdoor, .5f, 3, true, "TOD_01_00_SemiCloudy");
            Check(outdoor.Hour == .5f && outdoor.Winter == 1 && outdoor.Dryness == 0 && outdoor.ForcedSnow, "winter turns snow on after atmosphere reset");
            GameDirectorEnvironmentPolicy.Apply(outdoor, 12, 2, true, "TOD_12_00_SemiCloudy");
            Check(!outdoor.ForcedSnow && outdoor.Winter == 0 && outdoor.Dryness == .65f, "autumn clears previously forced winter snow");
            GameDirectorEnvironmentPolicy.Apply(outdoor, 6, 0, true, "TOD_06_00_SemiCloudy");
            Check(outdoor.Winter == 0 && outdoor.Dryness == 0, "spring clears autumn dryness");

            var indoor = new FakeScene { Indoor = true, Atmosphere = "authored_interior" };
            message = GameDirectorEnvironmentPolicy.Apply(indoor, 23.99f, 0, true, "TOD_01_00_SemiCloudy");
            Check(indoor.Atmosphere == "authored_interior" && !indoor.Writes.Contains("atmosphere"), "actual indoor atmosphere is preserved");
            Check(indoor.Hour == 23.99f && message.Contains("室内") && message.Contains("不会随日夜变化"), "indoor feedback does not promise day-night lighting changes");

            var campaign = new FakeScene { Hour = 13, Atmosphere = "mission_custom_light", ForcedSnow = true, Winter = .7f, Dryness = .4f };
            Reject(() => GameDirectorEnvironmentPolicy.Apply(campaign, 22, 1, false, "TOD_01_00_SemiCloudy"), "unrestorable campaign sky change is rejected clearly");
            Check(campaign.Writes.Count == 0 && campaign.Hour == 13 && campaign.Atmosphere == "mission_custom_light" && campaign.ForcedSnow && campaign.Winter == .7f && campaign.Dryness == .4f, "rejection preserves every original mission environment value");
            message = GameDirectorEnvironmentPolicy.Apply(campaign, 13, 1, false, "TOD_12_00_SemiCloudy");
            Check(campaign.Writes.Count == 0 && message.Contains("保持不变"), "unchanged existing mission apply is a true no-op");

            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, 24f, 100f })
            {
                var scene = new FakeScene(); Reject(() => GameDirectorEnvironmentPolicy.Apply(scene, invalid, 1, true, "valid"), "invalid hour rejected: " + invalid);
                Check(scene.Writes.Count == 0, "invalid hour causes no scene writes: " + invalid);
            }
            foreach (int invalid in new[] { -1, 4, int.MaxValue })
            {
                var scene = new FakeScene(); Reject(() => GameDirectorEnvironmentPolicy.Apply(scene, 12, invalid, true, "valid"), "invalid season rejected: " + invalid);
                Check(scene.Writes.Count == 0, "invalid season causes no scene writes: " + invalid);
            }
            var missing = new FakeScene();
            Reject(() => GameDirectorEnvironmentPolicy.Apply(missing, 22, 1, true, ""), "missing outdoor preset cannot report success");
            Check(missing.Writes.Count == 0, "missing preset fails before changing scene time");
            var failure = new FakeScene { FailAtmosphere = true };
            Reject(() => GameDirectorEnvironmentPolicy.Apply(failure, 22, 3, true, "night"), "native atmosphere failure is propagated");
            Check(failure.Writes.Count == 0 && failure.Hour == 12, "failed atmosphere does not continue changing time or materials");
            Reject(() => GameDirectorEnvironmentPolicy.Apply(null, 12, 1, true, "day"), "missing scene rejected");
            Console.WriteLine("Environment policy: " + _checks + " checks passed; no native game execution.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }
}
