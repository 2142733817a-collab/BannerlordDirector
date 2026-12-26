using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // Original siege setup consumes its health array in right-to-left order.
    // Check the native handler's assumptions before it indexes wall segments.
    internal sealed class GameDirectorFilmSiege : SiegeMissionPreparationHandler
    {
        private readonly GameDirectorScenarioLogic _owner;
        private readonly int _expectedBreaches;
        internal GameDirectorFilmSiege(GameDirectorScenarioLogic owner, GameDirectorFilmPreset film)
            : base(false, false, film.NativeWallHealth(), false)
        {
            _owner = owner;
            _expectedBreaches = film.BrokenWall == "both" ? 2 : 1;
        }

        public override void OnBehaviorInitialize()
        {
            var walls = Mission.ActiveMissionObjects.OfType<WallSegment>().Where(w =>
                w.DefenseSide != FormationAI.BehaviorSide.BehaviorSideNotSet &&
                w.GameEntity.GetChildren().Any(c => c.HasTag("broken_child"))).ToArray();
            if (walls.Length != 2 || !Mission.ActiveMissionObjects.OfType<BatteringRam>().Any() ||
                walls.Any(w => !w.GameEntity.GetChildren().Any(c => c.HasTag("solid_child") && c.GetFirstScriptOfType<WallSegment>() != null)
                    || !w.GameEntity.GetChildren().Any(c => c.HasTag("broken_child") && c.GetFirstScriptOfType<WallSegment>() != null)))
            {
                _owner.BlockFilm("当前城堡缺少原版可破损墙段或场景定位标记，请换用原版城堡。");
                return;
            }
            base.OnBehaviorInitialize();
            if (walls.Count(w => w.IsBreachedWall) != _expectedBreaches)
                _owner.BlockFilm("当前城堡未能启用预设的破损墙体，请检查场景变体。");
            else SubModule.Log("Film native wall variant applied; scene=" + Mission.SceneName + "; broken=" + walls.Count(w => w.IsBreachedWall));
        }
    }

    public sealed partial class GameDirectorScenarioLogic
    {
        private bool _filmPrepared, _initialFilmStagePending;
        private string _filmBlock;
        internal GameDirectorFilmPreset Film { get { return _standalone ? _options.Film : null; } }
        private readonly List<Vec3> _filmAttackPositions = new List<Vec3>();
        private readonly List<Vec3> _filmDefendPositions = new List<Vec3>();
        private Vec3? _filmContact;
        internal bool FilmBlocked { get { return _filmBlock != null; } }
        internal bool FilmStaging { get { return !_started || _initialFilmStagePending || _spawnQueue.Count > 0; } }
        internal bool FilmStaged { get { return _filmPrepared && !_ended; } }
        internal bool FilmReady
        {
            get
            {
                return Film != null && _started && !_ended && _filmPrepared && !_running && _spawnQueue.Count == 0 &&
                    _attackerAgents.Count == Film.Attackers.TotalCount && _defenderAgents.Count == Film.Defenders.TotalCount &&
                    _attackerAgents.All(a => a.IsActive()) && _defenderAgents.All(a => a.IsActive());
            }
        }

        internal void BlockFilm(string problem)
        {
            _filmBlock = problem;
            _filmPrepared = false;
            _message = problem;
            SubModule.Log("Film staging unavailable: " + problem);
        }

        internal void StageFilm()
        {
            RequireLive();
            var film = Film;
            if (film == null || !_started || _ended) throw new InvalidOperationException("仅可在已载入的独立预设场景布阵。");
            if (_filmBlock != null) throw new InvalidOperationException(_filmBlock);
            _initialFilmStagePending = false;
            film.Validate();
            var descriptor = GameDirectorScenarioCatalog.Classify(film.Scene);
            var resolved = GameDirectorScenarioPolicy.ResolveScene(_options, descriptor);
            if (Mission.SceneName != resolved || _options.WallLevel != film.WallLevel)
                throw new InvalidOperationException("当前关卡与短片预设不一致。");
            // Verify the camera coordinates in the live scene before replacing
            // any previously staged director teams.
            Vec3 min, max;
            Mission.Scene.GetSceneLimits(out min, out max);
            foreach (var shot in film.Shots)
                if (shot.From != null) foreach (var point in new[] { shot.From, shot.To, shot.LookAt })
                    if (point[0] < min.x || point[0] > max.x || point[1] < min.y || point[1] > max.y ||
                        point[2] < min.z - 10 || point[2] > max.z + 120)
                        throw new ArgumentException("预设开场机位超出所选场景。");
            ConfigureBattle(film.Attackers, film.Defenders);
            _filmContact = null;
            FilmBattleNote = "";
            _filmPrepared = true;
            _message = "正在布置短片人物，请稍候。";
        }

        internal void BeginFilmBattle()
        {
            if (!FilmReady) throw new InvalidOperationException("预设阵容已改变，请重新布阵。");
            try { StartBattle(); TrackFilmBattle(); }
            catch
            {
                _filmPrepared = false;
                try { StopBattle(); }
                catch (Exception error) { SubModule.Log("Film start rollback: " + error.Message); }
                throw;
            }
        }

        private static void SnapshotFilmPositions(List<Agent> agents, List<Vec3> positions)
        {
            positions.Clear();
            foreach (var agent in agents)
            {
                if (!agent.IsActive()) continue;
                var p = agent.Position;
                if (Finite(p)) positions.Add(p);
            }
        }

        internal bool TryFilmFocus(bool clash, out Vec3 point)
        {
            point = Vec3.Invalid;
            if (Film == null || _ended) return false;
            SnapshotFilmPositions(_attackerAgents, _filmAttackPositions);
            if (clash || _filmAttackPositions.Count == 0)
                SnapshotFilmPositions(_defenderAgents, _filmDefendPositions);
            if (!GameDirectorFilmCamera.TryTrackingPoint(_filmAttackPositions, _filmDefendPositions,
                clash, _filmContact, out point) || !Finite(point)) return false;
            _filmContact = clash ? (Vec3?)point : null;
            return true;
        }
    }
}
