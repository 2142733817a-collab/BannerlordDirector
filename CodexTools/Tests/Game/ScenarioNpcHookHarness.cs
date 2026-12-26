using System;
using System.Collections.Generic;
using System.Linq;
using BannerlordAnimationRender;
using SandBox;
using SandBox.Missions.AgentBehaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;

namespace TaleWorlds.CampaignSystem
{
    public static class Campaign { public static object Current; }
    public static class CampaignMission { public static object Current; }
}

namespace TaleWorlds.MountAndBlade
{
    public static class GameNetwork { public static bool IsMultiplayer; }
    public sealed class Mission
    {
        public static Mission Current;
        public bool MissionEnded;
        public Agent MainAgent;
    }
    public sealed class Agent
    {
        public bool Active = true;
        public bool IsPlayerControlled;
        public bool IsUsingGameObject;
        public Mission Mission;
        public CampaignAgentComponent Component;
        public bool IsActive() { return Active; }
        public T GetComponent<T>() where T : class { return Component as T; }
    }
}

namespace SandBox.Missions.AgentBehaviors
{
    public abstract class AgentBehaviorGroup
    {
        public readonly AgentNavigator Navigator;
        public readonly Mission Mission;
        public bool IsActive;
        public Agent OwnerAgent { get { return Navigator.OwnerAgent; } }
        protected AgentBehaviorGroup(AgentNavigator navigator, Mission mission) { Navigator = navigator; Mission = mission; }
        public abstract float GetScore(bool simulation);
    }
    public sealed class DailyGroup : AgentBehaviorGroup
    {
        public float Score = .5f;
        public DailyGroup(AgentNavigator navigator, Mission mission) : base(navigator, mission) { }
        public override float GetScore(bool simulation) { return Score; }
    }
}

namespace SandBox
{
    public sealed class CampaignAgentComponent { public AgentNavigator AgentNavigator; }
    public sealed class AgentNavigator
    {
        private readonly List<AgentBehaviorGroup> _groups = new List<AgentBehaviorGroup>();
        public readonly Agent OwnerAgent;
        public object TargetUsableMachine;
        public bool ThrowClear, ThrowRefresh;
        public int Refreshes, Clears;
        public AgentNavigator(Agent agent) { OwnerAgent = agent; AddBehaviorGroup<DailyGroup>().IsActive = true; }
        public T GetBehaviorGroup<T>() where T : AgentBehaviorGroup { return _groups.OfType<T>().FirstOrDefault(); }
        public T AddBehaviorGroup<T>() where T : AgentBehaviorGroup
        {
            var group = GetBehaviorGroup<T>();
            if (group == null)
            {
                group = (T)Activator.CreateInstance(typeof(T), this, OwnerAgent.Mission);
                _groups.Add(group);
            }
            return group;
        }
        public void RemoveBehaviorGroup<T>() where T : AgentBehaviorGroup { _groups.RemoveAll(group => group is T); }
        public void RefreshBehaviorGroups(bool simulation)
        {
            ++Refreshes;
            if (ThrowRefresh) throw new InvalidOperationException("refresh failed");
            var best = _groups.OrderByDescending(group => group.GetScore(simulation)).First();
            foreach (var group in _groups) group.IsActive = ReferenceEquals(group, best);
        }
        public void ClearTarget()
        {
            ++Clears;
            if (ThrowClear) throw new InvalidOperationException("clear failed");
            TargetUsableMachine = null;
            OwnerAgent.IsUsingGameObject = false;
        }
    }
}

namespace BannerlordAnimationRender
{
    public static class SubModule
    {
        public static int LogCount;
        public static void Log(string message) { ++LogCount; }
    }
}

