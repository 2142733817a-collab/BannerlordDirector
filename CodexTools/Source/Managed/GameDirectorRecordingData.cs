using System;
using System.Linq;
using System.Runtime.Serialization;

namespace BannerlordAnimationRender
{
    [DataContract]
    public sealed class GameDirectorCameraDefinition
    {
        [DataMember] public int Id { get; set; }
        [DataMember] public string Name { get; set; } = "镜头";
        [DataMember] public string Mode { get; set; } = "fixed";
        [DataMember] public float[] Position { get; set; } = new float[] { 0, 0, 2 };
        [DataMember] public float[] Target { get; set; } = new float[] { 0, 1, 2 };
        [DataMember] public int ActorId { get; set; }
        [DataMember] public float FollowDistance { get; set; } = 3f;
        // Projects saved before v0.9 used a constant 3 m offset. Deserialization
        // bypasses field initializers, so supply that exact framing for them.
        [OnDeserializing] private void LegacyFollowDistance(StreamingContext context) { FollowDistance = 3f; }
        [DataMember] public float[][] Path { get; set; }
        [DataMember] public double PathDuration { get; set; } = 10;
        [DataMember] public string Trigger { get; set; } = "on_start";
        [DataMember] public double Delay { get; set; }
        [DataMember] public double StartAt { get; set; }
        [DataMember] public double Duration { get; set; } = 30;
        [DataMember] public int TriggerActorId { get; set; }
        [DataMember] public float[] TriggerCenter { get; set; }
        [DataMember] public double TriggerRadius { get; set; } = 3;
        [DataMember] public int Width { get; set; } = 1280;
        [DataMember] public int Height { get; set; } = 720;
        [DataMember] public int Fps { get; set; } = 30;
        [DataMember] public double Fov { get; set; } = 60;
        [DataMember(EmitDefaultValue = false)] public bool RecordGameAudio { get; set; }
        [DataMember] public bool FlipVertical { get; set; }

        public GameDirectorCameraDefinition Copy()
        {
            var copy = (GameDirectorCameraDefinition)MemberwiseClone();
            copy.Position = Position == null ? null : (float[])Position.Clone();
            copy.Target = Target == null ? null : (float[])Target.Clone();
            copy.TriggerCenter = TriggerCenter == null ? null : (float[])TriggerCenter.Clone();
            copy.Path = Path == null ? null : Path.Select(p => p == null ? null : (float[])p.Clone()).ToArray();
            return copy;
        }

        public void Validate()
        {
            if (Id < 0 || Id > 1000000) throw new ArgumentException("镜头编号无效。");
            if (string.IsNullOrWhiteSpace(Name) || Name.Length > 80) throw new ArgumentException("镜头名称须为 1 至 80 个字符。");
            if (Mode != "fixed" && Mode != "third" && Mode != "first" && Mode != "path") throw new ArgumentException("镜头模式无效。");
            if (!Point(Position) || !Point(Target) || DistanceSquared(Position, Target) < .000001) throw new ArgumentException("镜头位置和目标不能重合，且必须为有限坐标。");
            if ((Mode == "third" || Mode == "first") && ActorId <= 0) throw new ArgumentException("跟随镜头须选择人物。");
            if (!Range(FollowDistance, .5, 12)) throw new ArgumentException("跟随距离须为 0.5 至 12 米。");
            if (Mode == "path" && (Path == null || Path.Length < 2 || Path.Length > 256 || Path.Any(p => !Point(p)))) throw new ArgumentException("镜头路线须包含 2 至 256 个有限坐标点。");
            if (!Range(PathDuration, .1, 86400) || !Range(Duration, .1, 86400) || !Range(Delay, 0, 86400) || !Range(StartAt, 0, 86400)) throw new ArgumentException("录像及路线时长无效。");
            if (Trigger != "manual" && Trigger != "on_start" && Trigger != "delay" && Trigger != "timed" && Trigger != "proximity") throw new ArgumentException("录像触发类型无效。");
            if (Trigger == "proximity" && (TriggerActorId <= 0 || !Point(TriggerCenter) || !Range(TriggerRadius, .1, 10000))) throw new ArgumentException("范围触发须设置人物、中心及有效半径。");
            if (Width < 320 || Width > 3840 || Height < 240 || Height > 2160 || Width % 2 != 0 || Height % 2 != 0 || (long)Width * Height > 8294400) throw new ArgumentException("录像分辨率须为偶数，且介于 320×240 和 3840×2160。");
            if (Fps < 1 || Fps > 60 || !Range(Fov, 10, 120)) throw new ArgumentException("帧率须为 1 至 60，视角须为 10 至 120 度。");
        }
        public static bool Point(float[] p) { return p != null && p.Length == 3 && p.All(x => !float.IsNaN(x) && !float.IsInfinity(x) && Math.Abs(x) <= 1000000); }
        internal static bool Range(double v, double min, double max) { return !double.IsNaN(v) && !double.IsInfinity(v) && v >= min && v <= max; }
        internal static double DistanceSquared(float[] a, float[] b) { double x = a[0] - b[0], y = a[1] - b[1], z = a[2] - b[2]; return x*x + y*y + z*z; }
    }

    public sealed class GameDirectorCameraStatus
    {
        public int Id { get; internal set; }
        public string Name { get; internal set; }
        public string State { get; internal set; }
        public int Frames { get; internal set; }
        public double Elapsed { get; internal set; }
        public string OutputPath { get; internal set; }
        public string Error { get; internal set; }
    }

    // Pure, deterministic scheduling. All timestamps are seconds since one common
    // monotonic ArmAll epoch; no CampaignTime or time-scaled Mission dt is used.
    public sealed class GameDirectorRecordingTrigger
    {
        private readonly GameDirectorCameraDefinition _definition;
        private bool _manual;
        public bool Started { get; private set; }
        public double StartedAt { get; private set; }
        public GameDirectorRecordingTrigger(GameDirectorCameraDefinition definition) { definition.Validate(); _definition = definition.Copy(); }
        public void RequestManual() { _manual = true; }
        public bool TryStart(double now, float[] actorPosition)
        {
            if (!GameDirectorCameraDefinition.Range(now, 0, 1e12) || Started) return false;
            bool ready = _definition.Trigger == "on_start" || (_definition.Trigger == "manual" && _manual) ||
                (_definition.Trigger == "delay" && now >= _definition.Delay) || (_definition.Trigger == "timed" && now >= _definition.StartAt) ||
                (_definition.Trigger == "proximity" && GameDirectorCameraDefinition.Point(actorPosition) && GameDirectorCameraDefinition.DistanceSquared(actorPosition, _definition.TriggerCenter) <= _definition.TriggerRadius * _definition.TriggerRadius);
            if (!ready) return false;
            Started = true; StartedAt = now; return true;
        }
        public bool IsDueToStop(double now) { return Started && GameDirectorCameraDefinition.Range(now, 0, 1e12) && now - StartedAt >= _definition.Duration; }
    }
}
