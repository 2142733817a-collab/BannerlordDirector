using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // The campaign navigator otherwise overwrites a borrowed NPC's director route
    // or action on the same Mission tick. Leave its original Tick untouched for
    // every other agent, including an NPC immediately after director release.
    public static class GameDirectorScenarioNpcHook
    {
        private static FieldInfo _ownerAgent;
        private static int _failureLogged;

        public static bool Install(Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            Assembly sandbox = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(assembly.GetName().Name, "SandBox", StringComparison.Ordinal)) continue;
                if (sandbox != null) throw new InvalidOperationException("Ambiguous SandBox NPC navigator assembly.");
                sandbox = assembly;
            }
            // Our load callback may precede SandBox. The framework retries from
            // its initial-screen callback; never load a game assembly ourselves.
            if (sandbox == null) return false;
            Type navigator = sandbox.GetType("SandBox.AgentNavigator", false, false);
            if (navigator == null || !navigator.IsPublic) throw new InvalidOperationException("Unsupported SandBox NPC navigator type.");
            FieldInfo owner = navigator.GetField("OwnerAgent", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            MethodInfo tick = navigator.GetMethod("Tick", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, new[] { typeof(float), typeof(bool) }, null);
            if (owner == null || !owner.IsInitOnly || owner.FieldType != typeof(Agent) || tick == null || tick.IsStatic || tick.ReturnType != typeof(void))
                throw new InvalidOperationException("Unsupported SandBox AgentNavigator.Tick(float,bool)/OwnerAgent contract.");
            _ownerAgent = owner;
            var patches = Harmony.GetPatchInfo(tick);
            if (patches != null && patches.Owners.Contains(harmony.Id)) return true;
            MethodInfo prefix = typeof(GameDirectorScenarioNpcHook).GetMethod(nameof(BeforeNavigatorTick), BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(tick, prefix: new HarmonyMethod(prefix));
            Interlocked.Exchange(ref _failureLogged, 0);
            SubModule.Log("Director NPC route/action arbitration installed: SandBox.AgentNavigator.Tick(float,bool); public OwnerAgent only.");
            return true;
        }

        private static bool BeforeNavigatorTick(object __instance)
        {
            try
            {
                Agent agent = __instance == null || _ownerAgent == null ? null : _ownerAgent.GetValue(__instance) as Agent;
                GameDirectorRuntime runtime = agent == null ? null : GameDirectorRuntime.TryGet(agent.Mission);
                return runtime == null || !runtime.IsAgentDirected(agent);
            }
            catch (Exception error)
            {
                // A compatibility failure restores the original navigator. It
                // must never skip arbitrary NPCs or abort a campaign Mission.
                if (Interlocked.Exchange(ref _failureLogged, 1) == 0)
                    SubModule.Log("Director NPC arbitration failed; original navigator retained: " + error);
                return true;
            }
        }
    }
}
