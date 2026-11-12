using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // Town AnimationPoint scripts ask for the active conversation agent even
    // when no conversation is running. Native SandBox assumes a Campaign exists;
    // our standalone CustomGame deliberately has none. Supply the normal "no
    // conversation" result only in that owned context, leaving the entire
    // AnimationPoint / pair animation state machine and campaign getter intact.
    public static class GameDirectorConversationGuard
    {
        public static bool Install(Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            Assembly sandbox = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(assembly.GetName().Name, "SandBox", StringComparison.Ordinal)) continue;
                if (sandbox != null) throw new InvalidOperationException("Ambiguous SandBox conversation assembly.");
                sandbox = assembly;
            }
            // SandBox can load after this module. Retry from the initial-screen
            // lifecycle callback, without loading or replacing game assemblies.
            if (sandbox == null) return false;
            Type conversation = sandbox.GetType("SandBox.Conversation.ConversationMission", false, false);
            MethodInfo getter = conversation == null ? null : conversation.GetMethod(
                "get_OneToOneConversationAgent", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            if (conversation == null || !conversation.IsPublic || !conversation.IsAbstract || !conversation.IsSealed ||
                getter == null || !getter.IsSpecialName || !getter.IsStatic || getter.ReturnType != typeof(Agent))
                throw new InvalidOperationException("Unsupported SandBox ConversationMission.OneToOneConversationAgent contract.");
            var patches = Harmony.GetPatchInfo(getter);
            if (patches != null && patches.Owners.Contains(harmony.Id)) return true;
            MethodInfo prefix = typeof(GameDirectorConversationGuard).GetMethod(nameof(BeforeConversationAgent), BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(getter, prefix: new HarmonyMethod(prefix));
            SubModule.Log("Director standalone conversation guard installed: exact SandBox.Conversation.ConversationMission.OneToOneConversationAgent getter; campaigns unchanged.");
            return true;
        }

        private static bool BeforeConversationAgent(ref Agent __result)
        {
            if (GameNetwork.IsMultiplayer || Campaign.Current != null) return true;
            Mission mission = Mission.Current;
            GameDirectorScenarioLogic scenario = mission == null ? null : mission.GetMissionBehavior<GameDirectorScenarioLogic>();
            if (scenario == null || !scenario.IsStandalone) return true;
            __result = null;
            return false;
        }
    }
}
