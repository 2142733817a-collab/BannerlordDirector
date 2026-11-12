using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Xml;
using FilePath = System.IO.Path;
using TaleWorlds.Core;
using TaleWorlds.DotNet;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.MountAndBlade.View.Scripts;

namespace BannerlordAnimationRender
{
    // All methods on this object run only from the director's real editor callback.
    // The Qt/service thread receives the Catalog's copied strings, never game objects.
    internal sealed class EditorCharacterComposer
    {
        private static readonly EquipmentIndex[] Slots = {
            EquipmentIndex.Head, EquipmentIndex.Body, EquipmentIndex.Leg,
            EquipmentIndex.Gloves, EquipmentIndex.Cape,
            EquipmentIndex.Weapon0, EquipmentIndex.Weapon1,
            EquipmentIndex.Weapon2, EquipmentIndex.Weapon3
        };
        private static readonly string[] Kinds = { "head", "body", "leg", "gloves", "cape", "weapon", "weapon", "weapon", "weapon" };
        private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;
        private readonly Dictionary<string, BasicCharacterObject> _characters = new Dictionary<string, BasicCharacterObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, ItemObject> _items = new Dictionary<string, ItemObject>(StringComparer.Ordinal);
        private EditorGameManager _manager;
        private Game _game;
        private bool _loadingComplete;
        private readonly Stopwatch _loadingWatch = Stopwatch.StartNew();
        private EditorResourceCatalog _catalog = EditorResourceCatalog.Loading(0, 0, "正在准备原版编辑器人物与装备资源。");
        internal EditorResourceCatalog Catalog { get { return _catalog; } }

        internal EditorResourceCatalog Advance()
        {
            EnsureThread();
            if (_catalog.State == "failed") return _catalog;
            if (_catalog.State == "ready" && _loadingComplete && _game != null && Game.Current == _game && _game.CurrentState == Game.State.Running && _game.GameType is EditorGame) return _catalog;
            try
            {
                if (_loadingWatch.Elapsed.TotalSeconds > 120 && _catalog.State != "ready")
                    throw new InvalidOperationException("超过 120 秒仍未取得人物与装备。原版模板来自 SandBox Core，请在启动器启用它和提供人物/装备的模块后重启编辑器。");
                if (Game.Current != null && !(Game.Current.GameType is EditorGame))
                    throw new InvalidOperationException("当前已经存在非编辑器 Game，拒绝覆盖；请返回普通场景编辑模式。");
                if (Game.Current != null && Game.Current.CurrentState != Game.State.Running)
                    throw new InvalidOperationException("编辑器 Game 正在销毁，人物目录不可继续访问。");
                if (_game != null && Game.Current != _game)
                    throw new InvalidOperationException("编辑器 Game 已改变，人物目录已失效；请重新添加编排脚本。");
                if (_manager == null && Game.Current == null) _manager = new EditorGameManager();
                if (_manager != null && !_loadingComplete)
                {
                    // Matches CharacterSpawner.OnEditorInit/OnEditorTick: advance one
                    // official game-loading step, never a synchronous loading loop.
                    bool loading = ((GameManagerBase)_manager).DoLoadingForGameManager();
                    if (Game.Current != null)
                    {
                        if (!(Game.Current.GameType is EditorGame))
                            throw new InvalidOperationException("原版编辑器人物初始化未创建 EditorGame。");
                        _game = Game.Current;
                    }
                    if (loading) return _catalog;
                    _loadingComplete = true;
                }
                else if (_manager == null && Game.Current != null)
                {
                    _game = Game.Current;
                    _loadingComplete = true;
                }
                if (_game == null || _game.ObjectManager == null)
                    throw new InvalidOperationException("原版编辑器人物资源初始化未完成。");
                if (_game.GameTextManager == null || _game.BasicModels == null)
                    return _catalog; // An existing EditorGame may still be loading elsewhere.
                BuildCatalog();
            }
            catch (Exception ex)
            {
                _characters.Clear(); _items.Clear();
                _catalog = EditorResourceCatalog.Failed("人物与装备目录不可用：" + ex.Message);
            }
            return _catalog;
        }

