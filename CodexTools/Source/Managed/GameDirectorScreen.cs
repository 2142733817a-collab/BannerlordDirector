using System;
using System.Linq;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace BannerlordAnimationRender
{
    public sealed class GameDirectorScenePickerVM : ViewModel
    {
        private const int PageSize = 48;
        private readonly string[] _scenes;
        private readonly Action<string> _enter;
        private readonly Action _close;
        private string _filter = "", _selected = "", _status = "", _pageText;
        private int _offset, _total;
        private bool _outputVisible = !GameDirectorProjectStorage.OutputConfirmed;
        private string _outputDirectory = GameDirectorProjectStorage.VideoDirectory;
        private string _sceneFilter = "nonbattle";
        private GameDirectorFilmPreset _preset;
        private bool _builtIn, _browsingScenes;
        [DataSourceProperty] public bool StartVisible { get { return !OutputVisible && !_browsingScenes; } }
        [DataSourceProperty] public bool StartChoicesVisible { get { return StartVisible && !HasFilmPreset; } }
        [DataSourceProperty] public string StartTitle { get { return HasFilmPreset ? "确认短片" : "导演模式"; } }
        [DataSourceProperty] public bool CanEnterScene { get { return !OutputVisible && !string.IsNullOrWhiteSpace(_selected); } }
        [DataSourceProperty] public string SceneStep
        {
            get
            {
                if (string.IsNullOrEmpty(_selected)) return "从中间列表选择一张地图。";
                if (SelectedSceneHasWalls) return _siege ? "攻城模式可在布阵页安排两队。" : "拍城内日常，或切换到攻城模式。";
                return SelectedSceneKind == "battle" ? "进场后可布置两队，也可以只拍风景。" : "进场后可放置人物，也可以直接设镜头。";
            }
        }
        private void NotifyNavigation()
        {
            foreach (var name in new[] { "StartVisible", "StartChoicesVisible", "StartTitle", "BrowserVisible", "CanEnterScene", "SceneStep" })
                OnPropertyChanged(name);
        }
        public void ExecuteFreeScene()
        {
            if (OutputVisible) return;
            if (HasFilmPreset) { ExecuteClearFilmPreset(); return; }
            _browsingScenes = true;
            Status = string.IsNullOrEmpty(_selected) ? "先选左侧类型，再从中间选择地图。" : "已保留上次选择，可直接进入。";
            NotifyNavigation();
        }
        public void ExecutePickerBack()
        {
            if (OutputVisible) { ExecuteCloseOutput(); return; }
            if (!_browsingScenes && !HasFilmPreset) { ExecuteClose(); return; }
            if (HasFilmPreset) { _wall = 0; _siege = false; _builtIn = false; _preset = null; }
            _browsingScenes = false;
            Status = "";
            NotifySelectedScene();
        }
        private bool _siege;
        private int _wall;
        [DataSourceProperty] public string SelectedSceneName { get { return string.IsNullOrEmpty(_selected) ? "请选择场景" : GameDirectorDisplayNames.SceneTitle(_selected); } }
        [DataSourceProperty] public string SelectedSceneDetail { get { return _selected; } }
        [DataSourceProperty] public bool SelectedSceneHasWalls { get { return !HasFilmPreset && !string.IsNullOrEmpty(_selected) && GameDirectorScenarioCatalog.Classify(_selected).SupportsWallLevels; } }
        [DataSourceProperty] public string WallLevelText { get { return "城墙等级：" + (_wall == 0 ? "默认（3 级）" : _wall.ToString() + " 级"); } }
        [DataSourceProperty] public bool WallLevelOne { get { return _wall == 1; } }
        [DataSourceProperty] public bool WallLevelTwo { get { return _wall == 2; } }
        [DataSourceProperty] public bool WallLevelThree { get { return _wall == 0 || _wall == 3; } }
        [DataSourceProperty] public string VariantText { get { return _siege ? "当前为攻城场景" : "当前为日常场景"; } }
        public void ExecuteToggleSiege() { if (!SelectedSceneHasWalls) return; _siege = !_siege; NotifySelectedScene(); }
        public void ExecuteWallLevel() { SetWallLevel((_wall + 1) % 4); }
        public void ExecuteWallLevelOne() { SetWallLevel(1); }
        public void ExecuteWallLevelTwo() { SetWallLevel(2); }
        public void ExecuteWallLevelThree() { SetWallLevel(3); }
        private void SetWallLevel(int level) { if (!SelectedSceneHasWalls) return; _wall = level; NotifySelectedScene(); }
        [DataSourceProperty] public bool HasFilmPreset { get { return _preset != null; } }
        [DataSourceProperty] public bool SeaRaidSelected { get { return HasFilmPreset && _builtIn; } }
        [DataSourceProperty] public string PresetSummary { get { return _preset == null ? "" : _preset.Summary; } }
        public void ExecuteSeaRaid()
        {
            try { SelectPreset(GameDirectorFilmPreset.SeaRaid(), true); }
            catch (Exception e) { Status = "无法使用海寇预设。" + e.Message; }
        }
        public void ExecuteImportPreset()
        {
            try
            {
                string path = GameDirectorProjectStorage.BrowsePreset();
                if (!string.IsNullOrEmpty(path)) SelectPreset(GameDirectorFilmPreset.Import(path), false);
            }
            catch (Exception e) { Status = "预设导入失败。" + e.Message; }
        }
        internal void SelectPreset(GameDirectorFilmPreset preset, bool builtIn)
        {
            // Validate the entire candidate before replacing the current choice.
            if (preset == null || !_scenes.Contains(preset.Scene, StringComparer.Ordinal))
                throw new ArgumentException("当前启用的模块没有预设所需场景 " + preset?.Scene + "。");
            var options = preset.ForScene(GameDirectorScenarioCatalog.Classify(preset.Scene));
            _sceneFilter = options.Kind; _filter = ""; _siege = options.IsSiege; _wall = options.WallLevel;
            _selected = options.SceneName; _preset = preset; _builtIn = builtIn; _browsingScenes = false;
            _offset = _scenes.TakeWhile(s => s != _selected).Count(MatchesCategory) / PageSize * PageSize;
            OnPropertyChangedWithValue(_filter, "FilterText"); NotifyFilters(); NotifySelectedScene(); RefreshPage();
            Status = "进入后自动布阵。准备好再点录制。";
        }
        public void ExecuteClearFilmPreset()
        {
            _preset = null; _builtIn = false; _wall = 0; _siege = false; _browsingScenes = true; NotifySelectedScene(); Status = "已保留地图。自由编辑时自行安排人物和镜头。";
        }
        public GameDirectorScenarioOptions SelectedOptions { get {
            if (_preset != null) return _preset.ForScene(GameDirectorScenarioCatalog.Classify(_selected));
            return new GameDirectorScenarioOptions { SceneName = _selected, Kind = SelectedSceneKind, IsSiege = SelectedSceneHasWalls && _siege, WallLevel = SelectedSceneHasWalls ? _wall : 0 }; } }
        public GameDirectorScenePickerVM(string[] scenes, Action<string> enter, Action close)
        {
            _scenes = (scenes ?? new string[0]).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
            _enter = enter ?? delegate { }; _close = close ?? delegate { };
            Scenes = new MBBindingList<GameDirectorUiChoiceVM>(); RefreshPage();
        }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> Scenes { get; private set; }
        [DataSourceProperty] public bool OutputVisible { get { return _outputVisible; } private set { _outputVisible = value; OnPropertyChangedWithValue(value, "OutputVisible"); NotifyNavigation(); } }
        [DataSourceProperty] public string OutputDirectory { get { return _outputDirectory; } set { _outputDirectory = value ?? ""; OnPropertyChangedWithValue(_outputDirectory, "OutputDirectory"); } }
        [DataSourceProperty] public string SceneFilterName { get { return _sceneFilter == "battle" ? "战斗场景" : "非战斗场景 · 城镇／城堡／村庄／其他"; } }
        [DataSourceProperty] public bool BrowserVisible { get { return !OutputVisible && _browsingScenes; } }
        [DataSourceProperty] public bool BattleFilter { get { return _sceneFilter == "battle"; } }
        [DataSourceProperty] public bool NonBattleFilter { get { return _sceneFilter == "nonbattle"; } }
        [DataSourceProperty] public bool TownFilter { get { return _sceneFilter == "town"; } }
        [DataSourceProperty] public bool CastleFilter { get { return _sceneFilter == "castle"; } }
        [DataSourceProperty] public bool VillageFilter { get { return _sceneFilter == "village"; } }
        [DataSourceProperty] public bool OtherFilter { get { return _sceneFilter == "other"; } }
        public void ExecuteTownScenes() { _sceneFilter = "town"; ChangeFilter(); }
        public void ExecuteCastleScenes() { _sceneFilter = "castle"; ChangeFilter(); }
        public void ExecuteVillageScenes() { _sceneFilter = "village"; ChangeFilter(); }
        public void ExecuteOtherScenes() { _sceneFilter = "other"; ChangeFilter(); }
        private bool MatchesCategory(string scene) {
            string kind = GameDirectorScenarioCatalog.Classify(scene).Kind;
            if (_sceneFilter == "nonbattle") return kind != "battle";
            if (_sceneFilter == "other") return kind != "battle" && kind != "town" && kind != "castle" && kind != "village";
            return kind == _sceneFilter;
        }
        public string SelectedSceneKind { get { return _sceneFilter == "battle" ? "battle" : GameDirectorScenarioCatalog.Classify(_selected).Kind; } }
        public void ExecuteBattleScenes() { _sceneFilter = "battle"; ChangeFilter(); }
        public void ExecuteNonBattleScenes() { _sceneFilter = "nonbattle"; ChangeFilter(); }
        private void ChangeFilter() { _browsingScenes = true; _wall = 0; _siege = false; _preset = null; _builtIn = false; _selected = ""; _offset = 0; NotifySelectedScene(); NotifyFilters(); RefreshPage(); Status = "请选择一张地图。"; }
        private void NotifyFilters() { OnPropertyChangedWithValue(SceneFilterName, "SceneFilterName"); foreach (string property in new[] { "BattleFilter", "NonBattleFilter", "TownFilter", "CastleFilter", "VillageFilter", "OtherFilter" }) OnPropertyChanged(property); }
        private void NotifySelectedScene() { foreach (string property in new[] { "SelectedSceneName", "SelectedSceneDetail", "SelectedSceneHasWalls", "WallLevelText", "WallLevelOne", "WallLevelTwo", "WallLevelThree", "VariantText", "HasFilmPreset", "SeaRaidSelected", "PresetSummary" }) OnPropertyChanged(property); NotifyNavigation(); }
        public void ExecuteBrowseOutput() { try { OutputDirectory = GameDirectorProjectStorage.BrowseOutput(OutputDirectory); } catch (Exception ex) { Status = ex.Message; } }
        public void ExecuteChangeOutput() { OutputDirectory = GameDirectorProjectStorage.VideoDirectory; Status = ""; OutputVisible = true; }
        public void ExecuteCloseOutput() { if (GameDirectorProjectStorage.OutputConfirmed) { OutputDirectory = GameDirectorProjectStorage.VideoDirectory; OutputVisible = false; } else _close(); }
        public void ExecuteConfirmOutput() { try { OutputDirectory = GameDirectorProjectStorage.ConfirmOutput(OutputDirectory); OutputVisible = false; Status = "保存位置已确认。"; } catch (Exception ex) { Status = "视频目录无法使用：" + ex.Message; } }
        [DataSourceProperty] public string Status { get { return _status; } internal set { _status = value; OnPropertyChangedWithValue(value, "Status"); } }
        [DataSourceProperty] public string PageText { get { return _pageText; } private set { _pageText = value; OnPropertyChangedWithValue(value, "PageText"); } }
        [DataSourceProperty] public string FilterText { get { return _filter; } set { _filter = (value ?? "").Substring(0, Math.Min(256, (value ?? "").Length)); _offset = 0; OnPropertyChangedWithValue(_filter, "FilterText"); RefreshPage(); } }
        private void RefreshPage()
        {
            Scenes.Clear();
            var matches = _scenes.Where(s => GameDirectorDisplayNames.SceneMatches(s, _filter) &&
                MatchesCategory(s)).ToArray(); _total = matches.Length;
            foreach (string scene in matches.Skip(_offset).Take(PageSize))
            {
                string selected = scene;
                string label = GameDirectorDisplayNames.SceneTitle(scene);
                Scenes.Add(new GameDirectorUiChoiceVM(label, () => {
                    if (_preset != null && _selected == selected) return;
                    if (_preset != null) { _wall = 0; _siege = false; }
                    _preset = null; _builtIn = false; _selected = selected;
                    NotifySelectedScene();
                    foreach (var row in Scenes) row.IsSelected = row.Detail == selected;
                    Status = "已选择：" + label;
                }, scene) { IsSelected = _selected == scene });
            }
            PageText = _total == 0 ? "没有符合条件的场景" : (_offset + 1) + "–" + Math.Min(_offset + PageSize, _total) + " / " + _total;
        }
        public void ExecutePreviousPage() { if (_offset > 0) { _offset = Math.Max(0, _offset - PageSize); RefreshPage(); } }
        public void ExecuteNextPage() { if (_offset + PageSize < _total) { _offset += PageSize; RefreshPage(); } }
        public void ExecuteEnter() { if (OutputVisible || !GameDirectorProjectStorage.OutputConfirmed) { Status = "请先确认视频存放位置。"; return; } if (string.IsNullOrEmpty(_selected)) { Status = "请先点击列表中的场景。"; return; } _enter(_selected); }
        public void ExecuteClose() { _close(); }
    }

    // Own only a modal layer on the existing main menu. Keeping the original
    // screen active preserves its menu, scene and background video ticks.
    public sealed class GameDirectorScreen
    {
        private static GameDirectorScreen _active;
        private ScreenBase _host;
        private ScreenLayer _previousFocus;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private GameDirectorScenePickerVM _vm;
        public static void ShowScenePicker()
        {
            if (_active != null) return;
            var host = ScreenManager.TopScreen;
            if (host == null || host.IsFinalized) return;
            var popup = new GameDirectorScreen { _host = host, _previousFocus = ScreenManager.FocusedLayer };
            _active = popup; popup.Open();
        }
        private void Open()
        {
            string stage = "scene catalog";
            try
            {
                _vm = new GameDirectorScenePickerVM(GameDirectorEntry.GetSceneNames(), EnterScene, Close);
                stage = "native UI resources";
                GameDirectorUiResources.LoadRequiredCategory("ui_group1");
                GameDirectorUiResources.LoadRequiredCategory("ui_textures");
                stage = "create layer";
                _layer = new GauntletLayer("BARScenePicker", 150, false) { IsFocusLayer = true };
                stage = "load BARScenePicker movie";
                _movie = _layer.LoadMovie("BARScenePicker", _vm);
                stage = "register input";
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                stage = "attach modal layer";
                _host.AddLayer(_layer); ScreenManager.TrySetFocus(_layer);
            }
            catch (Exception ex)
            {
                SubModule.Log("Scene picker open failed; stage=" + stage + Environment.NewLine + ex);
                InformationManager.DisplayMessage(new InformationMessage("导演场景界面加载失败：" + ex.Message));
                try { Close(); }
                catch (Exception cleanupError) { SubModule.Log("Scene picker failure cleanup failed: " + cleanupError); }
            }
        }
        internal static void Tick()
        {
            var popup = _active;
            if (popup == null) return;
            if (popup._host == null || popup._host.IsFinalized || ScreenManager.TopScreen != popup._host)
            { popup.Close(); return; }
            if (popup._layer != null && popup._layer.Input.IsHotKeyPressed("Exit"))
            { popup._vm.ExecutePickerBack(); }
        }
        private void EnterScene(string name)
        {
            if (ScreenManager.TopScreen != _host || _host.IsFinalized) return;
            string problem;
            try { problem = GameDirectorEntry.StartStandaloneScene(_vm.SelectedOptions, Close); }
            catch (Exception error) { problem = "无法进入场景。" + error.Message; }
            if (string.IsNullOrEmpty(problem)) return;
            if (_vm != null) _vm.Status = problem;
            InformationManager.DisplayMessage(new InformationMessage(problem));
        }
        internal static void CloseActive() { if (_active != null) _active.Close(); }
        private void Close()
        {
            if (ReferenceEquals(_active, this)) _active = null;
            if (_layer != null)
            {
                var layer = _layer; var movie = _movie; _layer = null; _movie = null;
                if (_host != null && !_host.IsFinalized)
                {
                    layer.InputRestrictions.ResetInputRestrictions(); layer.IsFocusLayer = false;
                    ScreenManager.TryLoseFocus(layer);
                    if (movie != null) layer.ReleaseMovie(movie);
                    _host.RemoveLayer(layer);
                    if (ReferenceEquals(ScreenManager.TopScreen, _host) && _previousFocus != null && _host.Layers.Contains(_previousFocus))
                        ScreenManager.TrySetFocus(_previousFocus);
                }
            }
            if (_vm != null) { _vm.OnFinalize(); _vm = null; }
            _host = null; _previousFocus = null;
        }
    }
}
