using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using TaleWorlds.ModuleManager;

namespace BannerlordAnimationRender
{
    // Display-only Chinese catalog. IDs, scene paths, action codes and saved
    // commands remain unchanged; the application's language is never changed.
    public static class GameDirectorDisplayNames
    {
        private static readonly object Gate = new object();
        private static GameDirectorChineseCatalog _catalog;
        private static GameDirectorChineseCatalog Catalog
        {
            get
            {
                lock (Gate)
                {
                    if (_catalog == null)
                    {
                        try { _catalog = GameDirectorChineseCatalog.Load(ModuleHelper.GetActiveModules().Select(m => ModuleHelper.GetModuleFullPath(m.Id))); }
                        catch { _catalog = GameDirectorChineseCatalog.Load(new string[0]); }
                    }
                    return _catalog;
                }
            }
        }
        public static string Scene(string id) { return Catalog.Scene(id); }
        public static string SceneTitle(string id) { return Catalog.SceneTitle(id); }
        public static bool SceneMatches(string id, string search) { return Catalog.SceneMatches(id, search); }
        public static string Resource(string kind, string id, string name = null) { return Catalog.Resource(kind, id, name); }
        public static string ResourceTitle(string kind, string id, string name = null) { return Catalog.ResourceTitle(kind, id, name); }
        public static string Mode(string value)
        {
            switch (value) { case "free": return "自由镜头"; case "fixed": return "固定镜头"; case "third": return "第三人称跟随"; case "first": return "第一人称跟随"; case "path": return "路线镜头"; default: return "未设置镜头"; }
        }
        public static string Trigger(string value)
        {
            switch (value) { case "on_start": return "统一启动"; case "delay": return "延迟启动"; case "timed": return "定时启动"; case "proximity": return "人物接近"; case "manual": return "手动启动"; default: return "未设置触发"; }
        }
        public static string Strategy(string value) { return value == "attack" ? "主动进攻" : value == "defend" ? "防守阵地" : "未设置策略"; }
        public static string Kind(string value)
        {
            switch (value) { case "battle": return "野外战场"; case "town": return "城镇"; case "castle": return "城堡"; case "village": return "村庄"; case "interior": return "室内场景"; default: return "其他场景"; }
        }
        public static string ItemType(string value) { return GameDirectorChineseCatalog.Term(value, "装备"); }
    }

