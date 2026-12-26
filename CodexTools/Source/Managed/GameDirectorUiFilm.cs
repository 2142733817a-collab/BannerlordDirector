using System;
using System.Globalization;
using System.Linq;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed class GameDirectorShotLineVM : ViewModel
    {
        [DataSourceProperty] public string TimeRange { get; private set; }
        [DataSourceProperty] public string ShotName { get; private set; }

        internal GameDirectorShotLineVM(GameDirectorFilmShot shot, double start)
        {
            TimeRange = start.ToString("0.##", CultureInfo.InvariantCulture) + "–" +
                (start + shot.Seconds).ToString("0.##", CultureInfo.InvariantCulture) + " 秒";
            ShotName = shot.Kind == "wide" ? "远景 · 全场" : shot.Kind == "follow" ? "跟拍 · 进攻方" : "近景 · 交战";
        }
    }

    public sealed partial class GameDirectorUiVM
    {
        // Presets own a complete cast and shot list. Keep the editor drafts
        // untouched when switching workspaces, including the prior tool page.
        private bool _filmWorkspace;
        private InspectorPage _lastEditorPage = InspectorPage.Character;
        private string _filmPublishedPhase, _filmPublishedProgress, _filmPublishedNote, _filmPublishedFolder;
        private bool _filmPublishedReady, _filmPublishedActive;

        [DataSourceProperty] public bool FilmWorkspaceVisible { get { return _filmWorkspace && HasFilmPreset; } }
        [DataSourceProperty] public bool EditorWorkspaceVisible { get { return !FilmWorkspaceVisible; } }
        [DataSourceProperty] public MBBindingList<GameDirectorShotLineVM> FilmShots { get; private set; } =
            new MBBindingList<GameDirectorShotLineVM>();
        [DataSourceProperty] public bool HasFilmPreset { get { return IsStandaloneScenario && _scenario != null && _scenario.Film != null; } }
        [DataSourceProperty] public string FilmName { get { return HasFilmPreset ? _scenario.Film.Name : ""; } }
        [DataSourceProperty] public string FilmDescription
        {
            get
            {
                if (!HasFilmPreset) return "";
                var film = _scenario.Film;
                bool raiders = film.Attackers.Troops.Length > 0 && film.Attackers.Troops.All(
                    t => t.CharacterId.StartsWith("sea_raiders_", StringComparison.Ordinal));
                bool sturgians = film.Defenders.Troops.Length > 0 && film.Defenders.Troops.All(
                    t => t.CharacterId.StartsWith("sturgian_", StringComparison.Ordinal));
                return (film.WallLevel > 0 ? film.WallDescription + "\n" : "") +
                    (raiders ? "海寇 " : "进攻方 ") + film.Attackers.TotalCount + " 人   ·   " +
                    (sturgians ? "斯特吉亚守军 " : "防守方 ") + film.Defenders.TotalCount + " 人";
            }
        }
        [DataSourceProperty] public string FilmSchedule
        {
            get
            {
                if (!HasFilmPreset) return "";
                double at = _scenario.Film.ChargeAt;
                return (at == 0 ? "开拍即交战" : "第 " + at.ToString("0.##", CultureInfo.InvariantCulture) + " 秒自动开战") + "，全程自动切镜。";
            }
        }
        [DataSourceProperty] public string VideoFolder
        {
            get { return _state != null && !string.IsNullOrWhiteSpace(_state.VideoDirectory) ? _state.VideoDirectory : GameDirectorProjectStorage.VideoDirectory; }
        }
        private string FilmPhase
        {
            get
            {
                if (!HasFilmPreset) return "";
                if (!string.IsNullOrEmpty(_state.FilmPhase)) return _state.FilmPhase;
                return _state.RecordingActive ? "recording" : _state.FilmReady ? "ready" : "staging";
            }
        }
        [DataSourceProperty] public bool CanRecordFilm
        {
            get
            {
                return HasFilmPreset && _state.FilmReady && !_state.RecordingActive &&
                    (FilmPhase == "ready" || FilmPhase == "error" || FilmPhase == "stopped");
            }
        }
        [DataSourceProperty] public bool FilmNeedsReset
        {
            get
            {
                return HasFilmPreset && !_state.RecordingActive && !CanRecordFilm &&
                    (FilmPhase == "complete" || FilmPhase == "reset" || FilmPhase == "error" || FilmPhase == "stopped");
            }
        }
        [DataSourceProperty] public bool FilmCanEdit
        {
            get { return HasFilmPreset && !_state.RecordingActive && FilmPhase != "recording" && FilmPhase != "encoding"; }
        }
        [DataSourceProperty] public string RecordFilmCaption { get { return HasFilmPreset ? "录制 " + _scenario.Film.DurationText : "录制短片"; } }
        [DataSourceProperty] public string FilmHeadline
        {
            get
            {
                switch (FilmPhase)
                {
                    case "ready": return "双方已就位";
                    case "recording": return "正在录制";
                    case "encoding": return "正在保存视频";
                    case "complete":
                        var result = _state.FilmProgress ?? "";
                        if (result.StartsWith("无声 MP4", StringComparison.Ordinal)) return "视频已保存 · 无声";
                        if (result.StartsWith("有声 MP4", StringComparison.Ordinal)) return "有声视频已保存";
                        return "视频已保存";
                    case "stopped": return "录制已停止";
                    case "blocked": return "无法布置预设";
                    case "error": return "短片录制失败";
                    case "reset": return "需要重新布阵";
                    default: return "正在布置双方";
                }
            }
        }
        [DataSourceProperty] public string FilmProgress
        {
            get
            {
                switch (FilmPhase)
                {
                    case "ready": return "点击录制即可开拍。按 F9 或 Esc 可提前结束。";
                    case "recording": return "按 F9 或 Esc 可提前结束。";
                    case "encoding": return "请等待保存完成再离开场景。";
                    case "complete": return "想再拍一次，请先恢复双方的初始位置。";
                    case "stopped": return CanRecordFilm ? "双方仍在原位，可以重新录制。" : "重新布阵后可以再拍一次。";
                    case "reset": return "重新布阵会恢复预设中的双方和开场镜头。";
                    case "error": return CanRecordFilm ? "可以直接重试。" : "请重新布阵后再试。";
                    case "blocked": return "请检查预设和场景是否匹配。";
                    default: return "人物正在入场，请稍候。";
                }
            }
        }
        [DataSourceProperty] public string FilmNote
        {
            get
            {
                if (!HasFilmPreset) return "";
                if (FilmPhase == "error" || FilmPhase == "blocked")
                    return (_state.FilmProgress ?? "").Replace("短片录制失败。", "").Trim();
                return _state.FilmResultNote ?? "";
            }
        }
        [DataSourceProperty] public bool HasFilmNote { get { return !string.IsNullOrWhiteSpace(FilmNote); } }

        private void OpenFilmWorkspace()
        {
            FilmShots.Clear();
            double elapsed = 0;
            foreach (var shot in _scenario.Film.Shots)
            {
                FilmShots.Add(new GameDirectorShotLineVM(shot, elapsed));
                elapsed += shot.Seconds;
            }
            _filmWorkspace = true;
            _page = InspectorPage.Recording;
            NotifyWorkspaceWindows();
            foreach (var field in new[] { "HasFilmPreset", "FilmName", "FilmDescription", "FilmSchedule", "RecordFilmCaption" })
                OnPropertyChanged(field);
        }
        private void RefreshFilmStatus()
        {
            if (_filmPublishedFolder != VideoFolder)
            {
                _filmPublishedFolder = VideoFolder;
                OnPropertyChanged("VideoFolder");
            }
            if (!HasFilmPreset || (_filmPublishedPhase == FilmPhase && _filmPublishedReady == _state.FilmReady &&
                _filmPublishedActive == _state.RecordingActive && _filmPublishedProgress == _state.FilmProgress &&
                _filmPublishedNote == _state.FilmResultNote)) return;
            _filmPublishedPhase = FilmPhase;
            _filmPublishedReady = _state.FilmReady;
            _filmPublishedActive = _state.RecordingActive;
            _filmPublishedProgress = _state.FilmProgress;
            _filmPublishedNote = _state.FilmResultNote;
            foreach (var field in new[] { "CanRecordFilm", "FilmNeedsReset", "FilmCanEdit", "FilmHeadline",
                "FilmProgress", "FilmNote", "HasFilmNote" }) OnPropertyChanged(field);
        }
        public void ExecutePresetWorkspace()
        {
            if (!FilmCanEdit || FilmWorkspaceVisible) return;
            if (CameraPreviewActive) ExecuteExitCameraPreview();
            if (_drawingRoute || _activeSceneTool != GameDirectorSceneTool.Select) ExecuteCancelTool();
            ExecuteCloseEditorMenu();
            _lastEditorPage = _page;
            _filmWorkspace = true;
            _page = InspectorPage.Recording;
            NotifyWorkspaceWindows();
        }
        public void ExecuteFreeEditor()
        {
            if (FilmCanEdit) SwitchWorkspace(_lastEditorPage);
        }
        public void ExecuteManualRecording()
        {
            if (FilmCanEdit) SwitchWorkspace(NoStudioCameras ? InspectorPage.Camera : InspectorPage.Recording);
        }
        public void ExecuteStageFilm()
        {
            if (FilmNeedsReset) StudioSend("studio_stage_film");
        }
        public void ExecuteRecordFilm()
        {
            if (!CanRecordFilm) return;
            StudioSend("studio_record_film");
        }
    }
}
