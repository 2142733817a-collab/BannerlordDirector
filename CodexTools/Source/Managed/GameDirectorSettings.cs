using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;

namespace BannerlordAnimationRender
{
    // Global settings are available in both CustomGame and an existing campaign.
    // They configure new operations; saved shot/actor plans retain their own values.
    public sealed class GameDirectorSettings : AttributeGlobalSettings<GameDirectorSettings>
    {
        public override string Id { get { return "BannerlordAnimationRender.Director.v1"; } }
        public override string DisplayName { get { return "导演模式"; } }
        public override string FolderName { get { return "BannerlordAnimationRender"; } }
        public override string FormatType { get { return "json"; } }

        [SettingPropertyBool("场景 Esc 菜单显示导演模式", Order = 0, RequireRestart = false,
            HintText = "更改后下一次打开 Esc 菜单生效。已创建人物和当前场景不会被移除。")]
        [SettingPropertyGroup("入口与诊断", GroupOrder = 0)]
        public bool EnableMissionEntry { get; set; } = true;

        [SettingPropertyBool("记录导演诊断日志", Order = 1, RequireRestart = false,
            HintText = "通过 ButterLib 日志服务记录导演状态，供定位问题使用。")]
        [SettingPropertyGroup("入口与诊断", GroupOrder = 0)]
        public bool DiagnosticLogging { get; set; } = true;

        [SettingPropertyFloatingInteger("自由镜头移动速度", 0.25f, 30f, "0.00", Order = 0, RequireRestart = false)]
        [SettingPropertyGroup("镜头默认设置", GroupOrder = 1)]
        public float FreeCameraSpeed { get; set; } = 4f;

        [SettingPropertyFloatingInteger("Shift 快速移动倍率", 1f, 8f, "0.00", Order = 1, RequireRestart = false)]
        [SettingPropertyGroup("镜头默认设置", GroupOrder = 1)]
        public float FastCameraMultiplier { get; set; } = 3f;

        [SettingPropertyInteger("默认视野角度", 25, 100, "0", Order = 2, RequireRestart = false,
            HintText = "用于新建镜头配置。已有镜头配置保持原角度。")]
        [SettingPropertyGroup("镜头默认设置", GroupOrder = 1)]
        public int DefaultFieldOfView { get; set; } = 60;

        [SettingPropertyFloatingInteger("第三人称跟随距离", 0.5f, 12f, "0.00", Order = 3, RequireRestart = false)]
        [SettingPropertyGroup("镜头默认设置", GroupOrder = 1)]
        public float FollowDistance { get; set; } = 2.5f;

        [SettingPropertyFloatingInteger("新路线步骤默认秒数", 0.1f, 120f, "0.00", Order = 0, RequireRestart = false,
            HintText = "只作为新增路线步骤的初始值，已有步骤时间不会改变。")]
        [SettingPropertyGroup("人物与路线默认设置", GroupOrder = 2)]
        public float DefaultRouteStepSeconds { get; set; } = 3f;

        [SettingPropertyFloatingInteger("新路线默认行走速度", 0.25f, 8f, "0.00", Order = 1, RequireRestart = false)]
        [SettingPropertyGroup("人物与路线默认设置", GroupOrder = 2)]
        public float DefaultWalkSpeed { get; set; } = 1.5f;
    }

    public static class GameDirectorDefaults
    {
        public static GameDirectorDefaultValues Read()
        {
            GameDirectorSettings settings;
            // MCM can still be initializing when the main menu creates its first VM.
            // Configuration must never prevent the director entry from opening.
            try { settings = GameDirectorSettings.Instance; }
            catch { return GameDirectorSettingsPolicy.Normalize(null); }
            if (settings == null) return GameDirectorSettingsPolicy.Normalize(null);
            return GameDirectorSettingsPolicy.Normalize(new GameDirectorDefaultValues
            {
                EnableMissionEntry = settings.EnableMissionEntry,
                DiagnosticLogging = settings.DiagnosticLogging,
                FreeCameraSpeed = settings.FreeCameraSpeed,
                FastCameraMultiplier = settings.FastCameraMultiplier,
                DefaultFieldOfView = settings.DefaultFieldOfView,
                DefaultRouteStepSeconds = settings.DefaultRouteStepSeconds,
                DefaultWalkSpeed = settings.DefaultWalkSpeed,
                FollowDistance = settings.FollowDistance
            });
        }
    }
}