internal static class ScenarioNpcHookHarness
{
    private static void Check(bool passed, string reason)
    {
        if (!passed) throw new InvalidOperationException(reason);
        Console.WriteLine("PASS: " + reason);
    }
    private static Agent MakeNpc(Mission mission)
    {
        var agent = new Agent { Mission = mission };
        agent.Component = new CampaignAgentComponent { AgentNavigator = new AgentNavigator(agent) };
        return agent;
    }
    private static bool Rejected(Mission mission, Agent agent)
    {
        try { GameDirectorNpcControl.Acquire(mission, agent); return false; }
        catch (InvalidOperationException) { return true; }
    }
    private static void Main()
    {
        Mission.Current = new Mission();
        Mission mission = Mission.Current;
        mission.MainAgent = MakeNpc(mission);
        var actor = MakeNpc(mission);
        var other = MakeNpc(mission);
        AgentNavigator navigator = actor.Component.AgentNavigator;
        var daily = navigator.GetBehaviorGroup<DailyGroup>();
        Campaign.Current = new object();
        CampaignMission.Current = new object();
        Check(Rejected(null, null) && Rejected(mission, null), "missing context is rejected");
        Check(Rejected(mission, mission.MainAgent), "main agent is never borrowed");
        actor.IsPlayerControlled = true;
        Check(Rejected(mission, actor), "other player-controlled units are excluded");
        actor.IsPlayerControlled = false;
        GameNetwork.IsMultiplayer = true;
        Check(Rejected(mission, actor), "multiplayer is excluded");
        GameNetwork.IsMultiplayer = false;
        mission.MissionEnded = true;
        Check(Rejected(mission, actor), "ended mission is excluded");
        mission.MissionEnded = false;
        actor.Active = false;
        Check(Rejected(mission, actor), "inactive unit is excluded");
        actor.Active = true;
        Check(Rejected(new Mission(), actor) && Rejected(mission, MakeNpc(new Mission())), "wrong mission is excluded in both directions");
        CampaignMission.Current = null;
        Check(Rejected(mission, actor), "campaign behavior activation waits for campaign mission");
        CampaignMission.Current = new object();
        Campaign.Current = null;
        Check(Rejected(mission, actor), "a campaign navigator cannot be ticked without campaign");
        Campaign.Current = new object();
        Check(GameDirectorNpcControl.Acquire(mission, new Agent { Mission = mission }) == null, "field unit without navigator needs no behavior group");
        actor.Component.AgentNavigator = other.Component.AgentNavigator;
        Check(Rejected(mission, actor), "foreign navigator cannot be claimed");
        actor.Component.AgentNavigator = navigator;
        actor.IsUsingGameObject = true;
        Check(Rejected(mission, actor), "unmanaged mission interaction is preserved");
        Check(navigator.Refreshes == 0 && navigator.Clears == 0, "all rejected inputs left native behavior intact");
        navigator.TargetUsableMachine = new object();
        var control = GameDirectorNpcControl.Acquire(mission, actor);
        Check(control.IsActive && !daily.IsActive && control.GetScore(false) > 1f, "temporary group owns only the selected agent");
        Check(!actor.IsUsingGameObject && navigator.Clears == 1, "old activity target is cleared exactly once");
        Check(other.Component.AgentNavigator.Refreshes == 0 && other.Component.AgentNavigator.Clears == 0, "neighboring NPC is untouched");
        Check(Rejected(mission, actor) && navigator.Clears == 1, "duplicate acquisition is rejected without touching active route");
        Check(control.GetScore(true) == 0f, "simulation is not claimed");
        actor.IsPlayerControlled = true;
        Check(control.GetScore(false) == 0f, "a later player takeover immediately disables the group");
        actor.IsPlayerControlled = false;
        control.Release(true);
        Check(control.GetScore(false) == 0f && !control.IsActive && navigator.GetBehaviorGroup<GameDirectorNpcControl>() == null, "release removes the director group");
        Check(ReferenceEquals(daily, navigator.GetBehaviorGroup<DailyGroup>()) && daily.IsActive, "same daily group resumes");
        control.Release(true);
        Check(navigator.Refreshes == 2, "repeat release is idempotent");
        navigator.ThrowClear = true;
        Check(Rejected(mission, actor) && navigator.GetBehaviorGroup<GameDirectorNpcControl>() == null && daily.IsActive, "failed target cleanup rolls behavior back");
        navigator.ThrowClear = false;
        daily.Score = 3f;
        int previousClears = navigator.Clears;
        Check(Rejected(mission, actor) && navigator.Clears == previousClears && navigator.GetBehaviorGroup<GameDirectorNpcControl>() == null, "a higher-priority mission group prevents takeover");
        daily.Score = .5f;
        control = GameDirectorNpcControl.Acquire(mission, actor);
        int count = navigator.Refreshes;
        actor.Active = false;
        control.Release(true);
        Check(navigator.Refreshes == count && navigator.GetBehaviorGroup<GameDirectorNpcControl>() == null, "removed actor is released without restarting AI");
        actor.Active = true;
        control = GameDirectorNpcControl.Acquire(mission, actor);
        count = navigator.Refreshes;
        control.Release(false);
        Check(navigator.Refreshes == count && navigator.GetBehaviorGroup<GameDirectorNpcControl>() == null, "teardown does not restart AI");
        control = GameDirectorNpcControl.Acquire(mission, actor);
        count = navigator.Refreshes;
        actor.Component.AgentNavigator = new AgentNavigator(actor);
        control.Release(true);
        Check(navigator.Refreshes == count && actor.Component.AgentNavigator.Refreshes == 0, "a replacement navigator is not refreshed or modified");
        actor.Component.AgentNavigator = navigator;
        control = GameDirectorNpcControl.Acquire(mission, actor);
        navigator.ThrowRefresh = true;
        control.Release(true);
        Check(SubModule.LogCount == 1 && navigator.GetBehaviorGroup<GameDirectorNpcControl>() == null, "native resumption failure leaves no director group");
    }
}
