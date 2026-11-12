using System;
using SandBox;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // AnimationPoint uses CampaignAgentComponent even outside a campaign: its
    // navigator owns the tools/props attached to the user's bones. Reuse that
    // native storage and stop-use lifecycle, without starting campaign AI.
    internal sealed class GameDirectorActivityComponent : CampaignAgentComponent
    {
        private GameDirectorActivityComponent(Agent agent) : base(agent)
        {
            // Publish the component only after its navigator is ready. A paired
            // point can access it on the very first scene-script tick.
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
            // GameDirectorScenarioLogic ticks the usable-machine AI exactly once.
            // base.OnTick would enter AgentNavigator.Tick -> ConversationAgents,
            // which requires Campaign.Current and is unsafe in this mission.
        }
    }
}
