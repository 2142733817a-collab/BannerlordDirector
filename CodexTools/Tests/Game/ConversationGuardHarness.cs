using System;
using System.Collections.Generic;
using System.Linq;
using BannerlordAnimationRender;
using SandBox.Objects;
using SandBox.Objects.AnimationPoints;
using SandBox.Objects.Usables;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TaleWorlds.Core
{
    public enum HumanBone { ItemR, ItemL, Missing }
}

namespace TaleWorlds.Library
{
    public struct Vec2
    {
        public float X, Y;
        public Vec2(float x, float y) { X = x; Y = y; }
        public bool IsValid { get { return !float.IsNaN(X) && !float.IsNaN(Y); } }
        public float LengthSquared { get { return X * X + Y * Y; } }
        public float RotationInRadians { get { return (float)Math.Atan2(-X, Y); } }
        public void Normalize() { float length = (float)Math.Sqrt(LengthSquared); X /= length; Y /= length; }
        public static float DotProduct(Vec2 a, Vec2 b) { return a.X * b.X + a.Y * b.Y; }
    }
    public struct Vec3
    {
        public Vec2 AsVec2;
        public float Z;
        public Vec3(float x, float y, float z) { AsVec2 = new Vec2(x, y); Z = z; }
        public bool IsValid { get { return AsVec2.IsValid && !float.IsNaN(Z); } }
        public float DistanceSquared(Vec3 other)
        {
            float x = AsVec2.X - other.AsVec2.X, y = AsVec2.Y - other.AsVec2.Y, z = Z - other.Z;
            return x * x + y * y + z * z;
        }
    }
    public struct Mat3 { public Vec3 f; }
}

namespace TaleWorlds.Engine
{
    public sealed class GameEntity
    {
        public static bool PrefabExists(string name) { return name != "missing"; }
        public readonly List<AnimationPoint> Children = new List<AnimationPoint>();
        public IList<T> CollectScriptComponentsIncludingChildrenRecursive<T>() { return Children.OfType<T>().ToList(); }
    }
    public struct WorldPosition
    {
        public Vec3 Position;
        public UIntPtr NavMesh;
        public Vec3 GetGroundVec3() { return Position; }
        public UIntPtr GetNavMesh() { return NavMesh; }
    }
    public struct WorldFrame
    {
        public bool IsValid;
        public WorldPosition Origin;
        public Mat3 Rotation;
    }
}

