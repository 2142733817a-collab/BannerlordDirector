using System;
#if NATIVE_API
namespace BannerlordAnimationRender
{
    public sealed class GameDirectorScenarioLogic : TaleWorlds.MountAndBlade.MissionLogic
    { public bool IsStandalone { get { return true; } } }
}
#else
using System.Collections.Generic;
using BannerlordAnimationRender;
using SandBox;
using TaleWorlds.MountAndBlade;

namespace TaleWorlds.MountAndBlade
{
    public static class GameNetwork { public static bool IsMultiplayer; }
    public sealed class Mission
    {
        public object Scenario;
        public bool AllowAiTicking = true;
        public T GetMissionBehavior<T>() where T : class { return Scenario as T; }
    }
    public class AgentComponent
    {
        protected Agent Agent;
        public AgentComponent(Agent agent) { Agent = agent; }
        public virtual void OnTick(float dt) { }
        public virtual void OnStopUsingGameObject() { }
    }
    public sealed class Agent
    {
        public Mission Mission;
        public bool IsAIControlled = true;
        public int AddCalls;
        public Action<AgentComponent> BeforePublish;
        public readonly List<AgentComponent> Components = new List<AgentComponent>();
        public T GetComponent<T>() where T : AgentComponent
        { foreach (AgentComponent component in Components) if (component is T) return (T)component; return null; }
        public void AddComponent(AgentComponent component)
        { if (BeforePublish != null) BeforePublish(component); Components.Add(component); AddCalls++; }
    }
}
namespace SandBox
{
    public sealed class AgentNavigator
    {
        public static int ConstructionCount;
        public static bool FailConstruction;
        public readonly Agent Owner;
        public object Target;
        public int TickCalls, StopCalls;
        public AgentNavigator(Agent owner)
        { ConstructionCount++; if (FailConstruction) throw new InvalidOperationException("fixture navigator construction failure"); Owner = owner; }
        public void Tick(float dt, bool isSimulation = false) { TickCalls++; throw new InvalidOperationException("campaign-dependent native Tick reached"); }
        public void OnStopUsingGameObject() { StopCalls++; Target = null; }
    }
    public class CampaignAgentComponent : AgentComponent
    {
        public AgentNavigator AgentNavigator { get; private set; }
        public CampaignAgentComponent(Agent agent) : base(agent) { }
        public AgentNavigator CreateAgentNavigator() { AgentNavigator = new AgentNavigator(Agent); return AgentNavigator; }
        public override void OnTick(float dt)
        { if (Agent.Mission.AllowAiTicking && Agent.IsAIControlled) { if (AgentNavigator != null) AgentNavigator.Tick(dt); } }
        public override void OnStopUsingGameObject()
        { if (Agent.IsAIControlled && AgentNavigator != null) AgentNavigator.OnStopUsingGameObject(); }
    }
}
namespace BannerlordAnimationRender
{
    public sealed class GameDirectorScenarioLogic { public bool IsStandalone { get; set; } }
}
internal static class ActivityComponentHarness
{
    private static int _checks;
    private static void Check(bool condition, string message)
    { if (!condition) throw new Exception(message); _checks++; Console.WriteLine("PASS: " + message); }
    private static void Reject<T>(Action action, string message) where T : Exception
    { bool rejected = false; try { action(); } catch (T) { rejected = true; } Check(rejected, message); }
    private static Mission Standalone() { return new Mission { Scenario = new GameDirectorScenarioLogic { IsStandalone = true } }; }
    private static void ScopeReject(Agent agent, Mission owner, string message)
    {
        int count = agent.Components.Count, constructions = AgentNavigator.ConstructionCount;
        Reject<InvalidOperationException>(() => GameDirectorActivityComponent.Attach(agent, owner), message);
        Check(agent.Components.Count == count && AgentNavigator.ConstructionCount == constructions, message + " without mutation");
    }
    private static int Main()
    {
        try
        {
            Mission owner = Standalone(); var agent = new Agent { Mission = owner };
            Reject<ArgumentNullException>(() => GameDirectorActivityComponent.Attach(null, owner), "null agent is rejected");
            ScopeReject(agent, null, "null owner is rejected");
            ScopeReject(agent, Standalone(), "foreign standalone mission is rejected");
            var unrelated = new Mission(); ScopeReject(new Agent { Mission = unrelated }, unrelated, "mission without director scenario is rejected");
            var attached = new Mission { Scenario = new GameDirectorScenarioLogic { IsStandalone = false } };
            ScopeReject(new Agent { Mission = attached }, attached, "director attached to campaign mission is rejected");
            ScopeReject(new Agent(), owner, "agent without owning mission is rejected");
            GameNetwork.IsMultiplayer = true;
            ScopeReject(agent, owner, "multiplayer rejects even standalone marker"); GameNetwork.IsMultiplayer = false;
            bool publishedReady = false;
            agent.BeforePublish = component => {
                var campaignComponent = component as CampaignAgentComponent;
                publishedReady = campaignComponent != null && campaignComponent.AgentNavigator != null && ReferenceEquals(campaignComponent.AgentNavigator.Owner, agent);
                if (!publishedReady) throw new Exception("navigator missing at AddComponent publication");
            };
            GameDirectorActivityComponent.Attach(agent, owner);
            CampaignAgentComponent installed = agent.GetComponent<CampaignAgentComponent>();
            Check(installed is GameDirectorActivityComponent && agent.AddCalls == 1, "standalone publishes exactly one derived activity component");
            Check(publishedReady, "navigator is initialized before AddComponent can expose component");
            Check(ReferenceEquals(installed.AgentNavigator.Owner, agent), "navigator belongs to exact supplied agent");
            AgentNavigator navigator = installed.AgentNavigator; int created = AgentNavigator.ConstructionCount;
            GameDirectorActivityComponent.Attach(agent, owner);
            Check(agent.AddCalls == 1 && ReferenceEquals(installed, agent.GetComponent<CampaignAgentComponent>()), "reattachment is idempotent for existing owned component");
            Check(ReferenceEquals(navigator, installed.AgentNavigator) && AgentNavigator.ConstructionCount == created, "reattachment preserves navigator and state");
            foreach (float dt in new[] { 0f, .016f, 10f, float.NaN }) ((AgentComponent)installed).OnTick(dt);
            Check(navigator.TickCalls == 0, "virtual component tick never enters campaign navigator tick");
            navigator.Target = new object(); ((AgentComponent)installed).OnStopUsingGameObject();
            Check(navigator.StopCalls == 1 && navigator.Target == null, "inherited native stop-use lifecycle clears navigator target");
            Check(typeof(GameDirectorActivityComponent).GetMethod("OnStopUsingGameObject").DeclaringType == typeof(CampaignAgentComponent), "stop-use cleanup is inherited rather than replaced");
            agent.IsAIControlled = false; navigator.Target = new object(); installed.OnStopUsingGameObject();
            Check(navigator.StopCalls == 1 && navigator.Target != null, "inherited stop preserves native non-AI scope"); agent.IsAIControlled = true;
            GameNetwork.IsMultiplayer = true; ScopeReject(agent, owner, "scope guard runs before idempotent return"); GameNetwork.IsMultiplayer = false;
            var other = new Agent { Mission = owner }; var foreign = new CampaignAgentComponent(other); foreign.CreateAgentNavigator(); other.AddComponent(foreign);
            ScopeReject(other, owner, "foreign campaign component is never replaced");
            Check(ReferenceEquals(foreign, other.GetComponent<CampaignAgentComponent>()) && other.AddCalls == 1, "foreign component and registration remain untouched");
            Reject<InvalidOperationException>(() => foreign.OnTick(.1f), "fixture detects campaign-dependent tick if override is lost");
            Check(foreign.AgentNavigator.TickCalls == 1, "fixture base tick actually traverses navigator");
            var failing = new Agent { Mission = owner }; AgentNavigator.FailConstruction = true;
            Reject<InvalidOperationException>(() => GameDirectorActivityComponent.Attach(failing, owner), "navigator initialization errors propagate");
            AgentNavigator.FailConstruction = false;
            Check(failing.Components.Count == 0 && failing.AddCalls == 0, "failed construction never publishes half-initialized component");
            GameDirectorActivityComponent.Attach(failing, owner);
            Check(failing.GetComponent<CampaignAgentComponent>().AgentNavigator != null, "successful retry publishes initialized component");
            Console.WriteLine("TOTAL: " + _checks + " production-helper checks; native game types are stubbed, never executed."); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
#endif
