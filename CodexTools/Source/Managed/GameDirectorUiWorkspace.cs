using System;
using System.Linq;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        // Property categories share the editor's right-hand inspector. Hiding
        // the sidebar or changing a category preserves every category's draft.
        private enum InspectorPage { Scene, Character, Battle, Camera, Route, Recording, Preferences }
        private InspectorPage _page = InspectorPage.Character;
        private bool _editorSidebarVisible = true, _editorObjectsTab = true;
        private bool _editorOutlinerVisible = true, _editorResourcesTab;
        private string _editorMenu = "";
        private bool _preciseTransformOpen, _routePlanOpen;
        private bool _scenePointerHandled;
        private void MarkScenePointerHandled() { _scenePointerHandled = true; }
        internal bool ConsumeScenePointerHandled()
        {
            bool handled = _scenePointerHandled; _scenePointerHandled = false; return handled;
        }
        private static HintViewModel EditorHint(string text) { return new HintViewModel(new TextObject(text), null); }
        [DataSourceProperty] public HintViewModel EditorNewActorHint { get; private set; } = EditorHint("新建人物：选择模板、捏脸和装备后，在场景地面放置。");
        [DataSourceProperty] public HintViewModel EditorCopyActorHint { get; private set; } = EditorHint("将选中人物的外观和装备复制到人物工坊，创建新演员。");
        [DataSourceProperty] public HintViewModel EditorSaveHint { get; private set; } = EditorHint("按当前项目名称保存演员、路线和镜头编排（Alt+2）。");
        [DataSourceProperty] public HintViewModel EditorLoadHint { get; private set; } = EditorHint("载入当前项目名称对应的编排；地图必须一致。");
        [DataSourceProperty] public HintViewModel EditorPauseHint { get; private set; } = EditorHint("暂停场景播放；自由镜头仍可操作。");
        [DataSourceProperty] public HintViewModel EditorResumeHint { get; private set; } = EditorHint("继续播放场景。");
        [DataSourceProperty] public bool ScenePage { get { return _page == InspectorPage.Scene; } }
        [DataSourceProperty] public bool CharacterPage { get { return _page == InspectorPage.Character; } }
        [DataSourceProperty] public bool BattlePage { get { return _page == InspectorPage.Battle; } }
        [DataSourceProperty] public bool CameraPage { get { return _page == InspectorPage.Camera; } }
        [DataSourceProperty] public bool RoutePage { get { return _page == InspectorPage.Route; } }
        [DataSourceProperty] public bool RecordingPage { get { return _page == InspectorPage.Recording; } }
        [DataSourceProperty] public bool HasSceneActor { get { return EditingActor() != null; } }
        [DataSourceProperty] public bool ScenePaused { get { return _state != null && _state.TimeScale == 0; } }
        [DataSourceProperty] public bool ScenePlaying { get { return !ScenePaused; } }
        [DataSourceProperty] public bool UsesMissionEnvironment { get { return !IsStandaloneScenario; } }
        [DataSourceProperty] public bool PreciseTransformOpen { get { return _preciseTransformOpen; } }
        [DataSourceProperty] public bool RoutePlanOpen { get { return _routePlanOpen; } }
        public void ExecuteTogglePreciseTransform()
        {
            _preciseTransformOpen = !_preciseTransformOpen;
            OnPropertyChanged("PreciseTransformOpen");
            MarkScenePointerHandled();
        }
        public void ExecuteToggleRoutePlan()
        {
            _routePlanOpen = !_routePlanOpen;
            OnPropertyChanged("RoutePlanOpen");
            MarkScenePointerHandled();
        }
        [DataSourceProperty] public bool LeftDockVisible { get { return EditorOutlinerVisible; } }
        [DataSourceProperty] public bool RightDockVisible { get { return EditorSidebarVisible; } }
        [DataSourceProperty] public bool BottomDockVisible { get { return false; } }
        [DataSourceProperty] public bool EditorSidebarVisible { get { return EditorWorkspaceVisible && _editorSidebarVisible; } }
        [DataSourceProperty] public bool EditorOutlinerVisible
        {
            get { return EditorWorkspaceVisible && _editorOutlinerVisible && (EditorResourcesTab || HasOutlinerItems); }
        }
        [DataSourceProperty] public bool HasScenePeople { get { return !NoSceneActors; } }
        [DataSourceProperty] public bool HasOutlinerItems { get { return HasScenePeople || HasManualCameras; } }
        [DataSourceProperty] public bool ShowResourceShortcut { get { return EditorWorkspaceVisible && !EditorOutlinerVisible; } }
        [DataSourceProperty] public bool EditorObjectsTab { get { return _editorObjectsTab; } }
        [DataSourceProperty] public bool EditorResourcesTab { get { return _editorResourcesTab; } }
        [DataSourceProperty] public bool CameraListInInspector { get { return !EditorOutlinerVisible || !EditorObjectsTab; } }
        [DataSourceProperty] public bool EditorInspectorTab { get { return EditorSidebarVisible; } }
        [DataSourceProperty] public bool FileMenuVisible { get { return _editorMenu == "file"; } }
        [DataSourceProperty] public bool WindowMenuVisible { get { return _editorMenu == "window"; } }
        [DataSourceProperty] public bool EditorMenuVisible { get { return _editorMenu.Length != 0; } }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> SceneActors { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public bool WorkspaceVisible { get { return true; } }
        [DataSourceProperty] public bool WorkspaceEnabled { get { return !PickerVisible && !OutputVisible && !CharacterComposerVisible && !GizmoDragging; } }
        [DataSourceProperty] public bool WorkspaceModalVisible { get { return PickerVisible || OutputVisible || CharacterComposerVisible; } }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> ActorControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> RouteControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> CameraControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> BattleResourceControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> AudioControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> EnvironmentControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> BattleStrategyControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> ShotControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> TriggerControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> RouteTriggerControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> ShotFields { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> RecordingFields { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> CameraDistanceField { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> CameraPathFields { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> RecordingTimeField { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> RecordingProximityFields { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> RouteTimeField { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> RouteProximityFields { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> TriggerActorControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> RouteTriggerActorControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        public void ExecuteScenePage() { SwitchWorkspace(InspectorPage.Scene); }
        public void ExecuteCharacterPage() { SwitchWorkspace(InspectorPage.Character); }
        public void ExecuteBattlePage() { SwitchWorkspace(InspectorPage.Battle); }
        public void ExecuteCameraPage() { SwitchWorkspace(InspectorPage.Camera); }
        public void ExecuteRoutePage() { SwitchWorkspace(InspectorPage.Route); }
        public void ExecuteRecordingPage() { SwitchWorkspace(InspectorPage.Recording); }
        // Toolbar/menu actions keep the same runtime commands as their original
        // inspector controls, and dismiss the menu before opening a modal.
        public void ExecuteEditorNewActor() { ExecuteCloseEditorMenu(); ExecuteOpenCharacterComposer(); }
        public void ExecuteEditorCopyActor() { ExecuteEditorNewActor(); ExecuteCharacterCopySelected(); }
        public void ExecuteEditorSave() { ExecuteCloseEditorMenu(); ExecuteSave(); }
        public void ExecuteEditorLoad() { ExecuteCloseEditorMenu(); ExecuteLoad(); }
        public void ExecuteEditorOutput() { ExecuteCloseEditorMenu(); ExecuteChangeOutput(); }
        public void ExecuteEditorReturn() { ExecuteCloseEditorMenu(); ExecuteClose(); }
        public void ExecuteEditorPause() { ExecuteCloseEditorMenu(); ExecutePause(); }
        public void ExecuteEditorResume() { ExecuteCloseEditorMenu(); ExecuteResume(); }
        public void ExecuteEditorReset() { ExecuteCloseEditorMenu(); ExecuteReset(); }
        public void ExecuteEditorBrowseActions() { ExecuteCharacterPage(); OpenPicker("action", "选择人物动作"); }
        public void ExecuteEditorBrowsePaths() { ExecuteRoutePage(); OpenPicker("path", "选择原版路线"); }
        private void SwitchWorkspace(InspectorPage page)
        {
            _filmWorkspace = false;
            _page = page;
            SelectEditorTab("inspector");
        }
        public void ExecuteToggleSidebar()
        {
            _editorSidebarVisible = !_editorSidebarVisible;
            ExecuteCloseEditorMenu();
            NotifyWorkspaceWindows();
        }
        public void ExecuteToggleOutliner()
        {
            if (!EditorOutlinerVisible && !HasOutlinerItems) { ExecuteResourcesTab(); return; }
            _editorOutlinerVisible = !_editorOutlinerVisible;
            ExecuteCloseEditorMenu(); NotifyWorkspaceWindows();
        }
        public void ExecuteObjectsTab() { SelectEditorTab("objects"); }
        public void ExecuteResourcesTab() { SelectEditorTab("resources"); }
        public void ExecuteInspectorTab() { SelectEditorTab("inspector"); }
        private void SelectEditorTab(string tab)
        {
            if (tab == "inspector") _editorSidebarVisible = true;
            else
            {
                _editorOutlinerVisible = true;
                _editorObjectsTab = tab == "objects";
                _editorResourcesTab = tab == "resources";
            }
            ExecuteCloseEditorMenu();
            NotifyWorkspaceWindows();
        }
        public void ExecuteFileMenu() { ToggleEditorMenu("file"); }
        public void ExecuteWindowMenu() { ToggleEditorMenu("window"); }
        private void ToggleEditorMenu(string menu)
        {
            if (FilmWorkspaceVisible) ExecuteFreeEditor();
            if (FilmWorkspaceVisible) return;
            _editorMenu = _editorMenu == menu ? "" : menu;
            NotifyEditorMenu();
        }
        public void ExecuteCloseEditorMenu()
        {
            if (_editorMenu.Length == 0) return;
            _editorMenu = "";
            NotifyEditorMenu();
        }
        private void NotifyEditorMenu()
        {
            MarkScenePointerHandled();
            foreach (string property in new[] { "FileMenuVisible", "WindowMenuVisible", "EditorMenuVisible" }) OnPropertyChanged(property);
        }
        public void ExecuteRestoreWindows()
        {
            _editorSidebarVisible = _editorOutlinerVisible = true;
            SelectEditorTab("objects");
        }
        private void NotifyWorkspaceWindows()
        {
            MarkScenePointerHandled();
            OnPropertyChanged("RoutePointCount"); OnPropertyChanged("RouteDrawingHint");
            NotifyWorkflow();
            foreach (string property in new[] { "FilmWorkspaceVisible", "EditorWorkspaceVisible", "ShowResourceShortcut", "ScenePage", "CharacterPage", "BattlePage", "CameraPage", "RoutePage", "RecordingPage", "PreferencesPage", "LeftDockVisible", "RightDockVisible", "BottomDockVisible", "EditorSidebarVisible", "EditorOutlinerVisible", "EditorObjectsTab", "EditorResourcesTab", "EditorInspectorTab", "CameraListInInspector" }) OnPropertyChanged(property);
        }
        private string _actorListSignature;
        private int _workspaceSceneActorId;
        private long _workspaceSceneActorRevision;
        private bool _workspacePreviewReady;
        [DataSourceProperty] public bool CharacterPreviewPlaceholder { get { return !CharacterPreviewReady; } }
        [DataSourceProperty] public string SelectedSceneActorSummary
        {
            get
            {
                var selected = _state == null || _state.Actors == null ? null : _state.Actors.FirstOrDefault(a => a.Id == _state.SelectedActorId);
                return selected == null ? "场景人物" : "已选 " + ActorName(selected);
            }
        }
        private void RefreshSceneActorList()
        {
            var actors = _state == null || _state.Actors == null ? new GameDirectorActorInfo[0] : _state.Actors;
            int sceneActorId = _state == null ? 0 : _state.SelectedActorId;
            long selectionRevision = _state == null ? 0L : _state.SelectedActorRevision;
            if (_workspacePreviewReady != CharacterPreviewReady)
            {
                _workspacePreviewReady = CharacterPreviewReady;
                OnPropertyChanged("CharacterPreviewPlaceholder");
            }
            if (sceneActorId != _workspaceSceneActorId || selectionRevision != _workspaceSceneActorRevision)
            {
                _workspaceSceneActorId = sceneActorId;
                _workspaceSceneActorRevision = selectionRevision;
                OnPropertyChanged("SelectedSceneActorSummary");
                // A new world click also reopens the selected actor inspector when
                // the same actor was already selected. Camera drafts do not alter this revision.
                if (sceneActorId > 0 && actors.Any(a => a.Id == sceneActorId)) ShowSelectedActor();
            }
            // Selection changes must not re-create a long Gauntlet list: doing
            // so discards its scroll position and the row under the pointer.
            string signature = string.Join("|", actors.Select(a => a.Id + ":" + a.CharacterId + ":" + a.Name));
            if (signature == _actorListSignature && actors.Length == SceneActors.Count)
            {
                for (int i = 0; i < actors.Length; i++) SceneActors[i].IsSelected = actors[i].Id == _actorId;
                return;
            }
            _actorListSignature = signature;
            OnPropertyChanged("NoSceneActors");
            SceneActors.Clear();
            foreach (var actor in actors)
            {
                int id = actor.Id;
                SceneActors.Add(new GameDirectorUiChoiceVM(ActorName(actor), () => {
                    SelectActor(id); Send(new GameDirectorCommand { Op = "select_actor", ActorId = id });
                    ShowSelectedActor();
                }, "人物 " + id) { IsSelected = id == _actorId });
            }
        }
        private void ShowSelectedActor()
        {
            // Picking the subject is part of editing a route or a follow camera.
            if (FilmWorkspaceVisible || EditorSidebarVisible && (RoutePage || CameraPage && CameraUsesActor)) return;
            ExecuteCharacterPage();
        }
        private void AddWorkspaceControl(string kind, GameDirectorUiChoiceVM control)
        {
            if (kind == "actor" || kind == "action") ActorControls.Add(control);
            if (kind == "actor" || kind == "action" || kind == "path" || kind == "route_mode") RouteControls.Add(control);
            if (kind == "camera") CameraControls.Add(control);
            if (kind == "sound") AudioControls.Add(control);
            if (kind == "trigger_actor") TriggerActorControls.Add(control);
            if (kind == "route_trigger_actor") RouteTriggerActorControls.Add(control);
            if (kind == "battle_attack_leader" || kind == "battle_defend_leader") BattleLeaderControls.Add(control);
            else if (kind.StartsWith("battle_", StringComparison.Ordinal)) BattleResourceControls.Add(control);
        }
        private void ClearWorkspaceControls()
        {
            ActorControls.Clear(); RouteControls.Clear(); CameraControls.Clear(); BattleResourceControls.Clear(); BattleLeaderControls.Clear(); AudioControls.Clear(); TriggerActorControls.Clear(); RouteTriggerActorControls.Clear();
            RefreshSceneActorList();
            OnPropertyChanged("HasSceneActor");
        }
        private void AddStudioControl(string page, GameDirectorUiChoiceVM control)
        {
            StudioControls.Add(control);
            if (page == "scene") EnvironmentControls.Add(control);
            else if (page == "battle") BattleStrategyControls.Add(control);
            else if (page == "shot") ShotControls.Add(control);
            else if (page == "trigger") TriggerControls.Add(control);
            else if (page == "route") RouteTriggerControls.Add(control);
        }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> BattleLeaderControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> TroopCountFields { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public bool NoSceneActors { get { return _state == null || _state.Actors == null || _state.Actors.Length == 0; } }
        [DataSourceProperty] public bool CanAddAnotherActor { get { return HasScenePeople && !HasSceneActor; } }
        [DataSourceProperty] public bool HasActorAction { get { var actor = EditingActor(); return actor != null && !string.IsNullOrEmpty(actor.ActionId); } }
        [DataSourceProperty] public bool CanPlayActorAction { get { return HasSceneActor && !string.IsNullOrEmpty(Id("action")) && Id("action") != "__pose__"; } }
        [DataSourceProperty] public bool ActorWalking { get { var actor = EditingActor(); return actor != null && actor.RouteRunning; } }
        [DataSourceProperty] public bool CanPlayRoute { get { return HasSceneActor && !ActorWalking && HasRouteSteps; } }
        [DataSourceProperty] public string ManualVideoSummary
        {
            get { return Value("resolution") + "    " + Value("fps") + " 帧/秒    " + Value("duration") + " 秒"; }
        }
        [DataSourceProperty] public bool HasRouteSteps { get { return Steps.Count > 0; } }
        [DataSourceProperty] public bool HasManualCameras { get { return !NoStudioCameras; } }
        [DataSourceProperty] public bool HasActorTools { get { return HasSceneActor || _activeSceneTool != GameDirectorSceneTool.Select || DrawingRoute; } }
        [DataSourceProperty] public bool HasActorEdits { get { return CanUndoEdit || CanRedoEdit; } }
        [DataSourceProperty] public bool RecordingBusy { get { return _state != null && _state.RecordingActive; } }
        [DataSourceProperty] public bool CanEditRecording { get { return !RecordingBusy; } }
        [DataSourceProperty] public bool CanSetDeployment { get { return IsBattleScene && !_state.BattleRunning && _state.PendingSpawnCount == 0; } }
        [DataSourceProperty] public bool CanStartBattle { get { return CanSetDeployment && _state.BattleReady; } }
        [DataSourceProperty] public bool BattleInProgress { get { return IsBattleScene && _state.BattleRunning; } }
        [DataSourceProperty] public bool HasBattleUnits { get { return IsBattleScene && _state.AttackerCount + _state.DefenderCount > 0; } }
        [DataSourceProperty] public bool HasAttackTroop { get { return !string.IsNullOrEmpty(Id("battle_attack_troop")); } }
        [DataSourceProperty] public bool HasDefendTroop { get { return !string.IsNullOrEmpty(Id("battle_defend_troop")); } }
        [DataSourceProperty] public bool HasBothRosters
        {
            get
            {
                return (_attackRoster.Count > 0 || !string.IsNullOrEmpty(Id("battle_attack_leader"))) &&
                       (_defendRoster.Count > 0 || !string.IsNullOrEmpty(Id("battle_defend_leader")));
            }
        }
        [DataSourceProperty] public string DeployedUnitsText
        {
            get { return _state == null ? "" : "场上    进攻方 " + _state.AttackerCount + " 人    防守方 " + _state.DefenderCount + " 人"; }
        }

        // Each advanced section preserves its disclosure state and draft.
        private bool _showBattleDetails, _showCameraDetails, _showRouteDetails, _showVideoDetails, _showRecordPlan, _showSceneDetails;
        [DataSourceProperty] public bool BattleDetailsOpen { get { return _showBattleDetails; } }
        [DataSourceProperty] public bool CameraDetailsOpen { get { return _showCameraDetails; } }
        [DataSourceProperty] public bool RouteDetailsOpen { get { return _showRouteDetails; } }
        [DataSourceProperty] public bool VideoDetailsOpen { get { return _showVideoDetails; } }
        [DataSourceProperty] public bool RecordPlanOpen { get { return _showRecordPlan; } }
        [DataSourceProperty] public bool SceneDetailsOpen { get { return _showSceneDetails; } }
        private void ToggleSection(ref bool open, string name)
        {
            open = !open;
            OnPropertyChanged(name);
            MarkScenePointerHandled();
        }
        public void ExecuteToggleBattleDetails() { ToggleSection(ref _showBattleDetails, "BattleDetailsOpen"); }
        public void ExecuteToggleCameraDetails() { ToggleSection(ref _showCameraDetails, "CameraDetailsOpen"); }
        public void ExecuteToggleRouteDetails() { ToggleSection(ref _showRouteDetails, "RouteDetailsOpen"); }
        public void ExecuteToggleVideoDetails() { ToggleSection(ref _showVideoDetails, "VideoDetailsOpen"); }
        public void ExecuteToggleRecordPlan() { ToggleSection(ref _showRecordPlan, "RecordPlanOpen"); }
        public void ExecuteToggleSceneDetails() { ToggleSection(ref _showSceneDetails, "SceneDetailsOpen"); }

        // A command already offered at the top of the page must not appear a
        // second time inside the same tool. Compare actions, not translations.
        [DataSourceProperty] public bool FinishRouteIsNext { get { return DrawingRoute && CurrentStep().Next == ExecuteFinishRoute; } }
        [DataSourceProperty] public bool StandardWorkflowAction { get { return HasWorkflowAction && !FinishRouteIsNext; } }
        [DataSourceProperty] public bool CanDrawActorPath { get { return !DrawingRoute && CurrentStep().Next != ExecuteDrawRoute; } }
        [DataSourceProperty] public bool CanDrawCameraPath { get { return !DrawingRoute && CurrentStep().Next != ExecuteDrawCameraRoute; } }
        [DataSourceProperty] public bool CanContinueActorPath { get { return !DrawingRoute && _points.Count > 0; } }
        [DataSourceProperty] public bool CanContinueCameraPath { get { return !DrawingRoute && _studioCameraPoints.Count > 0; } }
        [DataSourceProperty] public bool CanCopyActorPath { get { return !DrawingRoute && _points.Count >= 2 && string.IsNullOrEmpty(Id("path")); } }
        [DataSourceProperty] public bool CanChangeCameraSubject
        {
            get { return HasSceneActor && _actorId != _studioFollowActorId && CurrentStep().Next != ExecuteBindCameraActor; }
        }
        [DataSourceProperty] public bool CanAppendWalk
        {
            get { return !DrawingRoute && (_points.Count >= 2 || !string.IsNullOrEmpty(Id("path"))) && CurrentStep().Next != ExecuteAddWalkingStep; }
        }
        [DataSourceProperty] public bool HasTroopChoice { get { return HasAttackTroop || HasDefendTroop; } }
        [DataSourceProperty] public bool HasRoster
        {
            get { return _attackRoster.Count + _defendRoster.Count > 0 || !string.IsNullOrEmpty(Id("battle_attack_leader")) || !string.IsNullOrEmpty(Id("battle_defend_leader")); }
        }
        [DataSourceProperty] public bool DeploymentPositionsSet
        {
            get { return HasBothRosters && !string.IsNullOrWhiteSpace(Value("attack_pos")) && !string.IsNullOrWhiteSpace(Value("defend_pos")); }
        }
        private void NotifyContextActions()
        {
            foreach (string field in ActionFields) OnPropertyChanged(field);
        }
        private static readonly string[] ActionFields = {
            "FinishRouteIsNext", "StandardWorkflowAction", "CanDrawActorPath", "CanDrawCameraPath",
            "CanContinueActorPath", "CanContinueCameraPath", "CanChangeCameraSubject", "CanAppendWalk", "CanCopyActorPath"
        };
        private static readonly string[] ContextFields = {
            "HasSceneActor", "HasActorAction", "CanPlayActorAction", "ActorWalking", "HasRouteSteps",
            "CanPlayRoute", "ManualVideoSummary", "HasManualCameras", "HasActorTools", "HasActorEdits", "RecordingBusy", "CanEditRecording",
            "CanSetDeployment", "CanStartBattle", "BattleInProgress", "HasBattleUnits", "DeployedUnitsText",
            "HasAttackTroop", "HasDefendTroop", "HasBothRosters", "HasTroopChoice", "HasRoster", "DeploymentPositionsSet",
            "HasScenePeople", "CanAddAnotherActor", "HasOutlinerItems", "ShowResourceShortcut", "CameraListInInspector", "EditorOutlinerVisible", "LeftDockVisible"
        };
        private void RefreshWorkspaceContext()
        {
            if (_state == null) return;
            foreach (string field in ContextFields) OnPropertyChanged(field);
            NotifyContextActions();
            NotifyWorkflow();
        }

        private void InitializeWorkspaceFields()
        {
            foreach (string key in new[] { "name", "fov", "position", "target" }) ShotFields.Add(_studioFields[key]);
            CameraDistanceField.Add(_studioFields["follow_distance"]);
            CameraPathFields.Add(_studioFields["path_seconds"]);
            foreach (string key in new[] { "resolution", "fps", "duration" }) RecordingFields.Add(_studioFields[key]);
            RecordingTimeField.Add(_studioFields["delay"]);
            RouteTimeField.Add(_studioFields["route_delay"]);
            foreach (string key in new[] { "radius", "center" })
            {
                RecordingProximityFields.Add(_studioFields[key]);
                RouteProximityFields.Add(_studioFields["route_" + key]);
            }
        }
    }
}
