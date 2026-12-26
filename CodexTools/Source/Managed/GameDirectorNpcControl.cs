using System;
using SandBox;
using SandBox.Missions.AgentBehaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // AgentNavigator ranks its behavior groups before ticking them. Temporarily
    // claim only the selected agent, leaving the native component, the regular
    // behavior list and other NPCs intact. The director issues the movement.
    public sealed class GameDirectorNpcControl : AgentBehaviorGroup
    {
        private bool _claimed;

        // SandBox.AgentNavigator.AddBehaviorGroup<T> constructs this exact pair.
        public GameDirectorNpcControl(AgentNavigator navigator, Mission mission) : base(navigator, mission) { }

        public override float GetScore(bool isSimulation)
        {
            // Original daily, interrupting and alarmed groups score 0.5, 0.75
            // and 1. A released or stale group never wins another evaluation.
            return _claimed && !isSimulation && CanDirect(Mission, OwnerAgent) ? 2f : 0f;
        }

        internal static bool CanDirect(Mission mission, Agent agent)
        {
            return !GameNetwork.IsMultiplayer && mission != null && ReferenceEquals(mission, Mission.Current) &&
                !mission.MissionEnded && agent != null && ReferenceEquals(mission, agent.Mission) &&
                !ReferenceEquals(agent, mission.MainAgent) && agent.IsActive() && !agent.IsPlayerControlled;
        }

        internal static GameDirectorNpcControl Acquire(Mission mission, Agent agent)
        {
            if (!CanDirect(mission, agent)) throw new InvalidOperationException("无法接管玩家、其他场景或已离场的人物。");
            AgentNavigator navigator = agent.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
            // Many field-battle units have no settlement navigator to arbitrate.
            if (navigator == null) return null;
            if (!ReferenceEquals(navigator.OwnerAgent, agent) || Campaign.Current == null || CampaignMission.Current == null)
                throw new InvalidOperationException("当前人物的原版导航尚未就绪。");
            if (navigator.GetBehaviorGroup<GameDirectorNpcControl>() != null)
                throw new InvalidOperationException("当前人物已由另一个导演操作接管。");
            if (agent.IsUsingGameObject && navigator.TargetUsableMachine == null)
                throw new InvalidOperationException("人物正在使用任务物件，请等互动结束后再接管。");

            var control = navigator.AddBehaviorGroup<GameDirectorNpcControl>();
            if (control == null) throw new InvalidOperationException("未能接管当前人物的导航。");
            control._claimed = true;
            try
            {
                navigator.RefreshBehaviorGroups(false);
                if (!control.IsActive) throw new InvalidOperationException("其他任务仍在控制此人物。");
                // Old machine AI runs outside of behavior-group ticks. End
                // that use while the agent still has its normal AI controller.
                navigator.ClearTarget();
                return control;
            }
            catch
            {
                control.Release(true);
                throw;
            }
        }

        internal void Release(bool resume)
        {
            if (!_claimed) return;
            _claimed = false;
            IsActive = false;
            if (!ReferenceEquals(Navigator.GetBehaviorGroup<GameDirectorNpcControl>(), this)) return;
            Navigator.RemoveBehaviorGroup<GameDirectorNpcControl>();
            // Mission teardown or a new navigator belongs to the game. Never
            // start a fresh daily activity on a removed agent or old scene.
            if (!resume || !CanDirect(Mission, OwnerAgent) || Campaign.Current == null || CampaignMission.Current == null ||
                !ReferenceEquals(OwnerAgent.GetComponent<CampaignAgentComponent>()?.AgentNavigator, Navigator)) return;
            try { Navigator.RefreshBehaviorGroups(false); }
            catch (Exception error) { SubModule.Log("Director released NPC. Native AI refresh deferred to its next tick: " + error); }
        }
    }
}
