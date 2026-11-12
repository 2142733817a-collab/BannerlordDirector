using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BannerlordAnimationRender
{
    [DataContract]
    public sealed class DirectorRouteStep
    {
        [DataMember(Name = "end_percent", Order = 1)] public float EndPercent { get; set; }
        [DataMember(Name = "duration", Order = 2)] public float Duration { get; set; }
        [DataMember(Name = "animation", Order = 3)] public string Animation { get; set; }
        [DataMember(Name = "loop", Order = 4)] public bool Loop { get; set; }

        public DirectorRouteStep() { SetDefaults(); }
        [OnDeserializing] private void OnDeserializing(StreamingContext context) { SetDefaults(); }
        private void SetDefaults() { EndPercent = -1; Duration = 1; Animation = ""; Loop = true; }
        internal DirectorRouteStep Clone()
        {
            return new DirectorRouteStep { EndPercent = EndPercent, Duration = Duration, Animation = Animation ?? "", Loop = Loop };
        }
    }

    public static class EditorRoutePlan
    {
        public const int StepLimit = 64;
        public const double DurationLimit = 3600;

        public static DirectorRouteStep[] Validate(IEnumerable<DirectorRouteStep> steps)
        {
            if (steps == null) throw new ArgumentNullException("steps");
            var result = new List<DirectorRouteStep>();
            double duration = 0;
            foreach (DirectorRouteStep step in steps)
            {
                if (result.Count == StepLimit) throw new ArgumentException("路线最多支持 64 个片段。", "steps");
                if (step == null) throw new ArgumentException("路线片段不能为空。", "steps");
                if (!Finite(step.EndPercent) || (step.EndPercent != -1 && (step.EndPercent < 0 || step.EndPercent > 100)))
                    throw new ArgumentException("片段终点必须为 0–100%，或使用 -1 表示原地动作。", "steps");
                if (!Finite(step.Duration) || step.Duration < 0.1f || step.Duration > 120)
                    throw new ArgumentException("每个路线片段时长必须为 0.1–120 秒。", "steps");
                if (step.Animation != null)
                {
                    if (step.Animation.Length > 256 || (step.Animation.Length > 0 && string.IsNullOrWhiteSpace(step.Animation)))
                        throw new ArgumentException("动作名称无效或超过 256 个字符。", "steps");
                    foreach (char character in step.Animation)
                        if (char.IsControl(character)) throw new ArgumentException("动作名称不能包含控制字符。", "steps");
                }
                duration += step.Duration;
                if (duration > DurationLimit) throw new ArgumentException("路线总时长不能超过 3600 秒。", "steps");
                result.Add(step.Clone());
            }
            if (result.Count == 0) throw new ArgumentException("请至少添加一个路线片段。", "steps");
            return result.ToArray();
        }

        internal static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    public sealed class DirectorRouteSample
    {
        public float Percent { get; internal set; }
        public int StepIndex { get; internal set; }
        public float StepElapsed { get; internal set; }
        public bool Completed { get; internal set; }
    }

    // A time cursor along an existing editor Path. No coordinates, navigation
    // decisions, or engine references are created by this pure clock.
    public sealed class EditorRouteClock
    {
        private readonly DirectorRouteStep[] _steps;
        private int _stepIndex;
        private double _elapsed;
        private float _startPercent;
        private bool _completed;

        public EditorRouteClock(IEnumerable<DirectorRouteStep> steps, float startPercent = 0)
        {
            if (!EditorRoutePlan.Finite(startPercent) || startPercent < 0 || startPercent > 100)
                throw new ArgumentOutOfRangeException("startPercent", "路线起点必须为 0–100%。");
            _steps = EditorRoutePlan.Validate(steps);
            _startPercent = startPercent;
        }

        public DirectorRouteSample Sample
        {
            get
            {
                DirectorRouteStep step = _steps[_stepIndex];
                float endpoint = step.EndPercent == -1 ? _startPercent : step.EndPercent;
                float percent = _completed ? endpoint : (float)(_startPercent + (endpoint - _startPercent) * (_elapsed / step.Duration));
                return new DirectorRouteSample { Percent = percent, StepIndex = _stepIndex, StepElapsed = (float)_elapsed, Completed = _completed };
            }
        }

        public DirectorRouteSample Advance(float dt)
        {
            if (!EditorRoutePlan.Finite(dt) || dt < 0) throw new ArgumentOutOfRangeException("dt", "路线时间增量必须为非负有限值。");
            double remaining = dt;
            while (!_completed && remaining > 0)
            {
                DirectorRouteStep step = _steps[_stepIndex];
                double left = step.Duration - _elapsed;
                if (remaining < left)
                {
                    _elapsed += remaining;
                    break;
                }
                remaining -= left;
                _elapsed = step.Duration;
                float endpoint = step.EndPercent == -1 ? _startPercent : step.EndPercent;
                if (_stepIndex == _steps.Length - 1)
                {
                    _completed = true;
                    break;
                }
                _startPercent = endpoint;
                _stepIndex++;
                _elapsed = 0;
            }
            return Sample;
        }
    }
}
