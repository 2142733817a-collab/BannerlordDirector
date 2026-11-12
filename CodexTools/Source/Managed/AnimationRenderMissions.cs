using System;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Source.Missions;
using TaleWorlds.MountAndBlade.View;

namespace BannerlordAnimationRender
{
    [MissionManager]
    public static class AnimationRenderMissions
    {
        // Current Module.FindMissions removes Open/Mission and appends [type.Name].
        public const string MenuName = "AnimationRenderRecord[AnimationRenderMissions]";
        internal const string MissionName = "AnimationRenderRecord";

        [MissionMethod(UsableByEditor = true)]
        public static Mission OpenAnimationRenderRecordMission(string scene, string levels)
        {
            // The tester normally checks before any GameManager is created. Check
            // again here in case a caller bypassed it or the editor window closed.
            string refusalReason;
            bool recordingEnabled = SubModule.PrepareRecording(out refusalReason);
            if (!recordingEnabled && SubModule.IsEditorHost)
            {
                SubModule.Log("Factory recording preflight refused; reason=" + refusalReason
                    + "; opening an explicit non-recording preview to preserve the official MissionState caller contract.");
                SubModule.ShowRecordingRefusal(refusalReason, true);
            }
            UIntPtr originalEditorScene = MBEditor._editorScene == null ? UIntPtr.Zero : MBEditor._editorScene.Pointer;
            var record = new MissionInitializerRecord(scene)
            {
                SceneLevels = levels ?? string.Empty,
                EnableSceneRecording = recordingEnabled
            };
            SubModule.Log("Opening " + MissionName + "; scene=" + scene + "; levels=" + record.SceneLevels
                + "; EnableSceneRecording=" + recordingEnabled + "; " + SubModule.FeatureBoundary);

            // The flag must be set before OpenNew copies the initializer record.
            // Explicit views avoid combat/spawn/campaign behaviors in this scene test.
            return MissionState.OpenNew(MissionName, record, mission => new MissionBehavior[]
            {
                new RecordingMissionLogic(recordingEnabled, originalEditorScene, scene, record.SceneLevels),
                new BasicLeaveMissionLogic(),
                new MissionOptionsComponent(),
                ViewCreator.CreateOptionsUIHandler(),
                ViewCreator.CreateMissionSingleplayerEscapeMenu(false),
                ViewCreator.CreateMissionLeaveView(),
                ViewCreator.CreateMissionSpectatorControlView(mission)
            }, false, true);
        }
    }