namespace TaleWorlds.MountAndBlade
{
    public static class GameNetwork { public static bool IsMultiplayer; }
    public sealed class Mission
    {
        public static Mission Current;
        public bool MissionEnded;
        public Agent MainAgent;
        public GameDirectorScenarioLogic Scenario = new GameDirectorScenarioLogic { IsStandalone = true };
        public T GetMissionBehavior<T>() where T : class { return Scenario as T; }
        public bool IsPositionInsideHardBoundaries(Vec2 xy) { return xy.X < 100f; }
    }
    public class UsableMachine
    {
        public bool IsDeactivated, IsDisabledForAI;
        public List<StandingPoint> StandingPoints = new List<StandingPoint>();
        public bool IsStandingPointAvailableForAgent(Agent agent) { throw new Exception("unsafe machine availability"); }
        public void CreateAIBehaviorObject() { throw new Exception("unsafe machine AI"); }
    }
    public class StandingPoint
    {
        public bool IsDeactivated, HasUser, HasAIMovingTo, Disabled;
        public WorldFrame Frame = new WorldFrame { IsValid = true, Origin = new WorldPosition { NavMesh = new UIntPtr(1) },
            Rotation = new Mat3 { f = new Vec3(0, 2, 0) } };
        public virtual bool IsDisabledForAgent(Agent actor) { return Disabled; }
        public WorldFrame GetUserFrameForAgent(Agent actor) { return Frame; }
    }
    public readonly struct ActionIndexCache
    {
        public readonly int Index;
        private ActionIndexCache(int index) { Index = index; }
        public static readonly ActionIndexCache act_none = new ActionIndexCache(-1);
        public static ActionIndexCache Create(string name)
        {
            switch (name)
            {
                case "act_work": return new ActionIndexCache(1);
                case "act_pair": return new ActionIndexCache(2);
                case "act_stand_1": return new ActionIndexCache(3);
                case "act_incompatible": return new ActionIndexCache(4);
                case "act_out_of_range": return new ActionIndexCache(5);
                default: return act_none;
            }
        }
    }
    public static class MBAnimation { public static int GetNumActionCodes() { return 5; } }
    public sealed class MBActionSet
    {
        public bool IsValid = true;
        public static bool CheckActionAnimationClipExists(MBActionSet set, in ActionIndexCache action)
        {
            if (!set.IsValid || action.Index < 0 || action.Index >= 5) throw new Exception("invalid action lookup");
            return action.Index != 4;
        }
    }
    public sealed class Agent
    {
        [Flags] public enum AIScriptedFrameFlags { NoAttack = 1, DoNotRun = 2 }
        public Mission Mission = Mission.Current;
        public bool Active = true, IsAIControlled = true, RejectAction;
        public bool IsActive() { return Active; }
        public GameDirectorActivityComponent Component = new GameDirectorActivityComponent();
        public MBActionSet ActionSet = new MBActionSet();
        public Visuals AgentVisuals = new Visuals();
        public Vec3 Position;
        public Vec2 Direction = new Vec2(0, 1), MovementVelocity;
        public ActionIndexCache Current = ActionIndexCache.act_none;
        public int Starts, Stops, Frames;
        public T GetComponent<T>() where T : class { return Component as T; }
        public Vec2 GetMovementDirection() { return Direction; }
        public ActionIndexCache GetCurrentAction(int channel) { return Current; }
        public void SetScriptedPositionAndDirection(ref WorldPosition origin, float direction, bool delay, AIScriptedFrameFlags flags)
        {
            if (origin.NavMesh == UIntPtr.Zero || delay || flags != (AIScriptedFrameFlags.NoAttack | AIScriptedFrameFlags.DoNotRun))
                throw new InvalidOperationException("invalid navigation request");
            Frames++;
        }
        public void DisableScriptedMovement() { Stops++; }
        public bool SetActionChannel(int channel, in ActionIndexCache action, bool ignorePriority)
        {
            if (channel != 0 || !ignorePriority || !IsAIControlled) throw new Exception("unsafe animation request");
            if (RejectAction) return false;
            Current = action;
            Starts++;
            return true;
        }
        public void UseGameObject(StandingPoint point) { throw new Exception("unsafe point use"); }
    }
    public sealed class Visuals { public sbyte GetRealBoneIndex(HumanBone bone) { return bone == HumanBone.Missing ? (sbyte)-1 : (sbyte)bone; } }
}

namespace SandBox.Objects
{
    public class PatrolPoint : StandingPoint
    {
        public string LoopAction;
        public string RightHandItem, LeftHandItem;
        public HumanBone RightHandItemBone, LeftHandItemBone;
    }
}
namespace SandBox.Objects.AnimationPoints
{
    public class AnimationPoint : StandingPoint
    {
        public string LoopStartAction = "act_work", PairLoopStartAction;
        public GameEntity PairEntity;
        public int MinUserToStartInteraction = 1;
        public float MaxWaitInSeconds = 5;
        public string RightHandItem, LeftHandItem;
        public HumanBone RightHandItemBone = HumanBone.ItemR, LeftHandItemBone = HumanBone.ItemL;
    }
    public class ChairUsePoint : AnimationPoint { }
    public class PlayMusicPoint : AnimationPoint { }
    public class DynamicObjectAnimationPoint : StandingPoint
    {
        public string LoopStartAction;
        public string RightHandItem, LeftHandItem;
        public HumanBone RightHandItemBone, LeftHandItemBone;
    }
}
namespace SandBox.Objects.Usables
{
    public class Chair : UsableMachine { }
    public class MusicianGroup : UsableMachine { }
    public class UsablePlace : UsableMachine { }
    public class SmithingMachine : UsableMachine { }
    public class PatrolArea : UsableMachine { }
}
namespace BannerlordAnimationRender
{
    public sealed class GameDirectorScenarioLogic { public bool IsStandalone; }
    public static class GameDirectorScenarioPolicy { public static bool Finite(float x) { return !float.IsNaN(x) && !float.IsInfinity(x); } }
    public sealed class GameDirectorActivityComponent { public Navigator AgentNavigator = new Navigator(); }
    public sealed class Navigator
    {
        public readonly HashSet<string> Visible = new HashSet<string>();
        public void SetPrefabVisibility(sbyte index, string name, bool visible)
        {
            if (index < 0 || string.IsNullOrWhiteSpace(name) || name == "missing") throw new Exception("invalid visual");
            if (visible) Visible.Add(name); else Visible.Remove(name);
        }
        public void Tick(float dt) { throw new Exception("standalone navigator tick would access Campaign"); }
    }
}