    // Pure bounded reader, separately tested without loading any game assembly.
    // Only supplied active module roots are inspected. One catalog is built once
    // and dictionary lookups are used for later UI refresh/search operations.
    public sealed class GameDirectorChineseCatalog
    {
        private const int EntryLimit = 200000, FileLimit = 512;
        private readonly Dictionary<string, string> _translations = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _resourceTokens = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _sceneLabels = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _sceneNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _resourceNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private int _fileCount;
        private long _bytesRead;
        public int TranslationCount { get { return _translations.Count; } }
        public int ResourceCount { get { return _resourceTokens.Count; } }
        public int NamedSceneCount { get { return _sceneLabels.Count; } }
        public int FilesRead { get { return _fileCount; } }
        public static GameDirectorChineseCatalog Load(IEnumerable<string> roots)
        {
            var catalog = new GameDirectorChineseCatalog();
            var paths = (roots ?? new string[0]).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(128).ToArray();
            foreach (string root in paths) catalog.ReadLanguage(root);
            foreach (string root in paths) catalog.ReadMetadata(root);
            return catalog;
        }
        private void ReadLanguage(string root)
        {
            string languageRoot = SafeChild(root, "ModuleData/Languages");
            if (languageRoot == null) return;
            var languageData = ReadDocument(SafeChild(languageRoot, "CNs/language_data.xml"));
            if (languageData == null) return;
            foreach (XmlElement file in languageData.SelectNodes("/LanguageData/LanguageFile"))
            {
                string relative = file.GetAttribute("xml_path").Replace('\\', '/');
                if (!relative.StartsWith("CNs/", StringComparison.OrdinalIgnoreCase)) continue;
                var document = ReadDocument(SafeChild(languageRoot, relative));
                if (document == null) continue;
                foreach (XmlElement text in document.SelectNodes("/base/strings/string"))
                {
                    string id = text.GetAttribute("id"), value = text.GetAttribute("text");
                    if (id.Length == 0 || id.Length > 256 || value.Length == 0 || value.Length > 4096 || !HasChinese(value)) continue;
                    if (_translations.Count < EntryLimit || _translations.ContainsKey(id)) _translations[id] = value;
                }
            }
        }
        private void ReadMetadata(string root)
        {
            string moduleData = SafeChild(root, "ModuleData"); if (moduleData == null) return;
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var module = ReadDocument(SafeChild(root, "SubModule.xml"));
            if (module != null) foreach (XmlElement entry in module.SelectNodes("/Module/Xmls/XmlNode/XmlName"))
            {
                string kind = entry.GetAttribute("id");
                if (kind != "Items" && kind != "NPCCharacters" && kind != "SPCultures" && kind != "Settlements" && kind != "CustomBattleScenes" && kind != "SPBattleScenes") continue;
                string path = SafeChild(moduleData, entry.GetAttribute("path")); if (path == null) continue;
                if (Directory.Exists(path))
                {
                    try { foreach (string file in Directory.EnumerateFiles(path, "*.xml", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal).Take(64)) files.Add(file); }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                else files.Add(path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? path : path + ".xml");
            }
            // Original campaign/custom-battle scene metadata are not consistently
            // declared as Xmls; include only these known files in active roots.
            foreach (string name in new[] { "settlements.xml", "custom_battle_scenes.xml", "sp_battle_scenes.xml" })
            { string path = SafeChild(moduleData, name); if (path != null) files.Add(path); }
            foreach (string file in files.Take(128))
            {
                var document = ReadDocument(file); if (document == null) continue;
                foreach (XmlElement resource in document.SelectNodes("//NPCCharacter[@id][@name]|//Item[@id][@name]|//CraftedItem[@id][@name]|//Culture[@id][@name]"))
                {
                    string id = resource.GetAttribute("id"), name = resource.GetAttribute("name");
                    if (id.Length == 0 || id.Length > 256 || name.Length > 1024) continue;
                    string kind = resource.Name == "Item" || resource.Name == "CraftedItem" ? "item" : resource.Name == "Culture" ? "culture" : "character";
                    if (_resourceTokens.Count < EntryLimit) _resourceTokens[kind + "\0" + id] = name;
                }
                foreach (XmlElement settlement in document.SelectNodes("/Settlements/Settlement")) ReadSettlement(settlement);
                foreach (XmlElement scene in document.SelectNodes("/CustomBattleScenes/Scene"))
                {
                    string name = Translate(scene.GetAttribute("name"));
                    if (!HasChinese(name)) name = "自定义战场 · " + Term(scene.GetAttribute("terrain"), "地形");
                    AddScene(scene.GetAttribute("id"), name);
                }
                foreach (XmlElement scene in document.SelectNodes("/SPBattleScenes/Scene"))
                {
                    string id = scene.GetAttribute("id"); if (_sceneLabels.ContainsKey(id)) continue;
                    string label = "野外战场 · " + Term(scene.GetAttribute("terrain"), "地形");
                    var features = new List<string>();
                    foreach (XmlElement terrain in scene.SelectNodes("TerrainTypes/TerrainType")) features.Add(Term(terrain.GetAttribute("name"), "地形"));
                    string density = scene.GetAttribute("forest_density"); if (density == "High") features.Add("密林"); else if (density == "Low") features.Add("疏林");
                    if (features.Count > 0) label += " · " + string.Join("／", features.Distinct());
                    AddScene(id, label);
                }
            }
        }
        private void ReadSettlement(XmlElement settlement)
        {
            string settlementName = Translate(settlement.GetAttribute("name"));
            var town = settlement.SelectSingleNode("Components/Town") as XmlElement;
            string kind = town != null ? (town.GetAttribute("is_castle") == "true" ? "城堡" : "城镇") : settlement.SelectSingleNode("Components/Village") != null ? "村庄" : "聚落";
            if (!HasChinese(settlementName)) settlementName = Culture(settlement.GetAttribute("culture")) + kind;
            foreach (XmlElement location in settlement.SelectNodes("Locations/Location"))
            {
                string use = Location(location.GetAttribute("id"), kind);
                AddScene(location.GetAttribute("scene_name"), settlementName + " · " + use);
                for (int i = 1; i <= 3; i++) AddScene(location.GetAttribute("scene_name_" + i), settlementName + " · " + use + " · 城墙 " + i + " 级");
            }
        }
        private void AddScene(string id, string label)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || !HasChinese(label)) return;
            List<string> values;
            if (!_sceneLabels.TryGetValue(id, out values)) { if (_sceneLabels.Count == 30000) return; _sceneLabels[id] = values = new List<string>(); }
            if (values.Count < 256 && !values.Contains(label)) values.Add(Bound(label, 160));
        }
        private XmlDocument ReadDocument(string file)
        {
            if (file == null || _fileCount >= FileLimit) return null;
            try
            {
                if (!File.Exists(file)) return null;
                var info = new FileInfo(file); if (info.Length > 16 * 1024 * 1024 || _bytesRead + info.Length > 128 * 1024 * 1024 || IsReparseChain(file)) return null;
                _fileCount++; _bytesRead += info.Length;
                var document = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(file, new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 16 * 1024 * 1024 })) document.Load(reader);
                return document;
            }
            catch (XmlException) { return null; } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } catch (ArgumentException) { return null; }
        }
        private static string SafeChild(string root, string relative)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return null;
                string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string path = Path.GetFullPath(Path.Combine(prefix, relative.Replace('/', Path.DirectorySeparatorChar)));
                return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !IsReparseChain(path) ? path : null;
            }
            catch (ArgumentException) { return null; } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } catch (NotSupportedException) { return null; }
        }
        private static bool IsReparseChain(string path)
        {
            for (string current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
            return false;
        }
        public string Translate(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (value.StartsWith("{=", StringComparison.Ordinal))
            {
                int end = value.IndexOf('}'); string translated;
                if (end > 2 && _translations.TryGetValue(value.Substring(2, end - 2), out translated)) return translated;
                if (end >= 0) return value.Substring(end + 1);
            }
            return value;
        }
        public string Scene(string id)
        {
            id = id ?? ""; string result;
            if (_sceneNames.TryGetValue(id, out result)) return result;
            List<string> labels;
            string display = _sceneLabels.TryGetValue(id, out labels) ? string.Join("／", labels.Take(3)) + (labels.Count > 3 ? " 等 " + labels.Count + " 处共用场景" : labels.Count > 1 ? "（共用场景）" : "") : ScenePurpose(id);
            result = Auxiliary(display, id); if (_sceneNames.Count < 30000) _sceneNames[id] = result; return result;
        }
        // List rows use one location name. Full shared-location details stay in
        // Scene/SceneMatches so search and selection never lose those aliases.
        public string SceneTitle(string id)
        {
            List<string> labels;
            string title = _sceneLabels.TryGetValue(id ?? "", out labels) && labels.Count > 0
                ? labels[0] + (labels.Count > 1 ? "（" + labels.Count + " 处共用）" : "")
                : ScenePurpose(id);
            return Bound(title, 56);
        }
        public bool SceneMatches(string id, string search)
        {
            if (string.IsNullOrEmpty(search) || Contains(id, search) || Contains(Scene(id), search)) return true;
            List<string> labels; return _sceneLabels.TryGetValue(id ?? "", out labels) && labels.Any(l => Contains(l, search));
        }
        public string ResourceTitle(string kind, string id, string name = null)
        {
            string display = Resource(kind, id, name);
            string suffix = "【" + Bound(id, 80) + "】";
            return !string.IsNullOrEmpty(id) && display.EndsWith(suffix, StringComparison.Ordinal)
                ? display.Substring(0, display.Length - suffix.Length) : display;
        }
        public string Resource(string kind, string id, string name = null)
        {
            kind = kind ?? ""; id = id ?? ""; name = name ?? "";
            // An already localized in-game name preserves resolved variables,
            // campaign names and a user's renamed actor instead of a template.
            if (HasChinese(name)) return Bound(name, 256);
            string group = kind == "character" || kind == "culture" ? kind : "item";
            string source, translated;
            if (_resourceTokens.TryGetValue(group + "\0" + id, out source) && HasChinese(translated = Translate(source))) return Bound(translated, 256);
            if (HasChinese(translated = Translate(name))) return Bound(translated, 256);
            string key = kind + "\0" + id + "\0" + name, result;
            if (_resourceNames.TryGetValue(key, out result)) return result;
            string label = kind == "action" ? ActionPurpose(string.IsNullOrEmpty(id) ? name : id) : kind == "sound" ? SoundPurpose(id) : kind == "path" ? "场景路线 · " + IdentifierTerms(id) : kind == "character" ? Culture(id) + CharacterPurpose(id) : "装备 · " + IdentifierTerms(id);
            result = Auxiliary(label, id); if (_resourceNames.Count < 100000) _resourceNames[key] = result; return result;
        }
        private static string ScenePurpose(string id)
        {
            string value = (id ?? "").ToLowerInvariant();
            if (value.StartsWith("battle_terrain_")) return "野外战场 · " + IdentifierTerms(value);
            if (value.Contains("hideout")) return "强盗藏身处 · " + Culture(value);
            if (value.Contains("tavern")) return Culture(value) + "酒馆内景";
            if (value.Contains("prison") || value.Contains("dungeon")) return Culture(value) + "监狱内景";
            if (value.Contains("arena")) return Culture(value) + "竞技场";
            if (value.Contains("interior") || value.Contains("house")) return Culture(value) + "建筑内景";
            if (value.Contains("village")) return Culture(value) + "村庄场景";
            if (value.Contains("castle")) return Culture(value) + "城堡场景";
            if (value.Contains("town")) return Culture(value) + "城镇场景";
            if (value.Contains("siege")) return "攻城场景 · " + IdentifierTerms(value);
            if (value.StartsWith("mp_")) return "多人模式场景 · " + IdentifierTerms(value);
            if (value.Contains("test") || value.Contains("editor")) return "测试场景 · " + IdentifierTerms(value);
            if (value.Contains("sea") || value.Contains("naval") || value.Contains("ship")) return "海上场景 · " + IdentifierTerms(value);
            return "其他场景 · " + IdentifierTerms(value);
        }
        private static string Location(string value, string kind)
        {
            switch (value) { case "center": case "village_center": return kind + "中心"; case "tavern": return "酒馆"; case "lordshall": return "领主大厅"; case "prison": return "监狱"; case "arena": return "竞技场"; case "house": return "住宅"; case "hideout_center": return "藏身处"; default: return "聚落场景 · " + IdentifierTerms(value); }
        }
        private static string CharacterPurpose(string id)
        {
            string value = (id ?? "").ToLowerInvariant();
            if (value.Contains("tournament_template")) return "竞技比赛人物模板";
            if (value.Contains("lord") || value.Contains("king") || value.Contains("hero")) return "领主／英雄人物";
            if (value.Contains("wanderer") || value.Contains("companion")) return "流浪者／同伴模板";
            if (value.Contains("villager")) return "村民人物";
            if (value.Contains("townsman") || value.Contains("townswoman")) return "市民人物";
            if (value.Contains("merchant")) return "商人人物";
            return "人物 · " + IdentifierTerms(value);
        }
        private static string ActionPurpose(string value)
        {
            value = (value ?? "").ToLowerInvariant(); var labels = new List<string>();
            var groups = new[] { new[] {"attack","攻击"}, new[] {"defend","防御"}, new[] {"block","格挡"}, new[] {"parry","招架"}, new[] {"walk","行走"}, new[] {"run","奔跑"}, new[] {"idle","待机"}, new[] {"stand","站立"}, new[] {"sit","坐姿"}, new[] {"jump","跳跃"}, new[] {"die","死亡"}, new[] {"death","死亡"}, new[] {"fall","跌落"}, new[] {"hit","受击"}, new[] {"cheer","欢呼"}, new[] {"clap","鼓掌"}, new[] {"dance","舞蹈"}, new[] {"talk","交谈"}, new[] {"drink","饮用"}, new[] {"eat","进食"}, new[] {"sleep","睡眠"}, new[] {"smith","锻造"}, new[] {"anvil","铁砧"}, new[] {"hammer","锤击"}, new[] {"horse","骑乘"}, new[] {"mount","上下马"}, new[] {"shield","盾牌"}, new[] {"bow","弓箭"}, new[] {"crossbow","弩"}, new[] {"spear","长矛"}, new[] {"sword","剑"}, new[] {"reload","装填"}, new[] {"aim","瞄准"}, new[] {"shoot","射击"}, new[] {"throw","投掷"}, new[] {"crouch","蹲伏"}, new[] {"ladder","梯子"}, new[] {"siege","攻城"}, new[] {"swim","游泳"}, new[] {"row","划船"}, new[] {"sail","航行"}, new[] {"carry","搬运"}, new[] {"work","劳动"}, new[] {"left","左侧"}, new[] {"right","右侧"}, new[] {"forward","向前"}, new[] {"backward","向后"}, new[] {"up","上方"}, new[] {"down","下方"}, new[] {"loop","循环"}, new[] {"start","开始"}, new[] {"end","结束"}};
            var terms = groups.ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
            // Interpret the entire native code, including compound direction,
            // handedness, mount and balance. Do not collapse all ready_from_up
            // variants to one generic direction or append the name twice.
            terms["ready"] = "蓄势";
            terms["release"] = "出招";
            terms["strike"] = "打击";
            terms["strike2"] = "打击二";
            terms["strike3"] = "打击三";
            terms["slash"] = "挥砍";
            terms["slashleft"] = "向左挥砍";
            terms["slashright"] = "向右挥砍";
            terms["swingleft"] = "向左挥击";
            terms["swingright"] = "向右挥击";
            terms["overswing"] = "过顶挥击";
            terms["uppercut"] = "上勾击";
            terms["thrust"] = "刺击";
            terms["upperthrust"] = "上段刺击";
            terms["blocked"] = "被格挡";
            terms["bash"] = "猛击";
            terms["kick"] = "踢击";
            terms["stagger"] = "踉跄";
            terms["unbalanced"] = "失衡";
            terms["balanced"] = "平衡";
            terms["quick"] = "快速";
            terms["heavy"] = "重型";
            terms["light"] = "轻型";
            terms["hard"] = "强力";
            terms["active"] = "主动";
            terms["passive"] = "被动";
            terms["negative"] = "反向";
            terms["positive"] = "正向";
            terms["normal"] = "普通";
            terms["direct"] = "直接";
            terms["alternate"] = "交替";
            terms["alt"] = "变体";
            terms["sprint"] = "冲刺";
            terms["pace"] = "慢步";
            terms["strafe"] = "侧移";
            terms["turn"] = "转身";
            terms["stance"] = "架势";
            terms["leftstance"] = "左架势";
            terms["lstance"] = "左架势";
            terms["rightstance"] = "右架势";
            terms["rstance"] = "右架势";
            terms["sitting"] = "坐姿";
            terms["rise"] = "起身";
            terms["crawl"] = "爬行";
            terms["dismount"] = "下马";
            terms["rider"] = "骑手";
            terms["horseback"] = "骑乘";
            terms["camel"] = "骆驼";
            terms["gallop"] = "疾驰";
            terms["trot"] = "小跑";
            terms["0h"] = "空手";
            terms["1h"] = "单手";
            terms["2h"] = "双手";
            terms["unarmed"] = "徒手";
            terms["fist"] = "拳";
            terms["shld"] = "盾牌";
            terms["polearm"] = "长杆武器";
            terms["staff"] = "长棍";
            terms["lance"] = "骑枪";
            terms["pike"] = "长枪";
            terms["flail"] = "链枷";
            terms["axe"] = "斧";
            terms["dagger"] = "匕首";
            terms["arrow"] = "箭矢";
            terms["thrown"] = "投掷武器";
            terms["javelin"] = "标枪";
            terms["missile"] = "飞射物";
            terms["throwing"] = "投掷";
            terms["equip"] = "装备";
            terms["unequip"] = "收起";
            terms["switch"] = "切换";
            terms["hold"] = "保持";
            terms["stuck"] = "卡住";
            terms["pickup"] = "拾取";
            terms["drop"] = "丢弃";
            terms["hand"] = "手部";
            terms["arm"] = "手臂";
            terms["head"] = "头部";
            terms["chest"] = "胸部";
            terms["abdomen"] = "腹部";
            terms["legs"] = "腿部";
            terms["upper"] = "上段";
            terms["lower"] = "下段";
            terms["back"] = "后方";
            terms["front"] = "前方";
            terms["middle"] = "中部";
            terms["side"] = "侧面";
            terms["look"] = "观察";
            terms["around"] = "环顾";
            terms["begin"] = "起始";
            terms["continue"] = "持续";
            terms["main"] = "主体";
            terms["only"] = "仅用";
            terms["with"] = "持用";
            terms["from"] = "起自";
            terms["to"] = "转至";
            terms["by"] = "通过";
            terms["against"] = "对抗";
            terms["and"] = "及";
            terms["conversation"] = "对话";
            terms["argue"] = "争论";
            terms["taunt"] = "挑衅";
            terms["smithing"] = "锻造";
            terms["torch"] = "火把";
            terms["banner"] = "旗帜";
            terms["crowd"] = "观众";
            terms["prisoner"] = "囚犯";
            terms["dungeon"] = "地牢";
            terms["cutscene"] = "过场";
            terms["story"] = "剧情";
            terms["character"] = "人物";
            terms["creation"] = "创建";
            terms["childhood"] = "童年";
            terms["pose"] = "姿势";
            terms["play"] = "演奏";
            terms["instrument"] = "乐器";
            terms["floor"] = "地面";
            terms["guard"] = "守卫";
            terms["king"] = "国王";
            terms["lord"] = "领主";
            terms["npc"] = "人物";
            terms["troop"] = "士兵";
            terms["mp"] = "联机";
            foreach (string token in Tokens(value))
            {
                string label; int variant;
                if (terms.TryGetValue(token, out label)) labels.Add(label);
                else if (int.TryParse(token, out variant)) labels.Add("变体 " + variant);
            }
            return labels.Count == 0 ? "其他人物动作" : "人物动作 · " + string.Join("／", labels);
        }

        private static string SoundPurpose(string value)
        {
            string lower = (value ?? "").ToLowerInvariant();
            string kind = lower.Contains("music") || lower.Contains("bgm") ? "背景音乐" : lower.Contains("voice") || lower.Contains("vocal") ? "人物语音" : lower.Contains("ambient") || lower.Contains("ambience") ? "环境音" : lower.Contains("ui/") ? "界面音效" : "游戏音效";
            return kind + " · " + IdentifierTerms(value);
        }
        private static string IdentifierTerms(string value)
        {
            var labels = Tokens((value ?? "").ToLowerInvariant()).Select(t => Term(t, "")).Where(t => t.Length != 0).Distinct().Take(5).ToArray();
            return labels.Length == 0 ? "资源变体" : string.Join("／", labels);
        }
        private static string[] Tokens(string value) { return value.Split(new[] { '_', '/', ':', '-', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries); }
        private static string Culture(string value)
        {
            string lower = (value ?? "").ToLowerInvariant();
            foreach (var pair in new[] { new[] {"aserai","阿塞莱"},new[] {"arabian","阿塞莱"},new[] {"battania","巴旦尼亚"},new[] {"battanian","巴旦尼亚"},new[] {"sturgia","斯特吉亚"},new[] {"sturgian","斯特吉亚"},new[] {"khuzait","库赛特"},new[] {"vlandia","瓦兰迪亚"},new[] {"vlandian","瓦兰迪亚"},new[] {"empire","帝国"},new[] {"imperial","帝国"},new[] {"nord","诺德"} }) if (lower.Contains(pair[0])) return pair[1];
            return "";
        }
        public static string Term(string value, string fallback)
        {
            switch ((value ?? "").ToLowerInvariant())
            {
                case "plain": case "plains": return "平原"; case "forest": case "woods": return "森林"; case "desert": return "沙漠"; case "mountain": case "mountains": return "山地"; case "river": return "河流"; case "canyon": return "峡谷"; case "steppe": return "草原"; case "snow": case "snowy": return "雪地"; case "swamp": return "沼泽"; case "valley": return "山谷"; case "bridge": case "bridges": return "桥梁"; case "coast": case "bay": return "海岸"; case "island": return "岛屿"; case "water": return "水域"; case "sea": case "naval": return "海上"; case "ship": case "boat": return "船只"; case "rock": case "rocks": return "岩石"; case "stone": return "石质"; case "wood": case "wooden": return "木质";
                case "headarmor": case "helmet": return "头盔"; case "bodyarmor": case "armor": return "身体护甲"; case "legarmor": case "boots": return "腿部护甲"; case "handarmor": case "gloves": return "手部护甲"; case "cape": return "披肩"; case "shield": return "盾牌"; case "onehandedweapon": case "sword": return "单手武器"; case "twohandedweapon": return "双手武器"; case "polearm": case "spear": return "长杆武器"; case "bow": return "弓"; case "crossbow": return "弩"; case "arrows": return "箭矢"; case "bolts": return "弩矢"; case "thrown": case "javelin": return "投掷武器"; case "horse": return "坐骑"; case "horseharness": return "马具"; case "banner": return "旗帜"; case "goods": return "货物";
                case "infantry": return "步兵"; case "archer": return "弓兵"; case "cavalry": return "骑兵"; case "guard": return "守卫"; case "recruit": return "新兵"; case "veteran": return "资深"; case "elite": return "精锐"; case "militia": return "民兵"; case "bandit": case "bandits": return "强盗"; case "looter": return "劫匪"; case "female": return "女性"; case "male": return "男性"; case "civilian": return "平民"; case "merchant": return "商人"; case "prisoner": return "囚犯";
                case "combat": case "battle": return "战斗"; case "tavern": return "酒馆"; case "arena": return "竞技场"; case "town": return "城镇"; case "castle": return "城堡"; case "village": return "村庄"; case "hideout": return "藏身处"; case "fire": return "火焰"; case "rain": return "雨天"; case "wind": return "风声"; case "footstep": case "footsteps": return "脚步"; case "attack": return "攻击"; case "hit": return "击中"; case "ambient": case "ambience": return "环境"; case "music": return "音乐"; case "voice": case "vocal": return "语音"; case "intro": return "开场"; case "menu": return "菜单"; case "walk": return "行走"; case "patrol": return "巡逻"; case "npc": return "人物"; case "entry": return "入口";
                default: return fallback ?? "";
            }
        }
        private static string Auxiliary(string label, string id) { return Bound(label, 170) + (string.IsNullOrEmpty(id) ? "" : "【" + Bound(id, 80) + "】"); }
        private static bool Contains(string value, string search) { return value != null && value.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0; }
        private static bool HasChinese(string value) { return !string.IsNullOrEmpty(value) && value.Any(c => c >= '\u3400' && c <= '\u9fff'); }
        private static string Bound(string value, int length) { value = value ?? ""; return value.Length <= length ? value : value.Substring(0, length - 1) + "…"; }
    }
}
