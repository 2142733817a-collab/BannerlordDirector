using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BannerlordAnimationRender
{
    [DataContract]
    public sealed class GameDirectorTroopEntry
    {
        [DataMember] public string CharacterId { get; set; }
        [DataMember] public int Count { get; set; }
        public GameDirectorTroopEntry Copy()
        {
            GameDirectorScenarioPolicy.ValidateIdentifier(CharacterId);
            if (Count < 1 || Count > GameDirectorScenarioPolicy.SideTroopLimit) throw new ArgumentException("单项兵种数量必须为 1–256。");
            return new GameDirectorTroopEntry { CharacterId = CharacterId, Count = Count };
        }
    }

    [DataContract]
    public sealed class GameDirectorBattleSide
    {
        [DataMember] public GameDirectorTroopEntry[] Troops { get; set; } = new GameDirectorTroopEntry[0];
        [DataMember] public string LeaderCharacterId { get; set; }
        [DataMember] public string Strategy { get; set; } = "defend";
        [DataMember] public float[] Position { get; set; }
        [DataMember] public float DirectionRadians { get; set; }
        [DataMember] public int RowWidth { get; set; } = 10;
        [DataMember] public float Spacing { get; set; } = 2;
        public GameDirectorBattleSide Copy()
        {
            if (Strategy != "attack" && Strategy != "defend") throw new ArgumentException("策略需要选择进攻或防守。");
            if (!string.IsNullOrEmpty(LeaderCharacterId)) GameDirectorScenarioPolicy.ValidateIdentifier(LeaderCharacterId);
            if (!GameDirectorScenarioPolicy.Finite(DirectionRadians) || Math.Abs(DirectionRadians) > 1000) throw new ArgumentException("布阵方向无效。");
            if (RowWidth < 1 || RowWidth > 32 || !GameDirectorScenarioPolicy.Finite(Spacing) || Spacing < 1 || Spacing > 10) throw new ArgumentException("布阵间距或列数无效。");
            var source = Troops ?? new GameDirectorTroopEntry[0];
            if (source.Length > 32) throw new ArgumentException("一方最多配置 32 种兵种。");
            var troops = new GameDirectorTroopEntry[source.Length];
            int count = string.IsNullOrEmpty(LeaderCharacterId) ? 0 : 1;
            for (int i = 0; i < source.Length; i++) { if (source[i] == null) throw new ArgumentException("兵种配置不能为空。"); troops[i] = source[i].Copy(); count += troops[i].Count; }
            if (count > GameDirectorScenarioPolicy.SideTroopLimit) throw new ArgumentException("一方总人数（含领主）最多 256。");
            return new GameDirectorBattleSide { Troops = troops, LeaderCharacterId = LeaderCharacterId, Strategy = Strategy,
                Position = Position == null ? null : GameDirectorScenarioPolicy.CopyPosition(Position),
                DirectionRadians = DirectionRadians, RowWidth = RowWidth, Spacing = Spacing };
        }
        public int TotalCount { get { int total = string.IsNullOrEmpty(LeaderCharacterId) ? 0 : 1; foreach (var troop in Troops ?? new GameDirectorTroopEntry[0]) if (troop != null) total += troop.Count; return total; } }
    }

    [DataContract]
    public sealed class GameDirectorScenarioOptions
    {
        [DataMember] public string SceneName { get; set; }
        [DataMember] public string Kind { get; set; } = "scene";
        [DataMember] public float TimeOfDay { get; set; } = 12;
        [DataMember] public int Season { get; set; } = 1;
        [DataMember(EmitDefaultValue = false)] internal GameDirectorFilmPreset Film { get; set; }
        [DataMember] public bool IsSiege { get; set; }
        [DataMember] public int WallLevel { get; set; }
        [DataMember] public bool AmbientNpcs { get; set; } = true;
        [DataMember] public int AmbientNpcCount { get; set; } = 24;
        [DataMember] public GameDirectorBattleSide Attacker { get; set; } = new GameDirectorBattleSide { Strategy = "attack" };
        [DataMember] public GameDirectorBattleSide Defender { get; set; } = new GameDirectorBattleSide();
        public bool IsBattle { get { return Kind == "battle" || IsSiege || Film != null; } }
        public GameDirectorScenarioOptions Copy()
        {
            GameDirectorScenarioPolicy.ValidateIdentifier(SceneName);
            if (Kind != "battle" && Kind != "town" && Kind != "castle" && Kind != "village" && Kind != "interior" && Kind != "scene") throw new ArgumentException("场景类型无效。");
            if (!GameDirectorScenarioPolicy.Finite(TimeOfDay) || TimeOfDay < 0 || TimeOfDay >= 24) throw new ArgumentException("场景时间需要为 0–23.99 小时。");
            if (Season < 0 || Season > 3) throw new ArgumentException("季节无效。");
            if (WallLevel < 0 || WallLevel > 3) throw new ArgumentException("城墙等级需要为 1–3，0 表示场景默认。");
            if ((IsSiege || WallLevel > 0) && Kind != "town" && Kind != "castle") throw new ArgumentException("攻城与城墙等级仅适用于已声明等级的城镇或城堡中心场景。");
            if (Film != null && (SceneName != Film.Scene || WallLevel != Film.WallLevel ||
                (Kind == "castle" ? !IsSiege || WallLevel == 0 : IsSiege || WallLevel != 0 || Kind != "village" && Kind != "battle")))
                throw new ArgumentException("预设与当前场景不匹配。");
            if (AmbientNpcCount < 0 || AmbientNpcCount > 64) throw new ArgumentException("环境 NPC 数量需要为 0–64。");
            return new GameDirectorScenarioOptions { SceneName = SceneName, Kind = Kind, TimeOfDay = TimeOfDay, Season = Season,
                IsSiege = IsSiege, WallLevel = WallLevel, Film = Film, AmbientNpcs = AmbientNpcs, AmbientNpcCount = AmbientNpcCount,
                Attacker = (Attacker ?? new GameDirectorBattleSide { Strategy = "attack" }).Copy(), Defender = (Defender ?? new GameDirectorBattleSide()).Copy() };
        }
    }

    public sealed class GameDirectorScenarioDescriptor
    {
        public string SceneName { get; set; }
        public string Kind { get; set; } = "scene";
        public string CultureId { get; set; }
        public string SettlementName { get; set; }
        public string SettlementId { get; set; }
        public string LocationId { get; set; }
        public bool SupportsSiege { get; set; }
        public bool SupportsWallLevels { get; set; }
        public string[] WallSceneNames { get; set; }
        public bool IsBattle { get { return Kind == "battle"; } }
        public GameDirectorScenarioDescriptor Copy() { return new GameDirectorScenarioDescriptor { SceneName = SceneName, Kind = Kind, CultureId = CultureId,
            SettlementName = SettlementName, SettlementId = SettlementId, LocationId = LocationId, SupportsSiege = SupportsSiege,
            SupportsWallLevels = SupportsWallLevels, WallSceneNames = WallSceneNames == null ? null : (string[])WallSceneNames.Clone() }; }
    }

    public static class GameDirectorScenarioPolicy
    {
        public const int SideTroopLimit = 256;
        public static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        public static void ValidateIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 256) throw new ArgumentException("场景或人物资源编号无效。");
            foreach (char c in value) if (char.IsControl(c) || c == '/' || c == '\\' || c == ':') throw new ArgumentException("资源编号不能含路径或控制字符。");
            if (value == "." || value == "..") throw new ArgumentException("资源编号不能是路径。");
        }
        public static float[] CopyPosition(float[] value)
        {
            if (value == null || value.Length != 3) throw new ArgumentException("布阵位置需要三个坐标。");
            foreach (float number in value) if (!Finite(number) || Math.Abs(number) > 1000000) throw new ArgumentException("布阵位置超出支持范围。");
            return (float[])value.Clone();
        }
        public static string GetSeasonName(int season)
        {
            if (season < 0 || season > 3) throw new ArgumentOutOfRangeException("season");
            return new[] { "spring", "summer", "fall", "winter" }[season];
        }
        public static int ClosestAtmosphereHour(float hour)
        {
            if (!Finite(hour) || hour < 0 || hour >= 24) throw new ArgumentOutOfRangeException("hour");
            int chosen = 6; float distance = float.MaxValue;
            foreach (int preset in new[] { 6, 12, 15, 18, 22 }) { float d = Math.Abs(hour - preset); d = Math.Min(d, 24 - d); if (d < distance) { distance = d; chosen = preset; } }
            return chosen;
        }
        public static string ResolveScene(GameDirectorScenarioOptions options, GameDirectorScenarioDescriptor descriptor)
        {
            var copy = options.Copy();
            if (descriptor == null || descriptor.SceneName != copy.SceneName) throw new ArgumentException("场景元数据不匹配。");
            if (copy.IsSiege && !descriptor.SupportsSiege) throw new ArgumentException("所选场景没有声明攻城中心配置，请选择城镇或城堡的中心场景。");
            // A fortification with three authored variants must always choose one
            // variant. An empty level mask loads all tagged wall variants together.
            int level = copy.WallLevel > 0 ? copy.WallLevel : descriptor.SupportsWallLevels ? 3 : 0;
            if (level == 0) return copy.SceneName;
            if (!descriptor.SupportsWallLevels || descriptor.WallSceneNames == null || descriptor.WallSceneNames.Length != 3 || string.IsNullOrEmpty(descriptor.WallSceneNames[level - 1]))
                throw new ArgumentException("所选场景未声明这个城墙等级的资源。");
            return descriptor.WallSceneNames[level - 1];
        }
        public static int EffectiveWallLevel(GameDirectorScenarioOptions options, GameDirectorScenarioDescriptor descriptor)
        {
            ResolveScene(options, descriptor);
            return options.WallLevel > 0 ? options.WallLevel : descriptor.SupportsWallLevels ? 3 : 0;
        }
        public static string SceneLevels(GameDirectorScenarioOptions options, GameDirectorScenarioDescriptor descriptor)
        {
            int level = EffectiveWallLevel(options, descriptor);
            if (level == 0) return string.Empty;
            // Match the native loaders: BannerlordMissions uses "level_N siege";
            // DefaultLocationModel.GetCivilianUpgradeLevelTag uses "civilian level_N".
            // SceneUpgradeLevel alone does not substitute for these scene level tags.
            return options.IsSiege ? "level_" + level + " siege" : "civilian level_" + level;
        }
        public static float[][] LayoutPositions(GameDirectorBattleSide side)
        {
            var copy = side.Copy(); if (copy.Position == null) throw new ArgumentException("请先点击地面指定布阵位置。");
            int count = copy.TotalCount; var result = new float[count][];
            double sin = Math.Sin(copy.DirectionRadians), cos = Math.Cos(copy.DirectionRadians);
            int width = Math.Min(copy.RowWidth, Math.Max(1, count));
            for (int i = 0; i < count; i++) { double x = ((i % width) - (width - 1) / 2d) * copy.Spacing, y = -(i / width) * copy.Spacing;
                result[i] = new[] { copy.Position[0] + (float)(cos * x - sin * y), copy.Position[1] + (float)(sin * x + cos * y), copy.Position[2] }; }
            return result;
        }
        public static void CheckLiveChanges(GameDirectorScenarioOptions loaded, GameDirectorScenarioOptions requested, bool standalone)
        {
            var copy = requested.Copy();
            if (loaded == null) throw new InvalidOperationException("当前场景缺少导演加载配置。");
            if (copy.SceneName != loaded.SceneName || copy.Kind != loaded.Kind || copy.IsSiege != loaded.IsSiege || copy.WallLevel != loaded.WallLevel)
                throw new InvalidOperationException(standalone ? "攻城、城墙等级或场景类型变化需要从场景选择页重新进入；当前场景没有被重载。" : "现有游戏场景不能由导演面板重载或更改攻城及城墙配置。");
            // Existing missions expose readable time and winter factor but no public
            // dryness getter. Do not mutate un-restorable campaign seasonal state.
            if (!standalone && (copy.Season != loaded.Season || Math.Abs(copy.TimeOfDay - loaded.TimeOfDay) > .001f))
                throw new InvalidOperationException("现有游戏任务保持原版时间与季节；请从主菜单进入独立导演场景调整环境。");
        }
    }
}