internal static class ConversationGuardHarness
{
    private static readonly Dictionary<StandingPoint, GameDirectorAmbientActivity> Occupied = new Dictionary<StandingPoint, GameDirectorAmbientActivity>();
    private sealed class MissionOnlyPoint : AnimationPoint
    {
        public override bool IsDisabledForAgent(Agent agent) { throw new Exception("unsafe virtual availability call"); }
    }
    private static void Check(bool passed, string reason)
    {
        if (!passed) throw new InvalidOperationException(reason);
        Console.WriteLine("PASS: " + reason);
    }
    private static GameDirectorAmbientActivity Start(Agent agent, UsableMachine machine)
    {
        return GameDirectorAmbientActivity.TryStart(Mission.Current, agent, machine, Occupied);
    }
    private static void Main()
    {
        var mission = Mission.Current = new Mission();
        var point = new AnimationPoint { RightHandItem = "pen", LeftHandItem = "notebook" };
        var machine = new UsablePlace { StandingPoints = { point } };
        var agent = new Agent();
        Check(Start(null, machine) == null && Start(agent, null) == null, "missing agent and machine rejected");
        mission.Scenario.IsStandalone = false;
        Check(Start(agent, machine) == null, "campaign mission never acquires an ambient point");
        mission.Scenario.IsStandalone = true;
        GameNetwork.IsMultiplayer = true;
        Check(Start(agent, machine) == null, "multiplayer rejected");
        GameNetwork.IsMultiplayer = false;
        mission.MissionEnded = true;
        Check(Start(agent, machine) == null, "ended mission rejected");
        mission.MissionEnded = false;
        mission.MainAgent = agent;
        Check(Start(agent, machine) == null, "player excluded");
        mission.MainAgent = null;
        Check(Start(new Agent { Mission = new Mission() }, machine) == null, "other mission actor excluded");
        Check(Start(new Agent { Component = null }, machine) == null, "only marked director extras can use activity points");
        Check(Start(new Agent { Active = false }, machine) == null && Start(new Agent { IsAIControlled = false }, machine) == null, "inactive or directed agent excluded");
        Check(Start(agent, new UsableMachine { StandingPoints = { point } }) == null, "unknown machine excluded");
        Check(Start(agent, new UsablePlace { StandingPoints = { new MissionOnlyPoint() } }) == null, "unknown script excluded before virtual campaign check");
        point.HasUser = true;
        Check(Start(agent, machine) == null, "existing native user is undisturbed");
        point.HasUser = false;
        point.HasAIMovingTo = true;
        Check(Start(agent, machine) == null, "native destination is reserved");
        point.HasAIMovingTo = false;
        point.Frame.Origin.NavMesh = UIntPtr.Zero;
        Check(Start(agent, machine) == null, "non-navigable point excluded");
        point.Frame.Origin.NavMesh = new UIntPtr(1);
        point.Frame.Origin.Position = new Vec3(101,0,0);
        Check(Start(agent, machine) == null, "mission hard boundaries respected");
        point.Frame.Origin.Position = new Vec3(1,0,0);
        foreach (string action in new[] { "act_incompatible", "act_out_of_range", "act_invalid" })
        {
            point.LoopStartAction = action;
            Check(Start(agent, machine) == null, "invalid clip rejected before movement: " + action);
        }
        Check(Occupied.Count == 0 && agent.Frames == 0 && agent.Starts == 0, "rejected requests have no side effects");
        point.LoopStartAction = "act_work";
        var activity = Start(agent, machine);
        Check(activity != null && agent.Frames == 1 && Occupied.Count == 1 && !point.HasUser, "activity reserves only director-owned state");
        Check(Start(new Agent(), machine) == null, "single owner per point");
        var adjacent = new ChairUsePoint();
        adjacent.Frame.Origin.Position = new Vec3(1.1f, 0, 0);
        Check(Start(new Agent(), new Chair { StandingPoints = { adjacent } }) == null, "alternative seat cannot overlap a reservation");
        Check(activity.Tick(1) && agent.Starts == 0, "loop waits for arrival");
        agent.Position = point.Frame.Origin.Position;
        agent.Direction = new Vec2(1,0);
        Check(activity.Tick(1) && agent.Starts == 0, "loop waits for authored facing");
        agent.Direction = new Vec2(0,1);
        Check(activity.Tick(1) && agent.Current.Index == 1 && agent.Component.AgentNavigator.Visible.Count == 2, "compatible loop and both valid visual props appear");
        Check(activity.Tick(1) && agent.Starts == 1, "loop does not restart every frame");
        agent.Current = ActionIndexCache.act_none;
        Check(activity.Tick(1) && agent.Starts == 2, "ended clip can loop without an interaction script");
        Check(!activity.Tick(2), "authored maximum activity time is respected");
        activity.Release();
        Check(Occupied.Count == 0 && agent.Stops == 1 && agent.Current.Index == -1 && agent.Component.AgentNavigator.Visible.Count == 0, "release hides props and stops the current animation and movement");
        var next = Start(agent, machine);
        activity.Release();
        Check(Occupied.Count == 1 && agent.Stops == 1, "stale release cannot remove the new owner");
        next.Release();
        var missing = new AnimationPoint { RightHandItem = "missing", LeftHandItem = "pen", LeftHandItemBone = HumanBone.Missing };
        var extras = new Agent();
        var optional = Start(extras, new UsablePlace { StandingPoints = { missing } });
        Check(optional.Tick(.1f) && extras.Component.AgentNavigator.Visible.Count == 0, "missing prefab and missing bone do not create placeholder props");
        optional.Release();
        var pair = new GameEntity();
        pair.Children.Add(point);
        var second = new AnimationPoint { PairEntity = pair, PairLoopStartAction = "act_pair" };
        pair.Children.Add(second);
        point.PairEntity = pair;
        point.PairLoopStartAction = "act_pair";
        var a = Start(agent, machine);
        var b = Start(extras, new UsablePlace { StandingPoints = { second } });
        Check(a.Tick(.1f) && agent.Current.Index == 1, "unoccupied partner uses solo clip without a conversation");
        Check(b.Tick(.1f) && a.Tick(.1f) && extras.Current.Index == 2 && agent.Current.Index == 2, "both authored partner clips activate without a campaign");
        b.Release();
        Check(a.Tick(.1f) && agent.Current.Index == 1, "partner departure returns to solo clip");
        a.Release();
        var unreachable = Start(extras, machine);
        Check(!unreachable.Tick(45), "unreachable point times out");
        unreachable.Release();
        extras.RejectAction = true;
        var refused = Start(extras, new UsablePlace { StandingPoints = { second } });
        Check(!refused.Tick(.1f) && extras.Component.AgentNavigator.Visible.Count == 0, "engine refusal creates no props");
        refused.Release();
        extras.RejectAction = false;
        foreach (var supported in new UsableMachine[] {
            new PatrolArea { StandingPoints = { new PatrolPoint { LoopAction = "act_work" } } },
            new Chair { StandingPoints = { new ChairUsePoint() } },
            new MusicianGroup { StandingPoints = { new PlayMusicPoint() } },
            new SmithingMachine { StandingPoints = { new DynamicObjectAnimationPoint { LoopStartAction = "act_work" } } }
        })
        {
            var job = Start(extras, supported);
            Check(job != null && job.Tick(.1f) && extras.Current.Index == 1, "authored point data works for " + supported.GetType().Name);
            job.Release();
        }
        var finalJob = Start(extras, machine);
        extras.Active = false;
        int stops = extras.Stops;
        finalJob.Release();
        Check(Occupied.Count == 0 && extras.Stops == stops, "inactive agent frees its reservation without native callbacks");
    }
}
