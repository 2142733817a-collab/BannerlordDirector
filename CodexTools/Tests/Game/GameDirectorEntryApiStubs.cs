using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using System.Collections.Generic;
using TaleWorlds.Core;
namespace BannerlordAnimationRender
{
    internal static class SubModule { internal static bool IsClientHost { get { return true; } } internal static void Log(string value) { } }
    public sealed class GameDirectorMissionLogic : MissionLogic { }
    public sealed class GameDirectorMissionView : MissionView { public static void ShowFor(Mission mission) { } }
    public static class GameDirectorScreen { public static void ShowScenePicker() { } }
    public sealed class GameDirectorScenarioLogic : MissionLogic { public bool IsStandalone { get { return true; } } }
    public static class GameDirectorScenarioCatalog { public static GameDirectorScenarioDescriptor Classify(string scene) { return new GameDirectorScenarioDescriptor { SceneName=scene, Kind="scene" }; } }
    public static class GameDirectorScenarioAdapter
    {
        public static MissionInitializerRecord CreateInitializer(GameDirectorScenarioOptions options) { return new MissionInitializerRecord(options.Copy().SceneName); }
        public static IEnumerable<MissionBehavior> CreateBehaviors(Mission mission, GameDirectorScenarioOptions options) { return new MissionBehavior[] { new GameDirectorScenarioLogic() }; }
    }
}