        private void BuildCatalog()
        {
            _characters.Clear(); _items.Clear();
            var records = new List<DirectorResourceInfo>();
            var characters = _game.ObjectManager.GetObjectTypeList<BasicCharacterObject>();
            var items = _game.ObjectManager.GetObjectTypeList<ItemObject>();
            if (characters == null || items == null)
                throw new InvalidOperationException("原版 EditorGame 尚未注册人物或物品类型。");
            if (characters.Count == 0 || items.Count == 0) return;
            var skeletons = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (BasicCharacterObject character in characters)
            {
                if (character == null || !character.IsReady || !character.IsInitialized || !ValidId(character.StringId) || character.IsObsolete) continue;
                string key = character.Race.ToString() + "/" + (character.IsFemale ? "female" : "male");
                string skeleton;
                if (!skeletons.TryGetValue(key, out skeleton))
                {
                    Monster monster = TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(character.Race);
                    if (monster == null) continue;
                    string actionSetCode = ActionSetCode.GenerateActionSetNameWithSuffix(monster, character.IsFemale, "_facegen");
                    MBActionSet actionSet = MBActionSet.GetActionSet(actionSetCode);
                    if (!actionSet.IsValid) continue;
                    skeleton = actionSet.GetSkeletonName();
                    if (string.IsNullOrEmpty(skeleton) || skeleton.Length > 256) continue;
                    skeletons.Add(key, skeleton);
                }
                _characters[character.StringId] = character;
                records.Add(new DirectorResourceInfo { Kind = "character", Id = character.StringId,
                    Name = DisplayName(character.Name == null ? null : character.Name.ToString(), character.StringId),
                    Category = character.IsFemale ? "女性人物" : "男性人物", Skeleton = skeleton });
                if (records.Count >= EditorResourceCatalog.ResourceLimit) throw new InvalidOperationException("人物目录超出支持数量。");
            }
            foreach (ItemObject item in items)
            {
                if (item == null || !item.IsReady || !item.IsInitialized || !ValidId(item.StringId)) continue;
                string kind = null;
                for (int i = 0; i < 6; ++i)
                    if (Equipment.IsItemFitsToSlot(Slots[i], item)) { kind = Kinds[i]; break; }
                if (kind == null) continue;
                _items[item.StringId] = item;
                records.Add(new DirectorResourceInfo { Kind = kind, Id = item.StringId,
                    Name = DisplayName(item.Name == null ? null : item.Name.ToString(), item.StringId),
                    Category = item.ItemType.ToString(), Skeleton = kind == "weapon" ? "" : "human" });
                if (records.Count >= EditorResourceCatalog.ResourceLimit) throw new InvalidOperationException("装备目录超出支持数量。");
            }
            if (_characters.Count == 0 || _items.Count == 0) return;
            _catalog = EditorResourceCatalog.From(records, "ready", "人物和装备已从原版 EditorGame 加载；骨骼按人物种族与性别自动匹配。");
        }

