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
    public sealed class GameDirectorArenaLife : MissionLogic, IAgentStateDecider
    {
        private const int MaximumSpectators = 160;
        private const int MaximumFighters = 6;
        private readonly Queue<MatrixFrame> _audienceQueue = new Queue<MatrixFrame>();
        private readonly List<Agent> _audience = new List<Agent>(), _fighters = new List<Agent>();
        private readonly List<Team> _teams = new List<Team>();
        private readonly List<MatrixFrame> _spawnFrames = new List<MatrixFrame>(), _respawnFrames = new List<MatrixFrame>();
        private BasicCharacterObject[] _crowdCharacters, _fighterCharacters;
        private Equipment[] _practiceEquipment;
        private bool _active;
        private int _serial;
        private float _replacementDelay, _cheerDelay;
        private Vec3 _soundPosition;
        private SoundEvent _ambient;

        public override void AfterStart()
        {
            base.AfterStart();
            var scenario = Mission.GetMissionBehavior<GameDirectorScenarioLogic>();
            if (scenario == null || !scenario.IsStandalone || scenario.Options.IsBattle) return;
            var descriptor = GameDirectorScenarioCatalog.Classify(Mission.SceneName);
            if (!GameDirectorNativeSceneLife.IsArena(Mission.SceneName, descriptor.LocationId)) return;
            _active = true;
            try
            {
                ReadCharacters(descriptor.CultureId);
                PrepareAudience();
                PreparePractice();
                SubModule.Log("Director arena initialized using native audience/sp_arena markers; spectators=" + _audienceQueue.Count + "; fighter-spawns=" + _spawnFrames.Count);
            }
            catch (Exception error)
            {
                _active = false;
                ReleaseSound();
                SubModule.Log("Director arena initialization failed: " + error);
                InformationManager.DisplayMessage(new InformationMessage("竞技场初始化未完成：" + error.Message));
            }
        }

        private void ReadCharacters(string culture)
        {
            var all = MBObjectManager.Instance.GetObjectTypeList<BasicCharacterObject>()
                .Where(c => c.Age >= 18 && c.FirstBattleEquipment != null && c.Culture != null).ToArray();
            var local = all.Where(c => string.IsNullOrEmpty(culture) || c.Culture.StringId == culture).ToArray();
            _crowdCharacters = local.Where(c => GameDirectorNativeSceneLife.MatchesRole(c.StringId, "common") ||
                GameDirectorNativeSceneLife.MatchesRole(c.StringId, "merchant") || GameDirectorNativeSceneLife.MatchesRole(c.StringId, "armorer")).ToArray();
            if (_crowdCharacters.Length == 0) _crowdCharacters = all.Where(c => GameDirectorNativeSceneLife.MatchesRole(c.StringId, "common")).ToArray();
            _fighterCharacters = local.Where(c => !c.IsHero && c.IsSoldier && c.Level <= 21).OrderBy(c => c.Level).ToArray();
            if (_fighterCharacters.Length == 0) _fighterCharacters = all.Where(c => !c.IsHero && c.IsSoldier && c.Level <= 21).ToArray();
            if (_fighterCharacters.Length == 0 || _crowdCharacters.Length == 0) throw new InvalidOperationException("原版平民或士兵模板尚未加载。");
            var practice = MBObjectManager.Instance.GetObject<BasicCharacterObject>("weapon_practice_stage_1_" + culture) ??
                MBObjectManager.Instance.GetObject<BasicCharacterObject>("weapon_practice_stage_1_empire");
            if (practice == null) throw new InvalidOperationException("原版竞技场练习装备尚未加载。");
            _practiceEquipment = practice.BattleEquipments.Where(e => Enumerable.Range(0, 4).Any(i => !e[(EquipmentIndex)i].IsEmpty)).ToArray();
            if (_practiceEquipment.Length == 0) throw new InvalidOperationException("原版竞技场练习装备为空。");
        }

        private void PrepareAudience()
        {
            var markers = Mission.Scene.FindEntitiesWithTag("audience").ToArray();
            // These are editor dummy meshes, not actual spectators. Vanilla hides
            // every marker, including the seats left empty by audience density.
            foreach (var marker in markers) marker.SetVisibilityExcludeParents(false);
            int stride = Math.Max(1, (int)Math.Ceiling(markers.Length / (double)MaximumSpectators));
            for (int i = 0; i < markers.Length; i += stride) _audienceQueue.Enqueue(markers[i].GetGlobalFrame());
            var sound = Mission.Scene.FindEntityWithTag("arena_sound") ?? Mission.Scene.FindEntityWithTag("audience_mid_point");
            _soundPosition = sound == null ? Vec3.Zero : sound.GlobalPosition;
            try
            {
                _ambient = SoundManager.CreateEvent("event:/mission/ambient/detail/arena/arena", Mission.Scene);
                if (_ambient != null) { _ambient.SetPosition(_soundPosition); _ambient.Play(); }
            }
            catch (Exception error) { ReleaseSound(); SubModule.Log("Director arena ambient sound unavailable: " + error.Message); }
        }

        private void PreparePractice()
        {
            var selectedSet = Mission.Scene.FindEntityWithTag("tournament_practice") ?? Mission.Scene.FindEntityWithTag("tournament_fight");
            if (selectedSet != null)
                foreach (var arenaSet in Mission.Scene.FindEntitiesWithTag("arena_set").ToArray())
                    if (arenaSet != selectedSet) arenaSet.Remove(88);
            foreach (var marker in Mission.Scene.FindEntitiesWithTag("sp_arena")) _spawnFrames.Add(marker.GetGlobalFrame());
            foreach (var marker in Mission.Scene.FindEntitiesWithTag("sp_arena_respawn")) _respawnFrames.Add(marker.GetGlobalFrame());
            if (_spawnFrames.Count < 2) throw new InvalidOperationException("场景缺少原版 sp_arena 对战出生点。");
            for (int i = 0; i < MaximumFighters; i++)
            {
                Team team = Mission.Teams.Add(BattleSideEnum.Attacker, uint.MaxValue, uint.MaxValue, null);
                foreach (Team other in Mission.Teams)
                    if (other != team) { team.SetIsEnemyOf(other, false); other.SetIsEnemyOf(team, false); }
                foreach (Team other in _teams) { team.SetIsEnemyOf(other, true); other.SetIsEnemyOf(team, true); }
                _teams.Add(team);
            }
            _replacementDelay = 0;
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (!_active || Mission == null || Mission.MissionEnded || !GameDirectorScenarioPolicy.Finite(dt) || dt <= 0) return;
            for (int i = 0; i < 4 && _audienceQueue.Count > 0; i++)
            {
                try { SpawnSpectator(_audienceQueue.Dequeue()); }
                catch (Exception error) { _audienceQueue.Clear(); SubModule.Log("Director arena spectator spawn stopped: " + error); break; }
            }
            _cheerDelay -= dt;
            _replacementDelay -= dt;
            if (_spawnFrames.Count < 2 || _teams.Count == 0 || _replacementDelay > 0) return;
            foreach (Agent defeated in _fighters.Where(a => !a.IsActive()).ToArray())
            {
                // Remove only this adapter's defeated extras. Global corpse/item
                // clearing would also erase actors and props placed by the user.
                defeated.FadeOut(true, true);
                _fighters.Remove(defeated);
            }
            if (_fighters.Count >= Math.Min(MaximumFighters, _spawnFrames.Count)) return;
            Team vacant = _teams.FirstOrDefault(t => !_fighters.Any(a => a.Team == t));
            if (vacant == null) return;
            try { SpawnFighter(vacant); _replacementDelay = _fighters.Count < 2 ? .25f : 4f; }
            catch (Exception error) { _active = false; SubModule.Log("Director arena practice stopped: " + error); }
        }

        private void SpawnSpectator(MatrixFrame frame)
        {
            BasicCharacterObject character = _crowdCharacters[_serial++ % _crowdCharacters.Length];
            Equipment equipment = (character.FirstCivilianEquipment ?? character.FirstBattleEquipment).Clone();
            StripMountAndWeapons(equipment);
            Vec2 direction = -frame.rotation.f.AsVec2;
            if (direction.LengthSquared < .001f) direction = new Vec2(0, 1); else direction.Normalize();
            var build = new AgentBuildData(character).Equipment(equipment).FixedEquipment(true).NoHorses(true).CivilianEquipment(true)
                .InitialPosition(in frame.origin).InitialDirection(in direction).TroopOrigin(new BasicBattleAgentOrigin(character))
                .Team(Team.Invalid).Controller(AgentControllerType.None).CanSpawnOutsideOfMissionBoundary(true)
                .ClothingColor1(character.Culture.Color).ClothingColor2(character.Culture.Color2)
                .BodyProperties(character.GetBodyProperties(equipment, _serial));
            Agent agent = Mission.SpawnAgent(build);
            if (agent == null) return;
            // Same set and clip as vanilla: the shared civilian default alone is
            // not guaranteed to contain the spectator loop.
            var data = MonsterExtensions.FillAnimationSystemData(build.AgentMonster, MBActionSet.GetActionSetWithIndex(0), character.GetStepSize(), false);
            agent.SetActionSet(ref data);
            ActionIndexCache cheer = ActionIndexCache.act_arena_spectator;
            MBAnimation.PrefetchAnimationClip(agent.ActionSet, cheer);
            if (!agent.SetActionChannel(0, in cheer, true, 0, 0, .85f + (_serial % 4) * .05f, -.2f, .4f, .01f + (_serial % 97) / 100f))
                SubModule.Log("Director spectator animation rejected for agent " + agent.Index);
            agent.SetMortalityState(Agent.MortalityState.Invulnerable);
            _audience.Add(agent);
        }

        private void SpawnFighter(Team team)
        {
            BasicCharacterObject character = _fighterCharacters[_serial++ % _fighterCharacters.Length];
            Equipment equipment = (character.FirstCivilianEquipment ?? character.FirstBattleEquipment).Clone();
            StripMountAndWeapons(equipment);
            Equipment practice = _practiceEquipment[_serial % _practiceEquipment.Length];
            for (int i = 0; i < 4; i++) equipment[(EquipmentIndex)i] = practice[(EquipmentIndex)i];
            var candidates = _fighters.Count == 0 || _respawnFrames.Count == 0 ? _spawnFrames : _respawnFrames;
            // Select a free native arena spawn, avoiding respawns on a fighter.
            MatrixFrame frame = candidates.OrderByDescending(f => _fighters.Count == 0 ? 0 : _fighters.Min(a => a.Position.DistanceSquared(f.origin))).First();
            Vec2 direction = frame.rotation.f.AsVec2;
            if (direction.LengthSquared < .001f) direction = new Vec2(0, 1); else direction.Normalize();
            Agent agent = Mission.SpawnAgent(new AgentBuildData(character).Equipment(equipment).FixedEquipment(true).NoHorses(true)
                .InitialPosition(in frame.origin).InitialDirection(in direction).Team(team).Controller(AgentControllerType.AI)
                .TroopOrigin(new BasicBattleAgentOrigin(character)).BodyProperties(character.GetBodyProperties(equipment, _serial)));
            if (agent == null) throw new InvalidOperationException("引擎未生成竞技场练习人物。");
            agent.SetWatchState(Agent.WatchState.Alarmed);
            agent.WieldInitialWeapons(Agent.WeaponWieldActionType.InstantAfterPickUp);
            _fighters.Add(agent);
        }

        private static void StripMountAndWeapons(Equipment equipment)
        {
            equipment[EquipmentIndex.Horse] = EquipmentElement.Invalid;
            equipment[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
            for (int i = 0; i < 4; i++) equipment[(EquipmentIndex)i] = EquipmentElement.Invalid;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, killingBlow);
            if (!_active || !_fighters.Contains(affectedAgent)) return;
            _replacementDelay = Math.Max(_replacementDelay, 4);
            if (_cheerDelay > 0) return;
            _cheerDelay = 10;
            try { SoundManager.StartOneShotEvent("event:/mission/ambient/detail/arena/cheer_small", _soundPosition); }
            catch (Exception error) { SubModule.Log("Director arena cheer unavailable: " + error.Message); }
        }

        public AgentState GetAgentState(Agent affectedAgent, float deathProbability, out bool usedSurgery)
        {
            usedSurgery = false;
            // Vanilla ArenaAgentStateDecider knocks participants unconscious. An
            // unrelated director actor retains the engine's normal state decision.
            return _active && _fighters.Contains(affectedAgent) ? AgentState.Unconscious : AgentState.None;
        }

        private void ReleaseSound()
        {
            if (_ambient == null) return;
            try { _ambient.Stop(); _ambient.Release(); } finally { _ambient = null; }
        }

        protected override void OnEndMission()
        {
            _active = false; _audienceQueue.Clear(); ReleaseSound(); _audience.Clear(); _fighters.Clear();
            base.OnEndMission();
        }
    }
}
