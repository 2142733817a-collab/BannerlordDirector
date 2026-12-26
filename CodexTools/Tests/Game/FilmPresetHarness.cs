using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using TaleWorlds.Library;
using BannerlordAnimationRender;

internal static class FilmPresetHarness
{
    private static int checks;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        ++checks;
    }
    private static void Reject(Action action, string label)
    {
        try { action(); }
        catch (ArgumentException) { checks++; return; }
        throw new InvalidOperationException("Accepted invalid preset: " + label);
    }
    private static GameDirectorFilmPreset Parse(string text)
    {
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(text)))
            return GameDirectorFilmPreset.Read(stream);
    }
    private static string Change(string json, string from, string to)
    {
        if (!json.Contains(from)) throw new Exception("Fixture changed: " + from);
        return json.Replace(from, to);
    }
    private static XmlDocument Load(string path)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            doc.Load(reader);
        return doc;
    }
    private static void CheckStockFiles(string root, GameDirectorFilmPreset film)
    {
        var modules = Path.Combine(root, "Modules");
        var settlements = Load(Path.Combine(modules, @"SandBox\ModuleData\settlements.xml"));
        var location = settlements.SelectSingleNode("//Settlement[@culture='Culture.sturgia']/Locations/Location[@id='center' and @scene_name_1='" + film.Scene + "']");
        Check(location != null && location.ParentNode.Attributes["complex_template"].Value.EndsWith("castle_complex"), "Sturgian center map and level 1");
        var descriptor = new GameDirectorScenarioDescriptor { Kind = "castle", SceneName = film.Scene, SupportsSiege = true, SupportsWallLevels = true,
            WallSceneNames = Enumerable.Range(1, 3).Select(i => location.Attributes["scene_name_" + i].Value).ToArray() };
        var options = film.ForScene(descriptor).Copy();
        Check(options.IsBattle && options.IsSiege && options.Film == film && !options.AmbientNpcs &&
            options.TimeOfDay == film.TimeOfDay && options.Season == film.Season, "standalone battle options");
        Check(GameDirectorScenarioPolicy.SceneLevels(options, descriptor) == "level_1 siege" &&
            GameDirectorScenarioPolicy.EffectiveWallLevel(options, descriptor) == 1, "exact native siege tags");
        Check(GameDirectorScenarioPolicy.ResolveScene(options, descriptor) == film.Scene, "selected map");
        options.Attacker.Position[0] += 23;
        options.Defender.Troops[0].Count = 1;
        Check(options.Attacker.Position[0] != film.Attackers.Position[0] && film.Defenders.TotalCount == 16, "immutable roster template");
        var other = descriptor.Copy(); other.SceneName = "other";
        Reject(() => film.ForScene(other), "wrong map");
        other = descriptor.Copy(); other.SupportsWallLevels = false;
        Reject(() => film.ForScene(other), "no wall data");
        other = descriptor.Copy(); other.Kind = "interior";
        Reject(() => film.ForScene(other), "interior mismatch");
        options.WallLevel = 2;
        Reject(() => options.Copy(), "changed level");
        var xml = Path.Combine(modules, @"SandBox\SceneObj", film.Scene, "scene.xscene");
        Check(GameDirectorSceneFile.Inspect(film.Scene, xml).SceneName == film.Scene, "installed castle file");
        var map = Load(xml);
        foreach (var side in new[] { "left", "right" })
        {
            var wall = map.SelectSingleNode("//game_entity[tags/tag[@name='" + side + "_wall_lvl1']]");
            Check(wall != null, "level 1 " + side + " wall");
            foreach (var variant in new[] { "solid_child", "broken_child" })
                Check(wall.SelectSingleNode("children/game_entity[tags/tag[@name='" + variant + "']]") != null, side + " " + variant);
        }
        foreach (var side in new[] { film.Attackers, film.Defenders })
        {
            var troops = Load(Path.Combine(modules, side == film.Attackers ? @"SandBox\ModuleData\bandits.xml" : @"SandBoxCore\ModuleData\spnpccharacters.xml"));
            foreach (var entry in side.Troops)
                Check(troops.SelectSingleNode("//NPCCharacter[@id='" + entry.CharacterId + "']") != null, "native template " + entry.CharacterId);
            var positions = GameDirectorScenarioPolicy.LayoutPositions(side);
            Check(positions.Length == 16 && positions.Select(p => Tuple.Create(p[0], p[1])).Distinct().Count() == 16, "distinct placement");
        }
        var events = Load(Path.Combine(modules, @"Native\ModuleData\sound_event_data.gen.xml"));
        foreach (var id in film.Ambience.Concat(new[] { "event:/mission/ambient/detail/warning_bells" }))
            Check(events.SelectSingleNode("//*[@path='" + id + "']") != null, "native event " + id);
    }
    private static bool Finite(Vec3 p)
    {
        return GameDirectorScenarioPolicy.Finite(p.x) && GameDirectorScenarioPolicy.Finite(p.y) && GameDirectorScenarioPolicy.Finite(p.z);
    }
    private static void CheckShots(GameDirectorFilmPreset film, string build)
    {
        double f;
        Check(film.ShotAt(-.1, out f) == 0 && f == 0, "pre-roll");
        Check(film.ShotAt(6.9999, out f) == 0 && f > .999, "wide end");
        Check(film.ShotAt(7, out f) == 1 && f == 0, "first cut");
        Check(film.ShotAt(14.9999, out f) == 1 && f > .999, "follow end");
        Check(film.ShotAt(15, out f) == 2 && f == 0, "second cut");
        Check(film.ShotAt(30, out f) == 2 && f == 1 && film.ShotAt(40, out f) == 2 && f == 1, "end pose");
        var a = new List<Vec3> { Vec3.Zero, new Vec3(9, 0, 0) };
        var b = new List<Vec3> { new Vec3(1, 0, 0), new Vec3(10.1f, 0, 0) };
        Vec3 point;
        Check(GameDirectorFilmCamera.TryTrackingPoint(a, b, false, null, out point) && point.x == 4.5f, "follow the attackers");
        Check(GameDirectorFilmCamera.TryTrackingPoint(a, b, true, null, out point) && point.x == .5f, "closest pair");
        Check(GameDirectorFilmCamera.TryTrackingPoint(a, b, true, new Vec3(9, 0, 0), out point) && point.x > 9, "stable focus across competing pairs");
        var start = new Vec3(563.5f, 552.59f, 67.84f);
        var enemy = new Vec3(560.5f, 577.41f, 73.64f);
        Vec3 far;
        Check(GameDirectorFilmCamera.TryTrackingPoint(new List<Vec3>{start}, new List<Vec3>{enemy},
            true, null, out far) && (far - start).Length < 1.01f && (far - enemy).Length > 23,
            "stationary cast close-up never frames the empty field");
        var stuck = new GameDirectorFilmCamera(film);
        for (int i = 450; i < 900; i++)
        {
            stuck.Sample(i / 30d, far);
            Check((stuck.Target - (start + Vec3.Up * 1.25f)).Length < 1.01f, "close-up anchors to cast during stall " + i);
        }
        a.Clear();
        Check(GameDirectorFilmCamera.TryTrackingPoint(a, b, true, null, out point) && point.x > 5, "surviving defenders");
        b.Clear();
        Check(!GameDirectorFilmCamera.TryTrackingPoint(a, b, true, null, out point), "hold when no survivors");
        var camera = new GameDirectorFilmCamera(film);
        Reject(() => camera.Sample(double.NaN, null), "invalid clock");
        Check(camera.ShotIndex == 0 && camera.Fov == 46 && camera.Position.x == 574 && camera.Position.z == 75.5f, "first captured frame");
        var lengths = new int[3];
        var last = camera.Position;
        using (var writer = new StreamWriter(Path.Combine(build, "synthetic-trajectory.csv"), false, new UTF8Encoding(false)))
        {
            writer.WriteLine("time,shot,x,y,z,tx,ty,tz,fov");
            for (int frame = 0; frame < 900; frame++)
            {
                double t = frame / 30d;
                float p = (float)Math.Max(0, Math.Min(1, (t - film.ChargeAt) / 6.9));
                Vec3 focus = new Vec3(563.5f - 3*p, 552.59f + 24.82f*p, 67.84144f + 5.8f*p);
                int prev = camera.ShotIndex;
                camera.Sample(t, t < 7 || t > 28 ? (Vec3?)null : focus);
                lengths[camera.ShotIndex]++;
                var pos = camera.Position; var target = camera.Target;
                Check(Finite(pos) && Finite(target) && (pos-target).LengthSquared > .01f, "finite frame " + frame);
                Check(prev != camera.ShotIndex || (pos-last).Length < .5f, "no jump within shot " + frame);
                last = pos;
                writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:R},{1},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R}",
                    t, camera.ShotIndex, pos.x, pos.y, pos.z, target.x, target.y, target.z, camera.Fov));
            }
        }
        Check(lengths.SequenceEqual(new[] { 210, 240, 450 }), "frame counts at 30fps");
        camera.Sample(0, null);
        Check(camera.Position.x == 574 && camera.ShotIndex == 0, "retake starts at wide opening");
        camera.Sample(7, null);
        Check(Finite(camera.Position) && Finite(camera.Target), "missing tracking sample at cut");
    }
    private static void CheckMotion()
    {
        var monitor = new GameDirectorFilmEngagement(true);
        Check(monitor.Observe(0, 25) == FilmMotion.None, "first distance is only a baseline");
        Check(monitor.Observe(.05, 1) == FilmMotion.None && !monitor.Reached, "native sampling is throttled");
        Check(monitor.Observe(1, 24.9f) == FilmMotion.None, "small jitter does not immediately override orders");
        Check(monitor.Observe(1.25, 25) == FilmMotion.Guide, "stalled charge requests a navigation goal");
        Check(monitor.Observe(1.5, 23) == FilmMotion.None && monitor.MovedCloser, "advancing agents are not repeatedly redirected");
        Check(monitor.Observe(4.5, 4) == (FilmMotion.Contact | FilmMotion.Release), "reaching opponent releases guidance immediately");
        Check(monitor.Note.Contains("未检测到有效命中"), "proximity alone is not counted as a hit");
        Check(monitor.Observe(6, 2) == FilmMotion.Refresh && monitor.Observe(8, 2) == FilmMotion.None, "retarget at most once if no contact damage");
        monitor.Hit(); monitor.Hit();
        Check(monitor.Hits == 2 && monitor.Note.Contains("2 次"), "only reported hit events count");
        var stalled = new GameDirectorFilmEngagement(true);
        int guided = 0, released = 0;
        for (int i = 0; i <= 88; i++)
        {
            var action = stalled.Observe(i * .25, 25);
            if (action == FilmMotion.Guide) guided++;
            if (action == FilmMotion.Release) released++;
        }
        Check(guided == 2 && released == 2 && !stalled.Reached && stalled.Note.Contains("未检测到双方接近"),
            "a fully stuck cast has bounded retries and an honest final warning");
        var normal = new GameDirectorFilmEngagement(true);
        for (int i = 0; i < 20; i++) Check(normal.Observe(i * .25, 25-i) == FilmMotion.None, "unobstructed approach " + i);
        Check(normal.Observe(5, 4.5f) == FilmMotion.Contact && normal.Assists == 0, "no script on a working native approach");
        normal.Hit();
        Check(normal.Observe(9, 1) == FilmMotion.None, "working native fight stays under AI control");
        var missing = new GameDirectorFilmEngagement(true);
        missing.Observe(0, 15); missing.Observe(1.5, 15);
        Check(missing.Observe(2, float.PositiveInfinity) == FilmMotion.Release, "loss of a side clears guidance");
        Check(missing.Observe(double.NaN, 1) == FilmMotion.None, "invalid elapsed time ignored");
        var defend = new GameDirectorFilmEngagement(false);
        defend.Observe(0, 25);
        Check(defend.Observe(3, 25) == FilmMotion.None && defend.Note.Contains("防守"), "honor imported hold-only storyboards");
        var retake = new GameDirectorFilmEngagement(true);
        Check(retake.Hits == 0 && !retake.Reached && retake.Assists == 0, "retake starts without evidence from a prior take");
    }
    private static int Main(string[] args)
    {
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
            CheckMotion();
            string json = File.ReadAllText(args[0], Encoding.UTF8);
            var film = GameDirectorFilmPreset.Import(args[0]);
            var builtin = GameDirectorFilmPreset.SeaRaid();
            Check(film.Scene == "sturgia_castle_siege_001" && film.Name == "海寇入侵斯特吉亚" && film.Summary == builtin.Summary, "builtin vs imported");
            using (var stream = Assembly.Load(File.ReadAllBytes(args[2])).GetManifestResourceStream(GameDirectorFilmPreset.ResourceName))
            using (var copy = new MemoryStream())
            {
                Check(stream != null, "embedded preset present in runtime DLL");
                stream.CopyTo(copy);
                Check(copy.ToArray().SequenceEqual(File.ReadAllBytes(args[0])), "embedded JSON byte equality");
            }
            Check(film.Breached && film.NativeWallHealth().SequenceEqual(new[] { 0f, 1f }) && film.Summary.Contains("右侧破损"), "native right breach");
            Check(Parse(json.Replace("\"right\"", "\"left\"")).NativeWallHealth().SequenceEqual(new[] { 1f, 0f }), "native left breach");
            Check(Parse(json.Replace("\"right\"", "\"both\"")).NativeWallHealth().SequenceEqual(new[] { 0f, 0f }), "both breaches");
            Check(Parse(json.Replace("\"right\"", "\"none\"")).NativeWallHealth().Length == 0, "no breach");
            Check(film.Duration == 30 && film.ChargeAt == 8 && film.BellSeconds == 2.8f && film.DurationText == "30 秒" &&
                film.Shots.Select(s => s.Kind).SequenceEqual(new[] { "wide", "follow", "clash" }), "timed story");
            var bom = Path.Combine(args[3], "sample-from-editor.JSON");
            File.WriteAllText(bom, json.Replace(film.Name, "自定义短片"), new UTF8Encoding(true));
            Check(GameDirectorFilmPreset.Import(bom).Name == "自定义短片", "Windows BOM, Chinese name and extension");
            using (var serialized = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(GameDirectorFilmPreset)).WriteObject(serialized, film);
                serialized.Position = 0;
                Check(GameDirectorFilmPreset.Read(serialized).Summary == film.Summary, "preset data round trip");
            }
            Reject(() => GameDirectorFilmPreset.Import("relative.json"), "relative path");
            Reject(() => GameDirectorFilmPreset.Import(@"\\server\share\film.json"), "network path");
            Reject(() => GameDirectorFilmPreset.Import(args[0] + ".exe"), "executable file");
            Reject(() => GameDirectorFilmPreset.Read(new MemoryStream(new byte[] { 255, 250, 253 })), "invalid UTF8");
            Reject(() => Parse(new string('x', 16385)), "oversize");
            Reject(() => Parse(""), "empty");
            Reject(() => Parse(json.Substring(0, json.Length / 2)), "truncated JSON");
            Reject(() => Parse(json + "{}"), "trailing object");
            foreach (var invalid in new[] {
                new[] {"\"Schema\"", "\"NoSchema\""}, new[] {"Film/1", "Film/2"}, new[] {film.Name, "../out"},
                new[] {film.Scene, "../scene"}, new[] {"\"WallLevel\": 1", "\"WallLevel\": -1"},
                new[] {"\"WallLevel\": 1", "\"WallLevel\": 0"}, new[] {"\"right\"", "\"wrong\""},
                new[] {"\"BellSeconds\": 2.8", "\"BellSeconds\": 14"}, new[] {"\"TimeOfDay\": 8.5", "\"TimeOfDay\": 24"},
                new[] {"\"ChargeAt\": 8", "\"ChargeAt\": 30"}, new[] {"\"Season\": 2", "\"Season\": 4"},
                new[] {"\"Count\": 8", "\"Count\": 65"}, new[] { "sea_raiders_chief", "C:/invalid" },
                new[] {"\"Spacing\": 1.2", "\"Spacing\": 0.5"}, new[] {"\"RowWidth\": 8", "\"RowWidth\": 13"},
                new[] {"[563.5, 552.59033, 67.84144]", "[3,4]"}, new[] {"[560.5, 577.40967, 73.64139]", "[563.5, 552.59033, 67.84144]"},
                new[] {"\"follow\"", "\"script\""}, new[] {"\"Seconds\": 7", "\"Seconds\": 0"}, new[] {"\"Fov\": 46", "\"Fov\": 179"},
                new[] {"[574, 530, 75.5]", "null"}, new[] {"[574, 530, 75.5]", "[563.5, 568, 73.5]"},
                new[] {"event:/mission/ambient/area/plains", "file:///test"}, new[] {"event:/mission/ambient/area/plains", "event:/mission/ambient/detail/birds_taiga"}
            }) Reject(() => Parse(Change(json, invalid[0], invalid[1])), invalid[0]);
            CheckStockFiles(args[1], film);
            CheckShots(film, args[3]);
            Console.WriteLine("PASS " + checks + " film checks. Real DLL and preset, native XML and 900 synthetic 30 fps samples (210/240/450). No live gameplay or audio playback.");
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
    }
}