    internal sealed class RecordingMissionLogic : MissionLogic
    {
        private const float ConfiguredDeltaTime = 1f / SubModule.RecordingFps;
        private const string TargetTag = "bar_record";
        // Mission.Pointer is internal in the supported game. Cache its exact getter;
        // never infer native object offsets or use a pointer after mission teardown.
        private static readonly PropertyInfo NativePointer = typeof(Mission).GetProperty(
            "Pointer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private readonly bool _recordingEnabled;
        private readonly UIntPtr _originalEditorScene;
        private readonly RecordingSessionMetadata _metadata;
        private bool _bound;

        internal RecordingMissionLogic(bool recordingEnabled, UIntPtr originalEditorScene, string scene, string levels)
        {
            _recordingEnabled = recordingEnabled;
            _originalEditorScene = originalEditorScene;
            _metadata = new RecordingSessionMetadata(scene, levels);
        }

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            if (!_recordingEnabled)
            {
                SubModule.Log("Recording disabled: native bridge unavailable or ordinary client host; this mission is preview only.");
                return;
            }
            try
            {
                if (Mission.Scene == null || NativePointer == null || NativePointer.PropertyType != typeof(UIntPtr))
                    throw new InvalidOperationException("Initialized mission scene/native pointer contract is unavailable.");
                UIntPtr pointer = (UIntPtr)NativePointer.GetValue(Mission, null);
                if (pointer == UIntPtr.Zero || Mission.Scene.Pointer == UIntPtr.Zero)
                    throw new InvalidOperationException("Initialized mission/scene pointer is zero.");

                Mission.FixedDeltaTime = ConfiguredDeltaTime;
                Mission.FixedDeltaTimeMode = true;
                _metadata.ConfiguredDeltaTime = ConfiguredDeltaTime;
                SubModule.Log("Recording initialized; mission=0x" + pointer.ToUInt64().ToString("X")
                    + "; scene=0x" + Mission.Scene.Pointer.ToUInt64().ToString("X")
                    + "; configured_dt=1/60; cache_fps=unknown");
                _bound = SubModule.TryBindRecordingOwner(pointer);
                if (_bound) _metadata.ConfiguredSamplerFps = SubModule.RecordingFps;
                SubModule.Log("Recording owner_bound=" + _bound + "; result=" + SubModule.ReadRecordingResult());
                LogTimeConfiguration();
                if (_bound) MarkRuntimeTargets();
            }
            catch (Exception ex)
            {
                SubModule.Log("Recording initialization failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void LogTimeConfiguration()
        {
            // Diagnostic getters must not run before or prevent the owner bind.
            try
            {
                SubModule.Log("Recording timing configuration; managed_mode=" + Mission.Mode
                    + "; managed_state=" + Mission.CurrentState + "; fixed_dt_mode=" + Mission.FixedDeltaTimeMode
                    + "; fixed_dt=" + Mission.FixedDeltaTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + "; scene_time_speed=" + (Mission.Scene == null ? "unavailable"
                        : Mission.Scene.TimeSpeed.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    + "; cache_fps=unknown");
            }
            catch (Exception ex) { SubModule.Log("Recording timing diagnostics unavailable: " + ex.Message); }
        }

        private void MarkRuntimeTargets()
        {
            // Do not mutate an editor scene if this engine version reuses its pointer.
            // The runtime flags below apply only to the separate loaded mission scene.
            if ((_originalEditorScene != UIntPtr.Zero && _originalEditorScene == Mission.Scene.Pointer)
                || (MBEditor._editorScene != null && MBEditor._editorScene.Pointer == Mission.Scene.Pointer))
            {
                SubModule.Log("Recording target flags skipped: mission shares the live editor scene; preserve its existing flags.");
                return;
            }
            var entities = new List<GameEntity>();
            Mission.Scene.GetEntities(ref entities);
            int targets = 0;
            int changed = 0;
            int alreadyMarked = 0;
            int failed = 0;
            foreach (GameEntity entity in entities)
            {
                if (entity == null) continue;
                try
                {
                    EntityFlags flags = entity.EntityFlags;
                    if ((flags & EntityFlags.RecordToSceneReplay) != 0) alreadyMarked++;
                    if (!entity.HasTag(TargetTag) && entity.Skeleton == null) continue;
                    targets++;
                    if ((flags & EntityFlags.RecordToSceneReplay) != 0) continue;
                    entity.EntityFlags = flags | EntityFlags.RecordToSceneReplay;
                    changed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    SubModule.Log("Runtime recording target failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            SubModule.Log("Runtime recording targets: tagged_or_skeleton=" + targets + "; newly_marked=" + changed
                + "; already_marked=" + alreadyMarked + "; failed=" + failed
                + "; original scene file was not saved; agent/animation coverage requires output validation.");
            if (targets == 0 && alreadyMarked == 0)
                SubModule.Log("No dynamic recording targets found. A static scene does not establish recorded character animation.");
        }

        public override void OnEndMissionInternal()
        {
            // This callback precedes native FinalizeMission and its recording flush.
            // Do not cancel/unbind here: the owner must remain available to the hook.
            SubModule.Log("Mission ending; owner_bound=" + _bound + "; cache save pending native flush; result=" + SubModule.ReadRecordingResult());
            base.OnEndMissionInternal();
        }

        public override void OnMissionStateFinalized()
        {
            string nativeResult = SubModule.ReadRecordingResult();
            SubModule.Log("Mission finalized; native recording_result=" + nativeResult
                + "; video_export=unverified");
            _metadata.OwnerBound = _bound;
            _metadata.NativeResultJson = nativeResult;
            _metadata.Save();
            base.OnMissionStateFinalized();
        }
    }
}
