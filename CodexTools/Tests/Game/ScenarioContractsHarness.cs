using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using BannerlordAnimationRender;

namespace TaleWorlds.Engine { public static class Utilities { public static string[] GetModulesNames() { return new string[0]; } } }
namespace TaleWorlds.ModuleManager { public static class ModuleHelper { public static string GetModuleFullPath(string module) { return null; } } }
namespace TaleWorlds.ObjectSystem { public static class MBObjectManager { public static XmlDocument GetMergedXmlForManaged(string id, bool validation, bool inclusion, string gameType) { return null; } } }
namespace BannerlordAnimationRender { public static class SubModule { public static void Log(string message) { } } }

internal static class ScenarioContractsHarness
{
    private static int _passed;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); _passed++; Console.WriteLine("PASS: " + message); }
    private static void Reject(Action action, string message) { bool rejected = false; try { action(); } catch (ArgumentException) { rejected = true; } catch (InvalidOperationException) { rejected = true; } Check(rejected, message); }
    private static XmlDocument Xml(string source) { var document = new XmlDocument { XmlResolver = null }; using (var reader = XmlReader.Create(new StringReader(source), new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit })) document.Load(reader); return document; }
    private static GameDirectorScenarioOptions Options(string name = "map") { return new GameDirectorScenarioOptions { SceneName = name }; }
    private static GameDirectorBattleSide Side(int count = 3) { return new GameDirectorBattleSide { Troops = new[] { new GameDirectorTroopEntry { CharacterId = "imperial_archer", Count = count } }, Position = new[] { 900f, 1200f, 3f }, RowWidth = 2, Spacing = 2 }; }
    private static int Main(string[] args)
    {
        try
        {
            Check(Options().Copy().TimeOfDay == 12, "default environment is preserved");
            foreach (float hour in new[] { 0f, .1f, 6f, 12.5f, 23.99f }) Check(OptionsWithTime(hour).Copy().TimeOfDay == hour, "valid fractional and midnight hours accepted " + hour);
            foreach (float hour in new[] { -1f, 24f, float.NaN, float.PositiveInfinity }) Reject(() => OptionsWithTime(hour).Copy(), "invalid hours rejected " + hour);
            foreach (int season in new[] { 0, 1, 2, 3 }) Check(GameDirectorScenarioPolicy.GetSeasonName(season).Length > 0, "season identifier " + season);
            Reject(() => GameDirectorScenarioPolicy.GetSeasonName(4), "unknown season rejected");
            foreach (string id in new[] { "..", "../map", "C:map", "path\\map", "map\n", "" }) Reject(() => GameDirectorScenarioPolicy.ValidateIdentifier(id), "unsafe resource identifier rejected");
            Check(GameDirectorScenarioPolicy.ClosestAtmosphereHour(0) == 22, "atmosphere nearest hour wraps midnight");
            Check(GameDirectorScenarioPolicy.ClosestAtmosphereHour(11.9f) == 12, "atmosphere non-preset hour chooses available native preset");
            var side = Side(); side.LeaderCharacterId = "lord_1_1";
            var cloned = side.Copy(); side.Troops[0].CharacterId = "changed"; side.Position[0] = 0;
            Check(cloned.Troops[0].CharacterId == "imperial_archer" && cloned.Position[0] == 900, "side copies detach resource arrays and coordinates");
            Check(cloned.TotalCount == 4, "leader is counted in battle limit");
            Reject(() => Side(257).Copy(), "individual troop overflow rejected");
            var limit = Side(256); limit.LeaderCharacterId = "lord_1_1"; Reject(() => limit.Copy(), "leader plus troops overflow rejected");
            var invalidSide = Side(); invalidSide.Strategy = "typo"; Reject(() => invalidSide.Copy(), "unknown AI strategy rejected");
            invalidSide = Side(); invalidSide.Position = new[] { float.NaN, 0, 0 }; Reject(() => invalidSide.Copy(), "nonfinite deployment rejected");
            var layout = GameDirectorScenarioPolicy.LayoutPositions(cloned);
            Check(layout.Length == 4 && layout[0][0] == 899 && layout[1][0] == 901 && layout[2][1] == 1198, "free deployment produces centered rows far outside any default rectangle");
            var rotated = Side(2); rotated.DirectionRadians = (float)(Math.PI / 2); var turned = GameDirectorScenarioPolicy.LayoutPositions(rotated);
            Check(Math.Abs(turned[0][1] - 1199) < .001f && Math.Abs(turned[1][1] - 1201) < .001f, "deployment yaw rotates formation");
            var missingPosition = Side(); missingPosition.Position = null; Reject(() => GameDirectorScenarioPolicy.LayoutPositions(missingPosition), "deployment requires explicit position rather than origin");
            string metadata = "<Settlements><Settlement id='town_a' name='Town A' culture='Culture.empire'><Components><Town /></Components><Locations><Location id='center' scene_name='town_a' scene_name_1='town_a' scene_name_2='town_a_l2' scene_name_3='town_a_l3'/><Location id='tavern' scene_name='tavern_a'/></Locations></Settlement><Settlement id='castle_a'><Components><Town is_castle='true'/></Components><Locations><Location id='center' scene_name='castle_a'/></Locations></Settlement><Settlement id='village_a'><Components><Village/></Components><Locations><Location id='center' scene_name='village_a'/></Locations></Settlement></Settlements>";
            var scenes = GameDirectorScenarioCatalog.ReadMetadata(Xml(metadata), false);
            var town = scenes.First(s => s.SceneName == "town_a");
            Check(town.Kind == "town" && town.CultureId == "empire" && town.SupportsSiege && town.SupportsWallLevels, "declared center levels enable settlement options");
            Check(scenes.First(s => s.SceneName == "tavern_a").Kind == "interior" && !scenes.First(s => s.SceneName == "tavern_a").SupportsSiege, "interiors cannot pretend to be siege scenes");
            Check(scenes.First(s => s.SceneName == "castle_a").Kind == "castle" && !scenes.First(s => s.SceneName == "castle_a").SupportsWallLevels, "missing castle variants fail closed");
            Check(scenes.First(s => s.SceneName == "village_a").Kind == "village", "village classified from settlement components");
            var settlementOptions = new GameDirectorScenarioOptions { SceneName = "town_a", Kind = "town", WallLevel = 2, IsSiege = true };
            Check(GameDirectorScenarioPolicy.ResolveScene(settlementOptions, town) == "town_a_l2", "wall level selects declared scene resource");
            Check(GameDirectorScenarioPolicy.SceneLevels(settlementOptions, town) == "level_2 siege", "native wall and siege level selection matches official selector");
            var descriptorCopy = town.Copy(); descriptorCopy.WallSceneNames[0] = "changed"; Check(town.WallSceneNames[0] == "town_a", "descriptor variants are detached");
            Reject(() => GameDirectorScenarioPolicy.ResolveScene(settlementOptions, new GameDirectorScenarioDescriptor { SceneName = "town_a", Kind = "town" }), "undeclared siege and wall variants rejected");
            Reject(() => GameDirectorScenarioPolicy.ResolveScene(settlementOptions, new GameDirectorScenarioDescriptor { SceneName = "other", Kind = "town", SupportsSiege = true }), "mismatched descriptor rejected");
            var battlefield = Options(); battlefield.Kind = "battle"; battlefield.IsSiege = true; Reject(() => battlefield.Copy(), "open battle cannot request settlement walls");
            var battleScenes = GameDirectorScenarioCatalog.ReadMetadata(Xml("<SPBattleScenes><Scene id='battle_terrain_a'/><Scene id='../invalid'/></SPBattleScenes>"), true);
            Check(battleScenes.Length == 1 && battleScenes[0].Kind == "battle", "battle catalog rejects invalid scene path");
            Check(GameDirectorScenarioCatalog.Classify("battle_terrain_custom").Kind == "battle", "unknown battle prefix is browsing fallback only");
            Check(!GameDirectorScenarioCatalog.Classify("unlisted_siege_test").SupportsSiege, "name guess cannot grant siege support");
            var loaded = Options(); var environment = loaded.Copy(); environment.TimeOfDay = 19;
            Reject(() => GameDirectorScenarioPolicy.CheckLiveChanges(loaded, environment, false), "existing mission authored atmosphere cannot be overwritten without a full snapshot");
            environment.Season = 3; Reject(() => GameDirectorScenarioPolicy.CheckLiveChanges(loaded, environment, false), "existing mission seasonal state protected");
            GameDirectorScenarioPolicy.CheckLiveChanges(loaded, environment, true); Check(true, "standalone allows live seasonal appearance");
            environment.SceneName = "other"; Reject(() => GameDirectorScenarioPolicy.CheckLiveChanges(loaded, environment, true), "scene changes require explicit owned reload");
            var modifiedSiege = settlementOptions.Copy(); modifiedSiege.WallLevel = 3; Reject(() => GameDirectorScenarioPolicy.CheckLiveChanges(settlementOptions, modifiedSiege, true), "wall changes require reload instead of silently pretending");
            var serializer = new DataContractJsonSerializer(typeof(GameDirectorScenarioOptions)); var packed = new MemoryStream(); serializer.WriteObject(packed, settlementOptions); packed.Position = 0;
            Check(((GameDirectorScenarioOptions)serializer.ReadObject(packed)).Copy().WallLevel == 2, "scenario JSON roundtrip preserves wall settings");
            if (args.Length > 0)
            {
                var real = new XmlDocument { XmlResolver = null }; using (var reader = XmlReader.Create(args[0], new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit })) real.Load(reader);
                var actual = GameDirectorScenarioCatalog.ReadMetadata(real, false);
                Check(actual.Any(s => s.Kind == "town" && s.SupportsWallLevels), "installed native town wall metadata parsed");
                Check(actual.Any(s => s.Kind == "castle" && s.SupportsSiege), "installed native castle siege metadata parsed");
                Check(actual.Any(s => s.Kind == "village"), "installed native village metadata parsed");
                Console.WriteLine("METADATA_SCENES: " + actual.Length);
            }
            Console.WriteLine("TOTAL_PASS: " + _passed); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    private static GameDirectorScenarioOptions OptionsWithTime(float hour) { var options = Options(); options.TimeOfDay = hour; return options; }
}
