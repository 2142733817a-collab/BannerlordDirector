using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace BannerlordAnimationRender
{
    public sealed class GameDirectorScenarioState
    {
        public GameDirectorScenarioOptions Options { get; set; }
        public bool IsStandalone { get; set; }
        public bool BattleRunning { get; set; }
        public int AttackerCount { get; set; }
        public int DefenderCount { get; set; }
        public int AmbientNpcCount { get; set; }
        public int PendingSpawnCount { get; set; }
        public string Message { get; set; }
    }

    public static class GameDirectorScenarioAdapter
    {
        public static MissionInitializerRecord CreateInitializer(GameDirectorScenarioOptions options)
        {
            var copy = options.Copy(); var descriptor = GameDirectorScenarioCatalog.Classify(copy.SceneName);
            string scene = GameDirectorScenarioPolicy.ResolveScene(copy, descriptor);
            string scenePath; if (!Utilities.TryGetFullFilePathOfScene(scene, out scenePath)) throw new ArgumentException("这个等级的场景文件未在当前启用模块中找到。");
            // Keep the scene's authored atmosphere while loading. Overriding it
            // here would erase an interior's indoor marker before AfterStart can
            // decide whether an outdoor sky preset is appropriate.
            return new MissionInitializerRecord(scene) { SceneLevels = GameDirectorScenarioPolicy.SceneLevels(copy, descriptor),
                SceneUpgradeLevel = GameDirectorScenarioPolicy.EffectiveWallLevel(copy, descriptor), PlayingInCampaignMode = false, EnableSceneRecording = false,
                DecalAtlasGroup = copy.IsBattle ? 2 : 0 };
        }
        public static IEnumerable<MissionBehavior> CreateBehaviors(Mission mission, GameDirectorScenarioOptions options)
        {
            if (mission == null) throw new ArgumentNullException("mission");
            var copy = options.Copy();
            var scenario = new GameDirectorScenarioLogic(copy, true);
            if (copy.IsSiege)
            {
                if (copy.Film != null && copy.Film.Breached) yield return new GameDirectorFilmSiege(scenario, copy.Film);
                else yield return new SiegeMissionPreparationHandler(false, false, new float[0], false);
            }
            yield return new AgentHumanAILogic();
            if (copy.IsBattle) yield return new GameDirectorBattlePower();
            yield return scenario;
            if (!copy.IsBattle && GameDirectorNativeSceneLife.IsArena(copy.SceneName, GameDirectorScenarioCatalog.Classify(copy.SceneName).LocationId))
                yield return new GameDirectorArenaLife();
        }
        public static GameDirectorScenarioLogic AttachExisting(Mission mission)
        {
            if (mission == null || GameNetwork.IsMultiplayer) throw new InvalidOperationException("导演场景配置仅支持单人场景。");
            var existing = mission.GetMissionBehavior<GameDirectorScenarioLogic>(); if (existing != null) return existing;
            var info = GameDirectorScenarioCatalog.Classify(mission.SceneName);
            var options = new GameDirectorScenarioOptions { SceneName = mission.SceneName, Kind = info.Kind,
                TimeOfDay = mission.Scene == null ? 12 : mission.Scene.TimeOfDay,
                Season = mission.Scene != null && mission.Scene.GetWinterTimeFactor() > .5f ? 3 : 1,
                AmbientNpcs = false, AmbientNpcCount = 0 };
            var logic = new GameDirectorScenarioLogic(options, false); mission.AddMissionBehavior(logic); return logic;
        }
    }

    // Independent missions use real native agents, formations, Team AI, navigation
    // and authored activity data. A campaign retains its NPCs, teams and lighting.
    public sealed partial class GameDirectorScenarioLogic : MissionLogic
    {
        private GameDirectorScenarioOptions _options;
        private readonly bool _standalone;
        private readonly List<Agent> _attackerAgents = new List<Agent>(), _defenderAgents = new List<Agent>();
        private readonly List<Civilian> _civilians = new List<Civilian>();
        private readonly Queue<SpawnRequest> _spawnQueue = new Queue<SpawnRequest>();
        private readonly List<Vec3> _ambientPoints = new List<Vec3>();
        private readonly List<UsableMachine> _ambientMachines = new List<UsableMachine>();
        private readonly Dictionary<Agent, GameDirectorNpcControl> _directedAgents = new Dictionary<Agent, GameDirectorNpcControl>();
        private readonly Dictionary<StandingPoint, GameDirectorAmbientActivity> _occupied = new Dictionary<StandingPoint, GameDirectorAmbientActivity>();
        private Team _attackerTeam, _defenderTeam;
        private GameDirectorTeamTactics _attackerTactics, _defenderTactics;
        private bool _started, _running, _ended, _sceneTeamsReady, _teamsReady;
        private string _message = "进入后配置环境；双方阵地可点击任意有效地面。";
        private sealed class SpawnRequest { internal BasicCharacterObject Character; internal Vec3 Position; internal Vec2 Direction; internal bool Civilian, Leader; internal Team Team; internal int Serial; internal string Role; internal UsableMachine WorkPlace; }
        private sealed class Civilian { internal Agent Agent; internal int Point; internal float ThinkTime; internal UsableMachine WorkPlace; internal GameDirectorAmbientActivity Activity; }
        internal long OptionsRevision { get; private set; }
        public bool IsStandalone { get { return _standalone; } }
        public GameDirectorScenarioOptions Options { get { return _options.Copy(); } }
        public GameDirectorScenarioLogic(GameDirectorScenarioOptions options, bool standalone) { _options = options.Copy(); _standalone = standalone; }
        public GameDirectorScenarioState ReadState()
        {
            return new GameDirectorScenarioState { Options = _options.Copy(), IsStandalone = _standalone, BattleRunning = _running,
                AttackerCount = _attackerAgents.Count(a => a.IsActive()), DefenderCount = _defenderAgents.Count(a => a.IsActive()),
                AmbientNpcCount = _civilians.Count(a => a.Agent.IsActive()), PendingSpawnCount = _spawnQueue.Count, Message = _message };
        }
        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            EnsureSceneTeams();
        }
        public override void AfterStart()
        {
            base.AfterStart(); if (_started || _ended) return; _started = true;
            if (!_standalone) return;
            Mission.SetMissionMode(_options.IsBattle ? MissionMode.Battle : MissionMode.StartUp, true);
            string sceneMessage = _options.IsBattle ? "场景已加载。添加双方兵种和领主，点击地面布阵后启动战斗。" :
                GameDirectorNativeSceneLife.IsArena(_options.SceneName, GameDirectorScenarioCatalog.Classify(_options.SceneName).LocationId) ?
                "竞技场已加载，正在准备观众和练习对战。可暂停、添加人物或接管人物。" :
                "独立场景使用原版活动点与平民资源。完整城镇、村庄日常请从战役场景的 ESC 菜单进入导演模式。";
            try { ApplyEnvironment(_options); _message = sceneMessage + " " + _message; }
            catch (Exception error)
            {
                SubModule.Log("Director initial environment update failed: " + error);
                _message = sceneMessage + " 环境设置尚未应用：" + error.Message + "；可在环境面板中重新应用。";
            }
            if (Film != null)
            {
                // The engine calls scene-object AfterMissionStart after all
                // behaviors' AfterStart. Wait for that before preparing the film.
                _initialFilmStagePending = _filmBlock == null;
                _message = _filmBlock ?? "正在等待城堡和人物资源就绪。";
            }
            else if (!_options.IsBattle && _options.AmbientNpcs) PrepareAmbientNpcs();
        }
        public void ApplyEnvironment(GameDirectorScenarioOptions requested)
        {
            RequireLive(); var copy = requested.Copy(); GameDirectorScenarioPolicy.CheckLiveChanges(_options, copy, _standalone);
            string environmentMessage = GameDirectorEnvironment.Apply(Mission.Scene, copy, _standalone);
            bool refreshAmbient = _standalone && !_options.IsBattle && (copy.AmbientNpcs != _options.AmbientNpcs || copy.AmbientNpcCount != _options.AmbientNpcCount);
            _options.TimeOfDay = copy.TimeOfDay; _options.Season = copy.Season;
            _options.AmbientNpcs = copy.AmbientNpcs; _options.AmbientNpcCount = copy.AmbientNpcCount;
            OptionsRevision++;
            _message = environmentMessage;
            if (refreshAmbient) { ClearAmbient(); if (_options.AmbientNpcs) PrepareAmbientNpcs(); }
        }
        public void RestoreExistingEnvironment()
        {
            // Existing mission atmosphere is never overwritten: there is no
            // public full-state snapshot with which to restore its exact light.
        }
        public void SetAgentDirected(Agent agent, bool directed)
        {
            if (agent == null) return;
            if (!directed) { ReleaseAgent(agent, !_ended); return; }
            RequireLive();
            if (!GameDirectorNpcControl.CanDirect(Mission, agent))
                throw new InvalidOperationException("无法接管玩家、其他场景或已离场的人物。");
            if (_directedAgents.ContainsKey(agent)) return;
            if (_standalone)
            {
                var civilian = _civilians.FirstOrDefault(c => ReferenceEquals(c.Agent, agent));
                if (civilian != null) ReleaseActivity(civilian);
            }
            _directedAgents.Add(agent, _standalone ? null : GameDirectorNpcControl.Acquire(Mission, agent));
        }
        private void ReleaseAgent(Agent agent, bool resume)
        {
            GameDirectorNpcControl control;
            if (!_directedAgents.TryGetValue(agent, out control)) return;
            _directedAgents.Remove(agent);
            control?.Release(resume);
        }
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, killingBlow);
            if (affectedAgent == null) return;
            ReleaseAgent(affectedAgent, false);
            var civilian = _civilians.FirstOrDefault(c => ReferenceEquals(c.Agent, affectedAgent));
            if (civilian != null) ReleaseActivity(civilian);
        }
        public void SetDeploymentPlan(GameDirectorBattleSide attacker, GameDirectorBattleSide defender)
        {
            RequireLive(); if (!_standalone || !_options.IsBattle) throw new InvalidOperationException("仅独立战斗场景可配置导演队伍阵地。");
            var a = (attacker ?? new GameDirectorBattleSide { Strategy = "attack" }).Copy(); var d = (defender ?? new GameDirectorBattleSide()).Copy();
            if (a.Position != null) { ValidGround(new Vec3(a.Position[0], a.Position[1], a.Position[2])); BuildBattleRequests(a); }
            if (d.Position != null) { ValidGround(new Vec3(d.Position[0], d.Position[1], d.Position[2])); BuildBattleRequests(d); }
            _options.Attacker = a; _options.Defender = d;
            OptionsRevision++;
            _message = "阵地已保存。指定双方位置并配置兵种后，点击生成双方队伍。";
        }
        public void ConfigureBattle(GameDirectorBattleSide attacker, GameDirectorBattleSide defender)
        {
            RequireLive(); if (!_standalone || !_options.IsBattle) throw new InvalidOperationException("双方兵力配置仅用于独立战斗或攻城导演场景，现有战役战斗保持原游戏队伍。");
            var a = (attacker ?? new GameDirectorBattleSide { Strategy = "attack" }).Copy(); var d = (defender ?? new GameDirectorBattleSide()).Copy();
            if (a.TotalCount == 0 || d.TotalCount == 0) throw new ArgumentException("双方至少各配置一个人物或兵种。");
            if (a.Position == null || d.Position == null) throw new ArgumentException("请分别点击地面指定进攻方和防守方阵地，再生成双方队伍。");
            if (_options.IsSiege && !Mission.ActiveMissionObjects.OfType<CastleGate>().Any()) throw new InvalidOperationException("当前攻城变体缺少城门脚本，无法启用攻城 AI；请返回选择有效的攻城场景。");
            // Preflight the entire roster and every individual ground point before
            // removing previous actors. No vanilla deployment rectangle is consulted.
            var aRequests = BuildBattleRequests(a); var dRequests = BuildBattleRequests(d);
            ClearBattle(); EnsureBattleTeams(); _options.Attacker = a; _options.Defender = d;
            OptionsRevision++;
            foreach (var request in aRequests) { request.Team = _attackerTeam; _spawnQueue.Enqueue(request); }
            foreach (var request in dRequests) { request.Team = _defenderTeam; _spawnQueue.Enqueue(request); }
            _message = "双方配置已验证；正在分帧生成并布阵。布阵完成前不会开始战斗。";
        }
        public void StartBattle()
        {
            RequireLive(); if (!_standalone || !_options.IsBattle) throw new InvalidOperationException("当前不是独立导演战斗场景。");
            if (_spawnQueue.Count > 0) throw new InvalidOperationException("正在生成队伍，请等待布阵完成。");
            if (!_attackerAgents.Any(a => a.IsActive()) || !_defenderAgents.Any(a => a.IsActive())) throw new InvalidOperationException("请先配置并生成双方队伍。");
            _attackerTeam.SetIsEnemyOf(_defenderTeam, true); _defenderTeam.SetIsEnemyOf(_attackerTeam, true);
            // Use the same wake-up steps as native battle deployment. These
            // teams are owned by this standalone mission only.
            Mission.AllowAiTicking = true;
            Mission.DisableDying = false;
            foreach (Agent agent in _attackerAgents.Concat(_defenderAgents)) WakeBattleActor(agent);
            if (Film != null && _filmPrepared)
            {
                _attackerTactics.DirectFilm(_options.Attacker.Strategy == "attack");
                _defenderTactics.DirectFilm(_options.Defender.Strategy == "attack");
                SubModule.Log("Film battle started; scene=" + _options.SceneName);
                _filmPrepared = false;
            }
            else { ApplyStrategy(_attackerTactics, _options.Attacker); ApplyStrategy(_defenderTactics, _options.Defender); }
            _running = true; _message = "战斗已启动，双方按指定进攻／防守策略运行。";
        }
        public void StopBattle()
        {
            RequireLive(); if (!_standalone) throw new InvalidOperationException("不能暂停原游戏队伍的 AI。");
            FinishFilmBattle();
            _running = false;
            if (_attackerTeam != null && _defenderTeam != null) { _attackerTeam.SetIsEnemyOf(_defenderTeam, false); _defenderTeam.SetIsEnemyOf(_attackerTeam, false); }
            foreach (Agent agent in _attackerAgents.Concat(_defenderAgents)) PauseBattleActor(agent);
            _attackerTactics?.Hold(); _defenderTactics?.Hold();
            _message = "导演战斗已停止；双方人物保留在当前位置。";
        }
        public void ClearBattle()
        {
            RequireLive(); if (!_standalone) throw new InvalidOperationException("不能清除原游戏队伍。");
            FinishFilmBattle();
            _running = false; _filmPrepared = false; RemoveQueued(false);
            if (_attackerTeam != null && _defenderTeam != null) { _attackerTeam.SetIsEnemyOf(_defenderTeam, false); _defenderTeam.SetIsEnemyOf(_attackerTeam, false); }
            // Fade-out can span team ticks. Leave the existing controllers on
            // a safe standby option for outgoing actors and the next take.
            _attackerTactics?.Hold(); _defenderTactics?.Hold();
            foreach (Agent agent in _attackerAgents.Concat(_defenderAgents)) { _directedAgents.Remove(agent); if (agent.IsActive()) agent.FadeOut(true, true); }
            _attackerAgents.Clear(); _defenderAgents.Clear();
            foreach (Team team in new[] { _attackerTeam, _defenderTeam }) if (team != null) team.GeneralAgent = null;
            _message = "已移除导演创建的战斗人物。";
        }
        private void EnsureSceneTeams()
        {
            // Original town/castle scenes also contain DeploymentPoint scripts.
            // Their AfterMissionStart reads Mission.Teams[0] even outside siege.
            // Establish the owned mission's sides before deployment initialization
            // and scene-object callbacks, without starting combat or assigning AI.
            if (!_standalone || _ended || _sceneTeamsReady) return;
            if (_defenderTeam == null) _defenderTeam = Mission.Teams.Add(BattleSideEnum.Defender, 0xff3255a0, 0xffdedede, null);
            if (_attackerTeam == null) _attackerTeam = Mission.Teams.Add(BattleSideEnum.Attacker, 0xff9a352f, 0xffdedede, null);
            _attackerTeam.SetIsEnemyOf(_defenderTeam, false); _defenderTeam.SetIsEnemyOf(_attackerTeam, false);
            _sceneTeamsReady = true;
            SubModule.Log("Director scene teams initialized before scene objects; scene=" + Mission.SceneName + "; count=" + Mission.Teams.Count);
        }
        private void EnsureBattleTeams()
        {
            if (_teamsReady) return;
            EnsureSceneTeams();
            bool siege = _options.IsSiege && Film == null;
            Mission.MissionTeamAIType = siege ? Mission.MissionTeamAITypeEnum.Siege : Mission.MissionTeamAITypeEnum.FieldBattle;
            if (_attackerTactics == null)
                _attackerTactics = new GameDirectorTeamTactics(_attackerTeam, siege
                    ? (TeamAIComponent)new TeamAISiegeAttacker(Mission, _attackerTeam, 5, 1)
                    : new TeamAIGeneral(Mission, _attackerTeam));
            if (_defenderTactics == null)
                _defenderTactics = new GameDirectorTeamTactics(_defenderTeam, siege
                    ? (TeamAIComponent)new TeamAISiegeDefender(Mission, _defenderTeam, 5, 1)
                    : new TeamAIGeneral(Mission, _defenderTeam));
            _teamsReady = true;
            SubModule.Log("Director team AI ready; initial=TacticStop; scene=" + _options.SceneName);
        }
        private List<SpawnRequest> BuildBattleRequests(GameDirectorBattleSide side)
        {
            var characters = new List<BasicCharacterObject>();
            if (!string.IsNullOrEmpty(side.LeaderCharacterId)) characters.Add(ResolveCharacter(side.LeaderCharacterId));
            foreach (var entry in side.Troops) { var character = ResolveCharacter(entry.CharacterId); for (int i = 0; i < entry.Count; i++) characters.Add(character); }
            var positions = GameDirectorScenarioPolicy.LayoutPositions(side); var result = new List<SpawnRequest>();
            for (int i = 0; i < characters.Count; i++) result.Add(new SpawnRequest { Character = characters[i], Position = ValidGround(new Vec3(positions[i][0], positions[i][1], positions[i][2])),
                Direction = new Vec2(-(float)Math.Sin(side.DirectionRadians), (float)Math.Cos(side.DirectionRadians)), Leader = i == 0 && !string.IsNullOrEmpty(side.LeaderCharacterId), Serial = i });
            return result;
        }
        private BasicCharacterObject ResolveCharacter(string id)
        {
            var character = MBObjectManager.Instance.GetObject<BasicCharacterObject>(id);
            if (character == null || character.FirstBattleEquipment == null) throw new ArgumentException("人物资源尚未加载或缺少战斗装备：" + id);
            return character;
        }
        private Vec3 ValidGround(Vec3 point)
        {
            Vec3 min, max; Mission.Scene.GetSceneLimits(out min, out max);
            if (!Finite(point) || point.x < min.x || point.x > max.x || point.y < min.y || point.y > max.y) throw new ArgumentException("布阵点超出场景范围。");
            if (!Mission.IsPositionInsideHardBoundaries(point.AsVec2)) throw new ArgumentException("布阵点超出场景硬边界。");
            var world = new WorldPosition(Mission.Scene, point); Vec3 ground = world.GetGroundVec3();
            if (!Finite(ground) || Math.Abs(ground.z - point.z) > 2 || world.GetNavMesh() == UIntPtr.Zero) throw new ArgumentException("布阵点不在有效导航地面，请避开建筑内部、墙外空地或不可走区域。");
            return ground;
        }
        private static bool Finite(Vec3 p) { return GameDirectorScenarioPolicy.Finite(p.x) && GameDirectorScenarioPolicy.Finite(p.y) && GameDirectorScenarioPolicy.Finite(p.z); }
        private void ApplyStrategy(GameDirectorTeamTactics tactics, GameDirectorBattleSide side)
        {
            Team team = tactics.Team;
            if (_options.IsSiege && Film == null && ((team.Side == BattleSideEnum.Attacker && side.Strategy == "attack") || (team.Side == BattleSideEnum.Defender && side.Strategy == "defend")))
                tactics.Select(team.Side == BattleSideEnum.Attacker ? (TacticComponent)new TacticBreachWalls(team) : new TacticDefendCastle(team), true);
            else if (side.Strategy == "attack")
                tactics.Select(new TacticCharge(team), true);
            else
                tactics.Hold();
        }
        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt); if (_ended || Mission == null || Mission.MissionEnded || Mission.Scene == null) return;
            if (_initialFilmStagePending)
            {
                _initialFilmStagePending = false;
                try { StageFilm(); }
                catch (Exception error) { _message = "预设布阵失败。" + error.Message; SubModule.Log("Film preflight failed: " + error); }
            }
            bool hadPendingSpawn = _spawnQueue.Count > 0;
            for (int i = 0; i < 8 && _spawnQueue.Count > 0; i++)
            {
                SpawnRequest request = _spawnQueue.Dequeue();
                try { Spawn(request); }
                catch (Exception error) { RemoveQueued(request.Civilian); SubModule.Log("Director scenario spawn failed: " + error); if (!request.Civilian) ClearBattle(); _message = "人物生成中止：" + error.Message; break; }
            }
            if (hadPendingSpawn && Film != null && _filmPrepared)
                SubModule.Log("Film staging; attackers=" + _attackerAgents.Count + "; defenders=" + _defenderAgents.Count + "; queued=" + _spawnQueue.Count);
            if (hadPendingSpawn && !_running && _spawnQueue.Count == 0 && _attackerAgents.Count > 0 && _defenderAgents.Count > 0) _message = FilmReady ? "预设就绪。点击录制，自动切镜并采集游戏声音。" : "双方布阵完成，可启动战斗；镜头和录像需单独配置。";
            if (GameDirectorScenarioPolicy.Finite(dt) && dt > 0) foreach (Civilian civilian in _civilians.ToArray()) if (civilian.Agent.IsActive())
            {
                try { TickCivilian(civilian, Math.Min(dt, 10)); }
                catch (Exception error) { ReleaseActivity(civilian); civilian.Agent.DisableScriptedMovement(); civilian.ThinkTime = 15; SubModule.Log("Director ambient AI paused: " + error.Message); }
            }
        }
        private void Spawn(SpawnRequest request)
        {
            bool guard = request.Civilian && request.Role == "guard";
            Equipment equipment = (request.Civilian && !guard ? request.Character.FirstCivilianEquipment ?? request.Character.FirstBattleEquipment : request.Character.FirstBattleEquipment).Clone();
            if (request.Civilian) { equipment[EquipmentIndex.Horse] = EquipmentElement.Invalid; equipment[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid; if (!guard) for (int i = 0; i < 4; i++) equipment[(EquipmentIndex)i] = EquipmentElement.Invalid; }
            var build = new AgentBuildData(request.Character).Equipment(equipment).FixedEquipment(true).NoHorses(request.Civilian).CivilianEquipment(request.Civilian)
                .InitialPosition(in request.Position).InitialDirection(in request.Direction).Controller(AgentControllerType.AI)
                .TroopOrigin(new BasicBattleAgentOrigin(request.Character)).BodyProperties(request.Character.GetBodyProperties(equipment, request.Serial))
                .ClothingColor1(request.Team != null ? request.Team.Color : request.Character.Culture == null ? uint.MaxValue : request.Character.Culture.Color)
                .ClothingColor2(request.Team != null ? request.Team.Color2 : request.Character.Culture == null ? uint.MaxValue : request.Character.Culture.Color2).CanSpawnOutsideOfMissionBoundary(false);
            if (request.Team != null) build.Team(request.Team).Formation(request.Team.GetFormation(request.Character.DefaultFormationClass));
            if (request.Civilian) build.Monster(TaleWorlds.Core.FaceGen.GetMonsterWithSuffix(request.Character.Race, "_settlement"));
            // Keep the ordinary civilian path. The stock troop wrapper also
            // applies the native combat initialization missing from SpawnAgent.
            Agent agent = request.Civilian ? Mission.SpawnAgent(build) :
                Mission.SpawnTroopWithAgentBuildData(build, true, true);
            if (agent == null) throw new InvalidOperationException("引擎没有返回人物。");
            if (request.Civilian)
            {
                try
                {
                    GameDirectorActivityComponent.Attach(agent, Mission);
                    string actionSetCode = ActionSetCode.GenerateActionSetNameWithSuffix(build.AgentMonster, request.Character.IsFemale, GameDirectorNativeSceneLife.ActionSetSuffix(request.Role));
                    var animation = MonsterExtensions.FillAnimationSystemData(build.AgentMonster, MBGlobals.GetActionSet(actionSetCode), request.Character.GetStepSize(), false);
                    agent.SetActionSet(ref animation);
                    agent.SetMortalityState(Agent.MortalityState.Invulnerable); agent.SetMaximumSpeedLimit(1.1f, false);
                    _civilians.Add(new Civilian { Agent = agent, Point = request.Serial % Math.Max(1, _ambientPoints.Count), ThinkTime = request.WorkPlace == null ? request.Serial % 5 : 0, WorkPlace = request.WorkPlace });
                }
                catch
                {
                    // Never leave a half-initialized ambient actor in the scene
                    // after a dependency or animation initialization failure.
                    agent.FadeOut(true, true);
                    throw;
                }
            }
            else
            {
                (request.Team == _attackerTeam ? _attackerAgents : _defenderAgents).Add(agent);
                if (request.Leader) request.Team.GeneralAgent = agent;
                // Changing AI -> None tears down HumanAIComponent. Pause its
                // decision loop during staging instead of removing the component.
                agent.SetIsAIPaused(true);
                if (agent.Formation != null) { agent.Formation.SetControlledByAI(false); agent.Formation.SetMovementOrder(MovementOrder.MovementOrderStop); }
            }
        }
        private void PrepareAmbientNpcs()
        {
            // Native arena content has its own crowd/practice lifecycle. Never
            // populate its fighting floor with the town roaming population.
            if (GameDirectorNativeSceneLife.IsArena(_options.SceneName, GameDirectorScenarioCatalog.Classify(_options.SceneName).LocationId)) return;
            _ambientPoints.Clear(); _ambientMachines.Clear();
            foreach (string tag in new[] { "npc_common", "npc_common_limited", "npc_passage", "sp_player_conversation", "sp_center" }) foreach (GameEntity entity in Mission.Scene.FindEntitiesWithTag(tag))
            {
                try { var ground = ValidGround(entity.GlobalPosition); if (_ambientPoints.All(p => p.DistanceSquared(ground) > 2)) _ambientPoints.Add(ground); } catch (ArgumentException) { }
            }
            foreach (UsableMachine machine in Mission.ActiveMissionObjects.OfType<UsableMachine>())
                if (GameDirectorAmbientActivity.Supports(machine) && !machine.IsDisabledForAI && !machine.IsDeactivated &&
                    GameDirectorNativeSceneLife.ActivityTags.Any(machine.GameEntity.HasTag)) _ambientMachines.Add(machine);
            // Author-created navmesh is also a valid independent roaming graph.
            // It does not depend on CampaignMission, LocationCharacter or MainHero.
            int faceCount = Mission.Scene.GetNavMeshFaceCount(), step = Math.Max(1, faceCount / 64);
            for (int i = 0; i < faceCount && _ambientPoints.Count < 64; i += step)
            {
                Vec3 point = Vec3.Zero; Mission.Scene.GetNavMeshCenterPosition(i, ref point);
                try { var ground = ValidGround(point); if (_ambientPoints.All(p => p.DistanceSquared(ground) > 16)) _ambientPoints.Add(ground); } catch (ArgumentException) { }
            }
            if (_ambientPoints.Count == 0) { _message = "当前场景没有有效 NPC 导航点，未生成环境 NPC。"; return; }
            string culture = GameDirectorScenarioCatalog.Classify(_options.SceneName).CultureId;
            var population = MBObjectManager.Instance.GetObjectTypeList<BasicCharacterObject>().Where(c => c.FirstBattleEquipment != null && c.Age >= 18 &&
                (string.IsNullOrEmpty(culture) || c.Culture != null && c.Culture.StringId == culture)).ToArray();
            var characters = population.Where(c => GameDirectorNativeSceneLife.MatchesRole(c.StringId, "common")).ToArray();
            if (characters.Length == 0) { _message = "当前游戏资源没有已加载的平民模板，未生成环境 NPC。"; return; }
            int count = Math.Min(_options.AmbientNpcCount, _ambientPoints.Count);
            int serial = 0;
            // Occupy authored shop, guard, music and work points with their actual
            // culture template. Keep half the requested population free to roam.
            foreach (UsableMachine machine in _ambientMachines)
            {
                if (serial >= count / 2) break;
                string role = GameDirectorNativeSceneLife.ActivityRole(GameDirectorNativeSceneLife.ActivityTags.Where(machine.GameEntity.HasTag));
                if (role == "common") continue;
                BasicCharacterObject character = population.FirstOrDefault(c => GameDirectorNativeSceneLife.MatchesRole(c.StringId, role));
                if (character == null) continue;
                Vec3 position;
                try { position = ValidGround(machine.GameEntity.GlobalPosition); } catch (ArgumentException) { continue; }
                var frame = machine.GameEntity.GetGlobalFrame();
                _spawnQueue.Enqueue(new SpawnRequest { Character = character, Civilian = true, Role = role, WorkPlace = machine,
                    Position = position, Direction = frame.rotation.f.AsVec2, Serial = serial++ });
            }
            for (int i = serial; i < count; i++) _spawnQueue.Enqueue(new SpawnRequest { Character = characters[i % characters.Length], Civilian = true,
                Position = _ambientPoints[i], Direction = new Vec2(0, 1), Serial = i });
        }
        private void TickCivilian(Civilian civilian, float dt)
        {
            if (_directedAgents.ContainsKey(civilian.Agent) || !civilian.Agent.IsAIControlled) { ReleaseActivity(civilian); return; }
            civilian.ThinkTime -= dt;
            if (civilian.Activity != null)
            {
                if (civilian.Activity.Tick(dt)) return;
                ReleaseActivity(civilian);
                civilian.ThinkTime = 3;
                return;
            }
            if (civilian.ThinkTime > 0) return;
            if (civilian.WorkPlace != null)
            {
                civilian.Activity = GameDirectorAmbientActivity.TryStart(Mission, civilian.Agent, civilian.WorkPlace, _occupied);
                if (civilian.Activity != null) return;
            }
            else if (_ambientMachines.Count > 0 && (civilian.Point % 3) == 0)
            {
                var machine = _ambientMachines[(civilian.Point / 3) % _ambientMachines.Count];
                if (machine.GameEntity.HasTag("npc_common") || machine.GameEntity.HasTag("npc_common_limited"))
                {
                    civilian.Activity = GameDirectorAmbientActivity.TryStart(Mission, civilian.Agent, machine, _occupied);
                    if (civilian.Activity != null) return;
                }
            }
            civilian.Point = (civilian.Point + 1) % _ambientPoints.Count;
            Vec3 target = _ambientPoints[civilian.Point];
            var targetWorld = new WorldPosition(Mission.Scene, target);
            var sourceWorld = new WorldPosition(Mission.Scene, civilian.Agent.Position);
            var sourceFace = new PathFaceRecord(-1, -1, -1); var targetFace = new PathFaceRecord(-1, -1, -1);
            Mission.Scene.GetNavMeshFaceIndex(ref sourceFace, civilian.Agent.Position, true); Mission.Scene.GetNavMeshFaceIndex(ref targetFace, target, true);
            if (sourceWorld.GetNavMesh() == UIntPtr.Zero || targetWorld.GetNavMesh() == UIntPtr.Zero || sourceFace.FaceIndex < 0 || targetFace.FaceIndex < 0 ||
                !Mission.Scene.DoesPathExistBetweenFaces(sourceFace.FaceIndex, targetFace.FaceIndex, false)) { civilian.ThinkTime = 2; return; }
            civilian.Agent.SetScriptedPosition(ref targetWorld, false);
            civilian.ThinkTime = 8 + civilian.Point % 8;
        }
        private static void ReleaseActivity(Civilian civilian)
        {
            var activity = civilian.Activity;
            civilian.Activity = null;
            activity?.Release();
        }
        private void ClearAmbient()
        {
            RemoveQueued(true);
            foreach (Civilian civilian in _civilians)
            {
                ReleaseAgent(civilian.Agent, false);
                ReleaseActivity(civilian);
                if (civilian.Agent.IsActive()) civilian.Agent.FadeOut(true, true);
            }
            _civilians.Clear();
            _occupied.Clear();
        }
        private void RemoveQueued(bool civilian)
        {
            var keep = _spawnQueue.Where(r => r.Civilian != civilian).ToArray(); _spawnQueue.Clear(); foreach (var request in keep) _spawnQueue.Enqueue(request);
        }
        private void RequireLive()
        {
            if (_ended || Mission == null || Mission.MissionEnded || Mission.Scene == null || !ReferenceEquals(TaleWorlds.MountAndBlade.Mission.Current, Mission)) throw new InvalidOperationException("当前场景已结束或不是活动场景。");
        }
        protected override void OnEndMission()
        {
            RestoreExistingEnvironment();
            _ended = true;
            _engagement = null; _guidedCast.Clear();
            foreach (var control in _directedAgents.Values) control?.Release(false);
            _directedAgents.Clear();
            _occupied.Clear();
            _spawnQueue.Clear(); _civilians.Clear(); _attackerAgents.Clear(); _defenderAgents.Clear();
            base.OnEndMission();
        }
    }
}
