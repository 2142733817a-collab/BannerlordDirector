using System;
using System.Collections.ObjectModel;
using System.Reflection;
using BannerlordAnimationRender;
using TaleWorlds.MountAndBlade;

namespace TaleWorlds.CampaignSystem
{
    public sealed class ConversationManager { public Agent OneToOneConversationAgent; }
    public sealed class Campaign { public static Campaign Current; public ConversationManager ConversationManager; }
}
namespace TaleWorlds.MountAndBlade
{
    public sealed class Agent { }
    public static class GameNetwork { public static bool IsMultiplayer; }
    public sealed class Mission
    {
        public static Mission Current;
        public object Scenario;
        public T GetMissionBehavior<T>() where T : class { return Scenario as T; }
    }
}
namespace SandBox.Conversation
{
    public static class ConversationMission
    {
#if WRONG_CONTRACT
        public static object OneToOneConversationAgent { get { return null; } }
#else
        public static Agent OneToOneConversationAgent { get { return TaleWorlds.CampaignSystem.Campaign.Current.ConversationManager.OneToOneConversationAgent; } }
#endif
    }
}
namespace HarmonyLib
{
    public sealed class HarmonyMethod { public MethodInfo Method; public HarmonyMethod(MethodInfo method) { Method = method; } }
    public sealed class Patches { public ReadOnlyCollection<string> Owners; public Patches(string owner) { Owners = new ReadOnlyCollection<string>(new[] { owner }); } }
    public sealed class Harmony
    {
        public string Id { get; private set; }
        public static MethodBase Target;
        public static MethodInfo Prefix;
        public static string Owner;
        public static int PatchCalls;
        public Harmony(string id) { Id = id; }
        public static Patches GetPatchInfo(MethodBase target) { return target == Target && Owner != null ? new Patches(Owner) : null; }
        public MethodInfo Patch(MethodBase original, HarmonyMethod prefix = null)
        { Target = original; Prefix = prefix.Method; Owner = Id; PatchCalls++; return Prefix; }
    }
}
namespace BannerlordAnimationRender
{
    public static class SubModule { public static void Log(string message) { } }
    public sealed class GameDirectorScenarioLogic { public bool IsStandalone { get; set; } }
}
internal static class ConversationGuardHarness
{
    private static int _passed;
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); _passed++; Console.WriteLine("PASS: " + message); }
    private static bool Prefix(ref Agent agent)
    {
        object[] arguments = { agent };
        bool result = (bool)HarmonyLib.Harmony.Prefix.Invoke(null, arguments);
        agent = (Agent)arguments[0]; return result;
    }
    private static int Main()
    {
        try
        {
            var harmony = new HarmonyLib.Harmony("Fixture.Director");
            if (typeof(ConversationGuardHarness).Assembly.GetName().Name != "SandBox")
            {
                Check(!GameDirectorConversationGuard.Install(harmony), "Absent SandBox delays installation without loading a game DLL");
                Check(HarmonyLib.Harmony.PatchCalls == 0, "Same-named type in unrelated assembly is never patched"); return 0;
            }
#if WRONG_CONTRACT
            bool rejected = false;
            try { GameDirectorConversationGuard.Install(harmony); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected && HarmonyLib.Harmony.PatchCalls == 0, "Changed getter contract is rejected without a patch");
#else
            bool argumentRejected = false;
            try { GameDirectorConversationGuard.Install(null); } catch (ArgumentNullException) { argumentRejected = true; }
            Check(argumentRejected, "Null Harmony owner is rejected");
            Check(GameDirectorConversationGuard.Install(harmony), "Exact public static Agent property getter installs");
            Check(HarmonyLib.Harmony.Target == typeof(SandBox.Conversation.ConversationMission).GetProperty("OneToOneConversationAgent").GetGetMethod(), "Only the active-conversation-agent getter is targeted");
            GameDirectorConversationGuard.Install(harmony);
            Check(HarmonyLib.Harmony.PatchCalls == 1, "Lifecycle retry does not duplicate the owner patch");
            HarmonyLib.Harmony.Owner = null; GameDirectorConversationGuard.Install(harmony);
            Check(HarmonyLib.Harmony.PatchCalls == 2, "Uninstall followed by reinstall reapplies the patch");
            var sentinel = new Agent(); Agent result = sentinel;
            Check(Prefix(ref result) && ReferenceEquals(result, sentinel), "No mission keeps original getter and result untouched");
            Mission.Current = new Mission();
            Check(Prefix(ref result), "Unrelated custom mission keeps original getter");
            Mission.Current.Scenario = new GameDirectorScenarioLogic { IsStandalone = false };
            Check(Prefix(ref result), "Director attached to existing mission keeps original getter");
            Mission.Current.Scenario = new GameDirectorScenarioLogic { IsStandalone = true };
            bool originalCrashes = false;
            try { var ignored = SandBox.Conversation.ConversationMission.OneToOneConversationAgent; } catch (NullReferenceException) { originalCrashes = true; }
            Check(originalCrashes, "Fixture reproduces vanilla getter crash without Campaign");
            Check(!Prefix(ref result) && result == null, "Owned standalone without Campaign returns no active conversation");
            int pairTicks = 0;
            result = sentinel;
            if (Prefix(ref result)) result = SandBox.Conversation.ConversationMission.OneToOneConversationAgent;
            if (result == null) pairTicks++;
            Check(pairTicks == 1, "Caller continues normal animation-point processing after null result");
            GameNetwork.IsMultiplayer = true; result = sentinel;
            Check(Prefix(ref result) && ReferenceEquals(result, sentinel), "Multiplayer always keeps original getter");
            GameNetwork.IsMultiplayer = false;
            TaleWorlds.CampaignSystem.Campaign.Current = new TaleWorlds.CampaignSystem.Campaign { ConversationManager = new TaleWorlds.CampaignSystem.ConversationManager { OneToOneConversationAgent = sentinel } };
            Check(Prefix(ref result) && ReferenceEquals(SandBox.Conversation.ConversationMission.OneToOneConversationAgent, sentinel), "Real campaign conversation agent and getter are preserved even with standalone marker");
            TaleWorlds.CampaignSystem.Campaign.Current.ConversationManager.OneToOneConversationAgent = null;
            Check(Prefix(ref result) && SandBox.Conversation.ConversationMission.OneToOneConversationAgent == null, "Campaign with no active conversation keeps original result");
            TaleWorlds.CampaignSystem.Campaign.Current.ConversationManager = null;
            Check(Prefix(ref result), "Incomplete unrelated campaign retains original getter instead of hiding its error");
            TaleWorlds.CampaignSystem.Campaign.Current = null; Mission.Current = null; result = sentinel;
            Check(Prefix(ref result) && ReferenceEquals(result, sentinel), "Leaving standalone mission immediately restores original getter");
#endif
            Console.WriteLine("TOTAL: " + _passed); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
