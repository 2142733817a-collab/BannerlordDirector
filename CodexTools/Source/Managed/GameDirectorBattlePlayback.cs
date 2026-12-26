using System;
using System.Collections.Generic;
using System.Globalization;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorScenarioLogic
    {
        // Only the explicitly spawned cast of a standalone take participates.
        private GameDirectorFilmEngagement _engagement;
        private readonly List<Agent> _guidedCast = new List<Agent>();
        internal string FilmBattleNote { get; private set; } = "";

        private static void WakeBattleActor(Agent actor)
        {
            if (!actor.IsActive()) return;
            if (!actor.IsAIControlled) actor.Controller = AgentControllerType.AI;
            actor.DisableScriptedMovement();
            actor.DisableScriptedCombatMovement();
            actor.SetWatchState(Agent.WatchState.Alarmed);
            actor.SetIsAIPaused(false);
            actor.SetAutomaticTargetSelection(true);
            actor.ResetEnemyCaches();
            actor.HumanAIComponent?.SyncBehaviorParamsIfNecessary();
        }

        private static void PauseBattleActor(Agent actor)
        {
            if (!actor.IsActive()) return;
            actor.SetIsAIPaused(true);
            actor.DisableScriptedMovement();
            actor.DisableScriptedCombatMovement();
            actor.SetTargetAgent(null);
            actor.SetAutomaticTargetSelection(true);
        }

        private static Agent NearestOpponent(Agent actor, List<Agent> opponents, out float distanceSquared)
        {
            var origin = actor.Position;
            Agent best = null;
            distanceSquared = float.PositiveInfinity;
            if (!Finite(origin)) return null;
            foreach (var other in opponents)
            {
                if (!other.IsActive()) continue;
                var point = other.Position;
                if (!Finite(point)) continue;
                float score = (origin - point).LengthSquared;
                if (score >= distanceSquared) continue;
                distanceSquared = score;
                best = other;
            }
            return best;
        }

        private void DirectFilmActors(List<Agent> group, List<Agent> others, bool guide)
        {
            foreach (var actor in group)
            {
                if (!actor.IsActive() || !actor.IsAIControlled) continue;
                float squared;
                var target = NearestOpponent(actor, others, out squared);
                if (target == null) continue;
                actor.SetWatchState(Agent.WatchState.Alarmed);
                actor.SetIsAIPaused(false);
                actor.ResetEnemyCaches();
                actor.SetAutomaticTargetSelection(true);
                actor.SetTargetAgent(target);
                if (!guide || squared < 4.5f * 4.5f) continue;
                // A stopped formation gets a temporary native navigation goal.
                // Never translate actors or play an artificial impact animation.
                var end = new WorldPosition(Mission.Scene, target.Position);
                if (end.GetNavMesh() == UIntPtr.Zero) continue;
                actor.SetScriptedPosition(ref end, false);
                _guidedCast.Add(actor);
            }
        }

        private void ReleaseGuidedCast()
        {
            foreach (var actor in _guidedCast)
            {
                if (!actor.IsActive()) continue;
                actor.DisableScriptedMovement();
                actor.DisableScriptedCombatMovement();
                actor.SetAutomaticTargetSelection(true);
                actor.ResetEnemyCaches();
            }
            _guidedCast.Clear();
        }

        private void TrackFilmBattle()
        {
            _engagement = new GameDirectorFilmEngagement(
                _options.Attacker.Strategy == "attack" || _options.Defender.Strategy == "attack");
            FilmBattleNote = "";
            DirectFilmActors(_attackerAgents, _defenderAgents, false);
            DirectFilmActors(_defenderAgents, _attackerAgents, false);
            AdvanceFilmBattle(0);
        }

        internal void AdvanceFilmBattle(double seconds)
        {
            if (_engagement == null || !_standalone || !_running || _ended || seconds < _engagement.NextCheck) return;
            SnapshotFilmPositions(_attackerAgents, _filmAttackPositions);
            SnapshotFilmPositions(_defenderAgents, _filmDefendPositions);
            float squared = float.PositiveInfinity;
            foreach (var a in _filmAttackPositions)
                foreach (var d in _filmDefendPositions)
                    squared = Math.Min(squared, (a - d).LengthSquared);
            float gap = (float)Math.Sqrt(squared);
            FilmMotion motion = _engagement.Observe(seconds, gap);
            if (seconds == 0 || motion != FilmMotion.None)
                SubModule.Log(string.Format(CultureInfo.InvariantCulture,
                    "Film cast t={0:0.00} gap={1:0.00} attackers={2} defenders={3} events={4} hits={5}",
                    seconds, gap, _filmAttackPositions.Count, _filmDefendPositions.Count, motion, _engagement.Hits));
            if ((motion & FilmMotion.Release) != 0) ReleaseGuidedCast();
            if ((motion & FilmMotion.Guide) != 0)
            {
                if (_options.Attacker.Strategy == "attack") DirectFilmActors(_attackerAgents, _defenderAgents, true);
                if (_options.Defender.Strategy == "attack") DirectFilmActors(_defenderAgents, _attackerAgents, true);
            }
            if ((motion & FilmMotion.Contact) != 0)
            {
                // The defenders wait at their marks until the charge arrives.
                // Release the hold for close action only once per take.
                if (_options.Defender.Strategy == "defend" && _options.Attacker.Strategy == "attack")
                    _defenderTactics.DirectFilm(true);
                if (_options.Attacker.Strategy == "defend" && _options.Defender.Strategy == "attack")
                    _attackerTactics.DirectFilm(true);
            }
            if ((motion & (FilmMotion.Contact | FilmMotion.Refresh)) != 0)
            {
                DirectFilmActors(_attackerAgents, _defenderAgents, false);
                DirectFilmActors(_defenderAgents, _attackerAgents, false);
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon,
            in Blow blow, in AttackCollisionData attackCollisionData)
        {
            base.OnAgentHit(affectedAgent, affectorAgent, in affectorWeapon, in blow, in attackCollisionData);
            if (_engagement == null || !_running || _ended || blow.InflictedDamage <= 0 ||
                affectedAgent == null || affectorAgent == null) return;
            if (!((_attackerAgents.Contains(affectorAgent) && _defenderAgents.Contains(affectedAgent)) ||
                  (_defenderAgents.Contains(affectorAgent) && _attackerAgents.Contains(affectedAgent)))) return;
            _engagement.Hit();
            if (_engagement.Hits == 1) SubModule.Log("Film cast first damaging hit between staged sides.");
        }

        private void FinishFilmBattle()
        {
            if (_engagement == null) return;
            FilmBattleNote = _engagement.Note;
            SubModule.Log(string.Format(CultureInfo.InvariantCulture,
                "Film cast final closest={0:0.00} reached={1} assists={2} hits={3}",
                _engagement.Closest, _engagement.Reached, _engagement.Assists, _engagement.Hits));
            _engagement = null;
            ReleaseGuidedCast();
        }
    }
}
