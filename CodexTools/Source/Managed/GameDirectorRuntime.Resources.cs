using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ModuleManager;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private string[] _actionCandidates = new string[0];
        private readonly HashSet<string> _soundNames = new HashSet<string>(StringComparer.Ordinal);
        private sealed class ActionMap
        {
            internal MBActionSet Set;
            internal int Cursor, CodeCount, AnimationCount;
            internal readonly Dictionary<string, ActionIndexCache> Codes = new Dictionary<string, ActionIndexCache>(StringComparer.Ordinal);
            internal readonly List<DirectorResourceInfo> Entries = new List<DirectorResourceInfo>();
            internal EditorResourceCatalog Catalog;
        }
        private void BuildCatalog()
        {
            AssertThread(); _catalogBuilt = true;
            try
            {
                if (Game.Current == null || Game.Current.ObjectManager == null) throw new InvalidOperationException("当前游戏资源尚未初始化。 ");
                var entries = new List<DirectorResourceInfo>();
                var rulerTemplates = new HashSet<string>(StringComparer.Ordinal);
                foreach (var module in ModuleHelper.GetActiveModules())
                    ReadXmlNames(System.IO.Path.Combine(ModuleHelper.GetModuleFullPath(module.Id), "ModuleData", "spkingdoms.xml"), node =>
                    { if (node.Name == "Kingdom" && node.Attributes["owner"] != null) { string owner = node.Attributes["owner"].Value; if (owner.StartsWith("Hero.", StringComparison.Ordinal)) rulerTemplates.Add(owner.Substring(5)); } });
                foreach (BasicCharacterObject character in Game.Current.ObjectManager.GetObjectTypeList<BasicCharacterObject>())
                {
                    if (character == null || !character.IsReady || !character.IsInitialized || character.IsObsolete || !ValidResourceId(character.StringId)) continue;
                    _characters[character.StringId] = character;
                    entries.Add(new DirectorResourceInfo { Kind = "character", Id = character.StringId, Name = GameDirectorDisplayNames.Resource("character", character.StringId, character.Name.ToString()),
                        Category = CharacterCategory(character, rulerTemplates), Skeleton = "人物原生骨骼" });
                    if (_characters.Count == 20000) break;
                }
                string[] kinds = { "head", "body", "leg", "gloves", "cape", "weapon" }; int[] slots = { 5, 6, 7, 8, 9, 0 };
                foreach (ItemObject item in Game.Current.ObjectManager.GetObjectTypeList<ItemObject>())
                {
                    if (item == null || !item.IsReady || !item.IsInitialized || !ValidResourceId(item.StringId)) continue;
                    _items[item.StringId] = item;
                    for (int i = 0; i < slots.Length; i++) if (Equipment.IsItemFitsToSlot((EquipmentIndex)slots[i], item))
                        entries.Add(new DirectorResourceInfo { Kind = kinds[i], Id = item.StringId, Name = GameDirectorDisplayNames.Resource(kinds[i], item.StringId, item.Name.ToString()), Category = GameDirectorDisplayNames.ItemType(item.ItemType.ToString()) });
                    if (_items.Count == 20000) break;
                }
                foreach (TaleWorlds.Engine.Path path in _mission.Scene.GetPathsWithNamePrefix("").Take(4096))
                {
                    string name = path.GetName(); if (!ValidResourceId(name)) continue;
                    entries.Add(new DirectorResourceInfo { Kind = "path", Id = name, Name = GameDirectorDisplayNames.Resource("path", name), Category = "当前场景原版路线" });
                }
                var actions = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in typeof(ActionIndexCache).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                    if (field.FieldType == typeof(ActionIndexCache) && field.Name.StartsWith("act_", StringComparison.Ordinal)) actions.Add(field.Name);
                foreach (var module in ModuleHelper.GetActiveModules())
                {
                    string folder = System.IO.Path.Combine(ModuleHelper.GetModuleFullPath(module.Id), "ModuleData");
                    ReadXmlNames(System.IO.Path.Combine(folder, "action_types.xml"), node => { if (node.Name == "action" && node.Attributes["name"] != null) { string id = node.Attributes["name"].Value; if (ValidResourceId(id) && actions.Count < 20000) actions.Add(id); } });
                    ReadXmlNames(System.IO.Path.Combine(folder, "sound_event_data.gen.xml"), node => { if (node.Name == "event" && node.Attributes["path"] != null) { string id = node.Attributes["path"].Value; if (ValidResourceId(id) && _soundNames.Count < 20000) _soundNames.Add(id); } });
                }
                _actionCandidates = actions.OrderBy(x => x, StringComparer.Ordinal).ToArray();
                // IDs are checked against the current native event registry at playback,
                // because metadata may contain events absent from loaded banks.
                foreach (string id in _soundNames) entries.Add(new DirectorResourceInfo { Kind = "sound", Id = id, Name = GameDirectorDisplayNames.Resource("sound", id), Category = "启用模块音频事件；播放时核验" });
                _catalog = EditorResourceCatalog.From(entries, "ready", "目录来自当前游戏已加载人物／装备及启用模块音频元数据。动作按选中人物兼容性过滤。");
                _status = "资源已就绪，请选择人物和装备后放置。";
            }
            catch (Exception ex) { _catalog = EditorResourceCatalog.Failed("当前资源读取失败：" + ex.Message); _status = _catalog.Message; }
        }
        private static string CharacterCategory(BasicCharacterObject character, HashSet<string> rulerTemplates)
        {
            // In a saved campaign classify the current ruler, not the initial XML
            // ruler; in a standalone mission only read the starting template IDs.
            var campaignCharacter = character as TaleWorlds.CampaignSystem.CharacterObject;
            if (TaleWorlds.CampaignSystem.Campaign.Current != null && campaignCharacter != null)
            {
                var hero = campaignCharacter.HeroObject;
                if (hero != null && hero.Clan != null && hero.Clan.Kingdom != null && ReferenceEquals(hero.Clan.Kingdom.Leader, hero)) return "国王／国家领袖／领主";
            }
            else if (rulerTemplates.Contains(character.StringId)) return "国王／国家领袖／领主";
            return character.IsHero ? "领主／英雄外观" : character.IsSoldier ? "士兵／原版兵种" : "居民／其他人物";
        }
        private static bool ValidResourceId(string id) { return !string.IsNullOrWhiteSpace(id) && id.Length <= 256 && !id.Any(char.IsControl); }
        private static void ReadXmlNames(string file, Action<XmlElement> read)
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 16 * 1024 * 1024) return;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16 * 1024 * 1024 };
            try { using (var reader = XmlReader.Create(file, settings)) { var doc = new XmlDocument { XmlResolver = null }; doc.Load(reader); foreach (XmlNode node in doc.GetElementsByTagName("*")) { var element = node as XmlElement; if (element != null) read(element); } } }
            catch (XmlException) { /* One optional malformed metadata file cannot disable loaded game resources. */ }
            catch (IOException) { }
        }
        private ActionMap EnsureActionMap(MBActionSet set)
        {
            int key = set.GetHashCode(); ActionMap map;
            if (_actionMaps.TryGetValue(key, out map)) return map;
            map = new ActionMap { Set = set, CodeCount = MBAnimation.GetNumActionCodes(), AnimationCount = MBAnimation.GetNumAnimations(),
                Catalog = set.IsValid ? EditorResourceCatalog.Loading(_actionCandidates.Length, 0, "正在分帧读取当前人物兼容动作。") : EditorResourceCatalog.Failed("当前人物动作集无效。") };
            _actionMaps[key] = map; return map;
        }
        private void AdvanceActionMaps()
        {
            var pending = _actionMaps.Values.Where(x => x.Catalog.State == "loading").ToArray(); if (pending.Length == 0) return;
            ActionMap map = pending[(_mapCursor++) % pending.Length]; var budget = Stopwatch.StartNew();
            try
            {
                if (!map.Set.IsValid || map.CodeCount != MBAnimation.GetNumActionCodes() || map.AnimationCount != MBAnimation.GetNumAnimations()) throw new InvalidOperationException("加载资源已变化，请重新打开当前任务。 ");
                for (int count = 0; count < 64 && map.Cursor < _actionCandidates.Length && budget.ElapsedMilliseconds < 4; count++)
                {
                    string name = _actionCandidates[map.Cursor++]; int code = MBAnimation.GetActionCodeWithName(name);
                    if (code < 0 || code >= map.CodeCount) continue;
                    ActionIndexCache cache = ActionIndexCache.Create(name);
                    if (cache.Index < 0 || cache.Index >= map.CodeCount || !MBActionSet.CheckActionAnimationClipExists(map.Set, in cache)) continue;
                    int animation = MBActionSet.GetAnimationIndexOfAction(map.Set, in cache); if (animation < 0 || animation >= map.AnimationCount) continue;
                    string clip = MBActionSet.GetActionAnimationName(map.Set, in cache);
                    map.Codes[name] = cache; map.Entries.Add(new DirectorResourceInfo { Kind = "action", Id = name, Name = GameDirectorDisplayNames.Resource("action", name, clip), Category = name, Skeleton = map.Set.GetSkeletonName() });
                }
                map.Catalog = map.Cursor == _actionCandidates.Length ? EditorResourceCatalog.From(map.Entries, "ready", "已核验当前人物动作集的动作；ID 为动作代码。") : EditorResourceCatalog.Loading(_actionCandidates.Length, map.Cursor, "正在读取兼容动作：" + map.Cursor + "/" + _actionCandidates.Length);
            }
            catch (Exception ex) { map.Codes.Clear(); map.Entries.Clear(); map.Catalog = EditorResourceCatalog.Failed(ex.Message); }
        }
        private ActionIndexCache RequireAction(Actor actor, string id)
        {
            ActionMap map = EnsureActionMap(actor.Agent.ActionSet); ActionIndexCache cache;
            if (map.Catalog.State != "ready") throw new InvalidOperationException("当前人物兼容动作仍在读取，或读取失败。 ");
            if (!map.Codes.TryGetValue(id ?? "", out cache)) throw new ArgumentException("动作不在当前人物已核验的兼容动作中。 ");
            if (cache.Index < 0 || cache.Index >= MBAnimation.GetNumActionCodes() || !MBActionSet.CheckActionAnimationClipExists(actor.Agent.ActionSet, in cache)) throw new InvalidOperationException("人物当前动作集已变化。 ");
            return cache;
        }
        private static void CaptureBorrowedControl(Actor actor)
        {
            if (actor.Owned) return;
            actor.OriginalController = actor.Agent.Controller;
            actor.OriginalSpeedLimit = actor.Agent.GetMaximumSpeedLimit();
        }
        private void RestoreBorrowedControl(Actor actor, AgentControllerType controller)
        {
            if (actor.Owned || !GameDirectorNpcControl.CanDirect(_mission, actor.Agent)) return;
            actor.Agent.Controller = controller;
            // Setting the controller itself resets the native speed limit.
            actor.Agent.SetMaximumSpeedLimit(actor.OriginalSpeedLimit, false);
        }
        private void PlayAction(Actor actor, string id, float speed, bool loop, bool fromRoute = false)
        {
            if (!actor.Owned && ReferenceEquals(actor.Agent, _mission.MainAgent)) throw new InvalidOperationException("玩家本人可被镜头跟随；动作编排请选择 NPC 或新建人物。");
            ActionIndexCache action = RequireAction(actor, id);
            float duration = MBActionSet.GetActionAnimationDuration(actor.Agent.ActionSet, in action);
            bool acquired = actor.Route == null && string.IsNullOrEmpty(actor.ActionId);
            if (acquired) CaptureBorrowedControl(actor);
            ScenarioLogic.SetAgentDirected(actor.Agent, true);
            try
            {
                if (acquired && !actor.Owned)
                {
                    actor.Agent.DisableScriptedMovement();
                    actor.Agent.Controller = AgentControllerType.None;
                }
                if (!actor.Agent.SetActionChannel(0, in action, true, 0, 0, speed)) throw new InvalidOperationException("引擎拒绝播放该动作。");
            }
            catch
            {
                if (acquired)
                {
                    try { RestoreBorrowedControl(actor, actor.OriginalController); }
                    finally { ScenarioLogic.SetAgentDirected(actor.Agent, false); }
                }
                throw;
            }
            actor.ActionId = id; actor.ActionSpeed = speed; actor.LoopAction = loop; actor.ActionElapsed = 0;
            if (actor.Route != null) actor.Route.OwnsAction = fromRoute;
            actor.ActionDuration = duration; _status = "已播放兼容动作。";
        }
        private void StopAction(Actor actor)
        {
            if (string.IsNullOrEmpty(actor.ActionId)) return;
            actor.ActionId = null; actor.LoopAction = false;
            if (actor.Route != null) actor.Route.OwnsAction = false;
            try
            {
                // act_none is the engine's explicit stop sentinel (-1), not a
                // catalog clip. A normal action-index check would reject it.
                if (GameDirectorNpcControl.CanDirect(_mission, actor.Agent))
                    actor.Agent.SetActionChannel(0, in ActionIndexCache.act_none, true);
            }
            finally
            {
                if (actor.Route == null)
                {
                    try { RestoreBorrowedControl(actor, actor.OriginalController); }
                    finally { ScenarioLogic.SetAgentDirected(actor.Agent, false); }
                }
            }
            _status = "已停止人物动作。";
        }
    }
}
