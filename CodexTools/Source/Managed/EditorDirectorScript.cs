using System;
using System.Collections.Generic;
using System.Threading;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // Add this script to one empty entity in the editor. No mission is created.
    public sealed class EditorDirectorScript : ScriptComponentBehavior, IDirectorExecutor
    {
        private sealed class OwnedObject
        {
            internal string Id, Name, Kind;
            internal GameEntity Entity;
            internal bool HasSkeleton, Owned;
            internal EditorCharacterPreview Character;
            internal EditorCharacterActorScript ActorScript;
            internal RouteState Route;
            internal string RouteMessage = "";
            internal AnimationState Animation;
            internal OriginalAnimation OriginalAnimation;
        }
        private sealed class RouteState {
            internal string PathName;
            internal int Version;
            internal float Length;
            internal Vec3 Scale;
            internal EditorRouteClock Clock;
            internal DirectorRouteStep[] Steps;
            internal float[] StartPercents;
            internal int StepIndex = -1;
        }
        private EditorAnimationCatalogReader _animationReader;
        private EditorCharacterComposer _composer;
        private int _characterCatalogCursor;
        private EditorResourceCatalog _pathCatalog;
        private sealed class AnimationState
        {
            internal float Elapsed, Duration, Speed;
            internal bool Loop;
        }
        private sealed class OriginalAnimation
        {
            internal UIntPtr SkeletonPointer;
            internal int Index;
            internal float Speed, Progress;
        }
        private readonly Dictionary<string, OwnedObject> _objects = new Dictionary<string, OwnedObject>();
        private readonly HashSet<UIntPtr> _liveEntities = new HashSet<UIntPtr>();
        private readonly Dictionary<UIntPtr, GameEntity> _liveObjects = new Dictionary<UIntPtr, GameEntity>();
        private const int MaxSceneEntities = 100000;
        private int _threadId;
        private UIntPtr _scenePointer;
        private bool _registered, _faulted;
        private SoundEvent _sound;
        private bool _cameraPlaying;
        private float _cameraElapsed, _cameraDuration, _cameraAppliedAlpha;
        private Vec3 _cameraDisplacement;

        protected override void OnEditorInit()
        {
            base.OnEditorInit();
            TryRegister();
        }

        private void TryRegister()
        {
            if (_faulted) return;
            int thread = Thread.CurrentThread.ManagedThreadId;
            if (_threadId != 0 && _threadId != thread)
            {
                EditorDirectorRuntime.Unregister(this, "场景脚本线程发生变化，已拒绝重新绑定。");
                _registered = false;
                _faulted = true;
                return;
            }
            try
            {
                Scene scene = Scene;
                if (scene == null || scene.Pointer == UIntPtr.Zero || !scene.IsEditorScene() || MBEditor._editorScene == null || MBEditor._editorScene.Pointer != scene.Pointer) return;
                if (_registered && _scenePointer != scene.Pointer)
                {
                    EditorDirectorRuntime.Unregister(this, "脚本重新初始化到另一场景，旧命令已撤销。");
                    _cameraPlaying = false;
                    StopSound();
                    _objects.Clear();
                    _liveEntities.Clear();
                    _liveObjects.Clear();
                }
                _threadId = thread;
                _scenePointer = scene.Pointer;
                EditorDirectorRuntime.Register(this, scene.GetName(), _threadId, _scenePointer.ToUInt64().ToString("X"));
                _registered = true;
            }
            catch (Exception)
            {
                EditorDirectorRuntime.Unregister(this, "脚本初始化失败，旧命令已撤销。");
                _registered = false;
                _faulted = true;
            }
        }

        protected override void OnEditorTick(float dt)
        {
            base.OnEditorTick(dt);
            if (_faulted) return;
            // Newly added scripts may reach their editor tick before an init
            // notification. Register only here on the actual scene callback.
            if (!_registered) TryRegister();
            if (!_registered) return;
            if (_threadId != Thread.CurrentThread.ManagedThreadId)
            {
                EditorDirectorRuntime.Unregister(this, "场景脚本线程发生变化，旧命令已撤销。");
                _registered = false;
                _faulted = true;
                return;
            }
            try
            {
                Scene scene = Scene;
                if (scene == null || scene.Pointer != _scenePointer || !GameEntity.IsValid || !scene.IsEditorScene() ||
                    MBEditor._editorScene == null || MBEditor._editorScene.Pointer != _scenePointer)
                {
                    EditorDirectorRuntime.Unregister(this, "当前编辑场景已改变，旧命令已撤销。");
                    _registered = false;
                    _faulted = true;
                    _cameraPlaying = false;
                    return;
                }
                if (_objects.Count > 0 || EditorCharacterActorScript.Candidates().Length > 0) RefreshLiveEntities(scene);
                else { _liveEntities.Clear(); _liveObjects.Clear(); }
                EditorDirectorBootstrap.ConfirmEditorThread(_threadId, _scenePointer);
                if (!EditorDirectorRuntime.Pump(this, _threadId, dt, this))
                {
                    _cameraPlaying = false;
                    ClearOwned(); // On a valid own scene tick, including shutdown.
                }
            }
            catch (Exception ex)
            {
                SubModule.Log("Director editor callback stopped: " + ex.GetType().Name + ": " + ex.Message);
                EditorDirectorRuntime.Unregister(this, "场景回调失败，旧命令已撤销。");
                _registered = false;
                _faulted = true;
                _cameraPlaying = false;
            }
        }

        protected override void OnRemoved(int removeReason)
        {
            EditorDirectorRuntime.Unregister(this, "编排脚本已移除，旧命令已撤销。");
            _registered = false;
            _faulted = true;
            _cameraPlaying = false;
            // HandleOnRemoved calls this before clearing the script's Scene.
            // Do not perform engine cleanup from a different thread.
            if (_threadId == Thread.CurrentThread.ManagedThreadId)
            {
                try
                {
                    Scene scene = Scene;
                    if (scene != null && scene.Pointer == _scenePointer) RefreshLiveEntities(scene);
                    else _liveEntities.Clear();
                    // Independent actor roots are cleaned without deleting other
                    // scene entities reentrantly in a host removal callback.
                    ClearOwned(removeEntities: false);
                }
                catch (Exception) { }
            }
            _objects.Clear();
            _sound = null;
            base.OnRemoved(removeReason);
        }

        public override TickRequirement GetTickRequirement() { return TickRequirement.None; }

        string IDirectorExecutor.Execute(DirectorCommand command)
        {
            switch (command.Action)
            {
                case "director_add_prefab": return AddPrefab(command.Asset);
                case "director_create_character": return CreateCharacter(command);
                case "director_play_route": return StartRoute(command);
                case "director_stop_route":
                    OwnedObject routeTarget = GetOwned(command.TargetId); routeTarget.Route = null; routeTarget.Animation = null;
                    StopAnimation(routeTarget); routeTarget.RouteMessage = "路线已就地停止。"; return routeTarget.RouteMessage;
                case "director_refresh_resources":
                    _animationReader = new EditorAnimationCatalogReader(); _pathCatalog = null;
                    if (_composer == null || _composer.Catalog.State == "failed") _composer = new EditorCharacterComposer();
                    return "已请求重新读取动作与当前场景路径目录。";
                case "director_add_mesh": return AddMesh(command.Asset);
                case "director_bind_entity": return BindEntity(command.Asset);
                case "director_play_animation": return PlayAnimation(command);
                case "director_stop_animation":
                    OwnedObject target = GetOwned(command.TargetId);
                    StopAnimation(target);
                    return target.Owned ? "目标动画已停止在当前位置。" : "已尝试恢复原实体通道 0 的动画索引、速度与进度；原控制脚本内部状态不保证恢复。";
                case "director_play_sound": return PlaySound(command.Asset);
                case "director_stop_sound": StopSound(); return "本 Mod 的声音已停止。";
                case "director_camera_play":
                    _cameraDisplacement = new Vec3(command.Dx, command.Dy, command.Dz);
                    _cameraDuration = command.Duration;
                    _cameraElapsed = _cameraAppliedAlpha = 0f;
                    _cameraPlaying = true;
                    return "已开始主编辑器视口的世界轴平移；请勿同时手动移动视口。";
                case "director_camera_stop": _cameraPlaying = false; return "镜头已就地停止。";
                case "director_clear": ClearOwned(); return "已清理本 Mod 的预览实体、声音和镜头运动。";
                default: throw new InvalidOperationException("未知的场景操作。");
            }
        }

        private void EnsureObjectCapacity()
        {
            if (_objects.Count >= 64) throw new InvalidOperationException("最多保留 64 个预览实体，请先清理。");
        }
        private MatrixFrame SpawnFrame()
        {
            return SpawnFrame("camera_ground");
        }
        private MatrixFrame SpawnFrame(string placement)
        {
            if (placement != "selected_anchor") return EditorCameraPlacement.GetFrame(Scene, placement);
            var selected = new List<GameEntity>(); Utilities.GetSelectedEntities(ref selected);
            if (selected.Count != 1) throw new InvalidOperationException("请在场景中选择一个对象，或把生成位置改为镜头正下方。");
            GameEntity anchor = selected[0];
            if (anchor == null || anchor.Pointer == UIntPtr.Zero || anchor.Scene == null || anchor.Scene.Pointer != _scenePointer)
                throw new InvalidOperationException("选中对象不属于当前关卡，未创建人物。");
            MatrixFrame source = anchor.GetGlobalFrame();
            float[] position = EditorSpawnPlacement.Beside(source.origin.x, source.origin.y, source.origin.z, source.rotation.s.x, source.rotation.s.y);
            MatrixFrame frame = MatrixFrame.Identity;
            frame.origin = new Vec3(position[0], position[1], position[2]);
            return frame;
        }
        private string CreateCharacter(DirectorCommand command) {
            EnsureObjectCapacity();
            if (_composer == null) throw new InvalidOperationException("人物目录尚未加载。");
            MatrixFrame frame = SpawnFrame(command.Placement);
            string[] equipment = command.Equipment ?? new string[9];
            SubModule.Log("Character create begin: placement=" + command.Placement + "; template=" + command.Asset);
            EditorCharacterActorScript actor;
            GameEntity root = _composer.CreateActorRoot(Scene, frame, command.Asset, equipment, out actor);
            OwnedObject owned = new OwnedObject { Id = Guid.NewGuid().ToString("N"), Kind = "character", Entity = root, Owned = true, ActorScript = actor };
            _objects.Add(owned.Id, owned);
            _liveEntities.Add(root.Pointer); _liveObjects[root.Pointer] = root;
            try {
                RebuildCharacter(owned);
                Utilities.SelectEntities(new List<GameEntity> { root });
                MBEditor.UpdateSceneTree(doNextFrame: true);
                SubModule.Log("Character create complete: target=" + owned.Id + "; skeleton=" + owned.Character.SkeletonName);
                return "已创建并选中人物；组件已自动绑定，骨骼匹配为 " + owned.Character.SkeletonName + "。点击人物即可选择，可用原版移动、旋转和复制工具。";
            } catch {
                try { try { if (owned.Character != null) owned.Character.ReleaseVisuals(); } finally { actor.Suppress(); root.Remove(0); _liveEntities.Remove(root.Pointer); _liveObjects.Remove(root.Pointer); _objects.Remove(owned.Id); } } catch (Exception) { }
                throw;
            }
        }
        private void RebuildCharacter(OwnedObject owned)
        {
            EditorCharacterPreview preview = _composer.Create(Scene, owned.Entity, owned.ActorScript.CharacterTemplate, owned.ActorScript.EquipmentIds());
            owned.Character = preview; owned.Name = preview.Name; owned.HasSkeleton = true;
            _liveEntities.Add(preview.VisualEntity.Pointer); _liveObjects[preview.VisualEntity.Pointer] = preview.VisualEntity;
        }
        private void AdoptCopiedCharacters()
        {
            if (_composer.Catalog.State != "ready") return;
            foreach (OwnedObject owned in _objects.Values)
                if (owned.Character != null && !IsLive(owned.Character.VisualEntity))
                { owned.Character.ForgetVisuals(); owned.Character = null; owned.HasSkeleton = false; owned.Animation = null; owned.Route = null; }
            foreach (EditorCharacterActorScript actor in EditorCharacterActorScript.Candidates())
            {
                if (actor.Suppressed) continue;
                GameEntity root;
                if (!_liveObjects.TryGetValue(actor.GameEntity.Pointer, out root)) continue;
                OwnedObject owned = null;
                foreach (OwnedObject value in _objects.Values) if (value.ActorScript == actor) { owned = value; break; }
                if (owned != null && owned.Character != null) continue;
                if (owned == null)
                {
                    if (_objects.Count >= 64) { actor.Suppress(); SubModule.Log("Copied actor refused: 64 actor limit reached."); continue; }
                    owned = new OwnedObject { Id = Guid.NewGuid().ToString("N"), Kind = "character", Entity = root, Owned = true, ActorScript = actor };
                    _objects.Add(owned.Id, owned);
                }
                try { RebuildCharacter(owned); MBEditor.UpdateSceneTree(doNextFrame: true); SubModule.Log("Character visual rebuilt after copy/undo: target=" + owned.Id); }
                catch (Exception ex)
                {
                    actor.Suppress(); owned.HasSkeleton = false; owned.Name = "人物重建失败";
                    owned.RouteMessage = "人物重建失败：" + ex.Message;
                    SubModule.Log("Copied character rebuild failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
        private Skeleton SkeletonOf(OwnedObject owned) { return owned.Character == null ? owned.Entity.Skeleton : owned.Character.GetSkeleton(); }
        private string StartRoute(DirectorCommand command) {
            OwnedObject owned = GetOwned(command.TargetId);
            if (!owned.Owned) throw new InvalidOperationException("路线首版只控制本 Mod 创建的预览对象，避免移动原场景实体。");
            Skeleton skeleton = SkeletonOf(owned);
            if (skeleton == null || !skeleton.IsValid) throw new InvalidOperationException("目标没有可播放动作的骨骼。");
            TaleWorlds.Engine.Path path = Scene.GetPathWithName(command.Path);
            if (path == null || path.NumberOfPoints < 2) throw new InvalidOperationException("请选择当前场景至少两点的原版 Path。");
            float length = path.GetTotalLength();
            if (!EditorDirectorRuntime.Finite(length) || length <= 0f) throw new InvalidOperationException("路径长度无效。");
            DirectorRouteStep[] steps = EditorRoutePlan.Validate(command.Steps);
            foreach (DirectorRouteStep step in steps) if (!string.IsNullOrEmpty(step.Animation)) {
                int index = MBAnimation.GetAnimationIndexWithName(step.Animation);
                if (owned.Character != null && !owned.Character.AllowsAnimation(index)) throw new InvalidOperationException("路线动作不匹配该人物：" + step.Animation);
                if (index < 0 || !EditorDirectorRuntime.Finite(MBAnimation.GetAnimationDuration(index)) || MBAnimation.GetAnimationDuration(index) <= 0f) throw new InvalidOperationException("路线中的动作不存在或时长无效：" + step.Animation);
            }
            owned.Animation = null;
            float[] starts = new float[steps.Length]; float previousEnd = 0f;
            for (int i = 0; i < steps.Length; i++) { starts[i] = previousEnd; if (steps[i].EndPercent >= 0f) previousEnd = steps[i].EndPercent; }
            owned.RouteMessage = "路线播放中。";
            owned.Route = new RouteState { Scale = owned.Entity.GetGlobalFrame().rotation.GetScaleVector(), PathName = command.Path, Version = path.GetVersion(), Length = length, Steps = steps, StartPercents = starts, Clock = new EditorRouteClock(steps) };
            UpdateRoute(owned, 0f);
            if (owned.Route == null) throw new InvalidOperationException(owned.RouteMessage);
            return "已开始原版路径 " + command.Path + " 的定时路线与动作计划。";
        }
        private void UpdateRoute(OwnedObject owned, float dt) {
            RouteState route = owned.Route;
            try {
                TaleWorlds.Engine.Path path = Scene.GetPathWithName(route.PathName);
                if (path == null || path.NumberOfPoints < 2 || path.GetVersion() != route.Version) throw new InvalidOperationException("播放期间路径被修改或移除，请停止后重新预览。");
                DirectorRouteSample sample = route.Clock.Advance(dt);
                DirectorRouteStep step = route.Steps[sample.StepIndex];
                if (route.StepIndex != sample.StepIndex) {
                    route.StepIndex = sample.StepIndex; owned.Animation = null;
                    if (!string.IsNullOrEmpty(step.Animation)) {
                        PlayAnimationOn(owned, step.Animation, 1f, step.Loop);
                    }
                }
                MatrixFrame pathFrame = path.GetFrameForDistance(route.Length * sample.Percent / 100f);
                MatrixFrame current = owned.Entity.GetGlobalFrame();
                // The original PathTracker rotates its path frame by PI for actors.
                bool reverse = step.EndPercent >= 0f && step.EndPercent < route.StartPercents[sample.StepIndex];
                pathFrame.rotation.RotateAboutUp(reverse ? 0f : (float)Math.PI);
                pathFrame.rotation.ApplyScaleLocal(in route.Scale);
                current.origin = pathFrame.origin; if (step.EndPercent >= 0f) current.rotation = pathFrame.rotation;
                owned.Entity.SetGlobalFrame(in current);
                if (owned.Animation != null) { owned.Animation.Elapsed = sample.StepElapsed; ApplyAnimationFrame(owned); }
                if (sample.Completed) { owned.Route = null; owned.Animation = null; owned.RouteMessage = "路线与定时动作已完成。"; }
            } catch (Exception ex) {
                owned.Route = null; owned.Animation = null;
                owned.RouteMessage = "路线已停止：" + ex.Message;
                SubModule.Log("Route preview stopped: " + ex.Message);
            }
        }
        private EditorResourceCatalog ReadPaths() {
            try {
                var entries = new List<DirectorResourceInfo>();
                foreach (TaleWorlds.Engine.Path path in Scene.GetPathsWithNamePrefix("")) {
                    if (path == null || path.NumberOfPoints < 2) continue;
                    string name = path.GetName();
                    if (!EditorDirectorRuntime.ValidAsset(name)) continue;
                    entries.Add(new DirectorResourceInfo { Kind = "path", Id = name, Name = name, Category = "原版手绘路径" });
                }
                return EditorResourceCatalog.From(entries, "ready", "当前场景原版路径；修改路径后点击刷新资源。" );
            } catch (Exception ex) { return EditorResourceCatalog.Failed("路径目录读取失败：" + ex.Message); }
        }
        private string AddPrefab(string asset)
        {
            EnsureObjectCapacity();
            if (!TaleWorlds.Engine.GameEntity.PrefabExists(asset)) throw new InvalidOperationException("找不到 prefab：" + asset);
            GameEntity entity = TaleWorlds.Engine.GameEntity.Instantiate(Scene, asset, callScriptCallbacks: false, createPhysics: false);
            return Adopt(entity, asset, "prefab", null);
        }
        private string AddMesh(string asset)
        {
            EnsureObjectCapacity();
            Mesh source = Mesh.GetFromResource(asset);
            if (source == null || !source.IsValid) throw new InvalidOperationException("找不到 mesh：" + asset);
            Mesh copy = source.CreateCopy();
            if (copy == null || !copy.IsValid) throw new InvalidOperationException("无法复制 mesh：" + asset);
            GameEntity entity = TaleWorlds.Engine.GameEntity.CreateEmpty(Scene, isModifiableFromEditor: false, createPhysics: false, callScriptCallbacks: false);
            return Adopt(entity, asset, "mesh", copy);
        }
        private string Adopt(GameEntity entity, string asset, string kind, Mesh mesh)
        {
            if (entity == null || entity.Pointer == UIntPtr.Zero) throw new InvalidOperationException("资源未生成有效预览实体。");
            OwnedObject owned = new OwnedObject { Id = Guid.NewGuid().ToString("N"), Name = asset, Kind = kind, Entity = entity, Owned = true };
            _objects.Add(owned.Id, owned); // Track ownership before a later setter can fail.
            try
            {
                entity.EntityFlags |= EntityFlags.DontSaveToScene;
                GameEntity.AddChild(entity.WeakEntity);
                _liveEntities.Add(entity.Pointer);
                entity.SetMobility(TaleWorlds.Engine.GameEntity.Mobility.Dynamic);
                if (mesh != null) entity.AddMesh(mesh);
                MatrixFrame frame = SpawnFrame();
                entity.SetGlobalFrame(in frame);
                owned.HasSkeleton = entity.Skeleton != null;
                bool ready = entity.CheckResources(addToQueue: true, checkFaceResources: false);
                return "已创建预览实体 " + owned.Id + (ready ? "。" : "，引擎资源仍在加载队列中。");
            }
            catch
            {
                try { entity.Remove(0); _objects.Remove(owned.Id); } catch (Exception) { }
                throw;
            }
        }
        private string BindEntity(string name)
        {
            EnsureObjectCapacity();
            List<GameEntity> entities = CollectCurrentEntities(Scene);
            GameEntity match = null;
            foreach (GameEntity entity in entities)
            {
                if (entity == null || entity.Pointer == UIntPtr.Zero || entity.Name != name) continue;
                if (match != null) throw new InvalidOperationException("场景中存在多个同名实体，请使用唯一名称。");
                match = entity;
            }
            if (match == null) throw new InvalidOperationException("当前场景中找不到实体：" + name);
            foreach (OwnedObject existing in _objects.Values)
                if (existing.Entity != null && existing.Entity.Pointer == match.Pointer) throw new InvalidOperationException("该实体已经绑定。");
            OwnedObject target = new OwnedObject { Id = Guid.NewGuid().ToString("N"), Name = name, Kind = "scene_entity", Entity = match, Owned = false, HasSkeleton = match.Skeleton != null };
            _objects.Add(target.Id, target);
            _liveEntities.Add(match.Pointer);
            return "已绑定原场景实体 " + target.Id + "；清理不会删除它。播放会控制通道 0，停止仅尽力恢复该通道，不能恢复原脚本内部状态。";
        }
        private OwnedObject GetOwned(string id)
        {
            OwnedObject owned;
            if (!_objects.TryGetValue(id, out owned) || !IsLive(owned.Entity))
                throw new InvalidOperationException("目标实体不属于本 Mod 或已移除。");
            return owned;
        }
        private string PlayAnimation(DirectorCommand command)
        {
            OwnedObject owned = GetOwned(command.TargetId);
            Skeleton skeleton = SkeletonOf(owned);
            if (skeleton == null || !skeleton.IsValid) throw new InvalidOperationException("目标 prefab 没有可播放动画的骨骼。");
            owned.Route = null;
            return PlayAnimationOn(owned, command.Asset, command.Speed, command.Loop);
        }
        private string PlayAnimationOn(OwnedObject owned, string asset, float speed, bool loop) {
            Skeleton skeleton = SkeletonOf(owned);
            int animation = MBAnimation.GetAnimationIndexWithName(asset);
            if (animation < 0) throw new InvalidOperationException("找不到动画：" + asset);
            if (owned.Character != null && !owned.Character.AllowsAnimation(animation)) throw new InvalidOperationException("所选动作不属于该人物的动作集，请选择匹配人物的动作。");
            float duration = MBAnimation.GetAnimationDuration(animation);
            if (!EditorDirectorRuntime.Finite(duration) || duration <= 0f) throw new InvalidOperationException("动画时长无效。");
            if (!owned.Owned && owned.OriginalAnimation == null)
            {
                float originalSpeed = skeleton.GetAnimationSpeedAtChannel(0);
                float progress = skeleton.GetAnimationParameterAtChannel(0);
                int originalIndex = skeleton.GetAnimationIndexAtChannel(0);
                if (!EditorDirectorRuntime.Finite(originalSpeed) || !EditorDirectorRuntime.Finite(progress) || progress < 0f || progress > 1f)
                    throw new InvalidOperationException("原实体的动画通道状态无法安全保存，未改变它。");
                if (originalIndex < 0) throw new InvalidOperationException("原实体通道 0 没有可恢复的动画，首版未改变它；请使用带骨骼的预览 prefab。");
                owned.OriginalAnimation = new OriginalAnimation { SkeletonPointer = skeleton.Pointer, Index = originalIndex, Speed = originalSpeed, Progress = progress };
            }
            // Use a single explicit clock for these owned, script-free previews.
            // Speed zero stops native auto-advance; progress is set in our tick.
            if (owned.Character != null) skeleton.Freeze(false);
            skeleton.SetAnimationAtChannel(animation, 0, 0f, 0f, 0f);
            owned.Animation = new AnimationState { Duration = duration, Speed = speed, Loop = loop };
            return "已应用骨骼动画：" + asset + (owned.Character != null ? "，已确认匹配该人物。" : "。请确认动作匹配目标骨骼，名称存在不等于兼容性验证。");
        }
        private void StopAnimation(OwnedObject owned)
        {
            owned.Route = null; owned.Animation = null;
            if (!IsLive(owned.Entity)) return;
            Skeleton skeleton = SkeletonOf(owned);
            if (skeleton == null || !skeleton.IsValid) return;
            OriginalAnimation original = owned.OriginalAnimation;
            if (!owned.Owned && original != null)
            {
                if (skeleton.Pointer != original.SkeletonPointer) throw new InvalidOperationException("原实体骨骼已改变，无法恢复旧通道状态。");
                skeleton.SetAnimationAtChannel(original.Index, 0, original.Speed, 0f, original.Progress);
                if (original.Index >= 0) skeleton.SetAnimationParameterAtChannel(0, original.Progress);
                owned.OriginalAnimation = null;
            }
            else if (owned.Owned) skeleton.SetAnimationSpeedAtChannel(0, 0f);
        }
        private string PlaySound(string asset)
        {
            int eventId = SoundEvent.GetEventIdFromString(asset);
            if (eventId < 0) throw new InvalidOperationException("找不到声音事件：" + asset);
            StopSound();
            SoundEvent sound = SoundEvent.CreateEvent(eventId, Scene);
            if (sound == null || !sound.IsValid) throw new InvalidOperationException("声音事件未创建成功。");
            _sound = sound;
            if (!sound.PlayInPosition(GameEntity.GetGlobalFrame().origin))
            {
                StopSound();
                throw new InvalidOperationException("引擎未接受声音播放。");
            }
            return "已开始声音事件：" + asset;
        }
        private void StopSound()
        {
            SoundEvent sound = _sound;
            _sound = null;
            if (sound == null) return;
            try { if (sound.IsValid) sound.Stop(); }
            finally { sound.Release(); }
        }
        private void ClearOwned(bool removeEntities = true)
        {
            _cameraPlaying = false;
            string firstError = null;
            try { StopSound(); } catch (Exception ex) { firstError = ex.Message; }
            List<string> removed = new List<string>();
            foreach (OwnedObject owned in _objects.Values)
            {
                owned.Animation = null;
                try
                {
                    if (IsLive(owned.Entity))
                    {
                        if (owned.Owned)
                        {
                            if (owned.ActorScript != null) owned.ActorScript.Suppress();
                            try { if (owned.Character != null) owned.Character.ReleaseVisuals(); }
                            finally { if (removeEntities) { owned.Entity.Remove(0); _liveEntities.Remove(owned.Entity.Pointer); } }
                        }
                        else StopAnimation(owned);
                    }
                    removed.Add(owned.Id);
                }
                catch (Exception ex) { if (firstError == null) firstError = ex.Message; }
            }
            foreach (string id in removed) { if (_objects[id].Character != null) _objects[id].Character.ForgetVisuals(); _objects.Remove(id); }
            if (firstError != null) throw new InvalidOperationException("部分预览清理失败：" + firstError);
        }

        void IDirectorExecutor.Advance(float dt)
        {
            if (_animationReader == null) _animationReader = new EditorAnimationCatalogReader();
            _animationReader.Advance();
            if (_composer == null) _composer = new EditorCharacterComposer();
            _composer.Advance();
            AdoptCopiedCharacters();
            if (_pathCatalog == null) _pathCatalog = ReadPaths();
            var pendingCatalogs = new List<EditorCharacterPreview>();
            foreach (OwnedObject owned in _objects.Values)
                if (owned.Character != null && IsLive(owned.Entity) && owned.Character.AnimationCatalog.State == "loading") pendingCatalogs.Add(owned.Character);
            if (pendingCatalogs.Count > 0) {
                _characterCatalogCursor %= pendingCatalogs.Count;
                pendingCatalogs[_characterCatalogCursor].AdvanceAnimationCatalog();
                _characterCatalogCursor = (_characterCatalogCursor + 1) % pendingCatalogs.Count;
            }
            foreach (OwnedObject owned in _objects.Values)
            {
                if (owned.Route != null) { if (IsLive(owned.Entity)) UpdateRoute(owned, dt); else owned.Route = null; continue; }
                AnimationState animation = owned.Animation;
                if (animation == null) continue;
                if (!IsLive(owned.Entity)) { owned.Animation = null; continue; }
                Skeleton skeleton = SkeletonOf(owned);
                if (skeleton == null || !skeleton.IsValid) { owned.Animation = null; continue; }
                animation.Elapsed += dt * animation.Speed;
                ApplyAnimationFrame(owned);
            }
            if (!_cameraPlaying) return;
            _cameraElapsed = Math.Min(_cameraDuration, _cameraElapsed + dt);
            float t = _cameraElapsed / _cameraDuration;
            float eased = t * t * (3f - 2f * t);
            MBEditor.ApplyDeltaToEditorCamera(_cameraDisplacement * (eased - _cameraAppliedAlpha));
            _cameraAppliedAlpha = eased;
            if (t >= 1f) _cameraPlaying = false;
        }
        private void ApplyAnimationFrame(OwnedObject owned) {
            AnimationState animation = owned.Animation; Skeleton skeleton = SkeletonOf(owned);
            if (animation == null || skeleton == null || !skeleton.IsValid) return;
            float progress = animation.Elapsed / animation.Duration;
            if (animation.Loop) progress -= (float)Math.Floor(progress);
            else if (progress >= 1f) { progress = 1f; owned.Animation = null; }
            skeleton.SetAnimationParameterAtChannel(0, progress);
            skeleton.TickAnimationsAndForceUpdate(0f, owned.Entity.GetGlobalFrame(), false);
        }
        DirectorPublishedState IDirectorExecutor.Capture()
        {
            var targetCatalogs = new Dictionary<string, EditorResourceCatalog>();
            foreach (OwnedObject target in _objects.Values) if (target.Character != null && IsLive(target.Entity)) targetCatalogs[target.Id] = target.Character.AnimationCatalog;
            List<DirectorObjectInfo> objects = new List<DirectorObjectInfo>();
            foreach (OwnedObject owned in _objects.Values)
                if (IsLive(owned.Entity)) objects.Add(new DirectorObjectInfo { Id = owned.Id, Name = owned.Name, Kind = owned.Kind, HasSkeleton = owned.HasSkeleton, Owned = owned.Owned, RoutePlaying = owned.Route != null, RouteMessage = owned.RouteMessage });
            return new DirectorPublishedState { SelectedObjectId = ReadSelectedObject(), TargetAnimationCatalogs = targetCatalogs, AnimationCatalog = _animationReader == null ? null : _animationReader.Snapshot, CharacterCatalog = _composer == null ? null : _composer.Catalog, PathCatalog = _pathCatalog, Objects = objects.ToArray(), CameraPlaying = _cameraPlaying, SoundPlaying = _sound != null && _sound.IsValid && _sound.IsPlaying() };
        }
        private string ReadSelectedObject()
        {
            if (_objects.Count == 0) return "";
            var selected = new List<GameEntity>(); Utilities.GetSelectedEntities(ref selected);
            if (selected.Count != 1) return "";
            GameEntity current = selected[0];
            for (int depth = 0; depth < 128 && IsLive(current); ++depth)
            {
                foreach (OwnedObject owned in _objects.Values)
                    if (owned.Entity.Pointer == current.Pointer)
                    {
                        if (owned.ActorScript != null && selected[0].Pointer != current.Pointer)
                            Utilities.SelectEntities(new List<GameEntity> { current });
                        return owned.Id;
                    }
                current = current.Parent;
            }
            return "";
        }
        private void RefreshLiveEntities(Scene scene)
        {
            List<GameEntity> entities = CollectCurrentEntities(scene);
            _liveEntities.Clear();
            _liveObjects.Clear();
            foreach (GameEntity entity in entities)
                if (entity != null && entity.Pointer != UIntPtr.Zero) { _liveEntities.Add(entity.Pointer); _liveObjects[entity.Pointer] = entity; }
            List<string> stale = new List<string>();
            foreach (OwnedObject owned in _objects.Values)
                if (!IsLive(owned.Entity)) stale.Add(owned.Id);
            foreach (string id in stale) { if (_objects[id].Character != null) _objects[id].Character.ForgetVisuals(); _objects.Remove(id); }
        }
        private bool IsLive(GameEntity entity)
        {
            return entity != null && entity.Pointer != UIntPtr.Zero && _liveEntities.Contains(entity.Pointer);
        }
        internal static List<GameEntity> CollectCurrentEntities(Scene scene)
        {
            // The managed GetEntities wrapper does not document whether its
            // native array includes children. Traverse the public hierarchy so
            // our director-owned children cannot be mistaken for stale objects.
            List<GameEntity> roots = new List<GameEntity>();
            scene.GetEntities(ref roots);
            if (roots.Count > MaxSceneEntities) throw new InvalidOperationException("场景实体数超过首版安全扫描上限。");
            Queue<GameEntity> pending = new Queue<GameEntity>(roots);
            HashSet<UIntPtr> seen = new HashSet<UIntPtr>();
            List<GameEntity> result = new List<GameEntity>();
            int visits = 0;
            while (pending.Count > 0)
            {
                if (++visits > MaxSceneEntities * 4) throw new InvalidOperationException("场景层级遍历超过安全上限。");
                GameEntity entity = pending.Dequeue();
                if (entity == null || entity.Pointer == UIntPtr.Zero || !seen.Add(entity.Pointer)) continue;
                if (seen.Count > MaxSceneEntities) throw new InvalidOperationException("场景实体数超过首版安全扫描上限。");
                result.Add(entity);
                int childCount = entity.ChildCount;
                if (childCount < 0 || childCount > MaxSceneEntities || pending.Count + childCount > MaxSceneEntities * 2)
                    throw new InvalidOperationException("场景子实体数超过安全上限。");
                for (int i = 0; i < childCount; i++) pending.Enqueue(entity.GetChild(i));
            }
            return result;
        }
    }
}
