using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public interface IGameDirectorUiSession
    {
        GameDirectorState ReadState();
        GameDirectorResourcePage ReadResources(string kind, int offset, int limit, string search, int actorId);
        string Enqueue(GameDirectorCommand command);
    }

    public sealed class GameDirectorUiChoiceVM : ViewModel
    {
        private readonly Action _select;
        private bool _isSelected;
        public GameDirectorUiChoiceVM(string name, Action select, string detail = "") { Name = name ?? ""; Detail = detail ?? ""; _select = select; }
        [DataSourceProperty] public string Name { get; private set; }
        [DataSourceProperty] public string Detail { get; private set; }
        [DataSourceProperty] public bool IsSelected { get { return _isSelected; } internal set { if (_isSelected == value) return; _isSelected = value; OnPropertyChangedWithValue(value, "IsSelected"); } }
        public void ExecuteSelect() { _select(); }
    }

    public sealed class GameDirectorUiStepVM : ViewModel
    {
        private readonly Action _select;
        internal readonly DirectorRouteStep Value;
        private string _name;
        internal GameDirectorUiStepVM(DirectorRouteStep value, Action select) { Value = value; _select = select; }
        [DataSourceProperty] public string Name { get { return _name; } internal set { _name = value; OnPropertyChangedWithValue(value, "Name"); } }
        public void ExecuteSelect() { _select(); }
    }

    // All callbacks here read published data or enqueue DTOs. Raycasts and camera
    // calls belong to MissionView; mission Tick belongs to the mission logic.
    public sealed partial class GameDirectorUiVM : ViewModel
    {
        private const int PageSize = 128;
        private readonly IGameDirectorUiSession _session;
        private readonly Action _close;
        private readonly Dictionary<string, string> _ids = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        private readonly List<float[]> _points = new List<float[]>();
        private string _pickerKind = "", _filter = "", _status = "正在读取当前场景。", _pickerTitle = "", _pageText = "";
        private string _lastRuntimeStatus = "", _planName = "director_plan", _draftRevision;
        private int _offset, _total, _actorId, _lastSceneActorId, _selectedStep = -1;
        private float _poll, _speed = GameDirectorDefaults.Read().DefaultWalkSpeed;
        private bool _pickerVisible, _drawingRoute, _pickerWaiting;
        private GameDirectorState _state;
        private GameDirectorSceneTool _activeSceneTool;
        public GameDirectorUiVM(IGameDirectorUiSession session, Action close)
        {
            _session = session ?? throw new ArgumentNullException("session"); _close = close ?? delegate { };
            _ids["camera"] = "free"; _ids["route_mode"] = "nav"; _ids["action"] = "__pose__";
            _names["camera"] = "自由镜头"; _names["route_mode"] = "导航避障"; _names["action"] = "保持当前姿态";
            Controls = new MBBindingList<GameDirectorUiChoiceVM>(); Choices = new MBBindingList<GameDirectorUiChoiceVM>();
            Steps = new MBBindingList<GameDirectorUiStepVM>(); InitializeStudio(); RefreshControls(); Poll();
        }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> Controls { get; private set; }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> Choices { get; private set; }
        [DataSourceProperty] public MBBindingList<GameDirectorUiStepVM> Steps { get; private set; }
        [DataSourceProperty] public string Title { get { return "场景动画导演"; } }
        [DataSourceProperty] public string Status { get { return _status; } private set { _status = value ?? ""; OnPropertyChangedWithValue(_status, "Status"); } }
        [DataSourceProperty] public string PickerTitle { get { return _pickerTitle; } private set { _pickerTitle = value; OnPropertyChangedWithValue(value, "PickerTitle"); } }
        [DataSourceProperty] public string PageText { get { return _pageText; } private set { _pageText = value; OnPropertyChangedWithValue(value, "PageText"); } }
        [DataSourceProperty] public bool PickerVisible { get { return _pickerVisible; } private set { if (_pickerVisible != value) MarkScenePointerHandled(); _pickerVisible = value; OnPropertyChangedWithValue(value, "PickerVisible"); OnPropertyChanged("WorkspaceVisible"); OnPropertyChanged("WorkspaceEnabled"); OnPropertyChanged("WorkspaceModalVisible"); } }
        [DataSourceProperty] public string FilterText { get { return _filter; } set { _filter = (value ?? "").Substring(0, Math.Min(256, (value ?? "").Length)); _offset = 0; OnPropertyChangedWithValue(_filter, "FilterText"); if (PickerVisible) LoadPage(); } }
        [DataSourceProperty] public string PlanName { get { return _planName; } set { _planName = (value ?? "").Substring(0, Math.Min(64, (value ?? "").Length)); OnPropertyChangedWithValue(_planName, "PlanName"); } }
        [DataSourceProperty] public string StepSettings { get { return _selectedStep < 0 || _selectedStep >= Steps.Count ? "选择要调整的片段" : "正在调整第 " + (_selectedStep + 1) + " 个片段"; } }
        [DataSourceProperty] public string SceneHint
        {
            get
            {
                if (CameraPreviewActive) return "镜头预览 · Esc 返回编辑视角";
                if (DrawingRoute) return RouteDrawingHint;
                if (GizmoDragging) return "拖动中 · Ctrl 吸附 · 松开左键应用 · Esc 撤回本次拖动";
                switch (_activeSceneTool)
                {
                    case GameDirectorSceneTool.PlaceActor: return "放置人物 · 左键点击地面 · Esc 取消";
                    case GameDirectorSceneTool.DeployAttacker: return "布置进攻方 · 左键点击可行走地面 · Esc 取消";
                    case GameDirectorSceneTool.DeployDefender: return "布置防守方 · 左键点击可行走地面 · Esc 取消";
                    case GameDirectorSceneTool.MoveActor: return "移动人物 · 拖动坐标轴 · R 切换旋转 · Esc 返回选择";
                    case GameDirectorSceneTool.RotateActor: return "旋转人物 · 拖动圆环 · T 切换移动 · Esc 返回选择";
                    default: return "左键选人    右键转向    右键 + WASD 移动";
                }
            }
        }
        private bool SceneToolActive(GameDirectorSceneTool tool) { return !DrawingRoute && !CameraPreviewActive && _activeSceneTool == tool; }
        [DataSourceProperty] public bool SelectToolActive { get { return SceneToolActive(GameDirectorSceneTool.Select); } }
        [DataSourceProperty] public bool MoveToolActive { get { return SceneToolActive(GameDirectorSceneTool.MoveActor); } }
        [DataSourceProperty] public bool RotateToolActive { get { return SceneToolActive(GameDirectorSceneTool.RotateActor); } }
        private void NotifySceneTool()
        {
            OnPropertyChanged("SceneHint");
            OnPropertyChanged("HasActorTools");
            NotifyContextActions();
            if (_state != null) NotifyWorkflow();
            OnPropertyChanged("SelectToolActive"); OnPropertyChanged("MoveToolActive"); OnPropertyChanged("RotateToolActive");
        }
        [DataSourceProperty] public bool DrawingRoute { get { return _drawingRoute; } }
        public void Tick(float dt) { _poll += Math.Max(0, dt); if (_poll >= .4f) { _poll = 0; Poll(); } }
        internal void RefreshSelection()
        {
            // The runtime publishes world picks immediately. Do not let a quick
            // follow-up T/R/F command target the previously inspected actor.
            _poll = 0;
            Poll();
        }
        private void Poll()
        {
            try {
                bool wasPaused = ScenePaused;
                bool wasStandalone = IsStandaloneScenario;
                _state = _session.ReadState(); if (_state == null) return;
                if (wasPaused != ScenePaused) { OnPropertyChanged("ScenePaused"); OnPropertyChanged("ScenePlaying"); }
                if (wasStandalone != IsStandaloneScenario) OnPropertyChanged("UsesMissionEnvironment");
                if (_activeSceneTool != _state.SceneTool) { _activeSceneTool = _state.SceneTool; NotifySceneTool(); }
                RefreshSceneActorList();
                if (_state.SelectedActorId != _lastSceneActorId) {
                    _lastSceneActorId = _state.SelectedActorId; SelectActor(_state.SelectedActorId);
                    if (PickerVisible && _pickerKind == "action") { _offset = 0; LoadPage(); }
                }
                if (!string.IsNullOrEmpty(_state.DraftPlanRevision) && _draftRevision != _state.DraftPlanRevision) { _draftRevision = _state.DraftPlanRevision; RestoreDraft(_state); }
                if (_lastRuntimeStatus != _state.Status) { _lastRuntimeStatus = _state.Status; if (!string.IsNullOrEmpty(_state.Status)) Status = _state.Status; }
                if (PickerVisible && _pickerWaiting) LoadPage();
                PollStudio();
                RefreshActorEditing();
                RefreshWorkspaceContext();
            } catch (Exception ex) { Status = "场景状态读取失败：" + ex.Message; }
        }
        private void Send(GameDirectorCommand command) { try { Status = _session.Enqueue(command); _poll = .4f; } catch (Exception ex) { Status = "操作失败：" + ex.Message; } }
        private string Id(string kind) { string value; return _ids.TryGetValue(kind, out value) ? value : ""; }
        private void SelectActor(int id)
        {
            if (_actorId != id) { _ids["action"] = "__pose__"; _names["action"] = "保持当前姿态"; }
            _actorId = id;
            RefreshControls();
            RefreshActorEditing();
            RefreshWorkspaceContext();
        }
        private string Name(string kind, string fallback) { string value; return _names.TryGetValue(kind, out value) ? value : fallback; }
        private void RefreshControls()
        {
            Controls.Clear(); ClearWorkspaceControls();
            AddControl("character", "人物", "请选择");
            foreach (var pair in new[] { new[] {"head","头部"}, new[] {"body","身体"}, new[] {"leg","腿部"}, new[] {"gloves","手部"}, new[] {"cape","披肩"}, new[] {"weapon0","武器 1"}, new[] {"weapon1","武器 2"}, new[] {"weapon2","武器 3"}, new[] {"weapon3","武器 4"} }) AddControl(pair[0], pair[1], "人物原装备");
            var actor = _state == null || _state.Actors == null ? null : _state.Actors.FirstOrDefault(a => a.Id == _actorId);
            var actorControl = new GameDirectorUiChoiceVM("控制人物：" + (actor == null ? "请选择" : ActorName(actor)) + " ▼", () => OpenPicker("actor", "选择场景人物")); Controls.Add(actorControl); AddWorkspaceControl("actor", actorControl);
            AddControl("action", "动作", "请选择"); AddControl("path", "原版路线", "点画地面路线");
            AddControl("route_mode", "路线移动", "导航避障"); AddControl("camera", "镜头", "自由镜头"); AddControl("sound", "音频事件", "请选择");
            AddStudioResourceControls(); RefreshCharacterComposer();
            RefreshWorkspaceContext();
        }
        private void AddControl(string kind, string label, string fallback) { var control = new GameDirectorUiChoiceVM(label + "：" + Name(kind, fallback) + " ▼", () => OpenPicker(kind, "选择" + label)); Controls.Add(control); AddWorkspaceControl(kind, control); }
        private void OpenPicker(string kind, string title) { _pickerKind = kind; PickerTitle = title; _filter = ""; OnPropertyChangedWithValue(_filter, "FilterText"); _offset = 0; PickerVisible = true; LoadPage(); }
        private void LoadPage()
        {
            Choices.Clear(); _pickerWaiting = false;
            try {
                if (_pickerKind == "actor" || _pickerKind == "trigger_actor" || _pickerKind == "route_trigger_actor") {
                    var actors = _state == null || _state.Actors == null ? new GameDirectorActorInfo[0] : _state.Actors;
                    var matches = actors.Where(a => string.IsNullOrEmpty(_filter) || ActorName(a).IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0 || (a.CharacterId ?? "").IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0).ToArray(); _total = matches.Length;
                    string selectionKind = _pickerKind;
                    foreach (var actor in matches.Skip(_offset).Take(PageSize)) {
                        int selected = actor.Id; string label = ActorName(actor);
                        Choices.Add(new GameDirectorUiChoiceVM(label, () => {
                            if (selectionKind == "actor") { SelectActor(selected); Send(new GameDirectorCommand { Op = "select_actor", ActorId = selected }); }
                            else { _ids[selectionKind] = selected.ToString(CultureInfo.InvariantCulture); _names[selectionKind] = label; RefreshControls(); }
                            PickerVisible = false;
                        }, "人物 " + selected.ToString(CultureInfo.InvariantCulture) + " · " + actor.CharacterId));
                    }
                } else if (_pickerKind == "camera" || _pickerKind == "route_mode") {
                    var values = _pickerKind == "camera" ? new[] {new[] {"free","自由镜头"},new[] {"fixed","固定镜头"},new[] {"third","第三人称跟随"},new[] {"first","第一人称跟随"},new[] {"path","镜头路线"}} : new[] {new[] {"nav","导航避障"},new[] {"exact","严格沿路线"}};
                    _total = values.Length; foreach (var value in values) AddChoice(value[0], value[1]);
                } else {
                    if (_offset == 0 && _pickerKind != "character" && _pickerKind != "path" && _pickerKind != "sound" && !_pickerKind.StartsWith("battle_", StringComparison.Ordinal)) {
                        if (_pickerKind == "action") AddChoice("__pose__", "保持当前姿态");
                        else { AddChoice("", "人物原装备"); AddChoice("__none__", "不装备"); }
                    }
                    string resourceKind = _pickerKind.StartsWith("weapon", StringComparison.Ordinal) ? "weapon" : _pickerKind.StartsWith("battle_", StringComparison.Ordinal) ? "character" : _pickerKind;
                    var page = _session.ReadResources(resourceKind, _offset, PageSize, _filter, resourceKind == "action" ? _actorId : 0);
                    if (page == null) { Status = "资源目录暂不可用。"; _total = 0; }
                    else { _total = page.Total; if (page.Items != null) foreach (var resource in page.Items.Take(PageSize)) AddChoice(resource.Id, GameDirectorDisplayNames.ResourceTitle(resourceKind, resource.Id, resource.Name)); _pickerWaiting = page.State == "loading"; if (page.State != "ready") Status = page.Message; }
                }
                PageText = _total == 0 ? "暂无资源" : (_offset + 1) + "–" + Math.Min(_offset + PageSize, _total) + " / " + _total;
            } catch (Exception ex) { Status = "目录读取失败：" + ex.Message; }
        }
        private void AddChoice(string id, string name)
        {
            string kind = _pickerKind; Choices.Add(new GameDirectorUiChoiceVM(name, () => { _ids[kind] = id; _names[kind] = name; PickerVisible = false; RefreshControls(); Status = kind == "character" ? "已选人物模板。确认外观和装备后，点击放置并左键选择地面。" : "已选择 " + name; }, id));
        }
        public void ExecutePreviousPage() { if (_offset > 0) { _offset = Math.Max(0, _offset - PageSize); LoadPage(); } }
        public void ExecuteNextPage() { if (_offset + PageSize < _total) { _offset += PageSize; LoadPage(); } }
        public void ExecuteClosePicker() { PickerVisible = false; }
        public void ExecuteSpawn()
        {
            if (string.IsNullOrEmpty(Id("character"))) { Status = "请先从人物列表选择人物。"; return; }
            if (_drawingRoute) ExecuteCancelRoute();
            Send(new GameDirectorCommand { Op = "spawn_actor", CharacterId = Id("character"), EquipmentIds = new[] {Id("head"),Id("body"),Id("leg"),Id("gloves"),Id("cape"),Id("weapon0"),Id("weapon1"),Id("weapon2"),Id("weapon3")} });
        }
        public void ExecuteRemoveActor() { Send(new GameDirectorCommand { Op = "remove_actor", ActorId = _actorId }); }
        public void ExecutePlayAction() { if (Id("action") == "__pose__" || string.IsNullOrEmpty(Id("action"))) { Status = "请从动作列表选择动作。"; return; } Send(new GameDirectorCommand { Op = "play_action", ActorId = _actorId, ActionId = Id("action"), Speed = 1, Loop = true }); }
        public void ExecuteStopAction() { Send(new GameDirectorCommand { Op = "stop_action", ActorId = _actorId }); }
        public void ExecuteAddWalkingStep() { AddStep(100); }
        public void ExecuteAddStationaryStep() { AddStep(-1); }
        private void AddStep(float end) { if (Steps.Count >= 64) { Status = "最多 64 个时序片段。"; return; } int index = Steps.Count; var value = new DirectorRouteStep { EndPercent = end, Duration = GameDirectorDefaults.Read().DefaultRouteStepSeconds, Animation = Id("action") == "__pose__" ? "" : Id("action"), Loop = true }; Steps.Add(new GameDirectorUiStepVM(value, () => { _selectedStep = Steps.IndexOf(Steps.First(s => ReferenceEquals(s.Value, value))); RefreshStepNames(); })); _selectedStep = index; RefreshStepNames(); }
        private void RefreshStepNames()
        {
            for (int i = 0; i < Steps.Count; i++)
            {
                var step = Steps[i].Value;
                Steps[i].Name = (i == _selectedStep ? "已选 " : "") + (i + 1) + ". " +
                    (step.EndPercent < 0 ? "原地动作" : "走到 " + step.EndPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%") +
                    " · " + step.Duration.ToString("0.#", CultureInfo.InvariantCulture) + " 秒";
            }
            OnPropertyChanged("StepSettings");
            OnPropertyChanged("HasRouteSteps");
            OnPropertyChanged("CanPlayRoute");
            if (_state != null) NotifyWorkflow();
        }
        private DirectorRouteStep SelectedStep() { return _selectedStep >= 0 && _selectedStep < Steps.Count ? Steps[_selectedStep].Value : null; }
        public void ExecuteDurationLess() { var step = SelectedStep(); if (step != null) { step.Duration = Math.Max(.1f, step.Duration - .5f); RefreshStepNames(); } }
        public void ExecuteDurationMore() { var step = SelectedStep(); if (step != null) { step.Duration = Math.Min(120, step.Duration + .5f); RefreshStepNames(); } }
        public void ExecutePercentLess() { var step = SelectedStep(); if (step != null && step.EndPercent >= 0) { step.EndPercent = Math.Max(0, step.EndPercent - 5); RefreshStepNames(); } }
        public void ExecutePercentMore() { var step = SelectedStep(); if (step != null && step.EndPercent >= 0) { step.EndPercent = Math.Min(100, step.EndPercent + 5); RefreshStepNames(); } }
        public void ExecuteAssignStepAction() { var step = SelectedStep(); if (step != null) { step.Animation = Id("action") == "__pose__" ? "" : Id("action"); Status = "所选片段已绑定当前动作。"; } }
        public void ExecuteToggleStepLoop() { var step = SelectedStep(); if (step != null) { step.Loop = !step.Loop; Status = step.Loop ? "所选片段动作循环播放。" : "所选片段动作播放一次。"; } }
        public void ExecuteDeleteStep() { if (SelectedStep() != null) { Steps.RemoveAt(_selectedStep); _selectedStep = Math.Min(_selectedStep, Steps.Count - 1); RefreshStepNames(); } }
        public void ExecuteStepUp() { MoveStep(-1); }
        public void ExecuteStepDown() { MoveStep(1); }
        private void MoveStep(int offset) { int target = _selectedStep + offset; if (SelectedStep() == null || target < 0 || target >= Steps.Count) return; var step = Steps[_selectedStep]; Steps.RemoveAt(_selectedStep); Steps.Insert(target, step); _selectedStep = target; RefreshStepNames(); }
        private float[][] CopyPoints() { return _points.Count == 0 ? null : _points.Select(p => (float[])p.Clone()).ToArray(); }
        private DirectorRouteStep[] CopySteps() { return Steps.Count == 0 ? null : Steps.Select(s => s.Value.Clone()).ToArray(); }
        public void ExecutePlayRoute() { if (Steps.Count == 0) { Status = "请先添加路线行走或原地动作片段。"; return; } if (_drawingRoute) { FinishDrawing(); if (_drawingRoute) return; } Send(new GameDirectorCommand { Op = "start_route", ActorId = _actorId, PathName = Id("path"), Points = CopyPoints(), Steps = CopySteps(), RouteMode = Id("route_mode"), Speed = _speed, Duration = Steps.Sum(s => s.Value.Duration) }); }
        public void ExecuteStopRoute() { Send(new GameDirectorCommand { Op = "stop_route", ActorId = _actorId }); }
        public void ExecuteApplyCamera() { Send(new GameDirectorCommand { Op = "set_camera", ActorId = _actorId, CameraMode = Id("camera"), PathName = Id("path"), Points = CopyPoints(), Duration = Math.Max(1, Steps.Sum(s => s.Value.Duration)) }); }
        public void ExecutePlaySound() { Send(new GameDirectorCommand { Op = "play_sound", SoundId = Id("sound") }); }
        public void ExecuteStopSound() { Send(new GameDirectorCommand { Op = "stop_sounds" }); }
        public void ExecutePause() { Send(new GameDirectorCommand { Op = "set_time_scale", TimeScale = 0 }); }
        public void ExecuteResume() { Send(new GameDirectorCommand { Op = "resume_director" }); Send(new GameDirectorCommand { Op = "set_time_scale", TimeScale = 1 }); }
        public void ExecuteReset() { Send(new GameDirectorCommand { Op = "clear_actors" }); _points.Clear(); Steps.Clear(); _selectedStep = -1; _drawingRoute = false; ClearRouteOverlay(); NotifyRouteDrawing(); RefreshStepNames(); }
        public void ExecuteSave() { Send(new GameDirectorCommand { Op = "save_plan", PlanName = _planName, ActorId = _actorId, PathName = Id("path"), Points = CopyPoints(), Steps = CopySteps(), RouteMode = Id("route_mode"), CameraMode = Id("camera") }); }
        public void ExecuteLoad() { Send(new GameDirectorCommand { Op = "load_plan", PlanName = _planName }); }
        public void ExecuteClose() { _close(); }
        public void ShowError(string message) { Status = message; }
        private void RestoreDraft(GameDirectorState state)
        {
            _points.Clear(); if (state.DraftPoints != null) foreach (var point in state.DraftPoints.Take(64)) if (point != null && point.Length == 3) _points.Add((float[])point.Clone());
            Steps.Clear(); _selectedStep = -1;
            if (state.DraftSteps != null) foreach (var source in state.DraftSteps.Take(64)) {
                var step = source.Clone();
                Steps.Add(new GameDirectorUiStepVM(step, () => { _selectedStep = Steps.IndexOf(Steps.First(s => ReferenceEquals(s.Value, step))); RefreshStepNames(); }));
            }
            _drawingRoute = false; _ids["path"] = state.DraftPathName ?? ""; _names["path"] = string.IsNullOrEmpty(state.DraftPathName) ? "点画地面路线" : GameDirectorDisplayNames.Resource("path", state.DraftPathName);
            _ids["route_mode"] = state.DraftRouteMode == "exact" ? "exact" : "nav"; _names["route_mode"] = Id("route_mode") == "exact" ? "严格沿路线" : "导航避障";
            string cameraMode = string.IsNullOrEmpty(state.DraftCameraMode) ? state.CameraMode : state.DraftCameraMode;
            _ids["camera"] = cameraMode ?? "free"; _names["camera"] = cameraMode == "fixed" ? "固定镜头" : cameraMode == "third" ? "第三人称跟随" : cameraMode == "first" ? "第一人称跟随" : cameraMode == "path" ? "镜头路线" : "自由镜头";
            RefreshStepNames(); RefreshControls(); NotifyRouteDrawing();
        }
        private static string ActorName(GameDirectorActorInfo actor) { return GameDirectorDisplayNames.ResourceTitle("character", actor.CharacterId, actor.Name); }
    }
}
