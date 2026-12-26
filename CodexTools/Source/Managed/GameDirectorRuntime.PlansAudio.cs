using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private readonly List<SoundEvent> _sounds = new List<SoundEvent>();
        private GameDirectorCommand _draft;
        private string _draftRevision;
        [DataContract] private sealed class SavedPlan
        {
            [DataMember] public int Version;
            [DataMember] public string Scene;
            [DataMember] public GameDirectorActorInfo[] Actors;
            [DataMember] public GameDirectorCommand Draft;
            [DataMember] public GameDirectorCameraDefinition[] Cameras;
            [DataMember] public SavedRouteTrigger[] RouteTriggers;
        }
        [DataContract] private sealed class SavedRouteTrigger { [DataMember] public GameDirectorCommand Command; [DataMember] public GameDirectorCameraDefinition Definition; }
        private void PlaySound(string id, Vec3? position)
        {
            _sounds.Add(StartNativeSound(id, position));
            _status = "已播放音频事件。";
        }
        private SoundEvent StartNativeSound(string id, Vec3? position)
        {
            if (!_soundNames.Contains(id ?? "")) throw new ArgumentException("音频不在当前启用模块目录中。 ");
            if (_sounds.Count >= 32) throw new InvalidOperationException("最多同时创建32个导演音频事件；请先停止音频。 ");
            int eventId = SoundEvent.GetEventIdFromString(id);
            if (eventId < 0 || eventId >= SoundEvent.GetTotalEventCount()) throw new InvalidOperationException("当前游戏音频库未加载此事件。 ");
            SoundEvent sound = SoundEvent.CreateEvent(eventId, _mission.Scene);
            if (sound == null || !sound.IsValid) throw new InvalidOperationException("音频事件创建失败。 ");
            if (!(position.HasValue ? sound.PlayInPosition(position.Value) : sound.Play())) { sound.Stop(); throw new InvalidOperationException("音频事件无法播放。 "); }
            return sound;
        }
        private void StopSounds()
        {
            // Official Stop invalidates the wrapper ID and stops the native event.
            // Do not follow it with Release(-1), or stop unrelated mission sounds.
            foreach (SoundEvent sound in _sounds) try { if (sound.IsValid) sound.Stop(); } catch (Exception) { }
            _sounds.Clear();
        }
        public static string PlansDirectory { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mount and Blade II Bannerlord", "AnimationDirector", "Plans"); } }
        private static string PlanPath(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || name.Any(c => !(char.IsLetterOrDigit(c) || c == '_' || c == '-'))) throw new ArgumentException("计划名称只允许文字、数字、下划线和短横线。 ");
            string root = System.IO.Path.GetFullPath(PlansDirectory); string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, name + ".json"));
            if (!path.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("计划路径无效。 ");
            if (Directory.Exists(root) && (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("计划目录不能为链接目录。 ");
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("计划文件不能为链接文件。 ");
            return path;
        }
        private void SavePlan(GameDirectorCommand command)
        {
            string path = PlanPath(command.PlanName); GameDirectorCommand draft = command.Copy();
            // Saving a draft never starts a route or changes a camera.
            _draft = draft; _draftRevision = Guid.NewGuid().ToString("N"); Publish();
            var cameras = _cameraBank == null ? new GameDirectorCameraDefinition[0] : _cameraBank.Definitions;
            var ownedIds = new HashSet<int>(_actors.Values.Where(a => a.Owned).Select(a => a.Id));
            if ((draft.ActorId != 0 && !ownedIds.Contains(draft.ActorId)) || cameras.Any(c => (c.ActorId != 0 && !ownedIds.Contains(c.ActorId)) || (c.TriggerActorId != 0 && !ownedIds.Contains(c.TriggerActorId))) || _armedRoutes.Any(r => !ownedIds.Contains(r.Command.ActorId) || (r.Definition.TriggerActorId != 0 && !ownedIds.Contains(r.Definition.TriggerActorId))))
                throw new InvalidOperationException("原场景 NPC 身份不会写入独立计划。请改选新建人物后保存；原 NPC 仍可在当前场景跟随和拍摄。");
            var plan = new SavedPlan { Version = 2, Scene = _mission.SceneName, Actors = ReadState().Actors.Where(a => ownedIds.Contains(a.Id)).ToArray(), Draft = draft,
                Cameras = cameras, RouteTriggers = _armedRoutes.Select(r => new SavedRouteTrigger { Command = r.Command.Copy(), Definition = r.Definition.Copy() }).ToArray() };
            var serializer = new DataContractJsonSerializer(typeof(SavedPlan));
            Directory.CreateDirectory(PlansDirectory); string temporary = path + ".tmp";
            if (File.Exists(temporary) && (File.GetAttributes(temporary) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("计划临时文件不能为链接文件。 ");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None)) serializer.WriteObject(stream, plan);
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            _status = "计划已保存：" + path;
        }
        private void LoadPlan(string name)
        {
            string path = PlanPath(name); if (!File.Exists(path) || new FileInfo(path).Length > 2 * 1024 * 1024) throw new ArgumentException("计划文件不存在或超过2MB。 ");
            SavedPlan plan;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) plan = (SavedPlan)new DataContractJsonSerializer(typeof(SavedPlan)).ReadObject(stream);
            if (plan == null || (plan.Version != 1 && plan.Version != 2) || plan.Scene != _mission.SceneName || plan.Actors == null || plan.Actors.Length > 64) throw new ArgumentException("计划版本、场景或人物数量不匹配。 ");
            if (_cameraBank != null && (_cameraBank.IsRecording || _cameraBank.IsArmed)) throw new InvalidOperationException("请先停止全部录像，再载入计划。");
            GameDirectorCommand draft = plan.Draft == null ? null : plan.Draft.Copy();
            var savedIds = new HashSet<int>();
            // Validate every resource before changing the current actors. Create
            // replacements first; a failed creation keeps the old actors intact.
            foreach (var actor in plan.Actors)
            {
                if (actor == null || !_characters.ContainsKey(actor.CharacterId ?? "")) throw new ArgumentException("计划人物不在当前已加载资源中。 ");
                if (actor.Id <= 0 || !savedIds.Add(actor.Id)) throw new ArgumentException("计划人物编号必须为不重复的正整数。 ");
                if (!GameDirectorCommand.Finite(actor.Yaw) || Math.Abs(actor.Yaw) > 36000) throw new ArgumentException("计划人物朝向超出有效范围。");
                if (actor.CharacterAppearance != null) GameDirectorCharacterBody.Restore(actor.CharacterAppearance);
                if (actor.HoldPosition) ValidateAuthoredPosition(ToVec3(GameDirectorCommand.CopyPosition(actor.Position, false)));
                else ValidateSpawnPosition(ToVec3(GameDirectorCommand.CopyPosition(actor.Position, false)));
                if (actor.EquipmentIds == null || actor.EquipmentIds.Length != 9) throw new ArgumentException("计划装备槽位无效。 ");
                int[] slots = { 5, 6, 7, 8, 9, 0, 1, 2, 3 };
                for (int i = 0; i < 9; i++) { string id = actor.EquipmentIds[i]; ItemObject item;
                    if (!string.IsNullOrEmpty(id) && id != "__none__" && (!_items.TryGetValue(id, out item) || !Equipment.IsItemFitsToSlot((EquipmentIndex)slots[i], item))) throw new ArgumentException("计划装备不存在或不匹配。 "); }
            }
            if (draft != null && draft.ActorId != 0 && !savedIds.Contains(draft.ActorId)) throw new ArgumentException("计划草稿引用的人物不存在。 ");
            var cameras = plan.Cameras ?? new GameDirectorCameraDefinition[0];
            if (cameras.Length > 8 || cameras.Any(c => c == null)) throw new ArgumentException("计划镜头无效，最多可保存 8 个镜头。");
            foreach (var camera in cameras) { camera.Validate(); if ((camera.ActorId != 0 && !savedIds.Contains(camera.ActorId)) || (camera.TriggerActorId != 0 && !savedIds.Contains(camera.TriggerActorId))) throw new ArgumentException("计划镜头引用人物不存在。"); }
            var triggers = plan.RouteTriggers ?? new SavedRouteTrigger[0];
            if (triggers.Length > 64) throw new ArgumentException("计划触发路线数量超限。");
            foreach (var trigger in triggers) { if (trigger == null || trigger.Command == null || trigger.Definition == null) throw new ArgumentException("触发路线无效。"); trigger.Command = trigger.Command.Copy(); trigger.Definition.Validate(); if (!savedIds.Contains(trigger.Command.ActorId) || (trigger.Definition.ActorId != 0 && !savedIds.Contains(trigger.Definition.ActorId)) || (trigger.Definition.TriggerActorId != 0 && !savedIds.Contains(trigger.Definition.TriggerActorId))) throw new ArgumentException("触发路线引用人物不存在。"); PrepareRoute(trigger.Command, ToVec3(plan.Actors.First(a => a.Id == trigger.Command.ActorId).Position)); }
            if (cameras.Length > 0 && !GameDirectorProjectStorage.OutputConfirmed) throw new InvalidOperationException("请先确认视频存放位置。");
            if (draft != null && (!string.IsNullOrEmpty(draft.PathName) || draft.Points != null)) PrepareRoute(draft, plan.Actors.Length == 0 ? _mission.GetCameraFrame().origin : ToVec3(plan.Actors[0].Position));
            if (_actors.Count + plan.Actors.Length > 64) throw new InvalidOperationException("安全载入需要临时创建替换人物；当前与计划合计超过64，请先明确清除当前摆拍人物。 ");
            Actor[] previous = _actors.Values.ToArray(); var staged = new List<Actor>(); var ids = new Dictionary<int, int>();
            GameDirectorCameraBank stagedBank = null; var stagedTriggers = new List<ArmedRoute>();
            try
            {
                foreach (var saved in plan.Actors) { SpawnActor(saved.CharacterId, saved.EquipmentIds, saved.HoldPosition ? GroundForLoadedActor(saved.Position) : ToVec3(saved.Position), saved.CharacterAppearance); Actor actor = _actors[_selectedActorId]; staged.Add(actor); ApplyTransformSnapshot(actor, new GameDirectorTransformSnapshot { ActorId = actor.Id, X = saved.Position[0], Y = saved.Position[1], Z = saved.Position[2], Yaw = saved.Yaw, HoldPosition = saved.HoldPosition }); ids[saved.Id] = actor.Id; }
                if (cameras.Length > 0) stagedBank = new GameDirectorCameraBank(_mission, ResolveStudioActor, GameDirectorProjectStorage.VideoDirectory);
                foreach (var saved in cameras) { var camera = saved.Copy(); if (camera.ActorId != 0) camera.ActorId = ids[camera.ActorId]; if (camera.TriggerActorId != 0) camera.TriggerActorId = ids[camera.TriggerActorId]; stagedBank.Add(camera); }
                foreach (var saved in triggers) { var route = saved.Command.Copy(); route.ActorId = ids[route.ActorId]; var definition = saved.Definition.Copy(); if (definition.ActorId != 0) definition.ActorId = ids[definition.ActorId]; if (definition.TriggerActorId != 0) definition.TriggerActorId = ids[definition.TriggerActorId]; stagedTriggers.Add(new ArmedRoute { Command = route, Definition = definition }); }
            }
            catch { stagedBank?.Dispose(); foreach (Actor actor in staged) RemoveActor(actor); throw; }
            foreach (Actor actor in previous) RemoveActor(actor);
            try { _cameraBank?.Dispose(); } catch (Exception error) { SubModule.Log("Previous camera plan cleanup failed: " + error); }
            _cameraBank = stagedBank; _lastCreatedCameraId = 0; _armedRoutes.Clear(); _armedRoutes.AddRange(stagedTriggers); _studioClock.Stop();
            if (draft != null) { int mapped; if (ids.TryGetValue(draft.ActorId, out mapped)) draft.ActorId = mapped; _selectedActorId = draft.ActorId; }
            _draft = draft; _draftRevision = Guid.NewGuid().ToString("N"); _status = "已恢复计划人物和路线草稿；点击播放开始执行。";
        }
    }
}
