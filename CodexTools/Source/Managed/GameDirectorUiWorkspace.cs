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
        private bool _sceneWindow = true, _characterWindow, _battleWindow;
        private bool _cameraWindow, _routeWindow, _recordingWindow;
        private bool _editorSidebarVisible = true, _editorObjectsTab = true;
        private bool _editorOutlinerVisible = true, _editorResourcesTab;
        private string _editorMenu = "";
        private bool _scenePointerHandled;
        private void MarkScenePointerHandled() { _scenePointerHandled = true; }
        internal bool ConsumeScenePointerHandled()
        {
            bool handled = _scenePointerHandled; _scenePointerHandled = false; return handled;
        }
        private static HintViewModel EditorHint(string text) { return new HintViewModel(new TextObject(text), null); }
        [DataSourceProperty] public HintViewModel EditorNewActorHint { get; private set; } = EditorHint("新建人物：选择模板、捏脸和装备后，在场景地面放置。");
        [DataSourceProperty] public HintViewModel EditorCopyActorHint { get; private set; } = EditorHint("将选中人物的外观和装备复制到人物工坊，创建新演员。");
        [DataSourceProperty] public HintViewModel EditorSaveHint { get; private set; } = EditorHint("按当前项目名称保存演员、路线和镜头编排。");
        [DataSourceProperty] public HintViewModel EditorLoadHint { get; private set; } = EditorHint("载入当前项目名称对应的编排；地图必须一致。");
        [DataSourceProperty] public HintViewModel EditorPauseHint { get; private set; } = EditorHint("暂停场景播放；自由镜头仍可操作。");
        [DataSourceProperty] public HintViewModel EditorResumeHint { get; private set; } = EditorHint("继续播放场景。");
        [DataSourceProperty] public HintViewModel EditorRecordHint { get; private set; } = EditorHint("启动已配置的全部录像镜头和人物路线触发计划。");
        [DataSourceProperty] public HintViewModel EditorStopRecordHint { get; private set; } = EditorHint("停止所有录像，后台完成视频编码。");
        [DataSourceProperty] public bool ScenePage { get { return _sceneWindow; } }
        [DataSourceProperty] public bool CharacterPage { get { return _characterWindow; } }
        [DataSourceProperty] public bool BattlePage { get { return _battleWindow; } }
        [DataSourceProperty] public bool CameraPage { get { return _cameraWindow; } }
        [DataSourceProperty] public bool RoutePage { get { return _routeWindow; } }
        [DataSourceProperty] public bool RecordingPage { get { return _recordingWindow; } }
        [DataSourceProperty] public bool LeftDockVisible { get { return _editorOutlinerVisible; } }
        [DataSourceProperty] public bool RightDockVisible { get { return EditorSidebarVisible; } }
        [DataSourceProperty] public bool BottomDockVisible { get { return false; } }
        [DataSourceProperty] public bool EditorSidebarVisible { get { return _editorSidebarVisible; } }
        [DataSourceProperty] public bool EditorOutlinerVisible { get { return _editorOutlinerVisible; } }
        [DataSourceProperty] public bool EditorObjectsTab { get { return _editorObjectsTab; } }
        [DataSourceProperty] public bool EditorResourcesTab { get { return _editorResourcesTab; } }
        [DataSourceProperty] public bool EditorInspectorTab { get { return _editorSidebarVisible; } }
        [DataSourceProperty] public bool FileMenuVisible { get { return _editorMenu == "file"; } }
        [DataSourceProperty] public bool CreateMenuVisible { get { return _editorMenu == "create"; } }
        [DataSourceProperty] public bool SceneMenuVisible { get { return _editorMenu == "scene"; } }
        [DataSourceProperty] public bool CameraMenuVisible { get { return _editorMenu == "camera"; } }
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
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> TriggerFields { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> TriggerActorControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        public void ExecuteScenePage() { SwitchWorkspace("scene"); }
        public void ExecuteCharacterPage() { SwitchWorkspace("character"); }
        public void ExecuteBattlePage() { SwitchWorkspace("battle"); }
        public void ExecuteCameraPage() { SwitchWorkspace("camera"); }
        public void ExecuteRoutePage() { SwitchWorkspace("route"); }
        public void ExecuteRecordingPage() { SwitchWorkspace("recording"); }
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
        public void ExecuteEditorRecord() { ExecuteCloseEditorMenu(); ExecuteArmAll(); }
        public void ExecuteEditorStopRecord() { ExecuteCloseEditorMenu(); ExecuteStopAll(); }
        public void ExecuteEditorBrowseActions() { SwitchWorkspace("character"); OpenPicker("action", "选择人物动作"); }
        public void ExecuteEditorBrowsePaths() { SwitchWorkspace("route"); OpenPicker("path", "选择原版路线"); }
        private void SwitchWorkspace(string page)
        {
            _sceneWindow = page == "scene";
            _characterWindow = page == "character";
            _battleWindow = page == "battle";
            _cameraWindow = page == "camera";
            _routeWindow = page == "route";
            _recordingWindow = page == "recording";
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
        public void ExecuteCreateMenu() { ToggleEditorMenu("create"); }
        public void ExecuteSceneMenu() { ToggleEditorMenu("scene"); }
        public void ExecuteCameraMenu() { ToggleEditorMenu("camera"); }
        public void ExecuteWindowMenu() { ToggleEditorMenu("window"); }
        private void ToggleEditorMenu(string menu)
        {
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
            foreach (string property in new[] { "FileMenuVisible", "CreateMenuVisible", "SceneMenuVisible", "CameraMenuVisible", "WindowMenuVisible", "EditorMenuVisible" }) OnPropertyChanged(property);
        }
        public void ExecuteRestoreWindows()
        {
            _sceneWindow = true;
            _characterWindow = _battleWindow = _cameraWindow = _routeWindow = _recordingWindow = false;
            _editorSidebarVisible = _editorOutlinerVisible = true;
            SelectEditorTab("objects");
        }
        private void NotifyWorkspaceWindows()
        {
            MarkScenePointerHandled();
            OnPropertyChanged("RoutePointCount"); OnPropertyChanged("RouteDrawingHint");
            foreach (string property in new[] { "ScenePage", "CharacterPage", "BattlePage", "CameraPage", "RoutePage", "RecordingPage", "LeftDockVisible", "RightDockVisible", "BottomDockVisible", "EditorSidebarVisible", "EditorOutlinerVisible", "EditorObjectsTab", "EditorResourcesTab", "EditorInspectorTab" }) OnPropertyChanged(property);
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
                return selected == null ? "未选中人物 · 点击场景人物" : "已选：" + ActorName(selected);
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
                if (sceneActorId > 0 && actors.Any(a => a.Id == sceneActorId)) SwitchWorkspace("character");
            }
            string signature = _actorId + ":" + string.Join("|", actors.Select(a => a.Id + ":" + a.CharacterId + ":" + a.Name));
            if (signature == _actorListSignature) return;
            _actorListSignature = signature;
            SceneActors.Clear();
            foreach (var actor in actors)
            {
                int id = actor.Id;
                SceneActors.Add(new GameDirectorUiChoiceVM(ActorName(actor), () => {
                    SelectActor(id); Send(new GameDirectorCommand { Op = "select_actor", ActorId = id });
                    SwitchWorkspace("character");
                }, "人物 " + id) { IsSelected = id == _actorId });
            }
        }
        private void AddWorkspaceControl(string kind, GameDirectorUiChoiceVM control)
        {
            if (kind == "actor" || kind == "action") ActorControls.Add(control);
            if (kind == "action" || kind == "path" || kind == "route_mode" || kind == "trigger_actor") RouteControls.Add(control);
            if (kind == "camera") CameraControls.Add(control);
            if (kind == "sound") AudioControls.Add(control);
            if (kind == "trigger_actor") TriggerActorControls.Add(control);
            if (kind.StartsWith("battle_", StringComparison.Ordinal)) BattleResourceControls.Add(control);
        }
        private void ClearWorkspaceControls()
        {
            ActorControls.Clear(); RouteControls.Clear(); CameraControls.Clear(); BattleResourceControls.Clear(); AudioControls.Clear(); TriggerActorControls.Clear();
            RefreshSceneActorList();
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
        private void InitializeWorkspaceFields()
        {
            foreach (string key in new[] { "name", "position", "target", "fov", "path_seconds" }) ShotFields.Add(_studioFields[key]);
            foreach (string key in new[] { "resolution", "fps", "duration", "delay", "radius", "center" }) RecordingFields.Add(_studioFields[key]);
            foreach (string key in new[] { "delay", "radius", "center" }) TriggerFields.Add(_studioFields[key]);
        }
    }
}
