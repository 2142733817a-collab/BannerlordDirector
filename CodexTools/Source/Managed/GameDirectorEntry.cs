using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.CustomBattle;
using TaleWorlds.MountAndBlade.GauntletUI.Mission;
using TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer;
using TaleWorlds.MountAndBlade.Source.Missions;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu;
using MBModule = TaleWorlds.MountAndBlade.Module;

namespace BannerlordAnimationRender
{
    public sealed class GameDirectorSceneInfo
    {
        public string Name { get; private set; }
        public string ModuleName { get; private set; }
        public GameDirectorSceneInfo(string name, string moduleName) { Name = name; ModuleName = moduleName; }
    }

    // Two separate entry routes. Existing missions are never restarted or assigned
    // a new Game/GameManager; standalone scenes use the official game loading state.
    public static class GameDirectorEntry
    {
        public const string MainMenuId = "bar_game_director";
        public const string StandaloneMissionName = "BARGameDirector";
        private static bool _standaloneLoading;
        private static GameDirectorScenarioOptions _restartOptions;
        private static Game _restartOwner;
        private static bool _restartEndRequested;

        public static void QueueStandaloneRestart(Mission mission, GameDirectorScenarioOptions options)
        {
            if (!ReferenceEquals(mission, Mission.Current) || mission == null || mission.MissionEnded ||
                mission.GetMissionBehavior<GameDirectorScenarioLogic>() == null || !mission.GetMissionBehavior<GameDirectorScenarioLogic>().IsStandalone || !(MBGameManager.Current is DirectorStandaloneGameManager) ||
                Game.Current == null || !(Game.Current.GameType is CustomGame))
                throw new InvalidOperationException("攻城／城墙重载只适用于独立导演场景。现有战役场景保持原来的关卡。");
            if (_restartOptions != null) throw new InvalidOperationException("场景重载正在进行。");
            var copy = options.Copy();
            InspectScene(copy);
            GameDirectorScenarioAdapter.CreateInitializer(copy);
            _restartOptions = copy; _restartOwner = Game.Current; _restartEndRequested = false;
        }

        internal static void ProcessPendingRestart()
        {
            if (_restartOptions == null) return;
            try
            {
                if (!_restartEndRequested)
                {
                    if (!ReferenceEquals(Game.Current, _restartOwner) || !(MBGameManager.Current is DirectorStandaloneGameManager)) throw new InvalidOperationException("重载取消：游戏所属关系已改变。");
                    _restartEndRequested = true; MBGameManager.EndGame(); return;
                }
                if (Game.Current != null || Mission.Current != null) return;
                var next = _restartOptions; _restartOptions = null; _restartOwner = null; _restartEndRequested = false;
                StartStandaloneScene(next);
            }
            catch (Exception error) { _restartOptions = null; _restartOwner = null; _restartEndRequested = false; ReportFailure("场景重载失败：" + error.Message); }
        }

        public static void InitializeMainMenu()
        {
            if (!SubModule.IsClientHost || MBModule.CurrentModule == null) return;
            if (MBModule.CurrentModule.GetInitialStateOptions().Any(option => option.Id == MainMenuId)) return;
            MBModule.CurrentModule.AddInitialStateOption(new InitialStateOption(MainMenuId,
                new TextObject("导演模式"), 5, OpenScenePicker,
                () => new ValueTuple<bool, TextObject>(Game.Current != null || _standaloneLoading,
                    new TextObject("请先返回主菜单，再选择导演场景。"))));
            SubModule.Log("Director main menu entry registered.");
        }

        private static void OpenScenePicker()
        {
            if (!GameDirectorEntryPolicy.CanStartStandalone(SubModule.IsClientHost, GameNetwork.IsMultiplayer,
                Game.Current != null, Mission.Current != null, _standaloneLoading)) return;
            GameDirectorScreen.ShowScenePicker();
        }