        internal GameEntity CreateActorRoot(Scene scene, MatrixFrame frame, string characterId, string[] overrides, out EditorCharacterActorScript actor)
        {
            EnsureThread();
            if (!SubModule.CanUseEditorActors) throw new InvalidOperationException("当前编辑器版本未通过兼容校验，人物创建已停止。");
            const string prefab = "character_portrait_pose";
            if (!GameEntity.PrefabExists(prefab)) throw new InvalidOperationException("原版人物预设 character_portrait_pose 不可用。");
            // Template-derived roots retain the original editor copy semantics.
            // A plain CreateEmpty root does not have them and triggered the
            // confirmed +496c77 source/clone mesh-array mismatch in v0.5.0.
            GameEntity root = GameEntity.Instantiate(scene, prefab, callScriptCallbacks: false, createPhysics: false);
            actor = null;
            if (root == null || root.Pointer == UIntPtr.Zero) throw new InvalidOperationException("未创建有效人物配置实体。");
            try
            {
                root.SetVisibilityExcludeParents(false);
                if (root.ChildCount > 32) throw new InvalidOperationException("原版人物预设的子实体结构异常。");
                // This stock prefab also contains portrait lights and a camera.
                // They must never become children of the editable actor.
                while (root.ChildCount > 0) root.RemoveChild(root.GetChild(root.ChildCount - 1), false, false, false, 0);
                CharacterSpawner original = root.GetFirstScriptOfType<CharacterSpawner>();
                if (original != null && original.ScriptComponent != null)
                    root.RemoveScriptComponent(original.ScriptComponent.Pointer, 0);
                root.EntityFlags |= EntityFlags.DontSaveToScene;
                root.Name = "BAR_Actor_" + characterId;
                root.SetMobility(GameEntity.Mobility.Dynamic);
                root.SetGlobalFrame(in frame);
                root.CreateAndAddScriptComponent("EditorCharacterActorScript", callScriptCallbacks: true);
                actor = root.GetFirstScriptOfType<EditorCharacterActorScript>();
                if (actor == null) throw new InvalidOperationException("人物编排组件未自动绑定。");
                actor.Configure(characterId, overrides);
                return root;
            }
            catch { root.Remove(0); throw; }
        }

