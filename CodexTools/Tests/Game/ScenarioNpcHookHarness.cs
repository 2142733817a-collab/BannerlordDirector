using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using BannerlordAnimationRender;

namespace TaleWorlds.MountAndBlade
{
    public sealed class Mission { }
    public sealed class Agent { public Mission Mission { get; set; } }
}
namespace SandBox
{
    public sealed class AgentNavigator
    {
        public readonly TaleWorlds.MountAndBlade.Agent OwnerAgent;
        public AgentNavigator(TaleWorlds.MountAndBlade.Agent agent) { OwnerAgent = agent; }
        public void Tick(float dt, bool simulation = false) { }
    }
}
namespace HarmonyLib
{
    public sealed class HarmonyMethod { public readonly MethodInfo Method; public HarmonyMethod(MethodInfo method) { Method = method; } }
    public sealed class Patches { public readonly ReadOnlyCollection<string> Owners; public Patches(string owner) { Owners = new ReadOnlyCollection<string>(new[] { owner }); } }
    public sealed class Harmony
    {
        public string Id { get; private set; }
        public static MethodBase Target;
        public static MethodInfo Prefix;
        public static string Owner;
        public static int PatchCalls;
        public Harmony(string id) { Id = id; }
        public static Patches GetPatchInfo(MethodBase target) { return Target == target && Owner != null ? new Patches(Owner) : null; }
        public MethodInfo Patch(MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
        {
            Target = original; Prefix = prefix.Method; Owner = Id; PatchCalls++; return Prefix;
        }
        public static void SimulateOwnerUnpatch() { Owner = null; }
    }
}
namespace BannerlordAnimationRender
{
    public static class SubModule { public static int Logs; public static void Log(string message) { Logs++; } }
    public sealed class GameDirectorRuntime
    {
        private static readonly Dictionary<TaleWorlds.MountAndBlade.Mission, GameDirectorRuntime> Instances = new Dictionary<TaleWorlds.MountAndBlade.Mission, GameDirectorRuntime>();
        public readonly HashSet<TaleWorlds.MountAndBlade.Agent> Directed = new HashSet<TaleWorlds.MountAndBlade.Agent>();
        public bool Throw;
        public static GameDirectorRuntime TryGet(TaleWorlds.MountAndBlade.Mission mission) { GameDirectorRuntime value; return mission != null && Instances.TryGetValue(mission, out value) ? value : null; }
        public static GameDirectorRuntime Attach(TaleWorlds.MountAndBlade.Mission mission) { var runtime = new GameDirectorRuntime(); Instances.Add(mission, runtime); return runtime; }
        public bool IsAgentDirected(TaleWorlds.MountAndBlade.Agent agent) { if (Throw) throw new InvalidOperationException("Fixture failure"); return Directed.Contains(agent); }
    }
}
internal static class ScenarioNpcHookHarness
{
    private static int _passed;
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); _passed++; Console.WriteLine("PASS: " + message); }
    private static bool Tick(object navigator) { return (bool)HarmonyLib.Harmony.Prefix.Invoke(null, new[] { navigator }); }
    private static int Main()
    {
        try
        {
            var harmony = new HarmonyLib.Harmony("Fixture.Director");
            if (typeof(ScenarioNpcHookHarness).Assembly.GetName().Name != "SandBox")
            {
                Check(!GameDirectorScenarioNpcHook.Install(harmony), "Missing loaded SandBox returns false without loading an assembly");
                Check(HarmonyLib.Harmony.PatchCalls == 0, "Absent SandBox never patches unrelated types with the same name");
                return 0;
            }
            bool argumentRejected = false;
            try { GameDirectorScenarioNpcHook.Install(null); } catch (ArgumentNullException) { argumentRejected = true; }
            Check(argumentRejected, "Missing framework Harmony owner rejected");
            Check(GameDirectorScenarioNpcHook.Install(harmony), "Exact loaded navigator contract installs");
            Check(HarmonyLib.Harmony.PatchCalls == 1, "One explicit method patched");
            var target = (MethodInfo)HarmonyLib.Harmony.Target;
            Check(target.DeclaringType == typeof(SandBox.AgentNavigator) && target.Name == "Tick" && target.IsPublic && !target.IsStatic,
                "Only public instance AgentNavigator.Tick targeted");
            Check(target.GetParameters().Length == 2 && target.GetParameters()[0].ParameterType == typeof(float) && target.GetParameters()[1].ParameterType == typeof(bool),
                "Exact float/bool overload selected");
            GameDirectorScenarioNpcHook.Install(harmony);
            Check(HarmonyLib.Harmony.PatchCalls == 1, "Lifecycle retry is idempotent for the same Harmony owner");
            HarmonyLib.Harmony.SimulateOwnerUnpatch(); GameDirectorScenarioNpcHook.Install(harmony);
            Check(HarmonyLib.Harmony.PatchCalls == 2, "Framework uninstall/reinstall reapplies the owner patch");
            Check(Tick(null), "Null navigator keeps original Tick");
            Check(Tick(new SandBox.AgentNavigator(null)), "Null owner keeps original Tick");
            var mission = new TaleWorlds.MountAndBlade.Mission();
            var agent = new TaleWorlds.MountAndBlade.Agent { Mission = mission };
            var navigator = new SandBox.AgentNavigator(agent);
            Check(Tick(navigator), "Agent in a mission without director keeps original Tick");
            var runtime = GameDirectorRuntime.Attach(mission);
            Check(Tick(navigator), "Adopted but idle agent keeps original Tick");
            runtime.Directed.Add(agent);
            Check(!Tick(navigator), "Only director-controlled route/action suppresses original navigator Tick");
            var other = new TaleWorlds.MountAndBlade.Agent { Mission = mission };
            Check(Tick(new SandBox.AgentNavigator(other)), "Other NPC in the same director mission keeps original Tick");
            var differentMission = new TaleWorlds.MountAndBlade.Mission();
            Check(Tick(new SandBox.AgentNavigator(new TaleWorlds.MountAndBlade.Agent { Mission = differentMission })), "Other mission keeps original Tick");
            runtime.Directed.Remove(agent);
            Check(Tick(navigator), "Route/action release immediately restores original Tick");
            runtime.Throw = true;
            int before = SubModule.Logs;
            Check(Tick(navigator), "Runtime compatibility error keeps original Tick");
            Check(Tick(navigator) && SubModule.Logs == before + 1, "Repeated compatibility error logs only once and retains original Tick");
            Console.WriteLine("TOTAL: " + _passed); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
