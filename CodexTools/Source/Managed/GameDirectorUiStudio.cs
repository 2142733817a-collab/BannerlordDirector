using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed class GameDirectorFieldVM : ViewModel
    {
        private string _value;
        public GameDirectorFieldVM(string label, string value) { Label = label; _value = value; }
        [DataSourceProperty] public string Label { get; private set; }
        [DataSourceProperty] public string Value { get { return _value; } set { _value = (value ?? "").Substring(0, Math.Min(240, (value ?? "").Length)); OnPropertyChangedWithValue(_value, "Value"); } }
    }

    public sealed partial class GameDirectorUiVM
    {
        private readonly Dictionary<string, GameDirectorFieldVM> _studioFields = new Dictionary<string, GameDirectorFieldVM>();
        private GameDirectorScenarioOptions _scenario;
        private bool _recordGameAudio;
        [DataSourceProperty] public bool RecordGameAudio { get { return _recordGameAudio; } }
        [DataSourceProperty] public string GameAudioCaption { get { return _recordGameAudio ? "游戏声音 · 开启" : "游戏声音 · 关闭"; } }
        public void ExecuteToggleGameAudio()
        {
            _recordGameAudio = !_recordGameAudio; OnPropertyChanged("RecordGameAudio"); OnPropertyChanged("GameAudioCaption");
            Status = _recordGameAudio ? "所选镜头会录制游戏声音，不采集麦克风。" : "所选镜头仅录制画面。";
        }
        private GameDirectorCameraDefinition[] _studioDefinitions = new GameDirectorCameraDefinition[0];
        private readonly List<GameDirectorTroopEntry> _attackRoster = new List<GameDirectorTroopEntry>(), _defendRoster = new List<GameDirectorTroopEntry>();
        private int _studioCameraId, _studioFollowActorId, _season = 1, _wallLevel;
        private readonly List<float[]> _studioCameraPoints = new List<float[]>();
        private bool _studioInitialized, _siege, _outputVisible;
        private string _studioStatus = "", _scenarioSummary = "", _outputDirectory;
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> SceneFields { get; private set; }
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> BattleFields { get; private set; }
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> CameraFields { get; private set; }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> StudioControls { get; private set; }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> StudioCameras { get; private set; }
        [DataSourceProperty] public string StudioStatus { get { return _studioStatus; } private set { _studioStatus = value ?? ""; OnPropertyChangedWithValue(_studioStatus, "StudioStatus"); } }
        [DataSourceProperty] public string ScenarioSummary { get { return _scenarioSummary; } private set { _scenarioSummary = value ?? ""; OnPropertyChangedWithValue(_scenarioSummary, "ScenarioSummary"); } }
        [DataSourceProperty] public string OutputDirectory { get { return _outputDirectory; } set { _outputDirectory = value ?? ""; OnPropertyChangedWithValue(_outputDirectory, "OutputDirectory"); } }
        [DataSourceProperty] public bool OutputVisible { get { return _outputVisible; } private set { if (_outputVisible != value) MarkScenePointerHandled(); _outputVisible = value; OnPropertyChangedWithValue(value, "OutputVisible"); OnPropertyChanged("WorkspaceVisible"); OnPropertyChanged("WorkspaceEnabled"); OnPropertyChanged("WorkspaceModalVisible"); } }
        [DataSourceProperty] public bool IsStandaloneScenario { get { return _state != null && _state.IsStandaloneScenario; } }
        [DataSourceProperty] public bool IsBattleScene { get { return _scenario != null && _scenario.IsBattle && IsStandaloneScenario; } }
        [DataSourceProperty] public bool CameraUsesActor { get { return Id("shot_mode") == "third" || Id("shot_mode") == "first"; } }
        [DataSourceProperty] public bool CameraUsesDistance { get { return Id("shot_mode") == "third"; } }
        [DataSourceProperty] public bool CameraUsesPath { get { return Id("shot_mode") == "path"; } }
        [DataSourceProperty] public bool RecordingUsesTime { get { return Id("record_trigger") == "delay" || Id("record_trigger") == "timed"; } }
        [DataSourceProperty] public bool RecordingUsesProximity { get { return Id("record_trigger") == "proximity"; } }
        [DataSourceProperty] public bool RouteUsesTime { get { return Id("route_trigger") == "delay" || Id("route_trigger") == "timed"; } }
        [DataSourceProperty] public bool RouteUsesProximity { get { return Id("route_trigger") == "proximity"; } }
        [DataSourceProperty] public bool HasSelectedCamera { get { return _studioCameraId > 0; } }
        [DataSourceProperty] public bool NoStudioCameras { get { return _studioDefinitions.Length == 0; } }
        [DataSourceProperty] public string RecordingTargetSummary
        {
            get
            {
                var camera = _studioDefinitions.FirstOrDefault(c => c.Id == _studioCameraId);
                if (camera != null) return "所选镜头  " + camera.Id + " · " + camera.Name;
                return _studioDefinitions.Length == 0 ? "还没保存手动镜头。" : "请在镜头列表中选择一个机位。";
            }
        }
        private void Field(MBBindingList<GameDirectorFieldVM> list, string key, string label, string value) { var field = new GameDirectorFieldVM(label, value); _studioFields.Add(key, field); list.Add(field); }
        private string Value(string key) { return _studioFields[key].Value; }
        private void InitializeStudio()
        {
            SceneFields = new MBBindingList<GameDirectorFieldVM>(); BattleFields = new MBBindingList<GameDirectorFieldVM>(); CameraFields = new MBBindingList<GameDirectorFieldVM>();
            StudioControls = new MBBindingList<GameDirectorUiChoiceVM>(); StudioCameras = new MBBindingList<GameDirectorUiChoiceVM>();
            _outputDirectory = GameDirectorProjectStorage.VideoDirectory; _outputVisible = !GameDirectorProjectStorage.OutputConfirmed;
            _ids["shot_mode"] = "fixed"; _ids["record_trigger"] = "on_start"; _ids["route_trigger"] = "proximity";
            _ids["attack_strategy"] = "attack"; _ids["defend_strategy"] = "defend";
            Field(SceneFields, "hour", "时间（0–23.99 小时）", "12");
            Field(SceneFields, "npc", "独立城镇人数（0–64）", "24");
            Field(TroopCountFields, "troop_count", "每次添加人数", "20");
            Field(BattleFields, "attack_pos", "进攻方位置 x,y,z（也可点地面）", "");
            Field(BattleFields, "defend_pos", "防守方位置 x,y,z（也可点地面）", "");
            Field(BattleFields, "attack_angle", "进攻方朝向（角度）", "0");
            Field(BattleFields, "defend_angle", "防守方朝向（角度）", "180");
            Field(CameraFields, "name", "镜头名称", "镜头 1");
            Field(CameraFields, "position", "镜头位置 x,y,z（留空取当前视角）", "");
            Field(CameraFields, "target", "镜头注视点 x,y,z（留空取当前视角）", "");
            Field(CameraFields, "fov", "视野角度（10–120）", GameDirectorDefaults.Read().DefaultFieldOfView.ToString(CultureInfo.InvariantCulture));
            Field(CameraFields, "follow_distance", "跟随距离（米）", GameDirectorDefaults.Read().FollowDistance.ToString(CultureInfo.InvariantCulture));
            Field(CameraFields, "resolution", "分辨率（宽x高）", "1280x720");
            Field(CameraFields, "fps", "帧率（1–60）", "30");
            Field(CameraFields, "duration", "录像时长（秒）", "30");
            Field(CameraFields, "delay", "启动后等待（秒）", "0");
            Field(CameraFields, "radius", "人物接近的触发半径（米）", "3");
            Field(CameraFields, "center", "接近触发中心 x,y,z（留空取当前镜头）", "");
            Field(CameraFields, "path_seconds", "镜头路线完整时长（秒）", "10");
            _studioFields.Add("route_delay", new GameDirectorFieldVM("路线启动时间（秒）", "0"));
            _studioFields.Add("route_radius", new GameDirectorFieldVM("路线触发半径（米）", "3"));
            _studioFields.Add("route_center", new GameDirectorFieldVM("路线触发中心 x,y,z（留空取当前视角）", ""));
            InitializeWorkspaceFields();
            _blankCameraForm = CaptureCameraForm();
            RefreshStudioControls();
        }
        private void AddStudioResourceControls()
        {
            var triggerControl = new GameDirectorUiChoiceVM("触发人物：" + Name("trigger_actor", "当前选中人物") + " ▼", () => OpenPicker("trigger_actor", "选择进入范围的触发人物")); Controls.Add(triggerControl); AddWorkspaceControl("trigger_actor", triggerControl);
            var routeTriggerControl = new GameDirectorUiChoiceVM("路线触发人物：" + Name("route_trigger_actor", "当前选中人物") + " ▼", () => OpenPicker("route_trigger_actor", "选择触发路线的人物"));
            Controls.Add(routeTriggerControl); AddWorkspaceControl("route_trigger_actor", routeTriggerControl);
            if (!IsBattleScene) return;
            AddControl("battle_attack_troop", "进攻方兵种", "请选择"); AddControl("battle_defend_troop", "防守方兵种", "请选择");
            AddControl("battle_attack_leader", "进攻方领主", "无"); AddControl("battle_defend_leader", "防守方领主", "无");
        }
        private void PollStudio()
        {
            StudioStatus = _state.StudioStatus ?? "";
            ScenarioSummary = _state.ScenarioSummary;
            var current = string.IsNullOrEmpty(_state.ScenarioPayload) ? null :
                GameDirectorProjectStorage.Deserialize<GameDirectorScenarioOptions>(_state.ScenarioPayload);
            if (current != null) {
                var summary = current;
                string message = _state.ScenarioSummary ?? ""; int breakAt = message.IndexOf('\n');
                string kind = summary.SceneName.StartsWith("arena_", StringComparison.Ordinal) ? "竞技场" : GameDirectorDisplayNames.Kind(summary.Kind);
                ScenarioSummary = kind + " · " + GameDirectorDisplayNames.SceneTitle(summary.SceneName) + "\n关卡：" + summary.SceneName + (breakAt >= 0 ? message.Substring(breakAt) : "");
            }
            if (!_studioInitialized && current != null)
            {
                _scenario = current;
                _season = _scenario.Season; _siege = _scenario.IsSiege; _wallLevel = _scenario.WallLevel;
                _studioFields["hour"].Value = _scenario.TimeOfDay.ToString(CultureInfo.InvariantCulture);
                _studioFields["npc"].Value = _scenario.AmbientNpcCount.ToString(CultureInfo.InvariantCulture);
                RestoreSide(_scenario.Attacker, true); RestoreSide(_scenario.Defender, false); _studioInitialized = true;
                if (_scenario.IsBattle || !IsStandaloneScenario) SceneFields.Remove(_studioFields["npc"]);
                if (HasFilmPreset) OpenFilmWorkspace();
                OnPropertyChanged("IsBattleScene"); OnPropertyChanged("IsStandaloneScenario"); RefreshControls(); RefreshStudioControls();
            }
            if (!string.IsNullOrEmpty(_state.CameraPayload)) PollCameraDefinitions(_state.CameraPayload);
            if (_studioInitialized && current != null)
            {
                if (FormatPosition(current.Attacker.Position) != FormatPosition(_scenario.Attacker.Position)) _studioFields["attack_pos"].Value = FormatPosition(current.Attacker.Position);
                if (FormatPosition(current.Defender.Position) != FormatPosition(_scenario.Defender.Position)) _studioFields["defend_pos"].Value = FormatPosition(current.Defender.Position);
                _scenario = current;
            }
            RefreshFilmStatus();
        }
        private void RestoreSide(GameDirectorBattleSide side, bool attack)
        {
            if (side == null) return; string prefix = attack ? "attack" : "defend";
            var roster = attack ? _attackRoster : _defendRoster; roster.Clear(); roster.AddRange((side.Troops ?? new GameDirectorTroopEntry[0]).Select(t => t.Copy()));
            _ids[prefix + "_strategy"] = side.Strategy;
            _ids["battle_" + prefix + "_leader"] = side.LeaderCharacterId ?? "";
            _studioFields[prefix + "_pos"].Value = FormatPosition(side.Position);
            _studioFields[prefix + "_angle"].Value = (side.DirectionRadians * 180 / Math.PI).ToString("0.##", CultureInfo.InvariantCulture);
        }
        private void RefreshStudioControls()
        {
            StudioControls.Clear(); EnvironmentControls.Clear(); BattleStrategyControls.Clear(); ShotControls.Clear(); TriggerControls.Clear(); RouteTriggerControls.Clear();
            AddStudioControl("scene", new GameDirectorUiChoiceVM(IsStandaloneScenario ? "季节：" + new[] { "春", "夏", "秋", "冬" }[_season] + "（点击切换）" : "时间和季节随原游戏场景变化", () => { if (IsStandaloneScenario) { _season = (_season + 1) % 4; RefreshStudioControls(); } }));
            if (IsStandaloneScenario && !HasFilmPreset && _scenario != null && (_scenario.Kind == "town" || _scenario.Kind == "castle")) {
            AddStudioControl("scene", new GameDirectorUiChoiceVM("城镇攻城：" + (_siege ? "是" : "否") + "（更改需重载）", () => { _siege = !_siege; RefreshStudioControls(); }));
            AddStudioControl("scene", new GameDirectorUiChoiceVM("城墙等级：" + (_wallLevel == 0 ? "场景默认" : _wallLevel.ToString()) + "（更改需重载）", () => { _wallLevel = (_wallLevel + 1) % 4; RefreshStudioControls(); }));
            }
            if (IsBattleScene) {
            AddStudioControl("battle", new GameDirectorUiChoiceVM("进攻方：" + (_attackRoster.Count == 0 ? "尚未添加" : RosterText(_attackRoster)) + " · " + GameDirectorDisplayNames.Strategy(Id("attack_strategy")), () => Cycle("attack_strategy", new[] { "attack", "defend" })));
            AddStudioControl("battle", new GameDirectorUiChoiceVM("防守方：" + (_defendRoster.Count == 0 ? "尚未添加" : RosterText(_defendRoster)) + " · " + GameDirectorDisplayNames.Strategy(Id("defend_strategy")), () => Cycle("defend_strategy", new[] { "defend", "attack" })));
            }
            AddStudioControl("shot", new GameDirectorUiChoiceVM("录像镜头：" + GameDirectorDisplayNames.Mode(Id("shot_mode")) + (Id("shot_mode") == "third" || Id("shot_mode") == "first" ? "（" + CameraActorSummary + "）" : ""), () => Cycle("shot_mode", new[] { "fixed", "third", "first", "path" })));
            AddStudioControl("trigger", new GameDirectorUiChoiceVM("录像触发：" + GameDirectorDisplayNames.Trigger(Id("record_trigger")), () => Cycle("record_trigger", new[] { "on_start", "delay", "timed", "proximity", "manual" })));
            AddStudioControl("route", new GameDirectorUiChoiceVM("人物路线触发：" + GameDirectorDisplayNames.Trigger(Id("route_trigger")), () => Cycle("route_trigger", new[] { "proximity", "delay", "timed", "on_start" })));
            OnPropertyChanged("CameraUsesActor"); OnPropertyChanged("CameraUsesDistance"); OnPropertyChanged("CameraUsesPath");
            OnPropertyChanged("RecordingUsesTime"); OnPropertyChanged("RecordingUsesProximity");
            OnPropertyChanged("RouteUsesTime"); OnPropertyChanged("RouteUsesProximity");
            RefreshWorkspaceContext();
        }
        private static string RosterText(IEnumerable<GameDirectorTroopEntry> roster) { return string.Join("；", roster.Select(t => GameDirectorDisplayNames.Resource("character", t.CharacterId) + "×" + t.Count)); }
        private void Cycle(string key, string[] values) { int i = Array.IndexOf(values, Id(key)); _ids[key] = values[(i + 1) % values.Length]; RefreshStudioControls(); }
        private void StudioSend(string op, object payload = null, int cameraId = 0, string side = null) { Send(new GameDirectorCommand { Op = op, StudioPayload = payload == null ? null : GameDirectorProjectStorage.Serialize(payload), CameraId = cameraId, CameraMode = side }); }
        private void Guard(Action action) { try { action(); } catch (Exception error) { Status = error.Message; } }
        public void ExecuteBrowseOutput() { Guard(() => OutputDirectory = GameDirectorProjectStorage.BrowseOutput(OutputDirectory)); }
        public void ExecuteConfirmOutput() { Guard(() => { if (_state != null && _state.RecordingActive) throw new InvalidOperationException("请先停止全部并等待编码完成，再更改视频目录。"); GameDirectorProjectStorage.ConfirmOutput(OutputDirectory); StudioSend("studio_output"); OutputVisible = false; }); }
        public void ExecuteChangeOutput() { OutputDirectory = GameDirectorProjectStorage.VideoDirectory; OutputVisible = true; }
        private GameDirectorScenarioOptions ScenarioDraft()
        {
            if (_scenario == null) throw new InvalidOperationException("场景信息尚未就绪。");
            var draft = _scenario.Copy(); draft.TimeOfDay = (float)Number("hour", 0, 23.999); draft.Season = _season; draft.IsSiege = _siege; draft.WallLevel = _wallLevel;
            draft.AmbientNpcCount = Integer("npc", 0, 64); draft.Attacker = SideDraft(true); draft.Defender = SideDraft(false); return draft.Copy();
        }
        private GameDirectorBattleSide SideDraft(bool attack)
        {
            string prefix = attack ? "attack" : "defend";
            return new GameDirectorBattleSide { Troops = (attack ? _attackRoster : _defendRoster).Select(t => t.Copy()).ToArray(), LeaderCharacterId = Id("battle_" + prefix + "_leader"), Strategy = Id(prefix + "_strategy"), Position = ParsePosition(Value(prefix + "_pos")), DirectionRadians = (float)(Number(prefix + "_angle", -36000, 36000) * Math.PI / 180) }.Copy();
        }
        public void ExecuteApplyEnvironment() { Guard(() => StudioSend("studio_scenario", ScenarioDraft())); }
        public void ExecuteReloadScenario() { Guard(() => StudioSend("studio_reload", ScenarioDraft())); }
        public void ExecuteAddAttacker() { AddTroop(true); }
        public void ExecuteAddDefender() { AddTroop(false); }
        private void AddTroop(bool attack) { Guard(() => { string id = Id(attack ? "battle_attack_troop" : "battle_defend_troop"); if (string.IsNullOrEmpty(id)) throw new ArgumentException("请从人物资源列表选择兵种。"); var roster = attack ? _attackRoster : _defendRoster; var candidate = roster.Select(t => t.Copy()).ToList(); candidate.Add(new GameDirectorTroopEntry { CharacterId = id, Count = Integer("troop_count", 1, 256) }); new GameDirectorBattleSide { Troops = candidate.ToArray() }.Copy(); roster.Clear(); roster.AddRange(candidate); RefreshStudioControls(); }); }
        public void ExecuteClearRosters() { _attackRoster.Clear(); _defendRoster.Clear(); _ids["battle_attack_leader"] = ""; _ids["battle_defend_leader"] = ""; RefreshStudioControls(); }
        public void ExecuteDeployAttacker() { Guard(() => { var draft = ScenarioDraft(); PreparePlacementTool(); StudioSend("studio_placement", draft, side: "attack"); }); }
        public void ExecuteDeployDefender() { Guard(() => { var draft = ScenarioDraft(); PreparePlacementTool(); StudioSend("studio_placement", draft, side: "defend"); }); }
        public void ExecuteConfigureBattle() { Guard(() => StudioSend("studio_battle", ScenarioDraft())); }
        public void ExecuteStartBattle() { StudioSend("studio_battle_start"); }
        public void ExecuteStopBattle() { StudioSend("studio_battle_stop"); }
        public void ExecuteClearBattle() { StudioSend("studio_battle_clear"); }
        public void ExecuteAddCamera() { Guard(() => {
            if (_drawingRoute) throw new InvalidOperationException("请先完成或取消正在绘制的路线。");
            var camera = CameraDraft();
            if (HasSelectedCamera) {
                if (Value("position") == _savedCameraForm.Fields["position"]) camera.Position = null;
                if (Value("target") == _savedCameraForm.Fields["target"]) camera.Target = null;
                if (Value("name") == _savedCameraForm.Fields["name"]) {
                    int number = 1;
                    while (_studioDefinitions.Any(c => c.Name == "镜头 " + number)) number++;
                    camera.Name = "镜头 " + number;
                }
            }
            camera.Id = 0;
            StudioSend("studio_camera_add", camera);
        }); }
        public void ExecuteUpdateCamera() { Guard(() => { if (_studioCameraId <= 0) throw new ArgumentException("请先选择录像镜头。"); StudioSend("studio_camera_update", CameraDraft(), _studioCameraId); }); }
        public void ExecuteRemoveCamera() { Guard(() => { if (_studioCameraId <= 0) throw new ArgumentException("请先选择录像镜头。"); StudioSend("studio_camera_remove", cameraId: _studioCameraId); }); }
        public void ExecutePreviewCamera() { Guard(() => { if (_studioCameraId <= 0) throw new ArgumentException("请先选择录像镜头。"); PreparePlacementTool(); StudioSend("studio_camera_preview", cameraId: _studioCameraId); }); }
        public void ExecuteRecordManual() { Guard(() => StartRecording("studio_record_manual")); }
        public void ExecuteArmAll() { Guard(() => StartRecording("studio_arm_all")); }
        private void StartRecording(string operation)
        {
            if (!HasSelectedCamera) throw new InvalidOperationException(RecordingTargetSummary);
            if (_drawingRoute) throw new InvalidOperationException("请先完成或取消正在绘制的路线。");
            var changes = CameraFormChanged() ? CameraDraft() : null;
            StudioSend(operation, changes, _studioCameraId);
        }
        public void ExecuteStopAll() { StudioSend("studio_stop_all"); }
        public void ExecuteArmRoute() { Guard(() => {
            if (Steps.Count == 0) throw new ArgumentException("请先编辑人物路线及片段。");
            if (_drawingRoute) throw new InvalidOperationException("请先完成或取消正在绘制的路线。");
            var trigger = new GameDirectorCameraDefinition { Position = null, Target = null };
            ReadTrigger(trigger, "route_", Id("route_trigger"));
            Send(new GameDirectorCommand { Op = "studio_route_prepare", StudioPayload = GameDirectorProjectStorage.Serialize(trigger), ActorId = _actorId, PathName = Id("path"), Points = CopyPoints(), Steps = CopySteps(), RouteMode = Id("route_mode"), Duration = Steps.Sum(s => s.Value.Duration), Speed = _speed });
        }); }
        private void ReadTrigger(GameDirectorCameraDefinition draft, string prefix, string trigger)
        {
            draft.Trigger = trigger;
            if (trigger == "timed") draft.StartAt = Number(prefix + "delay", 0, 86400);
            if (trigger == "delay") draft.Delay = Number(prefix + "delay", 0, 86400);
            if (trigger == "proximity") {
                int id;
                draft.TriggerActorId = int.TryParse(Id(prefix + "trigger_actor"), out id) && id > 0 ? id : _actorId;
                draft.TriggerCenter = ParsePosition(Value(prefix + "center"));
                draft.TriggerRadius = Number(prefix + "radius", .1, 10000);
            }
        }
        private GameDirectorCameraDefinition CameraDraft()
        {
            string[] resolution = Value("resolution").ToLowerInvariant().Split('x'); if (resolution.Length != 2) throw new ArgumentException("分辨率格式为 1280x720。");
            int width, height; if (!int.TryParse(resolution[0], out width) || !int.TryParse(resolution[1], out height)) throw new ArgumentException("分辨率需要整数。");
            var saved = _studioDefinitions.FirstOrDefault(c => c.Id == _studioCameraId);
            var draft = saved == null ? new GameDirectorCameraDefinition() : saved.Copy();
            draft.RecordGameAudio = _recordGameAudio;
            draft.Name = Value("name"); draft.Mode = Id("shot_mode");
            draft.Position = ParsePosition(Value("position")); draft.Target = ParsePosition(Value("target"));
            draft.ActorId = _studioFollowActorId; draft.Path = CopyStudioCameraPoints();
            if (CameraUsesDistance) draft.FollowDistance = (float)Number("follow_distance", .5, 12);
            if (CameraUsesPath) draft.PathDuration = Number("path_seconds", .1, 86400);
            draft.Width = width; draft.Height = height; draft.Fps = Integer("fps", 1, 60);
            draft.Duration = Number("duration", .1, 86400); draft.Fov = Number("fov", 10, 120);
            ReadTrigger(draft, "", Id("record_trigger"));
            return draft;
        }
        private void SelectStudioCamera(int id)
        {
            var camera = _studioDefinitions.FirstOrDefault(c => c.Id == id); if (camera == null || _studioCameraId == id) return;
            ExecuteCancelRoute();
            _cameraEditorDrafts[_studioCameraId] = CaptureCameraForm();
            _studioCameraId = id;
            LoadStudioCamera(camera);
            if (RestoreCameraEditorDraft(id)) Status = "已恢复镜头草稿。";
            RefreshCameraSelection();
        }
        private void LoadStudioCamera(GameDirectorCameraDefinition camera)
        {
            _recordGameAudio = camera.RecordGameAudio;
            _ids["shot_mode"] = camera.Mode; _ids["record_trigger"] = camera.Trigger;
            _ids["trigger_actor"] = camera.TriggerActorId > 0 ? camera.TriggerActorId.ToString(CultureInfo.InvariantCulture) : "";
            var triggerActor = _state?.Actors?.FirstOrDefault(a => a.Id == camera.TriggerActorId);
            _names["trigger_actor"] = triggerActor != null ? ActorName(triggerActor) : camera.TriggerActorId > 0 ? "人物 " + camera.TriggerActorId : "当前选中人物";
            _studioFields["name"].Value = camera.Name; _studioFields["position"].Value = FormatPosition(camera.Position); _studioFields["target"].Value = FormatPosition(camera.Target);
            _studioFields["follow_distance"].Value = (camera.Mode == "third" ? camera.FollowDistance : GameDirectorDefaults.Read().FollowDistance).ToString(CultureInfo.InvariantCulture);
            _studioFields["fov"].Value = camera.Fov.ToString(CultureInfo.InvariantCulture); _studioFields["resolution"].Value = camera.Width + "x" + camera.Height;
            _studioFields["fps"].Value = camera.Fps.ToString(CultureInfo.InvariantCulture); _studioFields["duration"].Value = camera.Duration.ToString(CultureInfo.InvariantCulture);
            _studioFields["delay"].Value = (camera.Trigger == "timed" ? camera.StartAt : camera.Delay).ToString(CultureInfo.InvariantCulture);
            _studioFields["center"].Value = FormatPosition(camera.TriggerCenter); _studioFields["radius"].Value = camera.TriggerRadius.ToString(CultureInfo.InvariantCulture);
            _studioFields["path_seconds"].Value = camera.PathDuration.ToString(CultureInfo.InvariantCulture);
            _studioFollowActorId = camera.ActorId;
            _studioCameraPoints.Clear(); if (camera.Path != null) _studioCameraPoints.AddRange(camera.Path.Select(p => (float[])p.Clone()));
            NotifyCameraDraft();
            _savedCameraForm = CaptureCameraForm();
            RefreshStudioControls(); RefreshControls();
        }
        private double Number(string key, double min, double max) { double value; if (!double.TryParse(Value(key), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || double.IsInfinity(value) || value < min || value > max) throw new ArgumentException(_studioFields[key].Label + " 超出有效范围。"); return value; }
        private int Integer(string key, int min, int max) { double value = Number(key, min, max); if (value != Math.Truncate(value)) throw new ArgumentException(_studioFields[key].Label + " 需要整数。"); return (int)value; }
        private static float[] ParsePosition(string value) { if (string.IsNullOrWhiteSpace(value)) return null; var parts = value.Split(','); if (parts.Length != 3) throw new ArgumentException("坐标格式需要 x,y,z。"); var result = new float[3]; for (int i = 0; i < 3; i++) if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out result[i]) || !GameDirectorCommand.Finite(result[i]) || Math.Abs(result[i]) > 1000000) throw new ArgumentException("坐标无效。"); return result; }
        private static string FormatPosition(float[] point) { return point == null ? "" : string.Join(",", point.Select(v => v.ToString("R", CultureInfo.InvariantCulture))); }
    }
}
