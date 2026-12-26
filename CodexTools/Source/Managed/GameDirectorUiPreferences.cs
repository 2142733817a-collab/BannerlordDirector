using System;
using System.Globalization;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        private bool _enableMissionMenu, _enableLog;
        private float _navigationSpeed = 1;
        internal bool HelpersVisible { get; private set; } = true;
        internal bool LocalAxes { get; private set; } = true;
        internal float NavigationSpeed { get { return _navigationSpeed; } }
        [DataSourceProperty] public string EditorSpeedText { get { return "速度 ×" + _navigationSpeed.ToString("0.##", CultureInfo.InvariantCulture); } }
        [DataSourceProperty] public string EditorHelpersText { get { return HelpersVisible ? "隐藏辅助 H" : "显示辅助 H"; } }
        [DataSourceProperty] public string EditorAxesText { get { return LocalAxes ? "本地轴" : "世界轴"; } }
        [DataSourceProperty] public bool PreferencesPage { get { return _page == InspectorPage.Preferences; } }
        [DataSourceProperty] public MBBindingList<GameDirectorFieldVM> PreferenceFields { get; private set; } = new MBBindingList<GameDirectorFieldVM>();
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> PreferenceSwitches { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();

        internal void SetNavigationSpeed(float multiplier)
        {
            if (_navigationSpeed == multiplier) return;
            _navigationSpeed = multiplier;
            OnPropertyChanged("EditorSpeedText");
        }

        public void ExecuteToggleEditorHelpers()
        {
            HelpersVisible = !HelpersVisible;
            OnPropertyChanged("EditorHelpersText");
            MarkScenePointerHandled();
        }

        public void ExecuteToggleEditorAxes() { SetEditorAxes(!LocalAxes); }
        internal void SetEditorAxes(bool local)
        {
            if (GizmoDragging || LocalAxes == local) return;
            LocalAxes = local;
            OnPropertyChanged("EditorAxesText");
            MarkScenePointerHandled();
        }

        public void ExecutePreferences()
        {
            if (PreferenceFields.Count == 0) PopulatePreferences(GameDirectorDefaults.Read());
            SwitchWorkspace(InspectorPage.Preferences);
        }

        public void ExecuteResetPreferences()
        {
            PopulatePreferences(new GameDirectorDefaultValues());
            Status = "已填入默认值。点击“保存设置”后生效。";
        }

        private void PopulatePreferences(GameDirectorDefaultValues values)
        {
            _enableMissionMenu = values.EnableMissionEntry;
            _enableLog = values.DiagnosticLogging;
            PreferenceFields.Clear();
            AddPreference("飞行速度", values.FreeCameraSpeed);
            AddPreference("Shift 倍率", values.FastCameraMultiplier);
            AddPreference("默认视野角度", values.DefaultFieldOfView);
            AddPreference("跟随距离（米）", values.FollowDistance);
            AddPreference("片段时长（秒）", values.DefaultRouteStepSeconds);
            AddPreference("行走速度", values.DefaultWalkSpeed);
            PreferenceFields.Add(new GameDirectorFieldVM("打开导演热键", values.OpenKey));
            RefreshPreferenceSwitches();
        }

        private void AddPreference(string label, float value)
        {
            PreferenceFields.Add(new GameDirectorFieldVM(label, value.ToString("0.###", CultureInfo.InvariantCulture)));
        }

        private void RefreshPreferenceSwitches()
        {
            PreferenceSwitches.Clear();
            PreferenceSwitches.Add(new GameDirectorUiChoiceVM("Esc 菜单入口    " + (_enableMissionMenu ? "开" : "关"),
                () => { _enableMissionMenu = !_enableMissionMenu; RefreshPreferenceSwitches(); }));
            PreferenceSwitches.Add(new GameDirectorUiChoiceVM("诊断日志    " + (_enableLog ? "开" : "关"),
                () => { _enableLog = !_enableLog; RefreshPreferenceSwitches(); }));
        }

        private float PreferenceNumber(int index, float min, float max, bool integer = false)
        {
            var field = PreferenceFields[index];
            float value;
            if (!float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || !GameDirectorCommand.Finite(value) || value < min || value > max || (integer && value != Math.Truncate(value)))
                throw new ArgumentException(field.Label + "请输入 " + min + " 至 " + max + (integer ? " 的整数。" : " 的数值。"));
            return value;
        }

        private void ApplyCameraDefault(string key, string value)
        {
            // Preserve a camera's own framing and any unfinished text entry.
            string prior = _blankCameraForm.Fields[key];
            _blankCameraForm.Fields[key] = value;
            if (!HasSelectedCamera && Value(key) == prior) _studioFields[key].Value = value;
            CameraEditorDraft draft;
            if (_cameraEditorDrafts.TryGetValue(0, out draft) && draft.Fields[key] == prior)
                draft.Fields[key] = value;
        }

        public void ExecuteSavePreferences()
        {
            Guard(() =>
            {
                string key = GameDirectorSettingsPolicy.ParseKey(PreferenceFields[6].Value);
                if (key == null) throw new ArgumentException("请输入 F1 至 F12 中的一个功能键，F9 保留给停止录制。");
                var values = new GameDirectorDefaultValues {
                    FreeCameraSpeed = PreferenceNumber(0, .25f, 30),
                    FastCameraMultiplier = PreferenceNumber(1, 1, 8),
                    DefaultFieldOfView = (int)PreferenceNumber(2, 25, 100, true),
                    FollowDistance = PreferenceNumber(3, .5f, 12),
                    DefaultRouteStepSeconds = PreferenceNumber(4, .1f, 120),
                    DefaultWalkSpeed = PreferenceNumber(5, .25f, 8),
                    EnableMissionEntry = _enableMissionMenu, DiagnosticLogging = _enableLog, OpenKey = key
                };
                GameDirectorDefaults.Save(values);
                _speed = values.DefaultWalkSpeed;
                ApplyCameraDefault("fov", values.DefaultFieldOfView.ToString(CultureInfo.InvariantCulture));
                ApplyCameraDefault("follow_distance", values.FollowDistance.ToString(CultureInfo.InvariantCulture));
                PreferenceFields[6].Value = key;
                Status = "设置已保存 · " + key + " 打开导演 · 已有镜头和片段保留原值";
            });
        }
    }
}
