using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using TaleWorlds.Engine;
using TaleWorlds.ModuleManager;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace BannerlordAnimationRender
{
    public static class GameDirectorScenarioCatalog
    {
        private static readonly Dictionary<string, GameDirectorScenarioDescriptor> Catalog = new Dictionary<string, GameDirectorScenarioDescriptor>(StringComparer.Ordinal);
        private static bool _loaded;
        public static void Refresh() { Catalog.Clear(); _loaded = false; }
        public static GameDirectorScenarioDescriptor Classify(string sceneName)
        {
            GameDirectorScenarioPolicy.ValidateIdentifier(sceneName);
            EnsureLoaded(); GameDirectorScenarioDescriptor descriptor;
            if (Catalog.TryGetValue(sceneName, out descriptor)) return descriptor.Copy();
            // This fallback is only a browsing aid. It never grants wall/siege support.
            string kind = sceneName.StartsWith("battle_terrain_", StringComparison.Ordinal) ? "battle" :
                sceneName.IndexOf("_interior", StringComparison.Ordinal) >= 0 ? "interior" : "scene";
            return new GameDirectorScenarioDescriptor { SceneName = sceneName, Kind = kind };
        }
        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            bool mergedSettlements = false;
            try
            {
                // The same official active-module/XSLT merge used for our actor
                // catalog. Reading this DOM does not create campaign settlements.
                var merged = MBObjectManager.GetMergedXmlForManaged("Settlements", false, true, "CustomGame");
                if (merged != null && merged.DocumentElement != null && merged.DocumentElement.Name == "Settlements")
                {
                    foreach (var descriptor in ReadMetadata(merged, false)) Catalog[descriptor.SceneName] = descriptor;
                    mergedSettlements = true;
                }
            }
            catch (Exception error) { SubModule.Log("Director merged settlement metadata unavailable: " + error.Message); }
            foreach (string module in Utilities.GetModulesNames())
            {
                try
                {
                    string root = ModuleHelper.GetModuleFullPath(module);
                    if (string.IsNullOrEmpty(root)) continue;
                    if (!mergedSettlements) ReadFile(Path.Combine(root, "ModuleData", "settlements.xml"), false);
                    ReadFile(Path.Combine(root, "ModuleData", "sp_battle_scenes.xml"), true);
                }
                catch (Exception error) { SubModule.Log("Director scenario metadata skipped for module " + module + ": " + error.Message); }
            }
        }
        private static void ReadFile(string path, bool battle)
        {
            if (!File.Exists(path)) return;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16 * 1024 * 1024 };
            var document = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(path, settings)) document.Load(reader);
            foreach (var descriptor in ReadMetadata(document, battle)) Catalog[descriptor.SceneName] = descriptor;
        }
        // XML data are authoritative only for scene variants declared here. No
        // installed-but-disabled module is scanned and no campaign objects are made.
        public static GameDirectorScenarioDescriptor[] ReadMetadata(XmlDocument document, bool battle)
        {
            if (document == null || document.DocumentElement == null) return new GameDirectorScenarioDescriptor[0];
            var result = new List<GameDirectorScenarioDescriptor>();
            if (battle)
            {
                foreach (XmlElement element in document.SelectNodes("/SPBattleScenes/Scene"))
                {
                    string name = element.GetAttribute("id"); if (!IsIdentifier(name)) continue;
                    result.Add(new GameDirectorScenarioDescriptor { SceneName = name, Kind = "battle" });
                }
                return result.ToArray();
            }
            foreach (XmlElement settlement in document.SelectNodes("/Settlements/Settlement"))
            {
                var town = settlement.SelectSingleNode("Components/Town") as XmlElement;
                bool castle = town != null && town.GetAttribute("is_castle") == "true";
                string kind = town != null ? (castle ? "castle" : "town") : settlement.SelectSingleNode("Components/Village") != null ? "village" : "scene";
                string culture = settlement.GetAttribute("culture"); if (culture.StartsWith("Culture.", StringComparison.Ordinal)) culture = culture.Substring(8);
                foreach (XmlElement location in settlement.SelectNodes("Locations/Location"))
                {
                    string locationId = location.GetAttribute("id"); bool center = locationId == "center" || locationId == "village_center" || locationId == "hideout_center";
                    var levels = new[] { location.GetAttribute("scene_name_1"), location.GetAttribute("scene_name_2"), location.GetAttribute("scene_name_3") };
                    bool wall = center && town != null && levels.All(IsIdentifier);
                    var names = new List<string> { location.GetAttribute("scene_name") }; names.AddRange(levels);
                    foreach (string name in names.Where(IsIdentifier).Distinct(StringComparer.Ordinal)) result.Add(new GameDirectorScenarioDescriptor
                    {
                        SceneName = name, Kind = center ? kind : "interior", CultureId = culture,
                        SettlementId = settlement.GetAttribute("id"), SettlementName = settlement.GetAttribute("name"), LocationId = locationId,
                        SupportsSiege = center && town != null && wall, SupportsWallLevels = wall, WallSceneNames = wall ? (string[])levels.Clone() : null
                    });
                }
            }
            return result.ToArray();
        }
        private static bool IsIdentifier(string value) { try { GameDirectorScenarioPolicy.ValidateIdentifier(value); return true; } catch (ArgumentException) { return false; } }
    }
}