        public static GameDirectorSceneInfo[] GetScenes()
        {
            if (!SubModule.IsClientHost) return new GameDirectorSceneInfo[0];
            var scenes = new List<GameDirectorSceneInfo>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            // Engine module code describes currently activated modules. Do not scan
            // every installed Modules directory or activate an unselected module.
            foreach (string module in Utilities.GetModulesNames())
            {
                if (string.IsNullOrWhiteSpace(module)) continue;
                foreach (string scene in Utilities.GetSingleModuleScenesOfModule(module))
                {
                    if (!GameDirectorEntryPolicy.IsSceneIdentifier(scene)) continue;
                    if (seen.Add(module + "\0" + scene)) scenes.Add(new GameDirectorSceneInfo(scene, module));
                }
            }
            return scenes.OrderBy(scene => scene.Name, StringComparer.Ordinal)
                .ThenBy(scene => scene.ModuleName, StringComparer.Ordinal).ToArray();
        }

        public static string[] GetSceneNames()
        {
            return GetScenes().Select(scene => scene.Name).Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        }

        public static void StartStandaloneScene(string sceneName) { StartStandaloneScene(sceneName, GameDirectorScenarioCatalog.Classify(sceneName).Kind); }
        public static void StartStandaloneScene(string sceneName, string kind) { StartStandaloneScene(new GameDirectorScenarioOptions { SceneName = sceneName, Kind = kind }); }
        public static void StartStandaloneScene(GameDirectorScenarioOptions options)
        {
            string problem = StartStandaloneScene(options, null);
            if (problem != null) ReportFailure(problem);
        }

        private static GameDirectorSceneFile InspectScene(GameDirectorScenarioOptions options, GameDirectorSceneFile previous = null)
        {
            var descriptor = GameDirectorScenarioCatalog.Classify(options.SceneName);
            string scene = GameDirectorScenarioPolicy.ResolveScene(options, descriptor);
            string path;
            if (!GameDirectorEntryPolicy.IsSceneIdentifier(scene) || !Utilities.TryGetFullFilePathOfScene(scene, out path))
                throw new InvalidOperationException(scene + " · 找不到所选场景文件，请换图或检查对应模块。");
            try
            {
                var result = GameDirectorSceneFile.Inspect(scene, path, previous);
                if (!ReferenceEquals(previous, result))
                    SubModule.Log("Standalone scene XML verified; scene=" + scene + "; path=" + path);
                return result;
            }
            catch (InvalidOperationException error)
            {
                SubModule.Log("Standalone scene rejected before native load; scene=" + scene + "; path=" + path + Environment.NewLine + error);
                throw;
            }
        }

        internal static string StartStandaloneScene(GameDirectorScenarioOptions options, Action closePicker)
        {
            if (!GameDirectorEntryPolicy.CanStartStandalone(SubModule.IsClientHost, GameNetwork.IsMultiplayer,
                Game.Current != null, Mission.Current != null, _standaloneLoading))
                return "请先返回单人游戏主菜单，再选择导演场景。";
            GameDirectorSceneFile checkedFile;
            try
            {
                options = options.Copy();
                if (!GameDirectorEntryPolicy.IsSceneIdentifier(options.SceneName) ||
                    !GetSceneNames().Contains(options.SceneName, StringComparer.Ordinal))
                    return "选择的场景不在当前启用模块的场景列表中。";
                checkedFile = InspectScene(options);
            }
            catch (Exception error)
            {
                SubModule.Log("Standalone scene check failed: " + error.Message);
                return error.Message;
            }

            _standaloneLoading = true;
            try
            {
                // Keep the picker, filter and level selection intact on failure.
                var manager = new DirectorStandaloneGameManager(options, checkedFile);
                closePicker?.Invoke();
                MBGameManager.StartNewGame(manager);
                SubModule.Log("Standalone director game loading; scene=" + checkedFile.SceneName);
                return null;
            }
            catch (Exception error)
            {
                _standaloneLoading = false;
                SubModule.Log("Standalone director start failed: " + error);
                return "导演场景启动失败，详细信息已写入日志。";
            }
        }

