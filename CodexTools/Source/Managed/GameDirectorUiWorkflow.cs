using System;
using System.Linq;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        // Keep the prompt, its label and the action in a single decision.
        // Never infer progress from a translated status string.
        private struct WorkflowStep
        {
            internal readonly string Hint, Label;
            internal readonly Action Next;
            internal WorkflowStep(string hint, string label = "", Action next = null)
            { Hint = hint; Label = label; Next = next; }
        }
        private string _lastWorkflowHint, _lastWorkflowAction;
        [DataSourceProperty] public string WorkflowHint { get { return CurrentStep().Hint; } }
        [DataSourceProperty] public string WorkflowActionText { get { return CurrentStep().Label; } }
        [DataSourceProperty] public bool HasWorkflowAction { get { return CurrentStep().Next != null; } }

        private WorkflowStep CurrentStep()
        {
            if (_state == null) return new WorkflowStep("正在读取场景。");
            if (FilmWorkspaceVisible) return new WorkflowStep("");
            if (_state.RecordingActive)
            {
                if (_state.FilmPhase == "encoding" || _state.ManualPhase == "finishing" || _state.ManualPhase == "draining")
                    return new WorkflowStep("正在保存视频。保存完成后可以继续编辑。");
                if (_state.ManualPhase == "waiting")
                {
                    if (!RecordingPage) return new WorkflowStep("已启动录制计划。可回录制页查看。", "查看录制计划", ExecuteRecordingPage);
                    if (_state.WaitingCameraId > 0)
                        return new WorkflowStep("镜头 " + _state.WaitingCameraId + " 已就绪，等待手动开始。", "现在开始录制", StartWaitingTake);
                    return new WorkflowStep("正在等待触发条件。可停止计划后修改。");
                }
                return new WorkflowStep("正在录制。按 F9 或 Esc 可提前结束。");
            }
            if (_drawingRoute)
                return DrawingPoints.Count < 2
                    ? new WorkflowStep("左键点地面，至少放两点。Esc 取消。")
                    : new WorkflowStep("继续加点，或按空格完成。Esc 取消。", "完成绘制", ExecuteFinishRoute);
            if (_state.PendingPlacement || _state.PendingSceneTool)
            {
                if (_state.SceneTool == GameDirectorSceneTool.DeployAttacker)
                    return new WorkflowStep("左键点地面放置进攻方。Esc 取消。");
                if (_state.SceneTool == GameDirectorSceneTool.DeployDefender)
                    return new WorkflowStep("左键点地面放置防守方。Esc 取消。");
                if (_state.PendingPlacement || _state.SceneTool == GameDirectorSceneTool.PlaceActor)
                    return new WorkflowStep("左键点地面放下新人物。Esc 取消。");
            }
            if (CameraPreviewActive) return new WorkflowStep("正在预览机位。按 Esc 回到编辑视角。");
            if (ScenePage)
                return IsStandaloneScenario
                    ? new WorkflowStep("调整光照和时间后，点应用。", "去放人物", ExecuteCharacterPage)
                    : new WorkflowStep("沿用当前场景的环境和人物。", "去选人物", ExecuteCharacterPage);
            if (BattlePage && IsBattleScene) return DeploymentStep();
            if (RecordingPage)
            {
                if (!HasSelectedCamera)
                    return NoStudioCameras ? new WorkflowStep("先取景并保存一个手动镜头。", "去设镜头", ExecuteCameraPage)
                        : new WorkflowStep("在镜头列表里选择要录制的机位。", "去选镜头", ExecuteCameraPage);
                return new WorkflowStep("确认时长和声音，点录制。F9 提前结束。");
            }
            if (CameraPage)
            {
                if (CameraUsesPath && _studioCameraPoints.Count < 2)
                    return new WorkflowStep("先在地面画出相机移动的路线。", "画镜头路线", ExecuteDrawCameraRoute);
                if (CameraUsesActor && _studioFollowActorId <= 0)
                {
                    if (_actorId > 0) return new WorkflowStep("跟拍前，先把机位绑定到选中的人物。", "绑定当前人物", ExecuteBindCameraActor);
                    if (_state.Actors != null && _state.Actors.Length > 0)
                        return new WorkflowStep("选择一个演员作为跟拍对象。", "选择人物", () => OpenPicker("actor", "选择跟拍对象"));
                    return new WorkflowStep("跟拍需要一名演员。可以先放一个人物。", "新建人物", ExecuteEditorNewActor);
                }
                if (!HasSelectedCamera)
                    return new WorkflowStep("按住右键取景，再保存这个机位。", "保存当前机位", ExecuteAddCamera);
                return new WorkflowStep("可先预览。改过机位请更新所选镜头。", "去录制", ExecuteRecordingPage);
            }
            if (CharacterPage || RoutePage)
            {
                bool hasPeople = _state.Actors != null && _state.Actors.Length > 0;
                bool selected = hasPeople && _actorId > 0 && _state.Actors.Any(a => a.Id == _actorId);
                if (!selected)
                {
                    if (hasPeople) return new WorkflowStep("先选一个演员，再编辑动作或路线。", "选择人物",
                        () => OpenPicker("actor", "要控制哪个人物？"));
                    string hint = _points.Count > 0 ? "已画的路线会保留。先给它选一个演员。" :
                        _state.AttackerCount + _state.DefenderCount > 0 ? "部队在布阵页管理。这里可单独放演员。" :
                        IsStandaloneScenario ? "先选人物模板，再左键点地面放置。" : "可左键点场中人物，也可新建演员。";
                    return new WorkflowStep(hint, "新建人物", ExecuteEditorNewActor);
                }
                bool hasPath = _points.Count >= 2 || !string.IsNullOrEmpty(Id("path"));
                if (CharacterPage)
                    return new WorkflowStep("T 移动，R 旋转。站着不动可直接设镜头。",
                        hasPath || Steps.Count > 0 ? "继续编排路线" : "给人物画路线", ExecuteRoutePage);
                if (!hasPath && Steps.Count == 0)
                    return new WorkflowStep("给当前人物画一条路，空格完成。", "开始画路线", ExecuteDrawRoute);
                if (hasPath && Steps.Count == 0)
                    return new WorkflowStep("路线已就绪。添加行走后即可播放。", "添加行走", ExecuteAddWalkingStep);
                if (!hasPath && Steps.Any(s => s.Value.EndPercent >= 0))
                    return new WorkflowStep("已有行走片段，请补上地面路线。", "画人物路线", ExecuteDrawRoute);
                return new WorkflowStep("点播放路线试走，满意后再设镜头。", "去设镜头", ExecuteCameraPage);
            }
            return new WorkflowStep("调整后保存设置，或切回拍摄工具。");
        }

        private void StartWaitingTake()
        {
            // Trigger the already armed slot, even if the user has since
            // selected another camera. Never overwrite it with an unsaved draft.
            if (_state.RecordingActive && _state.WaitingCameraId > 0 && _state.ManualPhase == "waiting")
                StudioSend("studio_record_manual", cameraId: _state.WaitingCameraId);
        }

        private WorkflowStep DeploymentStep()
        {
            if (_state.PendingSpawnCount > 0) return new WorkflowStep("正在生成人物，还剩 " + _state.PendingSpawnCount + " 人。");
            if (_state.BattleRunning) return new WorkflowStep("正在对战。停止后可调整部队。");
            if (_state.BattleReady)
                return new WorkflowStep("场上 " + _state.AttackerCount + " 对 " + _state.DefenderCount + "。可试战或先设镜头。", "去设镜头", ExecuteCameraPage);
            foreach (bool attack in new[] { true, false })
            {
                if ((attack ? _attackRoster : _defendRoster).Count > 0 ||
                    !string.IsNullOrEmpty(Id(attack ? "battle_attack_leader" : "battle_defend_leader"))) continue;
                string key = attack ? "battle_attack_troop" : "battle_defend_troop";
                string side = attack ? "进攻方" : "防守方";
                if (!string.IsNullOrEmpty(Id(key)))
                    return new WorkflowStep("选好兵种和人数后，点添加" + side + "。");
                return new WorkflowStep("先给" + side + "选兵种、设置人数。", "选" + side + "兵种",
                    () => OpenPicker(key, "选择" + side + "兵种"));
            }
            if (string.IsNullOrWhiteSpace(Value("attack_pos")))
                return new WorkflowStep("部队名单已填好，先确定进攻方位置。", "定位进攻方", ExecuteDeployAttacker);
            if (string.IsNullOrWhiteSpace(Value("defend_pos")))
                return new WorkflowStep("再给防守方选一块可行走的地面。", "定位防守方", ExecuteDeployDefender);
            return new WorkflowStep("两处位置已选好。点生成双方，再开始战斗。");
        }

        public void ExecuteWorkflowNext()
        {
            if (!WorkspaceEnabled) return;
            var step = CurrentStep();
            if (step.Next == null) return;
            MarkScenePointerHandled();
            step.Next();
            NotifyWorkflow();
        }

        private void NotifyWorkflow()
        {
            var step = CurrentStep();
            if (_lastWorkflowHint != step.Hint)
            {
                _lastWorkflowHint = step.Hint;
                OnPropertyChanged("WorkflowHint");
            }
            if (_lastWorkflowAction != step.Label)
            {
                _lastWorkflowAction = step.Label;
                OnPropertyChanged("WorkflowActionText");
                OnPropertyChanged("HasWorkflowAction");
                NotifyContextActions();
            }
        }
    }
}
