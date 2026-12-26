using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        // Preserve raw edits, including an unfinished numeric entry, per camera.
        // These drafts never borrow the actor route buffer or actor selection.
        private sealed class CameraEditorDraft
        {
            internal Dictionary<string, string> Fields;
            internal string Mode, Trigger, TriggerActor, TriggerActorName;
            internal bool GameAudio;
            internal int FollowActor;
            internal float[][] Points;
        }
        private readonly Dictionary<int, CameraEditorDraft> _cameraEditorDrafts = new Dictionary<int, CameraEditorDraft>();
        private CameraEditorDraft _savedCameraForm, _blankCameraForm;
        private long _cameraCreationRevision;
        private string _lastCameraPayload, _cameraPlanRevision;
        [DataSourceProperty] public string CameraRouteSummary { get { return "独立镜头路线：" + _studioCameraPoints.Count + " / 64 个点"; } }
        [DataSourceProperty] public string CameraActorSummary { get { return _studioFollowActorId > 0 ? "跟随人物 " + _studioFollowActorId : "未绑定跟随人物"; } }
        private float[][] CopyStudioCameraPoints() { return _studioCameraPoints.Select(p => (float[])p.Clone()).ToArray(); }
        private void NotifyCameraDraft() { OnPropertyChanged("RecordGameAudio"); OnPropertyChanged("GameAudioCaption"); OnPropertyChanged("CameraRouteSummary"); OnPropertyChanged("CameraActorSummary"); NotifyWorkflow(); }
        private CameraEditorDraft CaptureCameraForm()
        {
            return new CameraEditorDraft {
                Fields = _studioFields.Where(p => CameraFields.Contains(p.Value)).ToDictionary(p => p.Key, p => p.Value.Value),
                Mode = Id("shot_mode"), Trigger = Id("record_trigger"), TriggerActor = Id("trigger_actor"), TriggerActorName = Name("trigger_actor", "当前选中人物"),
                GameAudio = _recordGameAudio, FollowActor = _studioFollowActorId, Points = CopyStudioCameraPoints()
            };
        }
        private bool CameraFormChanged()
        {
            return _savedCameraForm == null || _savedCameraForm.Fields.Any(p => Value(p.Key) != p.Value)
                || _savedCameraForm.GameAudio != _recordGameAudio || _savedCameraForm.Mode != Id("shot_mode") || _savedCameraForm.Trigger != Id("record_trigger")
                || _savedCameraForm.TriggerActor != Id("trigger_actor") || _savedCameraForm.FollowActor != _studioFollowActorId
                || _savedCameraForm.Points.Length != _studioCameraPoints.Count
                || _savedCameraForm.Points.Where((p, i) => !p.SequenceEqual(_studioCameraPoints[i])).Any();
        }
        private bool RestoreCameraEditorDraft(int id)
        {
            CameraEditorDraft draft; if (!_cameraEditorDrafts.TryGetValue(id, out draft)) return false;
            foreach (var field in draft.Fields) _studioFields[field.Key].Value = field.Value;
            _recordGameAudio = draft.GameAudio;
            _ids["shot_mode"] = draft.Mode; _ids["record_trigger"] = draft.Trigger;
            _ids["trigger_actor"] = draft.TriggerActor; _names["trigger_actor"] = draft.TriggerActorName;
            _studioFollowActorId = draft.FollowActor; _studioCameraPoints.Clear(); _studioCameraPoints.AddRange(draft.Points.Select(p => (float[])p.Clone()));
            NotifyCameraDraft(); RefreshStudioControls(); RefreshControls(); return true;
        }
        private void PollCameraDefinitions(string payload)
        {
            bool replacingPlan = _state.DraftPlanRevision != _cameraPlanRevision;
            if (!replacingPlan && _lastCameraPayload == payload && _cameraCreationRevision == _state.CameraCreationRevision) return;
            var next = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition[]>(payload);
            var previous = _studioDefinitions;
            _studioDefinitions = next;
            if (replacingPlan) {
                _cameraEditorDrafts.Clear();
                _studioCameraId = 0; _savedCameraForm = null;
                _cameraEditorDrafts[0] = _blankCameraForm;
                RestoreCameraEditorDraft(0);
                _cameraPlanRevision = _state.DraftPlanRevision;
            }
            foreach (var old in previous)
            {
                var current = next.FirstOrDefault(c => c.Id == old.Id);
                if (current == null || GameDirectorProjectStorage.Serialize(current) != GameDirectorProjectStorage.Serialize(old))
                {
                    _cameraEditorDrafts.Remove(old.Id);
                    if (_studioCameraId == old.Id)
                    {
                        ExecuteCancelRoute();
                        if (current != null) LoadStudioCamera(current);
                        else { _studioCameraId = 0; _savedCameraForm = null; RestoreCameraEditorDraft(0); }
                    }
                }
            }
            StudioCameras.Clear();
            foreach (var camera in next) {
                int id = camera.Id;
                string name = id + " · " + camera.Name + " · " + GameDirectorDisplayNames.Mode(camera.Mode);
                StudioCameras.Add(new GameDirectorUiChoiceVM(name, () => {
                    SelectStudioCamera(id);
                    if (!RecordingPage) ExecuteCameraPage();
                }, GameDirectorDisplayNames.Trigger(camera.Trigger)));
            }
            if (_cameraCreationRevision != _state.CameraCreationRevision)
                SelectStudioCamera(_state.LastCreatedCameraId);
            _cameraCreationRevision = _state.CameraCreationRevision;
            _lastCameraPayload = payload;
            RefreshCameraSelection();
        }
        private void RefreshCameraSelection()
        {
            for (int i = 0; i < StudioCameras.Count; i++)
                StudioCameras[i].IsSelected = _studioDefinitions[i].Id == _studioCameraId;
            OnPropertyChanged("HasSelectedCamera");
            OnPropertyChanged("NoStudioCameras");
            OnPropertyChanged("RecordingTargetSummary");
            RefreshWorkspaceContext();
        }
        public void ExecuteBindCameraActor() { Guard(() => { if (_actorId <= 0) throw new InvalidOperationException("请先从场景对象选择人物。"); _studioFollowActorId = _actorId; NotifyCameraDraft(); RefreshStudioControls(); Status = "镜头跟随人物已绑定。保存或更新机位后生效。"; }); }
        public void ExecuteCopyActorRouteToCamera()
        {
            Guard(() => {
                if (!string.IsNullOrEmpty(Id("path")) || _points.Count < 2) throw new InvalidOperationException("请先完成至少两个点的人物路线；资源路线请直接使用镜头画线。");
                ExecuteCancelRoute(); _studioCameraPoints.Clear(); _studioCameraPoints.AddRange(CopyPoints());
                _ids["shot_mode"] = "path"; NotifyCameraDraft(); RefreshStudioControls(); Status = "人物路线已复制为独立镜头路线；之后各自编辑互不影响。";
            });
        }
        public void ExecuteClearCameraRoute() { ExecuteCancelRoute(); _studioCameraPoints.Clear(); NotifyCameraDraft(); Status = "已清空镜头路线草稿，人物路线保留。"; }
        public void ExecuteExitCameraPreview() { StudioSend("studio_camera_preview_exit"); }
        public void ExecuteCaptureCameraView() { Guard(() => { if (_studioCameraId <= 0) throw new ArgumentException("请先选择录像镜头。"); StudioSend("studio_camera_capture", CameraDraft(), _studioCameraId); }); }
    }
}
