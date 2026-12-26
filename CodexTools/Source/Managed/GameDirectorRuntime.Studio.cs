using System;
using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private GameDirectorCameraBank _cameraBank;
        private long _cameraCreationRevision;
        private int _lastCreatedCameraId;
        private GameDirectorScenarioLogic _scenarioLogic;
        private long _publishedOptionsRevision = -1;
        private string _publishedOptions;
        private string _battlePlacement;
        private GameDirectorScenarioOptions _placementOptions;
        private readonly List<ArmedRoute> _armedRoutes = new List<ArmedRoute>();
        private readonly Stopwatch _studioClock = new Stopwatch();
        private DateTime _nextStudioFailureLog;
        private sealed class ArmedRoute { internal GameDirectorCommand Command; internal GameDirectorCameraDefinition Definition; internal GameDirectorRecordingTrigger Trigger; }
        private GameDirectorScenarioLogic ScenarioLogic { get { return _scenarioLogic ?? (_scenarioLogic = GameDirectorScenarioAdapter.AttachExisting(_mission)); } }
        private Agent ResolveStudioActor(int id) { Actor actor; return _actors.TryGetValue(id, out actor) && actor.Agent.IsActive() ? actor.Agent : null; }
        private GameDirectorCameraBank CameraBank
        {
            get
            {
                if (!GameDirectorProjectStorage.OutputConfirmed) throw new InvalidOperationException("请先选择并确认视频存放位置。");
                return _cameraBank ?? (_cameraBank = new GameDirectorCameraBank(_mission, ResolveStudioActor, GameDirectorProjectStorage.VideoDirectory));
            }
        }
        private GameDirectorCameraDefinition PrepareCamera(string payload)
        {
            var definition = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(payload);
            MatrixFrame frame = _ownCamera != null ? _ownCamera.Frame : _mission.GetCameraFrame();
            if (definition.Position == null) definition.Position = FromVec3(frame.origin);
            if (definition.Target == null) definition.Target = FromVec3(frame.origin - frame.rotation.u * 10);
            if (definition.TriggerCenter == null) definition.TriggerCenter = (float[])definition.Position.Clone();
            if (definition.Mode == "third" || definition.Mode == "first") RequireActor(definition.ActorId);
            if (definition.Trigger == "proximity") RequireActor(definition.TriggerActorId);
            definition.Validate(); return definition;
        }
        private void ExecuteStudio(GameDirectorCommand command)
        {
            switch (command.Op)
            {
                case "studio_record_film": RecordFilm(); break;
                case "studio_stage_film": RestageFilm(); break;
                case "studio_output":
                    _cameraBank?.SetOutputDirectory(GameDirectorProjectStorage.VideoDirectory);
                    _status = "视频目录已更新。"; break;
                case "studio_scenario": ScenarioLogic.ApplyEnvironment(GameDirectorProjectStorage.Deserialize<GameDirectorScenarioOptions>(command.StudioPayload).Copy()); _status = ScenarioLogic.ReadState().Message; break;
                case "studio_reload": GameDirectorEntry.QueueStandaloneRestart(_mission, GameDirectorProjectStorage.Deserialize<GameDirectorScenarioOptions>(command.StudioPayload).Copy()); _status = "准备重载独立场景；本场景人物与镜头将清除。"; break;
                case "studio_battle":
                    var options = GameDirectorProjectStorage.Deserialize<GameDirectorScenarioOptions>(command.StudioPayload).Copy(); ScenarioLogic.ConfigureBattle(options.Attacker, options.Defender); _status = "双方部队已布置，点击开始战斗后执行策略。"; break;
                case "studio_placement":
                    if (command.CameraMode != "attack" && command.CameraMode != "defend") throw new ArgumentException("布阵阵营无效。");
                    _placementOptions = GameDirectorProjectStorage.Deserialize<GameDirectorScenarioOptions>(command.StudioPayload).Copy();
                    var previous = ScenarioLogic.Options; if (_placementOptions.Attacker.Position == null) _placementOptions.Attacker.Position = previous.Attacker.Position; if (_placementOptions.Defender.Position == null) _placementOptions.Defender.Position = previous.Defender.Position;
                    _battlePlacement = command.CameraMode; _pendingPlacement = null; _transformActorId = 0; _status = "左键点击可行走地面布置" + (_battlePlacement == "attack" ? "进攻方" : "防守方") + "，Esc 取消。"; break;
                case "studio_battle_start": ScenarioLogic.StartBattle(); _status = "战斗已开始。"; break;
                case "studio_battle_stop": ScenarioLogic.StopBattle(); _status = "战斗已停止。"; break;
                case "studio_battle_clear": ScenarioLogic.ClearBattle(); _status = "已清除导演创建的战场部队。"; break;
                case "studio_camera_add":
                    _lastCreatedCameraId = CameraBank.Add(PrepareCamera(command.StudioPayload));
                    _cameraCreationRevision++; _status = "已添加镜头 " + _lastCreatedCameraId + "。"; break;
                case "studio_camera_update": UpdateStudioCamera(command); _status = "镜头已更新。"; break;
                case "studio_camera_remove": CameraBank.Remove(command.CameraId); if (_studioPreviewCameraId == command.CameraId) EndStudioCameraPreview(); _status = "镜头已移除。"; break;
                case "studio_camera_preview":
                    BeginStudioCameraPreview(command.CameraId); break;
                case "studio_camera_preview_exit": EndStudioCameraPreview(); break;
                case "studio_camera_capture":
                    if (IsStudioCameraPreviewActive) throw new InvalidOperationException("请先退出镜头预览，再用编辑视角更新镜头。");
                    var captured = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(command.StudioPayload);
                    captured.Position = null; captured.Target = null;
                    captured = PrepareCamera(GameDirectorProjectStorage.Serialize(captured)); captured.Id = command.CameraId; CameraBank.Update(captured);
                    _status = "已用当前编辑视角更新镜头姿态。"; break;
                case "studio_record_manual":
                    bool continuingPlan = CameraBank.IsArmed;
                    if (command.StudioPayload != null) UpdateStudioCamera(command);
                    CameraBank.StartSelected(command.CameraId); ResumeControl();
                    if (!continuingPlan) _studioClock.Stop(); _status = "已启动所选镜头录制。"; break;
                case "studio_arm_all":
                    if (command.StudioPayload != null) UpdateStudioCamera(command);
                    CameraBank.ArmSelected(command.CameraId); ResumeControl(); _studioClock.Restart(); foreach (var route in _armedRoutes) route.Trigger = new GameDirectorRecordingTrigger(route.Definition); _status = "所选镜头与人物路线使用同一启动时刻；一次录制一个镜头，F9 / Esc 停止。"; break;
                case "studio_stop_all": CameraBank.StopAll(); _studioClock.Stop(); foreach (var route in _armedRoutes) { Actor actor; if (_actors.TryGetValue(route.Command.ActorId, out actor) && actor.Route != null) StopRoute(actor); } _status = "全部录像停止，后台完成编码。"; break;
                case "studio_route_prepare":
                    var triggerDefinition = PrepareCamera(command.StudioPayload); RequireActor(command.ActorId);
                    var prepared = command.Copy(); prepared.Op = "start_route"; PrepareRoute(prepared, RequireActor(prepared.ActorId).Agent.Position);
                    if (_armedRoutes.Count >= 64) throw new InvalidOperationException("最多64条触发路线。");
                    _armedRoutes.RemoveAll(r => r.Command.ActorId == command.ActorId); _armedRoutes.Add(new ArmedRoute { Command = prepared, Definition = triggerDefinition.Copy() }); _status = "人物路线已加入触发列表；点击启动所选镜头计划。"; break;
                default: throw new ArgumentException("不支持的导演工作室操作。");
            }
        }
        private void UpdateStudioCamera(GameDirectorCommand command)
        {
            var update = PrepareCamera(command.StudioPayload);
            update.Id = command.CameraId;
            CameraBank.Update(update);
            if (_studioPreviewCameraId == command.CameraId) EndStudioCameraPreview();
        }
        public void RenderStudio(float dt)
        {
            AssertThread(); if (!IsLive) return;
            try
            {
                _cameraBank?.Tick(0); _cameraBank?.RenderTick(); AdvanceFilm();
                if (_studioClock.IsRunning) foreach (var route in _armedRoutes)
                {
                    Agent triggerActor = ResolveStudioActor(route.Definition.TriggerActorId);
                    Actor directedActor; if (!_actors.TryGetValue(route.Command.ActorId, out directedActor) || !directedActor.Agent.IsActive() || (_suspended && !directedActor.Owned)) continue;
                    if (route.Trigger != null && route.Trigger.TryStart(_cameraBank.ElapsedSeconds, triggerActor == null ? null : FromVec3(triggerActor.Position))) StartRoute(RequireActor(route.Command.ActorId), route.Command);
                }
            }
            catch (Exception error) { _status = "镜头／触发执行失败：" + error.Message; if (DateTime.UtcNow >= _nextStudioFailureLog) { _nextStudioFailureLog = DateTime.UtcNow.AddSeconds(5); SubModule.Log("Studio render tick failed: " + error); } }
        }
        private bool TryBattlePlacement(float[] ground)
        {
            if (_battlePlacement == null) return false;
            if (_battlePlacement == "attack") _placementOptions.Attacker.Position = (float[])ground.Clone(); else _placementOptions.Defender.Position = (float[])ground.Clone();
            ScenarioLogic.SetDeploymentPlan(_placementOptions.Attacker, _placementOptions.Defender); _battlePlacement = null; _placementOptions = null;
            _status = "阵地已保存；指定双方阵地后点击生成双方部队。"; return true;
        }
        private void PublishStudio(GameDirectorState state)
        {
            var scenario = ScenarioLogic.ReadState();
            state.IsStandaloneScenario = scenario.IsStandalone;
            state.BattleRunning = scenario.BattleRunning;
            state.AttackerCount = scenario.AttackerCount;
            state.DefenderCount = scenario.DefenderCount;
            state.PendingSpawnCount = scenario.PendingSpawnCount;
            state.BattleReady = scenario.IsStandalone && scenario.Options.IsBattle && scenario.PendingSpawnCount == 0 &&
                scenario.AttackerCount > 0 && scenario.DefenderCount > 0;
            state.VideoDirectory = GameDirectorProjectStorage.VideoDirectory;
            // The film, troop rosters and coordinates remain unchanged while
            // recording. Only rebuild the JSON after an actual options edit.
            if (_publishedOptionsRevision != ScenarioLogic.OptionsRevision)
            {
                _publishedOptions = GameDirectorProjectStorage.Serialize(scenario.Options);
                _publishedOptionsRevision = ScenarioLogic.OptionsRevision;
            }
            state.ScenarioPayload = _publishedOptions;
            state.ScenarioSummary = scenario.Options.Kind + " · " + scenario.Options.SceneName + "\n" + scenario.Message;
            state.CameraPayload = GameDirectorProjectStorage.Serialize(_cameraBank == null ? new GameDirectorCameraDefinition[0] : _cameraBank.Definitions);
            state.CameraCreationRevision = _cameraCreationRevision;
            state.LastCreatedCameraId = _lastCreatedCameraId;
            state.RecordingActive = _cameraBank != null && (_cameraBank.IsRecording || _cameraBank.IsArmed);
            state.StudioStatus = _cameraBank == null ? "" : _cameraBank.Status;
            state.ManualPhase = _cameraBank == null ? "" : _cameraBank.ManualPhase;
            state.WaitingCameraId = _cameraBank == null ? 0 : _cameraBank.WaitingCameraId;
            PublishFilm(state, scenario);
        }
    }
}
