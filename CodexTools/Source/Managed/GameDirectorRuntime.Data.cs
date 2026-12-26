using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BannerlordAnimationRender
{
    internal static class GameDirectorNavSampling
    {
        internal const int TargetLimit = 16384;
        internal static float NextPercent(float current, float endpoint, float length, bool started)
        {
            if (!GameDirectorCommand.Finite(current) || !GameDirectorCommand.Finite(endpoint) || !GameDirectorCommand.Finite(length) ||
                current < 0 || current > 100 || endpoint < 0 || endpoint > 100 || length < 0) throw new ArgumentException("导航采样参数无效。 ");
            if (!started) return 0;
            if (length < .001f || current == endpoint) return endpoint;
            double increment = Math.Min(100, 100d / length);
            float target = (float)(current + Math.Sign(endpoint - current) * Math.Min(increment, Math.Abs((double)endpoint - current)));
            if (target == current) throw new ArgumentException("路线过长，无法在当前坐标精度下继续分段导航。 ");
            return target;
        }
    }

    // Only numeric appearance data crosses the queue, never a shared Hero or template.
    [DataContract]
    public sealed class GameDirectorCharacterAppearance
    {
        [DataMember] public ulong[] Keys { get; set; }
        [DataMember] public float Age { get; set; } = 30;
        [DataMember] public float Weight { get; set; }
        [DataMember] public float Build { get; set; }
        [DataMember] public int Race { get; set; }
        [DataMember] public bool IsFemale { get; set; }
        public GameDirectorCharacterAppearance Copy()
        {
            if (Keys == null || Keys.Length != 8) throw new ArgumentException("人物外观需要完整的八段面容数据。");
            if (!GameDirectorCommand.Finite(Age) || Age < 18 || Age > 100) throw new ArgumentException("人物年龄支持 18–100 岁。");
            if (!GameDirectorCommand.Finite(Weight) || Weight < 0 || Weight > 1 || !GameDirectorCommand.Finite(Build) || Build < 0 || Build > 1) throw new ArgumentException("人物体重与体型参数必须在 0–1 之间。");
            if (Race < 0 || Race > 63) throw new ArgumentException("人物种族编号无效。");
            return new GameDirectorCharacterAppearance { Keys = (ulong[])Keys.Clone(), Age = Age, Weight = Weight, Build = Build, Race = Race, IsFemale = IsFemale };
        }
    }

    [DataContract]
    public sealed class GameDirectorCommand
    {
        [DataMember] public string Op { get; set; }
        [DataMember] public int ActorId { get; set; }
        [DataMember] public string CharacterId { get; set; }
        [DataMember] public string[] EquipmentIds { get; set; }
        [DataMember] public GameDirectorCharacterAppearance CharacterAppearance { get; set; }
        [DataMember] public float[] Position { get; set; }
        [DataMember] public float[][] Points { get; set; }
        [DataMember] public DirectorRouteStep[] Steps { get; set; }
        [DataMember] public string PathName { get; set; }
        [DataMember] public string RouteMode { get; set; } = "nav";
        [DataMember] public string ActionId { get; set; }
        [DataMember] public string CameraMode { get; set; } = "free";
        [DataMember] public float Duration { get; set; } = 5;
        [DataMember] public float Speed { get; set; } = 1;
        [DataMember] public float TimeScale { get; set; } = 1;
        [DataMember] public bool Loop { get; set; }
        [DataMember] public string SoundId { get; set; }
        [DataMember] public string PlanName { get; set; }
        [DataMember] public string StudioPayload { get; set; }
        [DataMember] public int CameraId { get; set; }
        [DataMember] public float ActorYaw { get; set; }

        // Admission performs no engine access. All caller-owned arrays are copied.
        public GameDirectorCommand Copy()
        {
            ValidateText(Op, false); ValidateText(CharacterId); ValidateText(PathName);
            ValidateText(ActionId); ValidateText(RouteMode); ValidateText(CameraMode);
            ValidateText(SoundId); ValidateText(PlanName);
            if (CameraId < 0 || (StudioPayload != null && StudioPayload.Length > 32768)) throw new ArgumentException("镜头编号或配置长度无效。");
            if (!Finite(ActorYaw) || Math.Abs(ActorYaw) > 36000) throw new ArgumentException("朝向角度超出范围。");
            if (ActorId < 0) throw new ArgumentException("演员编号无效。");
            if (!Finite(Duration) || Duration < 0.1f || Duration > 3600) throw new ArgumentException("时长必须为0.1–3600秒。");
            if (!Finite(Speed) || Speed < 0.01f || Speed > 10) throw new ArgumentException("速度必须为0.01–10。");
            if (!Finite(TimeScale) || TimeScale < 0 || TimeScale > 1) throw new ArgumentException("游戏时速必须为0–1。");
            string[] equipment = null;
            if (EquipmentIds != null)
            {
                if (EquipmentIds.Length != 9) throw new ArgumentException("装备配置必须包含九个槽位。");
                equipment = (string[])EquipmentIds.Clone(); foreach (string id in equipment) ValidateText(id);
            }
            float[][] points = null;
            if (Points != null)
            {
                if (Points.Length < 1 || Points.Length > 64) throw new ArgumentException("路线支持1–64个点击点。");
                points = new float[Points.Length][];
                for (int i = 0; i < points.Length; i++) points[i] = CopyPosition(Points[i], false);
            }
            return new GameDirectorCommand { Op = Op, ActorId = ActorId, CharacterId = CharacterId,
                EquipmentIds = equipment, CharacterAppearance = CharacterAppearance == null ? null : CharacterAppearance.Copy(), Position = CopyPosition(Position, true), Points = points,
                Steps = Steps == null ? null : EditorRoutePlan.Validate(Steps), PathName = PathName,
                RouteMode = RouteMode, ActionId = ActionId, CameraMode = CameraMode,
                Duration = Duration, Speed = Speed, TimeScale = TimeScale, Loop = Loop,
                SoundId = SoundId, PlanName = PlanName, StudioPayload = StudioPayload, CameraId = CameraId, ActorYaw = ActorYaw };
        }
        internal static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        internal static void ValidateText(string value, bool optional = true)
        {
            if (optional && value == null) return;
            if (value == null || value.Length > 256 || (!optional && string.IsNullOrWhiteSpace(value))) throw new ArgumentException("文本或资源编号无效。");
            foreach (char c in value) if (char.IsControl(c)) throw new ArgumentException("资源编号不能包含控制字符。");
        }
        internal static float[] CopyPosition(float[] value, bool optional)
        {
            if (value == null && optional) return null;
            if (value == null || value.Length != 3) throw new ArgumentException("位置需要三个坐标。");
            foreach (float number in value) if (!Finite(number) || Math.Abs(number) > 1000000) throw new ArgumentException("位置超出支持范围。");
            return (float[])value.Clone();
        }
    }

    [DataContract]
    public sealed class GameDirectorActorInfo
    {
        [DataMember] public int Id { get; set; }
        [DataMember] public string Name { get; set; }
        [DataMember] public string CharacterId { get; set; }
        [DataMember] public float[] Position { get; set; }
        [DataMember] public string[] EquipmentIds { get; set; }
        [DataMember] public GameDirectorCharacterAppearance CharacterAppearance { get; set; }
        [DataMember] public string ActionId { get; set; }
        [DataMember] public bool RouteRunning { get; set; }
        [DataMember] public bool Owned { get; set; }
        [DataMember] public bool HoldPosition { get; set; }
        [DataMember] public float Yaw { get; set; }
        [OnDeserializing] private void InitializeLegacyHeading(StreamingContext context) { Yaw = 90; }
        internal GameDirectorActorInfo Copy() { return new GameDirectorActorInfo { Id = Id, Name = Name, CharacterId = CharacterId,
            Position = Position == null ? null : (float[])Position.Clone(), EquipmentIds = EquipmentIds == null ? null : (string[])EquipmentIds.Clone(),
            CharacterAppearance = CharacterAppearance == null ? null : CharacterAppearance.Copy(), ActionId = ActionId, RouteRunning = RouteRunning, Owned = Owned, HoldPosition = HoldPosition, Yaw = Yaw }; }
    }

    public enum GameDirectorSceneTool { Select, PlaceActor, DeployAttacker, DeployDefender, MoveActor, RotateActor }

    public sealed class GameDirectorState
    {
        public GameDirectorActorInfo[] Actors { get; set; } = new GameDirectorActorInfo[0];
        public int SelectedActorId { get; set; }
        public long SelectedActorRevision { get; set; }
        public string Status { get; set; } = "正在连接当前场景。";
        public bool PendingPlacement { get; set; }
        public bool PendingSceneTool { get; set; }
        public GameDirectorSceneTool SceneTool { get; set; }
        public bool CanUndoEdit { get; set; }
        public bool CanRedoEdit { get; set; }
        public bool EditingPlaybackBlocked { get; set; }
        public long TransformRevision { get; set; }
        public string CameraMode { get; set; } = "free";
        public bool DirectorSuspended { get; set; }
        public float TimeScale { get; set; } = 1;
        public string CatalogState { get; set; } = "loading";
        public string CatalogMessage { get; set; } = "正在读取当前游戏资源。";
        public string CatalogRevision { get; set; }
        public string DraftPlanRevision { get; set; }
        public string DraftPathName { get; set; }
        public float[][] DraftPoints { get; set; }
        public DirectorRouteStep[] DraftSteps { get; set; }
        public string DraftRouteMode { get; set; }
        public string DraftCameraMode { get; set; }
        public string[] StudioCameras { get; set; } = new string[0];
        public string FilmProgress { get; set; }
        public bool FilmReady { get; set; }
        public string FilmPhase { get; set; }
        public string FilmResultNote { get; set; }
        public string StudioStatus { get; set; }
        public string ManualPhase { get; set; }
        public int WaitingCameraId { get; set; }
        public string VideoDirectory { get; set; }
        public string ScenarioSummary { get; set; }
        public string ScenarioPayload { get; set; }
        public string CameraPayload { get; set; }
        public long CameraCreationRevision { get; set; }
        public int LastCreatedCameraId { get; set; }
        public bool RecordingActive { get; set; }
        public bool IsStandaloneScenario { get; set; }
        public bool BattleRunning { get; set; }
        public bool BattleReady { get; set; }
        public int AttackerCount { get; set; }
        public int DefenderCount { get; set; }
        public int PendingSpawnCount { get; set; }
        internal GameDirectorState Copy()
        {
            var actors = new GameDirectorActorInfo[Actors.Length];
            for (int i = 0; i < actors.Length; i++) actors[i] = Actors[i].Copy();
            return new GameDirectorState { Actors = actors, SelectedActorId = SelectedActorId, SelectedActorRevision = SelectedActorRevision, Status = Status,
                PendingPlacement = PendingPlacement, PendingSceneTool = PendingSceneTool, SceneTool = SceneTool, CanUndoEdit = CanUndoEdit, CanRedoEdit = CanRedoEdit, EditingPlaybackBlocked = EditingPlaybackBlocked, TransformRevision = TransformRevision, CameraMode = CameraMode, DirectorSuspended = DirectorSuspended,
                TimeScale = TimeScale, CatalogState = CatalogState, CatalogMessage = CatalogMessage, CatalogRevision = CatalogRevision,
                DraftPlanRevision = DraftPlanRevision, DraftPathName = DraftPathName, DraftRouteMode = DraftRouteMode, DraftCameraMode = DraftCameraMode,
                DraftPoints = DraftPoints == null ? null : Array.ConvertAll(DraftPoints, p => (float[])p.Clone()),
                StudioCameras = StudioCameras == null ? new string[0] : (string[])StudioCameras.Clone(),
                FilmProgress = FilmProgress, FilmReady = FilmReady, FilmPhase = FilmPhase, FilmResultNote = FilmResultNote, StudioStatus = StudioStatus, VideoDirectory = VideoDirectory, ScenarioSummary = ScenarioSummary,
                ScenarioPayload = ScenarioPayload, CameraPayload = CameraPayload, CameraCreationRevision = CameraCreationRevision, LastCreatedCameraId = LastCreatedCameraId,
                ManualPhase = ManualPhase, WaitingCameraId = WaitingCameraId,
                RecordingActive = RecordingActive, IsStandaloneScenario = IsStandaloneScenario,
                BattleRunning = BattleRunning, BattleReady = BattleReady, AttackerCount = AttackerCount,
                DefenderCount = DefenderCount, PendingSpawnCount = PendingSpawnCount,
                DraftSteps = DraftSteps == null ? null : EditorRoutePlan.Validate(DraftSteps) };
        }
    }

    public sealed class GameDirectorResourcePage
    {
        public string State { get; set; }
        public string Message { get; set; }
        public string Revision { get; set; }
        public int Total { get; set; }
        public int Offset { get; set; }
        public DirectorResourceInfo[] Items { get; set; } = new DirectorResourceInfo[0];
    }
}
