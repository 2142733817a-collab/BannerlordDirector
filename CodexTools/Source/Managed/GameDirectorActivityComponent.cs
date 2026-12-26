using System;
using SandBox;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // Keep the native per-agent store for visual props without starting the
    // campaign AI or assigning an NPC to an AnimationPoint's use state.
    internal sealed class GameDirectorActivityComponent : CampaignAgentComponent
    {
        private GameDirectorActivityComponent(Agent agent) : base(agent)
        {
            // Attach the navigator before the first ambient tick.
            CreateAgentNavigator();
        }

        internal static void Attach(Agent agent, Mission owner)
        {
            if (agent == null) throw new ArgumentNullException("agent");
            var scenario = owner == null ? null : owner.GetMissionBehavior<GameDirectorScenarioLogic>();
            if (GameNetwork.IsMultiplayer || scenario == null || !scenario.IsStandalone || !ReferenceEquals(agent.Mission, owner))
                throw new InvalidOperationException("互动组件只能安装到独立导演场景生成的人物。");
            var existing = agent.GetComponent<CampaignAgentComponent>();
            if (existing is GameDirectorActivityComponent) return;
            if (existing != null)
                throw new InvalidOperationException("人物已具有其他活动组件，未覆盖其控制状态。");
            agent.AddComponent(new GameDirectorActivityComponent(agent));
        }

        public override void OnTick(float dt)
        {
            // GameDirectorScenarioLogic drives movement and activities.
            // base.OnTick would enter AgentNavigator.Tick -> ConversationAgents,
            // which requires Campaign.Current and is unsafe in this mission.
        }
    }
}
