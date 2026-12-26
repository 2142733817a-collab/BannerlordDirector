using System;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // Owned by one side of an independent director battle. Team.Tick can
    // decide while the first batch of agents is still waiting for the rest.
    internal sealed class GameDirectorTeamTactics
    {
        internal Team Team { get; private set; }
        private readonly TeamAIComponent _ai;
        private Type _selected;

        internal GameDirectorTeamTactics(Team team, TeamAIComponent ai)
        {
            Team = team;
            _ai = ai;
            // Team.AddTeamAI calls ResetTactic immediately. Seed the component
            // itself first, even when there are no formations on this side yet.
            _ai.AddTacticOption(new TacticStop(team));
            _selected = typeof(TacticStop);
            team.AddTeamAI(ai, forceNotAIControlled: true);
        }

        internal void Select(TacticComponent tactic, bool delegateFormations)
        {
            if (!ReferenceEquals(Team.TeamAI, _ai) || !ReferenceEquals(tactic.Team, Team))
                throw new InvalidOperationException("导演队伍控制权已改变，请重新进入场景。");

            // Keep at least one valid choice even during a switch. In a
            // continuing mission the native decision loop calls MaxBy
            // regardless of whether individual formations use manual orders.
            Type next = tactic.GetType();
            if (next != _selected)
            {
                _ai.AddTacticOption(tactic);
                _ai.RemoveTacticOption(_selected);
                _selected = next;
            }
            foreach (Formation formation in Team.FormationsIncludingSpecialAndEmpty)
                formation.SetControlledByAI(delegateFormations);
            Team.QuerySystem.Expire();
            _ai.ResetTactic(keepCurrentTactic: false);
        }

        internal void Hold()
        {
            Select(new TacticStop(Team), false);
            foreach (Formation formation in Team.FormationsIncludingSpecialAndEmpty)
                if (formation.CountOfUnits > 0)
                    formation.SetMovementOrder(MovementOrder.MovementOrderStop);
        }

        internal void DirectFilm(bool advance)
        {
            if (!advance) { Hold(); return; }
            Select(new TacticCharge(Team), false);
            foreach (Formation formation in Team.FormationsIncludingSpecialAndEmpty)
                if (formation.CountOfUnits > 0)
                    formation.SetMovementOrder(MovementOrder.MovementOrderCharge);
        }
    }

    // Director actors are spawned from an explicit roster. The stock battle
    // implementation assumes IMissionAgentSpawnLogic and campaign origins.
    // TeamQuerySystem subtracts native casualty power from this total itself.
    internal sealed class GameDirectorBattlePower : MissionLogic, IBattlePowerCalculationLogic
    {
        public float GetTotalTeamPower(Team team)
        {
            var casualties = Mission.GetMissionBehavior<CasualtyHandler>();
            float total = 0;
            foreach (Formation formation in team.FormationsIncludingSpecialAndEmpty)
            {
                if (formation.CountOfUnits > 0) total += formation.GetFormationPower();
                if (casualties != null) total += casualties.GetCasualtyPowerLossOfFormation(formation);
            }
            return total;
        }
    }
}