        internal EditorCharacterPreview Create(Scene scene, GameEntity actorRoot, string characterId, string[] overrides)
        {
            EnsureThread();
            if (_catalog.State != "ready" || !_loadingComplete || _game == null || Game.Current != _game || _game.CurrentState != Game.State.Running || !(_game.GameType is EditorGame))
                throw new InvalidOperationException("人物目录尚未准备好，请等待目录加载完成。");
            if (scene == null || scene.Pointer == UIntPtr.Zero || !scene.IsEditorScene() || MBEditor._editorScene == null || MBEditor._editorScene.Pointer != scene.Pointer)
                throw new InvalidOperationException("人物只能生成在当前编辑器场景中。");
            BasicCharacterObject character;
            if (characterId == null || !_characters.TryGetValue(characterId, out character))
                throw new InvalidOperationException("请选择目录中的人物模板。");
            if (overrides == null || overrides.Length != Slots.Length)
                throw new InvalidOperationException("人物装备参数必须包含五件护甲和四个武器槽。");
            Equipment equipment = (character.Equipment ?? new Equipment()).Clone();
            for (int i = 0; i < Slots.Length; ++i)
            {
                string id = overrides[i];
                if (string.IsNullOrEmpty(id)) continue;
                if (id == "__none__") { equipment[Slots[i]] = EquipmentElement.Invalid; continue; }
                ItemObject item;
                if (!_items.TryGetValue(id, out item) || !Equipment.IsItemFitsToSlot(Slots[i], item))
                    throw new InvalidOperationException("所选装备不适合当前槽位：" + Kinds[i]);
                equipment[Slots[i]] = new EquipmentElement(item);
            }
            // A human preview is separate from mount creation. Keep no hidden mount
            // equipment that would change the skin-generation path.
            equipment[EquipmentIndex.Horse] = EquipmentElement.Invalid;
            equipment[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
            CharacterCode code = CharacterCode.CreateFrom(character, equipment);
            Monster monster = TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(code.Race);
            if (monster == null || monster.HeadLookDirectionBoneIndex < 0 || monster.ThoraxLookDirectionBoneIndex < 0)
                throw new InvalidOperationException("人物的基础 Monster 或骨骼绑定不可用。");
            string actionSetCode = ActionSetCode.GenerateActionSetNameWithSuffix(monster, code.IsFemale, "_facegen");
            MBActionSet actionSet = MBActionSet.GetActionSet(actionSetCode);
            if (!actionSet.IsValid) throw new InvalidOperationException("人物匹配的动作集不可用。");
            GameEntity entity = null;
            AgentVisuals visuals = null;
            try
            {
                entity = GameEntity.CreateEmpty(scene, isModifiableFromEditor: true, createPhysics: false, callScriptCallbacks: false);
                if (entity == null || entity.Pointer == UIntPtr.Zero) throw new InvalidOperationException("未创建有效人物实体。");
                entity.EntityFlags |= EntityFlags.DontSaveToScene;
                entity.Name = "BAR_GeneratedVisuals";
                // An editable visual child supplies the body's picking ID.
                // Normal editor picking promotes it to the independent actor
                // root. DontSave excludes it from cloning; the root's copied
                // string configuration rebuilds it on the following tick.
                actorRoot.AddChild(entity, autoLocalizeFrame: false);
                // AgentVisuals.SetFrame operates in entity space when Entity(data)
                // is supplied; keep its local frame identity and place the entity.
                MatrixFrame identity = MatrixFrame.Identity;
                ActionIndexCache idle = ActionIndexCache.act_inventory_idle_start;
                AgentVisualsData data = new AgentVisualsData().Equipment(equipment).BodyProperties(code.BodyProperties)
                    .Race(code.Race).Frame(identity).Scale(1f).SkeletonType(code.IsFemale ? SkeletonType.Female : SkeletonType.Male)
                    .Entity(entity).Scene(scene).Monster(monster).ActionSet(actionSet)
                    .ActionCode(in idle).PrepareImmediately(true)
                    .Banner(code.Banner).ClothColor1(code.Color1).ClothColor2(code.Color2).UseMorphAnims(true);
                visuals = AgentVisuals.Create(data, "BAR_CharacterVisuals", isRandomProgress: false, needBatchedVersionForWeaponMeshes: false, forceUseFaceCache: false);
                visuals.GetVisuals().SetFrame(ref identity);
                entity.SetVisibilityExcludeParents(true);
                Skeleton skeleton = visuals.GetVisuals().GetSkeleton();
                if (skeleton == null || !skeleton.IsValid) throw new InvalidOperationException("人物外观未生成有效骨骼。");
                skeleton.Freeze(false);
                skeleton.TickAnimationsAndForceUpdate(0.001f, entity.GetGlobalFrame(), false);
                skeleton.SetUptoDate(false);
                skeleton.Freeze(true);
                MakeVisualsSelectable(entity);
                entity.SetBoundingboxDirty();
                entity.CheckResources(addToQueue: true, checkFaceResources: true);
                actorRoot.SetVisibilityExcludeParents(true);
                return new EditorCharacterPreview(actorRoot, entity, visuals, DisplayName(character.Name == null ? null : character.Name.ToString(), character.StringId), skeleton.GetName(), actionSet);
            }
            catch
            {
                if (visuals != null) { try { visuals.Reset(); ((NativeObject)visuals.GetVisuals()).ManualInvalidate(); } catch (Exception) { } }
                if (entity != null) { try { entity.Remove(0); } catch (Exception) { } }
                throw;
            }
        }

        private static void MakeVisualsSelectable(GameEntity visual)
        {
            var pending = new Queue<GameEntity>(); pending.Enqueue(visual);
            int count = 0;
            while (pending.Count > 0)
            {
                if (++count > 128) throw new InvalidOperationException("人物生成层级超过支持范围。");
                GameEntity entity = pending.Dequeue();
                entity.EntityFlags = (entity.EntityFlags | EntityFlags.DontSaveToScene) & ~EntityFlags.NonModifiableFromEditor;
                int children = entity.ChildCount;
                if (children < 0 || children > 128 || pending.Count + children > 128)
                    throw new InvalidOperationException("人物生成层级异常。");
                for (int i = 0; i < children; ++i) pending.Enqueue(entity.GetChild(i));
            }
        }

        private void EnsureThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != _threadId)
                throw new InvalidOperationException("人物资源只能在原编辑器回调线程访问。");
        }
        private static bool ValidId(string id) { return !string.IsNullOrWhiteSpace(id) && id.Length <= 256; }
        private static string DisplayName(string name, string fallback)
        {
            if (string.IsNullOrWhiteSpace(name)) return fallback;
            return name.Length <= 256 ? name : name.Substring(0, 256);
        }
    }

    internal sealed class EditorCharacterPreview
    {
        internal GameEntity Entity { get; private set; }
        internal GameEntity VisualEntity { get; private set; }
        internal string Name { get; private set; }
        internal string SkeletonName { get; private set; }
        private AgentVisuals _visuals;
        private readonly MBActionSet _actionSet;
        private readonly HashSet<int> _compatibleAnimationIndices = new HashSet<int>();
        private readonly HashSet<int> _seenActionCodes = new HashSet<int>();
        private readonly List<DirectorResourceInfo> _animationEntries = new List<DirectorResourceInfo>();
        private readonly List<ActionCandidate> _actionCandidates = new List<ActionCandidate>();
        private EditorResourceCatalog _animationCatalog;
        private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;
        private int _candidateCursor;
        private int _codeCount;
        private int _animationCount;
        private bool _mappingCountsRead;
        private bool _nativeNamesRead;
        private const int AnimationCandidatesPerTick = 64;
        private const double AnimationMappingMillisecondsPerTick = 4.0;
        private static readonly object NativeNamesLock = new object();
        private static bool _nativeNamesInitialized;
        private static string[] _nativeActionNames;
        private static bool _nativeActionNamesRead;
        private static string _nativeActionNamesFailure;

        private sealed class ActionCandidate
        {
            internal readonly FieldInfo Field;
            internal readonly string Name;
            internal ActionCandidate(FieldInfo field) { Field = field; }
            internal ActionCandidate(string name) { Name = name; }
        }

        internal EditorCharacterPreview(GameEntity entity, GameEntity visualEntity, AgentVisuals visuals, string name, string skeletonName, MBActionSet actionSet)
        {
            Entity = entity; VisualEntity = visualEntity; _visuals = visuals; Name = name; SkeletonName = skeletonName; _actionSet = actionSet;
            PrepareAnimationCatalog();
        }
        // These two accessors read immutable copied data. No engine calls run
        // when the panel requests a page for the currently selected character.
        internal EditorResourceCatalog AnimationCatalog { get { return _animationCatalog; } }
        internal bool AllowsAnimation(int index)
        {
            return _animationCatalog.State == "ready" && index >= 0 && _compatibleAnimationIndices.Contains(index);
        }
        internal string[] CompatibleAnimationIds
        {
            get
            {
                DirectorResourceInfo[] values = _animationCatalog.All();
                string[] result = new string[values.Length];
                for (int i = 0; i < result.Length; ++i) result[i] = values[i].Id;
                return result;
            }
        }

        private void PrepareAnimationCatalog()
        {
            // Metadata and stock XML supply candidates only. Reading their
            // values, registered names and loaded action-set mapping is deferred
            // to the same real editor callback that created this preview.
            try
            {
                FieldInfo[] fields = typeof(ActionIndexCache).GetFields(BindingFlags.Public | BindingFlags.Static);
                if (fields.Length > 8192) throw new InvalidOperationException("公开动作字段数量超过安全上限。");
                foreach (FieldInfo field in fields)
                    if (field.FieldType == typeof(ActionIndexCache)) _actionCandidates.Add(new ActionCandidate(field));
                foreach (string name in GetNativeActionNames(out _nativeNamesRead))
                    _actionCandidates.Add(new ActionCandidate(name));
                if (_actionCandidates.Count > 16384) throw new InvalidOperationException("人物动作候选超出安全上限。");
                _animationCatalog = EditorResourceCatalog.Loading(_actionCandidates.Count, 0, "正在分批核对当前人物动作集，请等待动作目录准备完成。");
            }
            catch (Exception ex) { FailAnimationCatalog(ex.Message); }
        }

        internal void AdvanceAnimationCatalog()
        {
            if (_animationCatalog.State != "loading") return;
            try
            {
                if (Thread.CurrentThread.ManagedThreadId != _threadId)
                    throw new InvalidOperationException("人物动作映射只能在原编辑器回调线程读取。");
                if (_visuals == null) throw new InvalidOperationException("人物外观已释放，动作目录停止加载。");
                var watch = Stopwatch.StartNew();
                int currentCodeCount = MBAnimation.GetNumActionCodes();
                int currentAnimationCount = MBAnimation.GetNumAnimations();
                if (!_mappingCountsRead)
                {
                    if (!_actionSet.IsValid) throw new InvalidOperationException("人物动作集无效。");
                    _codeCount = currentCodeCount;
                    _animationCount = currentAnimationCount;
                    if (_codeCount < 0 || _codeCount > 100000 || _animationCount < 0 || _animationCount > 100000)
                        throw new InvalidOperationException("引擎动作或动画数量超过人物预览的安全范围。");
                    _mappingCountsRead = true;
                }
                else if (currentCodeCount != _codeCount || currentAnimationCount != _animationCount)
                    throw new InvalidOperationException("动作资源数量在核对期间发生变化，请重新创建人物以刷新动作目录。");
                int inspected = 0;
                // The time budget is checked between candidates; a single
                // native query cannot be interrupted safely. The hard count cap
                // also bounds work when the timer has coarse resolution.
                while (_candidateCursor < _actionCandidates.Count && inspected < AnimationCandidatesPerTick
                    && watch.Elapsed.TotalMilliseconds < AnimationMappingMillisecondsPerTick)
                {
                    ActionCandidate candidate = _actionCandidates[_candidateCursor++];
                    ++inspected;
                    MapAnimationCandidate(candidate);
                }
                if (_candidateCursor < _actionCandidates.Count)
                {
                    _animationCatalog = EditorResourceCatalog.Loading(_actionCandidates.Count, _candidateCursor,
                        "正在分批核对当前人物动作集：" + _candidateCursor + "/" + _actionCandidates.Count + "。完成后即可选择动作。");
                    return;
                }
                _animationCatalog = EditorResourceCatalog.From(_animationEntries, "ready",
                    "只列出当前人物动作集已确认匹配的动作；" + (_nativeNamesRead ? "已读取原版动作类型及公开动作代码。" : "原版动作文件不可用，目前仅枚举公开动作代码。") + "未登记的 Mod 动作未列入。",
                    _candidateCursor, _actionCandidates.Count);
                _actionCandidates.Clear();
                _seenActionCodes.Clear();
                _animationEntries.Clear();
            }
            catch (Exception ex) { FailAnimationCatalog(ex.Message); }
        }

        private void MapAnimationCandidate(ActionCandidate candidate)
        {
            ActionIndexCache code;
            if (candidate.Field != null)
            {
                // These public fields hold initialized action codes. Reading
                // the fields happens only inside the budgeted editor callback.
                code = (ActionIndexCache)candidate.Field.GetValue(null);
                if (code.Index < 0 || code.Index >= _codeCount || _seenActionCodes.Contains(code.Index)) return;
            }
            else
            {
                // Create(name) asserts when a name is unknown. Probe first and
                // never pass an unregistered name to the public constructor.
                int registeredIndex = MBAnimation.GetActionCodeWithName(candidate.Name);
                if (registeredIndex < 0 || registeredIndex >= _codeCount || _seenActionCodes.Contains(registeredIndex)) return;
                code = ActionIndexCache.Create(candidate.Name);
                if (code.Index != registeredIndex) return;
            }
            if (!_seenActionCodes.Add(code.Index)) return;
            if (_seenActionCodes.Count > 8192) throw new InvalidOperationException("人物动作映射超出安全上限。");
            if (!MBActionSet.CheckActionAnimationClipExists(_actionSet, in code)) return;
            int index = MBActionSet.GetAnimationIndexOfAction(_actionSet, in code);
            if (index < 0 || index >= _animationCount) return;
            string id = MBActionSet.GetActionAnimationName(_actionSet, in code);
            if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || HasControl(id)) return;
            // Accept a name as a resource ID only when the loaded animation
            // lookup confirms exactly the index from this character's set.
            if (MBAnimation.GetAnimationIndexWithName(id) != index) return;
            _compatibleAnimationIndices.Add(index);
            _animationEntries.Add(new DirectorResourceInfo { Kind = "animation", Id = id, Name = id,
                Category = "当前人物动作集已确认匹配", Skeleton = SkeletonName });
        }

        private void FailAnimationCatalog(string message)
        {
            _compatibleAnimationIndices.Clear();
            _seenActionCodes.Clear();
            _animationEntries.Clear();
            _actionCandidates.Clear();
            _animationCatalog = EditorResourceCatalog.Failed("人物动作目录不可用：" + message);
        }

        private static string[] GetNativeActionNames(out bool namesRead)
        {
            lock (NativeNamesLock)
            {
                if (!_nativeNamesInitialized)
                {
                    try { _nativeActionNames = ReadNativeActionNames(out _nativeActionNamesRead); }
                    catch (Exception ex) { _nativeActionNamesFailure = ex.Message; _nativeActionNames = new string[0]; }
                    finally { _nativeNamesInitialized = true; }
                }
                if (_nativeActionNamesFailure != null) throw new InvalidOperationException(_nativeActionNamesFailure);
                namesRead = _nativeActionNamesRead;
                return _nativeActionNames;
            }
        }

        private static string[] ReadNativeActionNames(out bool namesRead)
        {
            // Native supplies the complete stock action-type names. XML only
            // supplies candidates; the loaded engine/action-set mapping is the
            // final compatibility authority. This file parse runs once and
            // contains no engine registration probes or action-set queries.
            namesRead = false;
            try
            {
                string bin = FilePath.GetDirectoryName(typeof(MBEditor).Assembly.Location);
                string gameRoot = FilePath.GetDirectoryName(FilePath.GetDirectoryName(bin));
                string source = FilePath.Combine(gameRoot, "Modules", "Native", "ModuleData", "action_types.xml");
                if (!File.Exists(source)) return new string[0];
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    MaxCharactersInDocument = 8 * 1024 * 1024 };
                var names = new HashSet<string>(StringComparer.Ordinal);
                using (XmlReader reader = XmlReader.Create(source, settings))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType != XmlNodeType.Element || reader.Name != "action") continue;
                        string name = reader.GetAttribute("name");
                        if (string.IsNullOrWhiteSpace(name) || name == "act_none" || name.Length > 256 || HasControl(name)) continue;
                        if (!names.Add(name)) continue;
                        if (names.Count > 8192) throw new InvalidOperationException("原版动作类型超出安全上限。");
                    }
                }
                string[] result = new string[names.Count];
                names.CopyTo(result);
                Array.Sort(result, StringComparer.Ordinal);
                namesRead = true;
                return result;
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
            catch (XmlException) { return new string[0]; }
        }
        private static bool HasControl(string text) { foreach (char c in text) if (char.IsControl(c)) return true; return false; }
        internal Skeleton GetSkeleton()
        {
            if (Thread.CurrentThread.ManagedThreadId != _threadId) throw new InvalidOperationException("人物骨骼不能从非场景线程访问。");
            return _visuals == null ? null : _visuals.GetVisuals().GetSkeleton();
        }
        // Caller must first establish that its owned entity is still live in the
        // current scene. This resets visuals only; director owns entity removal.
        internal void ReleaseVisuals()
        {
            if (Thread.CurrentThread.ManagedThreadId != _threadId) throw new InvalidOperationException("人物外观不能从非场景线程释放。");
            AgentVisuals visuals = _visuals;
            _visuals = null;
            FailAnimationCatalog("人物外观已释放。");
            if (visuals == null) return;
            try { visuals.Reset(); }
            finally { ((NativeObject)visuals.GetVisuals()).ManualInvalidate(); }
        }
        internal void ForgetVisuals() { _visuals = null; FailAnimationCatalog("人物实体已不在当前场景中。"); }
    }
}
