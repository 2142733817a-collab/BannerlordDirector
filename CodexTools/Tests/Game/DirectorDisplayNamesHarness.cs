using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using BannerlordAnimationRender;

namespace TaleWorlds.ModuleManager
{
    public sealed class ModuleInfo { public string Id { get; set; } }
    public static class ModuleHelper
    {
        public static int Calls;
        public static ModuleInfo[] GetActiveModules() { Calls++; return new ModuleInfo[0]; }
        public static string GetModuleFullPath(string id) { throw new InvalidOperationException("No native module loader is called."); }
    }
}
internal static class DirectorDisplayNamesHarness
{
    private static int _passed;
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); _passed++; Console.WriteLine("PASS: " + message); }
    private static void Write(string root, string relative, string text) { string file = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, text, new UTF8Encoding(true)); }
    private static string Doc(string content) { return "<base><strings>" + content + "</strings></base>"; }
    public static int Main(string[] args)
    {
        try
        {
            string work = args[1]; Directory.CreateDirectory(work); string active = Path.Combine(work, "active"), disabled = Path.Combine(work, "disabled");
            Write(active, "SubModule.xml", "<Module><Xmls><XmlNode><XmlName id='NPCCharacters' path='characters'/></XmlNode><XmlNode><XmlName id='Items' path='items'/></XmlNode></Xmls></Module>");
            Write(active, "ModuleData/Languages/CNs/language_data.xml", "<LanguageData><LanguageFile xml_path='CNs/names.xml'/><LanguageFile xml_path='../../outside.xml'/><LanguageFile xml_path='CNs/bad.xml'/></LanguageData>");
            Write(active, "ModuleData/Languages/CNs/names.xml", Doc("<string id='town' text='测试城'/><string id='town2' text='另一个城'/><string id='troop' text='精锐步兵'/><string id='item' text='铁制头盔'/>"));
            Write(active, "ModuleData/Languages/CNs/bad.xml", "<!DOCTYPE base [<!ENTITY leak SYSTEM 'file:///C:/Windows/win.ini'>]><base><strings><string id='leak' text='&leak;'/></strings></base>");
            Write(active, "ModuleData/characters.xml", "<NPCCharacters><NPCCharacter id='test_troop' name='{=troop}Elite Troop'/></NPCCharacters>");
            Write(active, "ModuleData/items/armor.xml", "<Items><Item id='test_helmet' name='{=item}Iron Helmet'/><CraftedItem id='test_crafted_weapon' name='{=item}Crafted Helmet'/></Items>");
            Write(active, "ModuleData/settlements.xml", "<Settlements><Settlement name='{=town}Test town' culture='Culture.empire'><Components><Town is_castle='false'/></Components><Locations><Location id='center' scene_name_1='shared_scene' scene_name_2='wall_two' scene_name_3='wall_three'/><Location id='tavern' scene_name='tavern_interior'/></Locations></Settlement><Settlement name='{=town2}Other town'><Components><Town is_castle='false'/></Components><Locations><Location id='center' scene_name='shared_scene'/></Locations></Settlement></Settlements>");
            Write(disabled, "ModuleData/Languages/CNs/language_data.xml", "<LanguageData><LanguageFile xml_path='CNs/names.xml'/></LanguageData>");
            Write(disabled, "ModuleData/Languages/CNs/names.xml", Doc("<string id='troop' text='不应加载的翻译'/>"));
            var fixture = GameDirectorChineseCatalog.Load(new[] { active });
            Check(fixture.TranslationCount == 4, "Only supplied active Chinese locale is read; malformed DTD is ignored");
            Check(fixture.Resource("character", "test_troop", "Elite Troop") == "精锐步兵", "Character official token is Chinese independent of current game language");
            Check(fixture.Resource("head", "test_helmet", "Iron Helmet") == "铁制头盔", "Equipment token directory is Chinese");
            Check(fixture.Resource("weapon", "test_crafted_weapon", "Crafted Helmet") == "铁制头盔", "Crafted weapon token is included without loading an item");
            Check(fixture.Resource("character", "test_troop", "用户改名") == "用户改名", "Resolved Chinese or custom actor name is preserved");
            Check(fixture.Scene("shared_scene").Contains("测试城") && fixture.Scene("shared_scene").Contains("另一个城") && fixture.Scene("shared_scene").Contains("共用场景"), "Shared scene lists multiple places and never asserts a unique town");
            Check(fixture.SceneTitle("shared_scene").Contains("测试城") && fixture.SceneTitle("shared_scene").Contains("2 处共用") && !fixture.SceneTitle("shared_scene").Contains("另一个城") && !fixture.SceneTitle("shared_scene").Contains("shared_scene"), "Scene row title shows one Chinese label and shared-place count without concatenating all aliases or ID");
            Check(fixture.SceneTitle("shared_scene").Length <= 56 && fixture.SceneTitle(new string('x', 400)).Length <= 56 && fixture.SceneTitle(new string('x', 400)).StartsWith("其他场景"), "Scene row titles remain bounded even for long unknown technical IDs");
            Check(fixture.SceneMatches("shared_scene", "另一个城"), "Chinese town scene search finds shared metadata");
            Check(fixture.SceneMatches("wall_two", "城墙 2 级"), "Chinese wall variant search works");
            Check(fixture.SceneMatches("wall_two", "WALL_TWO"), "Original technical ID remains searchable");
            Check(fixture.Scene("tavern_interior").Contains("酒馆"), "Interior location purpose is Chinese");
            Check(!fixture.SceneMatches("wall_two", "不存在"), "Nonmatching scene search remains excluded");
            Check(fixture.Resource("action", "act_smithing_machine_anvil_part_1").StartsWith("人物动作 · 锻造／铁砧"), "Untranslated action code receives honest Chinese purpose");
            Check(fixture.Resource("action", "act_unique_unknown").StartsWith("其他人物动作【"), "Unknown action is a Chinese category plus auxiliary ID");
            Check(fixture.ResourceTitle("action", "act_unique_unknown") == "其他人物动作", "Compact action row title leaves the full original ID for its separate detail line");
            Check(fixture.ResourceTitle("character", "test_troop", "Elite Troop") == "精锐步兵" && fixture.ResourceTitle("character", "test_troop", "用户改名") == "用户改名", "Compact resource titles preserve original translated and custom Chinese names");
            string[] readyIds = { "act_ready_from_up_slashleft_flail", "act_ready_from_up_slashleft_staff_horseback", "act_ready_from_up_slashleft_staff_unbalanced_horseback", "act_ready_from_up_slashleft_staff_unbalanced", "act_ready_from_up_slashleft_staff", "act_ready_from_up_slashright_1h_unbalanced", "act_ready_from_up_slashright_1h", "act_ready_from_up_slashright_2h_unbalanced" };
            Check(readyIds.Select(id => fixture.ResourceTitle("action", id)).Distinct().Count() == readyIds.Length, "Every reported ready action has a distinct Chinese title");
            Check(fixture.ResourceTitle("action", readyIds[2]).Contains("蓄势／起自／上方／向左挥砍／长棍／失衡／骑乘"), "Action title preserves phase, source direction, swing, weapon, balance and mounted qualifiers");
            Check(fixture.ResourceTitle("action", readyIds[7]).Contains("向右挥砍／双手／失衡"), "Compound direction and handedness are localized");
            Check(fixture.ResourceTitle("action", "act_release_slashright_1h") != fixture.ResourceTitle("action", "act_ready_slashright_1h"), "Release and ready are distinct phases");
            Check(fixture.ResourceTitle("action", "act_idle_1") != fixture.ResourceTitle("action", "act_idle_2"), "Numeric variants remain visible in Chinese title");
            foreach (string id in readyIds) Check(fixture.Resource("action", id).EndsWith("【"+id+"】"), "Original action ID retained " + id);
            Check(fixture.Resource("sound", "event:/music/tavern").StartsWith("背景音乐"), "Music event receives Chinese category");
            Check(fixture.Resource("sound", "event:/voice/attack").StartsWith("人物语音"), "Voice event receives Chinese category");
            Check(fixture.Resource("path", "npc_patrol_01").Contains("巡逻"), "Scene route purpose is Chinese");
            Check(fixture.Scene("mp_custom_unknown").StartsWith("多人模式场景"), "Unnamed technical map is not a fabricated geographic name");
            Check(GameDirectorDisplayNames.Mode("third") == "第三人称跟随", "Camera mode is Chinese");
            Check(GameDirectorDisplayNames.Trigger("proximity") == "人物接近", "Proximity trigger is Chinese");
            Check(GameDirectorDisplayNames.Trigger("on_start") == "统一启动", "Start trigger is Chinese");
            Check(GameDirectorDisplayNames.Strategy("attack") == "主动进攻" && GameDirectorDisplayNames.Strategy("defend") == "防守阵地", "Both strategy codes have Chinese labels");
            Check(GameDirectorDisplayNames.Kind("town") == "城镇", "Scenario kind is Chinese");
            int read = fixture.FilesRead; for (int i = 0; i < 1000; i++) { fixture.Scene("wall_two"); fixture.SceneMatches("shared_scene", "测试城"); fixture.Resource("character", "test_troop"); }
            Check(fixture.FilesRead == read, "Repeated UI refresh/search performs no XML reread");
            for (int i = 0; i < 20; i++) GameDirectorDisplayNames.Resource("action", "act_unique_unknown");
            Check(TaleWorlds.ModuleManager.ModuleHelper.Calls == 1, "Active module lookup is cached once");
            var entries = EditorResourceCatalog.From(new[] { new DirectorResourceInfo { Kind="action",Id="act_walk",Name=fixture.Resource("action","act_walk") },new DirectorResourceInfo { Kind="character",Id="test_troop",Name=fixture.Resource("character","test_troop") } });
            Check(entries.GetPage("character",0,128,"精锐").Single().Id == "test_troop", "Chinese resource search preserves original character ID");
            Check(entries.GetPage("action",0,128,"行走").Single().Id == "act_walk", "Chinese action search preserves action code");
            string modules = Path.Combine(args[0], "Modules");
            var actual = GameDirectorChineseCatalog.Load(new[] { "Native", "SandBoxCore", "CustomBattle", "SandBox" }.Select(id => Path.Combine(modules,id)));
            Check(actual.TranslationCount > 10000, "Actual official Chinese locale loaded");
            Check(actual.ResourceCount > 1000, "Actual original character/equipment tokens indexed");
            Check(actual.NamedSceneCount > 250, "Actual settlement/custom battle scenes indexed");
            string[] settlementFiles = { Path.Combine(modules,"SandBox", "ModuleData", "settlements.xml") };
            int named = 0, scenes = 0;
            foreach (string file in settlementFiles) {
                var doc = new XmlDocument { XmlResolver=null }; doc.Load(file);
                foreach (XmlElement town in doc.SelectNodes("/Settlements/Settlement")) {
                    Check(actual.Translate(town.GetAttribute("name")).Any(c => c >= '\u3400' && c <= '\u9fff'), "Original settlement token is actually Chinese " + town.GetAttribute("id")); named++;
                    foreach (XmlElement location in town.SelectNodes("Locations/Location")) foreach (string attribute in new[] { "scene_name","scene_name_1","scene_name_2","scene_name_3" }) {
                        string id = location.GetAttribute(attribute); if (id.Length == 0) continue;
                        string officialTownName = actual.Translate(town.GetAttribute("name"));
                        Check(actual.SceneMatches(id, officialTownName) && actual.SceneMatches(id,id), "Original scene maps to exact official Chinese settlement and preserves ID " + id); scenes++;
                    }
                }
            }
            Check(named > 400 && scenes > 700, "All actual settlement scene entries were checked");
            var battle = new XmlDocument { XmlResolver=null }; battle.Load(Path.Combine(modules,"CustomBattle", "ModuleData", "custom_battle_scenes.xml"));
            foreach (XmlElement scene in battle.SelectNodes("/CustomBattleScenes/Scene")) {
                string id = scene.GetAttribute("id"), officialName = actual.Translate(scene.GetAttribute("name"));
                bool officialChinese = officialName.Any(c => c >= '\u3400' && c <= '\u9fff');
                Check((officialChinese ? actual.Scene(id).Contains(officialName) : actual.Scene(id).StartsWith("自定义战场")) && actual.SceneMatches(id,id), "Original custom battle map uses exact available official Chinese name or honest missing-translation category " + id);
            }
            var actionDoc = new XmlDocument { XmlResolver = null }; actionDoc.Load(Path.Combine(modules, "Native", "ModuleData", "action_types.xml"));
            var actionIds = actionDoc.SelectNodes("/action_types/action[@name]").Cast<XmlElement>().Select(e => e.GetAttribute("name")).ToArray();
            var actualReady = actionIds.Where(id => id.StartsWith("act_ready_from_up_slashleft_", StringComparison.Ordinal) || id.StartsWith("act_ready_from_up_slashright_", StringComparison.Ordinal)).ToArray();
            Check(actualReady.Length > 20, "Reported native ready/swing family exists in local game action catalog");
            foreach (string id in actualReady) {
                string title = actual.ResourceTitle("action", id);
                Check(title.Contains("蓄势") && (title.Contains("向左挥砍") || title.Contains("向右挥砍")) && title != "人物动作 · 上方", "Actual native action contains phase and compound swing " + id);
            }
            Check(actualReady.Select(id => actual.ResourceTitle("action", id)).Distinct().Count() == actualReady.Length, "Actual ready/swing family Chinese labels are unique");
            var npc = new XmlDocument { XmlResolver = null }; npc.Load(Path.Combine(modules, "SandBoxCore", "ModuleData", "spnpccharacters.xml"));
            var recruit = (XmlElement)npc.SelectSingleNode("/NPCCharacters/NPCCharacter[@id='imperial_recruit']");
            Check(recruit != null, "Actual original Imperial Recruit fixture exists");
            string recruitName = actual.Translate(recruit.GetAttribute("name"));
            Check(recruitName.Any(c => c >= '\u3400' && c <= '\u9fff') && actual.Resource("character", recruit.GetAttribute("id"), "Imperial Recruit") == recruitName, "Actual original NPC ID maps to exact official Chinese name");
            var items = new XmlDocument { XmlResolver = null }; items.Load(Path.Combine(modules, "SandBoxCore", "ModuleData", "items", "head_armors.xml"));
            var scarf = (XmlElement)items.SelectSingleNode("/Items/Item[@id='headscarf_d']");
            Check(scarf != null, "Actual original Hijab equipment fixture exists");
            string scarfName = actual.Translate(scarf.GetAttribute("name"));
            Check(scarfName.Any(c => c >= '\u3400' && c <= '\u9fff') && actual.Resource("head", scarf.GetAttribute("id"), "Hijab") == scarfName, "Actual original equipment ID maps to exact official Chinese name");
            Console.WriteLine("SUMMARY: " + _passed + " checks; locale=" + actual.TranslationCount + "; resources=" + actual.ResourceCount + "; named_scenes=" + actual.NamedSceneCount + "; XML_reads=" + actual.FilesRead + "; no native execution");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