        public static void OpenInExistingMission(Mission mission)
        {
            if (!SubModule.IsClientHost || GameNetwork.IsMultiplayer || mission == null || !ReferenceEquals(Mission.Current, mission) || mission.MissionEnded) return;
            try
            {
                var escape = mission.GetMissionBehavior<MissionGauntletSingleplayerEscapeMenu>();
                if (escape != null && escape.IsActive) escape.OnEscape();
                GameDirectorMissionView.ShowFor(mission);
            }
            catch (Exception error) { SubModule.Log("Director panel open failed: " + error); }
        }

        internal static void ReportFailure(string message)
        {
            SubModule.Log(message);
            InformationManager.DisplayMessage(new InformationMessage(message));
        }

        private sealed class DirectorStandaloneGameManager : CustomGameManager
        {
            private readonly GameDirectorScenarioOptions _options;
            private readonly GameDirectorSceneFile _checkedFile;
            private bool _opened;
            internal DirectorStandaloneGameManager(GameDirectorScenarioOptions options, GameDirectorSceneFile checkedFile)
            {
                _options = options.Copy();
                _checkedFile = checkedFile;
            }

            public override void OnLoadFinished()
            {
                if (_opened) return;
                _opened = true;
                // CustomGameManager's base implementation would push the custom
                // battle setup state. MBGameManager.OnLoadFinished only sets this
                // protected flag; this independent route goes straight to our scene.
                IsLoaded = true;
                Game ownedGame = null;
                try
                {
                    if (!ReferenceEquals(MBGameManager.Current, this) || Game.Current == null ||
                        !(Game.Current.GameType is CustomGame) || Mission.Current != null)
                        throw new InvalidOperationException("Standalone game ownership changed during loading.");
                    ownedGame = Game.Current;
                    GameDirectorEntryResources.LoadMissingStandaloneTemplates(ownedGame, this);
                    if (!ReferenceEquals(MBGameManager.Current, this) || !ReferenceEquals(Game.Current, ownedGame) || Mission.Current != null)
                        throw new InvalidOperationException("Standalone game ownership changed while loading director templates.");
                    var sceneFile = InspectScene(_options, _checkedFile);
                    var record = GameDirectorScenarioAdapter.CreateInitializer(_options);
                    MissionState.OpenNew(StandaloneMissionName, record, mission => GameDirectorScenarioAdapter.CreateBehaviors(mission, _options).Concat(new MissionBehavior[]
                    {
                        new GameDirectorMissionLogic(),
                        new GameDirectorMissionView(),
                        new BasicLeaveMissionLogic(),
                        new MissionOptionsComponent(),
                        ViewCreator.CreateOptionsUIHandler(),
                        ViewCreator.CreateMissionSingleplayerEscapeMenu(false),
                        ViewCreator.CreateMissionLeaveView(),
                        ViewCreator.CreateMissionSpectatorControlView(mission)
                    }).ToArray(), true, true);
                    SubModule.Log("Standalone director mission requested; scene=" + sceneFile.SceneName + "; no_campaign_save=true");
                }
                catch (Exception error)
                {
                    SubModule.Log("Standalone director load completion failed: " + error);
                    ReportFailure("导演场景加载失败，详细信息已写入日志。");
                    // Official independent-game teardown; never invoked on the
                    // existing-mission entry path or an unrelated campaign game.
                    // EndGame assumes any existing Mission is on the active state
                    // stack. An OpenNew failure before PushState cannot satisfy it.
                    if (ownedGame != null && ReferenceEquals(MBGameManager.Current, this) &&
                        ReferenceEquals(Game.Current, ownedGame) && Mission.Current == null)
                    {
                        // OnCleanStates(empty) does not call OnStateStackEmpty.
                        // An owned game's pre-mission loading failure therefore
                        // needs the same public Destroy used by that owner callback.
                        if (ownedGame.GameStateManager != null && !ownedGame.GameStateManager.GameStates.Any())
                            ownedGame.Destroy();
                        else MBGameManager.EndGame();
                    }
                    else SubModule.Log("Standalone cleanup skipped: ownership changed or a partially opened mission requires the normal game lifecycle.");
                }
                finally { _standaloneLoading = false; }
            }
        }
    }

}
