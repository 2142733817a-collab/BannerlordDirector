using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BannerlordAnimationRender
{
    // This core deliberately has no game references. A panel callback may read
    // snapshots or enqueue values; only the scene callback can call Pump.
    public static class EditorDirectorRuntime
    {
        public const int QueueLimit = 64;
        public const int CommandsPerTick = 4;
        public const int HistoryLimit = 16;
        private static readonly object Sync = new object();
        private static readonly object DispatchSync = new object();
        private static readonly Dictionary<object, Registration> Owners = new Dictionary<object, Registration>();
        private static readonly Queue<Pending> Queue = new Queue<Pending>();
        private static readonly List<DirectorCommandStatus> History = new List<DirectorCommandStatus>();
        private static EditorResourceCatalog _animationCatalog, _characterCatalog, _pathCatalog;
        private static Dictionary<string, EditorResourceCatalog> _targetCatalogs = new Dictionary<string, EditorResourceCatalog>();
        private static long _epoch;
        private static bool _accepting = true;
        private static DirectorSnapshot _snapshot = Disconnected("打开关卡后自动连接；选择人物与装备即可创建。");

        private sealed class Registration
        {
            internal string SceneName;
            internal string SceneToken;
            internal int ThreadId;
        }
        private sealed class Pending
        {
            internal DirectorCommand Command;
            internal object Owner;
            internal long Epoch;
        }

        internal static void Register(object owner, string sceneName, int threadId, string sceneToken = null)
        {
            if (owner == null) throw new ArgumentNullException("owner");
            lock (DispatchSync)
            lock (Sync)
            {
                if (!_accepting) return;
                Registration existing;
                if (Owners.TryGetValue(owner, out existing) && existing.SceneName == Bound(sceneName, 256) && existing.ThreadId == threadId && existing.SceneToken == sceneToken) return;
                InvalidateQueue("场景脚本连接发生变化，旧命令已撤销。");
                Owners[owner] = new Registration { SceneName = Bound(sceneName, 256), ThreadId = threadId, SceneToken = sceneToken };
                RefreshConnection();
            }
        }

        internal static void Unregister(object owner, string reason)
        {
            lock (DispatchSync)
            lock (Sync)
            {
                if (!Owners.Remove(owner)) return;
                InvalidateQueue(Bound(reason, 512));
                RefreshConnection();
            }
        }

        // Unloading only revokes managed permissions. It never calls an engine
        // getter, removes a scene entity, or releases a sound on the UI thread.
        public static void Shutdown()
        {
            lock (DispatchSync)
            lock (Sync)
            {
                _accepting = false;
                InvalidateQueue("Mod 已卸载，命令已撤销。");
                Owners.Clear();
                _snapshot = Disconnected("Mod 已卸载。");
            }
        }

        public static DirectorSnapshot Snapshot()
        {
            lock (Sync)
            {
                DirectorSnapshot copy = Copy(_snapshot);
                copy.Commands = History.ToArray();
                for (int i = 0; i < copy.Commands.Length; i++) copy.Commands[i] = Copy(copy.Commands[i]);
                return copy;
            }
        }

        internal static DirectorResourcePage ReadResources(string kind, int offset, int limit, string search, string targetId = null)
        {
            if (kind != "animation" && kind != "path" && kind != "character" && kind != "head" && kind != "body" && kind != "leg" && kind != "gloves" && kind != "cape" && kind != "weapon") throw new ArgumentException("资源类别无效。");
            if (offset < 0 || offset > EditorResourceCatalog.ResourceLimit || limit < 1 || limit > EditorResourceCatalog.PageLimit || (search != null && search.Length > 256)) throw new ArgumentException("资源分页参数无效。");
            if (!string.IsNullOrEmpty(targetId) && !ValidId(targetId)) throw new ArgumentException("动作对象无效。");
            EditorResourceCatalog catalog; long epoch; DirectorSnapshot snapshot;
            lock (Sync) {
                if (!_accepting || !_snapshot.Connected || Owners.Count != 1) return new DirectorResourcePage { State = "disconnected", Message = _snapshot.ConnectionMessage };
                catalog = kind == "animation" ? _animationCatalog : kind == "path" ? _pathCatalog : _characterCatalog;
                if (kind == "animation" && !string.IsNullOrEmpty(targetId)) {
                    DirectorObjectInfo target = null;
                    foreach (DirectorObjectInfo candidate in _snapshot.Objects) if (candidate.Id == targetId) { target = candidate; break; }
                    if (target == null) return new DirectorResourcePage { State = "failed", Message = "动作对象已移除，请重新选择当前场景中的对象。", Snapshot = Copy(_snapshot) };
                    EditorResourceCatalog targetCatalog;
                    if (_targetCatalogs.TryGetValue(targetId, out targetCatalog)) catalog = targetCatalog;
                    else if (target.Kind == "character") catalog = null;
                }
                epoch = _epoch; snapshot = Copy(_snapshot);
            }
            DirectorResourcePage page = catalog == null ? new DirectorResourcePage { State = "loading", Message = "等待场景 tick 读取资源目录。", Snapshot = snapshot }
                : new DirectorResourcePage { Revision = catalog.Revision, State = catalog.State, Message = catalog.Message, Snapshot = snapshot,
                    Total = catalog.State == "ready" ? catalog.Count(kind, search) : catalog.Total, Scanned = catalog.Scanned, Offset = offset, Resources = catalog.GetPage(kind, offset, limit, search) };
            lock (Sync) {
                if (_epoch != epoch || !_accepting || !_snapshot.Connected || Owners.Count != 1) return new DirectorResourcePage { State = "disconnected", Message = "资源目录属于旧场景，已忽略。", Snapshot = Copy(_snapshot) };
            }
            return page;
        }

        internal static DirectorEnqueueResult Enqueue(DirectorCommand command)
        {
            string error = Validate(command);
            if (error != null) return new DirectorEnqueueResult(false, null, error);
            lock (Sync)
            {
                if (!_accepting || Owners.Count != 1 || !_snapshot.Connected)
                    return new DirectorEnqueueResult(false, null, _snapshot.ConnectionMessage);
                if (Queue.Count >= QueueLimit) return new DirectorEnqueueResult(false, null, "命令队列已满，请等待场景处理后重试。");
                object owner = null;
                foreach (object key in Owners.Keys) owner = key;
                DirectorCommand accepted = command.Clone();
                accepted.Id = Guid.NewGuid().ToString("N");
                Queue.Enqueue(new Pending { Command = accepted, Owner = owner, Epoch = _epoch });
                AddHistory(new DirectorCommandStatus { Id = accepted.Id, Action = accepted.Action, State = "queued", Message = "等待当前场景的编辑器 tick。" });
                return new DirectorEnqueueResult(true, accepted.Id, "命令已排队；应用结果请查看状态。");
            }
        }

        internal static bool Pump(object owner, int threadId, float dt, IDirectorExecutor executor)
        {
            // Lifecycle changes serialize with dispatch, while UI readers and
            // enqueue writers use only Sync and never wait for engine work.
            lock (DispatchSync) return PumpCore(owner, threadId, dt, executor);
        }

        private static bool PumpCore(object owner, int threadId, float dt, IDirectorExecutor executor)
        {
            if (executor == null) throw new ArgumentNullException("executor");
            long epoch;
            lock (Sync)
            {
                Registration registration;
                if (!_accepting || Owners.Count != 1 || !Owners.TryGetValue(owner, out registration)) return false;
                if (registration.ThreadId != threadId)
                {
                    InvalidateQueue("脚本 tick 线程与初始化线程不一致，已拒绝引擎操作。");
                    _snapshot = Disconnected("脚本 tick 线程不一致，请重新加载场景。");
                    return false;
                }
                epoch = _epoch;
            }
            for (int i = 0; i < CommandsPerTick; i++)
            {
                Pending pending;
                lock (Sync)
                {
                    if (!LeaseValid(owner, epoch) || Queue.Count == 0) break;
                    pending = Queue.Dequeue();
                    if (pending.Epoch != epoch || !ReferenceEquals(pending.Owner, owner))
                    {
                        Complete(pending.Command, "failed", "命令属于旧场景，已撤销。");
                        continue;
                    }
                }
                string state = "applied";
                string message;
                lock (Sync)
                {
                    if (!LeaseValid(owner, epoch)) { Complete(pending.Command, "failed", "场景连接已撤销。"); return false; }
                }
                try { message = executor.Execute(pending.Command); }
                catch (Exception ex) { state = "failed"; message = "场景操作失败：" + ex.Message; }
                lock (Sync)
                {
                    Complete(pending.Command, state, Bound(message, 512));
                    if (!LeaseValid(owner, epoch)) return false;
                }
            }
            try
            {
                lock (Sync) { if (!LeaseValid(owner, epoch)) return false; }
                executor.Advance(Finite(dt) && dt >= 0 ? Math.Min(dt, 0.1f) : 0f);
                lock (Sync) { if (!LeaseValid(owner, epoch)) return false; }
                DirectorPublishedState state = executor.Capture();
                lock (Sync)
                {
                    if (!LeaseValid(owner, epoch)) return false;
                    Registration registration = Owners[owner];
                    _targetCatalogs = state == null || state.TargetAnimationCatalogs == null ? new Dictionary<string, EditorResourceCatalog>() : new Dictionary<string, EditorResourceCatalog>(state.TargetAnimationCatalogs);
                    _animationCatalog = state == null ? null : state.AnimationCatalog;
                    _characterCatalog = state == null ? null : state.CharacterCatalog;
                    _pathCatalog = state == null ? null : state.PathCatalog;
                    _snapshot = new DirectorSnapshot {
                        Connected = true, ConnectionMessage = "当前场景脚本已连接。", SceneName = registration.SceneName, SceneRevision = _epoch.ToString(),
                        Objects = CopyObjects(state == null ? null : state.Objects),
                        SelectedObjectId = state == null ? "" : Bound(state.SelectedObjectId, 32),
                        CameraPlaying = state != null && state.CameraPlaying,
                        SoundPlaying = state != null && state.SoundPlaying
                    };
                }
                return true;
            }
            catch (Exception ex)
            {
                lock (Sync)
                {
                    InvalidateQueue("场景 tick 失败，待处理命令已撤销。");
                    _snapshot = Disconnected("场景 tick 失败：" + Bound(ex.Message, 400));
                }
                return false;
            }
        }

        private static bool LeaseValid(object owner, long epoch)
        {
            return _accepting && _epoch == epoch && Owners.Count == 1 && Owners.ContainsKey(owner);
        }
        private static void RefreshConnection()
        {
            if (!_accepting) { _snapshot = Disconnected("Mod 已卸载。"); return; }
            if (Owners.Count != 1)
            {
                _snapshot = Disconnected(Owners.Count == 0 ? "打开关卡后自动连接；选择人物与装备即可创建。" : "检测到多个动画编排控制器，请仅保留一个；已暂停执行命令。");
                return;
            }
            foreach (Registration value in Owners.Values)
                _snapshot = new DirectorSnapshot { Connected = true, ConnectionMessage = "当前场景脚本已连接，等待编辑器 tick 更新。", SceneName = value.SceneName, SceneRevision = _epoch.ToString() };
        }
        private static void InvalidateQueue(string message)
        {
            _epoch++;
            _animationCatalog = _characterCatalog = _pathCatalog = null; _targetCatalogs.Clear();
            while (Queue.Count > 0) Complete(Queue.Dequeue().Command, "failed", message);
        }
        private static void AddHistory(DirectorCommandStatus status)
        {
            History.Add(status);
            while (History.Count > HistoryLimit) History.RemoveAt(0);
        }
        private static void Complete(DirectorCommand command, string state, string message)
        {
            for (int i = 0; i < History.Count; i++)
            {
                if (History[i].Id != command.Id) continue;
                History[i] = new DirectorCommandStatus { Id = command.Id, Action = command.Action, State = state, Message = Bound(message, 512) };
                return;
            }
            AddHistory(new DirectorCommandStatus { Id = command.Id, Action = command.Action, State = state, Message = Bound(message, 512) });
        }

        internal static string Validate(DirectorCommand command)
        {
            if (command == null) return "缺少命令。";
            switch (command.Action)
            {
                case "director_add_prefab": case "director_add_mesh": case "director_bind_entity": case "director_play_sound":
                    if (!ValidAsset(command.Asset)) return "资源名必须为 1–256 个字符，且不能包含控制字符。";
                    break;
                case "director_create_character":
                    if (!ValidAsset(command.Asset)) return "请选择人物模板。";
                    if (command.Placement != "camera_ground" && command.Placement != "camera_center" && command.Placement != "selected_anchor") return "人物生成位置无效，请从位置列表选择。";
                    if (command.Equipment != null && command.Equipment.Length != 9) return "人物装备必须对应九个槽位。";
                    if (command.Equipment != null) foreach (string item in command.Equipment) if (!string.IsNullOrEmpty(item) && !ValidAsset(item)) return "装备资源无效。";
                    break;
                case "director_play_route":
                    if (!ValidId(command.TargetId) || !ValidAsset(command.Path)) return "请选择人物与原版路径。";
                    try { EditorRoutePlan.Validate(command.Steps); } catch (Exception ex) { return "路线计划无效：" + ex.Message; }
                    break;
                case "director_stop_route":
                    if (!ValidId(command.TargetId)) return "请选择路线预览人物。";
                    break;
                case "director_play_animation":
                    if (!ValidAsset(command.Asset)) return "动画名无效。";
                    if (!ValidId(command.TargetId)) return "请选择本 Mod 创建的目标实体。";
                    if (!Finite(command.Speed) || command.Speed < 0.05f || command.Speed > 10f) return "动画速度必须为 0.05–10。";
                    break;
                case "director_stop_animation":
                    if (!ValidId(command.TargetId)) return "请选择本 Mod 创建的目标实体。";
                    break;
                case "director_camera_play":
                    if (!Finite(command.Dx) || !Finite(command.Dy) || !Finite(command.Dz) || Math.Abs(command.Dx) > 1000 || Math.Abs(command.Dy) > 1000 || Math.Abs(command.Dz) > 1000)
                        return "镜头世界轴位移必须为有限数，且每轴在 -1000–1000 米内。";
                    if (!Finite(command.Duration) || command.Duration < 0.1f || command.Duration > 120f) return "镜头移动时长必须为 0.1–120 秒。";
                    break;
                case "director_stop_sound": case "director_camera_stop": case "director_clear": case "director_refresh_resources": break;
                default: return "未知的编排命令。";
            }
            return null;
        }
        internal static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        internal static bool ValidAsset(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 256 || value != value.Trim()) return false;
            foreach (char c in value) if (char.IsControl(c)) return false;
            return true;
        }
        internal static bool ValidId(string value)
        {
            if (value == null || value.Length != 32) return false;
            foreach (char c in value) if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }
        internal static string Bound(string value, int limit)
        {
            if (value == null) return "";
            if (value.Length <= limit) return value;
            if (char.IsHighSurrogate(value[limit - 1])) limit--;
            return value.Substring(0, limit);
        }
        private static DirectorSnapshot Disconnected(string message) { return new DirectorSnapshot { ConnectionMessage = message }; }
        private static DirectorSnapshot Copy(DirectorSnapshot value)
        {
            return new DirectorSnapshot { Connected = value.Connected, ConnectionMessage = value.ConnectionMessage, SceneName = value.SceneName, SceneRevision = value.SceneRevision, SelectedObjectId = value.SelectedObjectId, Objects = CopyObjects(value.Objects), CameraPlaying = value.CameraPlaying, SoundPlaying = value.SoundPlaying };
        }
        private static DirectorObjectInfo[] CopyObjects(DirectorObjectInfo[] values)
        {
            if (values == null) return new DirectorObjectInfo[0];
            int count = Math.Min(values.Length, 64);
            DirectorObjectInfo[] copy = new DirectorObjectInfo[count];
            for (int i = 0; i < count; i++)
            {
                DirectorObjectInfo item = values[i] ?? new DirectorObjectInfo();
                copy[i] = new DirectorObjectInfo { Id = Bound(item.Id, 32), Name = Bound(item.Name, 256), Kind = Bound(item.Kind, 32), HasSkeleton = item.HasSkeleton, Owned = item.Owned, RoutePlaying = item.RoutePlaying, RouteMessage = Bound(item.RouteMessage, 512) };
            }
            return copy;
        }
        private static DirectorCommandStatus Copy(DirectorCommandStatus value) { return new DirectorCommandStatus { Id = value.Id, Action = value.Action, State = value.State, Message = value.Message }; }
    }

    internal interface IDirectorExecutor
    {
        string Execute(DirectorCommand command);
        void Advance(float dt);
        DirectorPublishedState Capture();
    }
    internal sealed class DirectorCommand
    {
        internal string Id, Action, Asset, TargetId, Path;
        internal string Placement = "camera_ground";
        internal string[] Equipment;
        internal DirectorRouteStep[] Steps;
        internal float Speed = 1f, Duration = 1f, Dx, Dy, Dz;
        internal bool Loop = true;
        internal DirectorCommand Clone() {
            DirectorCommand copy = (DirectorCommand)MemberwiseClone();
            copy.Placement = EditorDirectorRuntime.Bound(Placement, 32);
            copy.Equipment = Equipment == null ? null : (string[])Equipment.Clone();
            copy.Steps = Steps == null ? null : EditorRoutePlan.Validate(Steps);
            return copy;
        }
    }
    internal sealed class DirectorEnqueueResult
    {
        internal readonly bool Accepted;
        internal readonly string Id, Message;
        internal DirectorEnqueueResult(bool accepted, string id, string message) { Accepted = accepted; Id = id; Message = message; }
    }
    internal sealed class DirectorPublishedState
    {
        internal DirectorObjectInfo[] Objects;
        internal string SelectedObjectId = "";
        internal EditorResourceCatalog AnimationCatalog, CharacterCatalog, PathCatalog;
        internal Dictionary<string, EditorResourceCatalog> TargetAnimationCatalogs = new Dictionary<string, EditorResourceCatalog>();
        internal bool CameraPlaying, SoundPlaying;
    }
    internal sealed class DirectorResourcePage {
        internal string Revision = "", State = "loading", Message = "";
        internal int Total, Scanned, Offset;
        internal DirectorSnapshot Snapshot;
        internal DirectorResourceInfo[] Resources = new DirectorResourceInfo[0];
    }
    [DataContract] public sealed class DirectorObjectInfo
    {
        [DataMember(Name = "id")] public string Id;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "kind")] public string Kind;
        [DataMember(Name = "has_skeleton")] public bool HasSkeleton;
        [DataMember(Name = "owned")] public bool Owned;
        [DataMember(Name = "route_playing")] public bool RoutePlaying;
        [DataMember(Name = "route_message")] public string RouteMessage = "";
    }
    [DataContract] public sealed class DirectorCommandStatus
    {
        [DataMember(Name = "id")] public string Id;
        [DataMember(Name = "action")] public string Action;
        [DataMember(Name = "state")] public string State;
        [DataMember(Name = "message")] public string Message;
    }
    public sealed class DirectorSnapshot
    {
        public bool Connected;
        public string ConnectionMessage = "", SceneName = "", SceneRevision = "";
        public string SelectedObjectId = "";
        public DirectorObjectInfo[] Objects = new DirectorObjectInfo[0];
        public DirectorCommandStatus[] Commands = new DirectorCommandStatus[0];
        public bool CameraPlaying, SoundPlaying;
    }
}
