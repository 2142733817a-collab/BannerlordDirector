using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TaleWorlds.MountAndBlade.View.Screens;

namespace BannerlordAnimationRender
{
    // A session belongs to one existing Mission. UI only reads copied snapshots
    // and queues copied commands; the official mission tick executes commands.
    public sealed partial class GameDirectorRuntime
    {
        private static readonly Dictionary<Mission, GameDirectorRuntime> Sessions = new Dictionary<Mission, GameDirectorRuntime>();
        private readonly Mission _mission;
        private readonly int _threadId;
        private readonly object _gate = new object();
        private readonly Queue<GameDirectorCommand> _commands = new Queue<GameDirectorCommand>();
        private readonly Dictionary<int, Actor> _actors = new Dictionary<int, Actor>();
        private readonly Dictionary<string, BasicCharacterObject> _characters = new Dictionary<string, BasicCharacterObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, ItemObject> _items = new Dictionary<string, ItemObject>(StringComparer.Ordinal);
        private readonly Dictionary<int, ActionMap> _actionMaps = new Dictionary<int, ActionMap>();
        private EditorResourceCatalog _catalog = EditorResourceCatalog.Loading(0, 0);
        private GameDirectorState _state = new GameDirectorState();
        private Dictionary<int, EditorResourceCatalog> _publishedActions = new Dictionary<int, EditorResourceCatalog>();
        private int _nextActorId = 1, _selectedActorId, _mapCursor;
        private bool _disposed, _suspended, _catalogBuilt;
        private string _status = "正在读取当前场景已加载的资源。";
        private GameDirectorCommand _pendingPlacement;
        private float _requestedTime = 1;
        private int _timeRequestId;
        private sealed class Actor
        {
            internal int Id;
            internal Agent Agent;
            internal string CharacterId, Name, ActionId;
            internal string[] EquipmentIds;
            internal GameDirectorCharacterAppearance CharacterAppearance;
            internal Route Route;
            internal bool LoopAction;
            internal bool Owned, HoldPosition;
            internal AgentControllerType OriginalController;
            internal float OriginalSpeedLimit = -1f;
            internal float ActionElapsed, ActionDuration, ActionSpeed = 1;
        }
        public static GameDirectorRuntime For(Mission mission)
        {
            if (mission == null) throw new ArgumentNullException("mission");
            GameDirectorRuntime session;
            lock (Sessions) { if (!Sessions.TryGetValue(mission, out session)) { session = new GameDirectorRuntime(mission); Sessions.Add(mission, session); } }
            session.AssertThread(); return session;
        }
        public static GameDirectorRuntime TryGet(Mission mission)
        {
            if (mission == null) return null;
            lock (Sessions) { GameDirectorRuntime session; return Sessions.TryGetValue(mission, out session) ? session : null; }
        }
        private GameDirectorRuntime(Mission mission) { _mission = mission; _threadId = Thread.CurrentThread.ManagedThreadId; }
        private void AssertThread() { if (Thread.CurrentThread.ManagedThreadId != _threadId) throw new InvalidOperationException("导演执行必须在当前 Mission 的主线程。 "); }
        private bool IsLive { get { return !_disposed && !_mission.MissionEnded && _mission.Scene != null; } }
        public string Enqueue(GameDirectorCommand command)
        {
            if (command == null) return "操作不能为空。";
            GameDirectorCommand copy;
            try { copy = command.Copy(); } catch (Exception ex) { return ex.Message; }
            lock (_gate) { if (_disposed) return "当前导演会话已结束。"; if (_commands.Count >= 128) return "操作队列已满，请稍后重试。"; _commands.Enqueue(copy); }
            return "已提交操作。";
        }
        public GameDirectorState ReadState() { lock (_gate) return _state.Copy(); }
        public GameDirectorResourcePage ReadResources(string kind, int offset, int limit, string search = null, int actorId = 0)
        {
            lock (_gate)
            {
                EditorResourceCatalog catalog = _catalog;
                if (kind == "action") { if (!_publishedActions.TryGetValue(actorId, out catalog)) catalog = EditorResourceCatalog.Failed("请先生成并选择人物，以读取与当前骨骼兼容的动作。"); }
                return new GameDirectorResourcePage { State = catalog.State, Message = catalog.Message, Revision = catalog.Revision,
                    Total = catalog.Count(kind, search), Offset = offset, Items = catalog.GetPage(kind, offset, limit, search) };
            }
        }
        public void Tick(float dt)
        {
            AssertThread(); if (!IsLive) return;
            // Queue draining always runs, including when the game time request is zero.
            if (!_catalogBuilt) BuildCatalog();
            for (int i = 0; i < 16; i++)
            {
                GameDirectorCommand command;
                lock (_gate) { if (_commands.Count == 0) break; command = _commands.Dequeue(); }
                try { Execute(command); } catch (Exception ex) { _status = "操作失败：" + ex.Message; }
            }
            ValidateGizmoOwnership();
            if (EditingPlaybackBlocked) _editHistory.Clear();
            AdvanceActionMaps();
            if (GameDirectorCommand.Finite(dt) && dt > 0)
            {
                foreach (Actor actor in _actors.Values.ToArray())
                {
                    if (!actor.Agent.IsActive()) { StopRoute(actor); StopAction(actor); continue; }
                    try { AdvanceActor(actor, Math.Min(dt, 10)); } catch (Exception ex) { StopRoute(actor); if (!string.IsNullOrEmpty(actor.ActionId)) StopAction(actor); _status = "人物执行已停止：" + ex.Message; }
                }
                AdvanceCameraPlan(Math.Min(dt, 10));
            }
            Publish();
        }
        private void Execute(GameDirectorCommand c)
        {
            PrepareGizmoForCommand(c);
            switch (c.Op)
            {
                case "cancel_tool": CancelGizmoDrag(); EndStudioCameraPreview(); _pendingPlacement = null; _battlePlacement = null; _placementOptions = null; _transformActorId = 0; break;
                case "focus_actor": FocusActor(c.ActorId); break;
                case "transform_actor": TransformActor(c); break;
                case "begin_move_actor": BeginTransformTool(c.ActorId, false); break;
                case "begin_rotate_actor": BeginTransformTool(c.ActorId, true); break;
                case "undo_edit": ApplyHistory(false); break;
                case "redo_edit": ApplyHistory(true); break;
                case "spawn_actor":
                    _battlePlacement = null; _placementOptions = null; _transformActorId = 0;
                    if (c.Position == null) { if (!_characters.ContainsKey(c.CharacterId ?? "")) throw new ArgumentException("人物资源尚未加载。"); _pendingPlacement = c; _status = "左键点击地面放置人物，Esc 取消。"; }
                    else SpawnActor(c.CharacterId, c.EquipmentIds, ToVec3(c.Position), c.CharacterAppearance); break;
                case "select_actor": var selected = RequireActor(c.ActorId); _selectedActorId = c.ActorId; if (_transformActorId > 0) _transformActorId = selected.Owned ? selected.Id : 0; _status = "已选择人物。"; break;
                case "remove_actor": RemoveActor(RequireActor(c.ActorId)); break;
                case "clear_actors": foreach (Actor actor in _actors.Values.ToArray()) RemoveActor(actor); _status = "已移除本会话创建的人物。"; break;
                case "play_action": PlayAction(RequireActor(c.ActorId), c.ActionId, c.Speed, c.Loop); break;
                case "stop_action": StopAction(RequireActor(c.ActorId)); break;
                case "start_route": _editHistory.Clear(); StartRoute(RequireActor(c.ActorId), c); break;
                case "stop_route": StopRoute(RequireActor(c.ActorId)); _status = "已停止人物路线。"; break;
                case "play_sound": PlaySound(c.SoundId, c.Position == null ? (Vec3?)null : ToVec3(c.Position)); break;
                case "stop_sounds": StopSounds(); _status = "已停止导演音频。"; break;
                case "set_camera": SetCamera(c); break;
                case "set_time_scale": SetTimeScale(c.TimeScale); break;
                case "suspend_director": SuspendDirector(_cameraScreen); break;
                case "resume_director": ResumeControl(); _status = "已恢复导演控制。"; break;
                case "save_plan": Publish(); SavePlan(c); break;
                case "load_plan": _editHistory.Clear(); LoadPlan(c.PlanName); break;
                default: if (c.Op != null && c.Op.StartsWith("studio_", StringComparison.Ordinal)) ExecuteStudio(c); else throw new ArgumentException("不支持的操作。 "); break;
            }
            // Release held actors only after the scenario accepts battle start.
            if (c.Op == "studio_battle_start") ReleaseAllActorPositionHolds();
        }
        private Actor RequireActor(int id) { Actor actor; if (!_actors.TryGetValue(id, out actor) || !actor.Agent.IsActive()) throw new ArgumentException("请先选择本会话中仍有效的人物。"); return actor; }
        private void SpawnActor(string id, string[] overrides, Vec3 position, GameDirectorCharacterAppearance appearance = null)
        {
            if (_actors.Count >= 64) throw new InvalidOperationException("单个导演会话最多64个人物。 ");
            position = ValidateSpawnPosition(position);
            BasicCharacterObject character; if (!_characters.TryGetValue(id ?? "", out character)) throw new ArgumentException("人物不在当前已加载资源中。");
            Equipment equipment = (character.FirstBattleEquipment ?? character.Equipment ?? new Equipment()).Clone();
            var slots = new[] { 5, 6, 7, 8, 9, 0, 1, 2, 3 };
            for (int i = 0; overrides != null && i < 9; i++)
            {
                string itemId = overrides[i]; if (string.IsNullOrEmpty(itemId)) continue;
                EquipmentIndex slot = (EquipmentIndex)slots[i];
                if (itemId == "__none__") { equipment[slot] = EquipmentElement.Invalid; continue; }
                ItemObject item; if (!_items.TryGetValue(itemId, out item) || !Equipment.IsItemFitsToSlot(slot, item)) throw new ArgumentException("装备不匹配所选槽位：" + itemId);
                equipment[slot] = new EquipmentElement(item);
            }
            equipment[EquipmentIndex.Horse] = EquipmentElement.Invalid; equipment[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
            GameDirectorCharacterAppearance body = appearance == null ? null : appearance.Copy();
            BodyProperties bodyProperties = body == null ? character.GetBodyProperties(equipment, 0) : GameDirectorCharacterBody.Restore(body);
            // BasicBattleAgentOrigin has no campaign party/casualty callbacks.
            // Never attach SimpleAgentOrigin to a saved lord or mutate its Equipment.
            Vec2 direction = new Vec2(0, 1);
            var build = new AgentBuildData(character).Equipment(equipment).FixedEquipment(true).NoHorses(true)
                .InitialPosition(in position).InitialDirection(in direction).Controller(AgentControllerType.None)
                .TroopOrigin(new BasicBattleAgentOrigin(character)).BodyProperties(bodyProperties)
                .ClothingColor1(character.Culture == null ? uint.MaxValue : character.Culture.Color)
                .ClothingColor2(character.Culture == null ? uint.MaxValue : character.Culture.Color2)
                .CanSpawnOutsideOfMissionBoundary(false);
            if (body != null) build.Age((int)body.Age).IsFemale(body.IsFemale).Race(body.Race).Monster(TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(body.Race));
            Agent agent = _mission.SpawnAgent(build);
            if (agent == null) throw new InvalidOperationException("引擎未能创建人物。 ");
            agent.SetMortalityState(Agent.MortalityState.Invulnerable);
            var actor = new Actor { Id = _nextActorId++, Agent = agent, Owned = true, OriginalController = AgentControllerType.None, CharacterId = id, Name = SafeName(character.Name.ToString(), id),
                CharacterAppearance = body,
                EquipmentIds = slots.Select(slot => equipment[(EquipmentIndex)slot].Item == null ? "__none__" : equipment[(EquipmentIndex)slot].Item.StringId).ToArray() };
            _actors.Add(actor.Id, actor); _selectedActorId = actor.Id; _pendingPlacement = null; ResumeControl();
            EnsureActionMap(agent.ActionSet); _status = "已生成独立摆拍人物；正在读取兼容动作。";
        }
        private void RemoveActor(Actor actor)
        {
            CancelGizmoDrag(); ReleaseActorPositionHold(actor);
            if (_transformActorId == actor.Id) _transformActorId = 0;
            StopRoute(actor);
            if (!actor.Owned && actor.Agent.IsActive() && !string.IsNullOrEmpty(actor.ActionId)) StopAction(actor);
            // Official FadeOut is the non-casualty removal path. Do not call Die,
            // KillAgentCheat, OnAgentDeleted, or any campaign hero death callback.
            if (actor.Owned && actor.Agent.IsActive()) actor.Agent.FadeOut(true, true);
            _actors.Remove(actor.Id); if (_selectedActorId == actor.Id) _selectedActorId = 0;
        }
        private void SetTimeScale(float value)
        {
            RemoveOwnTimeRequest(); _requestedTime = value;
            if (value < 1)
            {
                int candidate = 1847000000;
                float existing; while (_mission.GetRequestedTimeSpeed(candidate, out existing)) { if (++candidate >= 1847001024) throw new InvalidOperationException("无法分配导演时速请求。 "); }
                _timeRequestId = candidate; _mission.AddTimeSpeedRequest(new Mission.TimeSpeedRequest(value, candidate));
            }
            _status = "导演时速已更新。";
        }
        private void RemoveOwnTimeRequest() { if (_timeRequestId == 0) return; float value; if (_mission.GetRequestedTimeSpeed(_timeRequestId, out value)) _mission.RemoveTimeSpeedRequest(_timeRequestId); _timeRequestId = 0; }
        public void SuspendDirector(MissionScreen screen)
        {
            AssertThread(); if (_disposed) return;
            CancelGizmoDrag(); ReleaseAllActorPositionHolds();
            if (_filmCamera != null) { _cameraBank?.StopAll(); FinishFilm(); }
            _suspended = true; _pendingPlacement = null; _transformActorId = 0;
            _battlePlacement = null; _placementOptions = null;
            // Closing the UI also invalidates commands it queued earlier in this
            // frame, so a hidden old pause/camera command cannot reactivate control.
            lock (_gate) _commands.Clear();
            if (_mission.Scene != null && _mission.CurrentState != Mission.State.Over) foreach (Actor actor in _actors.Values) if (actor.Agent.IsActive() && actor.Route != null && !actor.Owned) StopRoute(actor);
            _scenarioLogic?.RestoreExistingEnvironment();
            foreach (Actor actor in _actors.Values) if (!actor.Owned && actor.Agent.IsActive() && !string.IsNullOrEmpty(actor.ActionId)) StopAction(actor);
            RemoveOwnTimeRequest(); _requestedTime = 1; StopSounds(); RestoreCamera(screen);
            _status = "已返回当前游戏；摆拍人物和计划保留。"; Publish();
        }
        private void ResumeControl()
        {
            _suspended = false;
            foreach (Actor actor in _actors.Values) if (actor.Route != null && actor.Route.Mode == "nav" && GameDirectorNpcControl.CanDirect(_mission, actor.Agent)) { actor.Agent.Controller = AgentControllerType.AI; actor.Route.TargetIssued = false; }
        }
        public void DisposeSession()
        {
            AssertThread(); if (_disposed) return;
            try { CancelGizmoDrag(); ReleaseAllActorPositionHolds(); }
            catch (Exception error) { SubModule.Log("Gizmo cleanup failed: " + error); }
            try
            {
                if (_filmCamera != null && IsLive && _mission.CurrentState != Mission.State.Over) FinishFilm();
                try { _cameraBank?.Dispose(); } catch (Exception error) { SubModule.Log("Recording cleanup failed: " + error); }
                _cameraBank = null; _armedRoutes.Clear(); _studioClock.Stop();
                try { RemoveOwnTimeRequest(); }
                finally
                {
                    if (_mission.Scene != null && _mission.CurrentState != Mission.State.Over)
                    {
                        try { StopSounds(); }
                        finally
                        {
                            try { RestoreCamera(_cameraScreen); }
                            finally { if (!_mission.MissionEnded) foreach (Actor actor in _actors.Values.ToArray()) try { RemoveActor(actor); } catch (Exception) { } }
                        }
                    }
                }
            }
            finally { try { ReleaseFinalCameraResources(); } catch (Exception error) { SubModule.Log("Camera resource cleanup failed: " + error); } lock (_gate) { _disposed = true; _commands.Clear(); _actors.Clear(); _sounds.Clear(); _publishedActions.Clear(); } lock (Sessions) Sessions.Remove(_mission); }
        }
        private void Publish()
        {
            bool editingPlaybackBlocked = EditingPlaybackBlocked;
            var actorData = new List<GameDirectorActorInfo>(); var maps = new Dictionary<int, EditorResourceCatalog>();
            foreach (Actor actor in _actors.Values)
            {
                if (!actor.Agent.IsActive()) continue;
                actorData.Add(new GameDirectorActorInfo { Id = actor.Id, Name = actor.Name, CharacterId = actor.CharacterId,
                    Position = FromVec3(actor.Agent.Position), EquipmentIds = (string[])actor.EquipmentIds.Clone(), CharacterAppearance = actor.CharacterAppearance == null ? null : actor.CharacterAppearance.Copy(), ActionId = actor.ActionId, RouteRunning = actor.Route != null, Owned = actor.Owned, HoldPosition = actor.HoldPosition, Yaw = CaptureTransform(actor).Yaw });
                ActionMap map = EnsureActionMap(actor.Agent.ActionSet); maps[actor.Id] = map.Catalog;
            }
            lock (_gate) { _publishedActions = maps; _state = new GameDirectorState { Actors = actorData.ToArray(), SelectedActorId = _selectedActorId, SelectedActorRevision = _selectedActorRevision,
                Status = _status, SceneTool = ActiveSceneTool, PendingSceneTool = HasPendingSceneTool, CanUndoEdit = _editHistory.CanUndo && !editingPlaybackBlocked, CanRedoEdit = _editHistory.CanRedo && !editingPlaybackBlocked, EditingPlaybackBlocked = editingPlaybackBlocked, TransformRevision = _transformRevision, PendingPlacement = _pendingPlacement != null, CameraMode = _cameraMode, DirectorSuspended = _suspended,
                TimeScale = _requestedTime, CatalogState = _catalog.State, CatalogMessage = _catalog.Message, CatalogRevision = _catalog.Revision,
                DraftPlanRevision = _draftRevision, DraftPathName = _draft == null ? null : _draft.PathName, DraftRouteMode = _draft == null ? null : _draft.RouteMode,
                DraftCameraMode = _draft == null ? null : _draft.CameraMode,
                DraftPoints = _draft == null || _draft.Points == null ? null : Array.ConvertAll(_draft.Points, p => (float[])p.Clone()),
                DraftSteps = _draft == null || _draft.Steps == null ? null : EditorRoutePlan.Validate(_draft.Steps) }; PublishStudio(_state); }
        }
        private static Vec3 ToVec3(float[] p) { return new Vec3(p[0], p[1], p[2]); }
        private Vec3 ValidateSpawnPosition(Vec3 position)
        {
            if (!Finite(position)) throw new ArgumentException("人物位置必须为有限坐标。 ");
            Vec3 minimum, maximum; _mission.Scene.GetSceneLimits(out minimum, out maximum);
            if (!Finite(minimum) || !Finite(maximum) || position.x < minimum.x || position.x > maximum.x || position.y < minimum.y || position.y > maximum.y)
                throw new ArgumentException("人物位置超出当前场景边界。 ");
            if (_mission.Boundaries.Count > 0 && !_mission.IsPositionInsideBoundaries(position.AsVec2)) throw new ArgumentException("人物位置超出当前 Mission 的可用范围。 ");
            var world = new WorldPosition(_mission.Scene, position); Vec3 ground = world.GetGroundVec3();
            if (!Finite(ground) || Math.Abs(ground.z - position.z) > 1.5f) throw new ArgumentException("人物位置不在可识别的地面附近。 ");
            return ground;
        }
        private static float[] FromVec3(Vec3 p) { return new[] { p.x, p.y, p.z }; }
        private static string SafeName(string name, string fallback) { string value = string.IsNullOrWhiteSpace(name) ? fallback : name; return value.Substring(0, Math.Min(value.Length, 256)); }
    }
}
