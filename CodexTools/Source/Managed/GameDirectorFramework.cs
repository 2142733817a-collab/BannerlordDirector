using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bannerlord.ButterLib.Common.Extensions;
using Bannerlord.ButterLib.Extensions;
using Bannerlord.ButterLib.HotKeys;
using Bannerlord.UIExtenderEx;
using HarmonyLib;
using Microsoft.Extensions.Logging;
using TaleWorlds.InputSystem;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer;
using TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu;
using ButterHotKeyManager = Bannerlord.ButterLib.HotKeys.HotKeyManager;
using NativeHotKeyManager = TaleWorlds.InputSystem.HotKeyManager;

namespace BannerlordAnimationRender
{
    public static class GameDirectorFramework
    {
        public const string PatchId = "BannerlordAnimationRender.Director";
        public const string HotKeyCategoryId = "BannerlordAnimationRender.Director";
        private static Harmony _harmony;
        private static UIExtender _extender;
        private static ILogger _logger;
        private static DirectorOpenHotKey _openHotKey;
        private static bool _installed;
        private static bool _npcInstalled;
        private static bool _conversationInstalled;

        public static void Install(SubModule owner)
        {
            if (_installed || owner == null || !SubModule.IsClientHost) return;
            // Exact managed contract only: never PatchAll, transpile gameplay,
            // replace a menu, or scan arbitrary assemblies for a similarly named method.
            MethodInfo target = typeof(MissionGauntletSingleplayerEscapeMenu).GetMethod(
                "GetEscapeMenuItems", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            if (target == null || target.ReturnType != typeof(List<EscapeMenuItemVM>) || target.IsStatic)
                throw new InvalidOperationException("The singleplayer Esc menu contract is unsupported.");
            _harmony = new Harmony(PatchId);
            try
            {
                _harmony.Patch(target, postfix: new HarmonyMethod(typeof(GameDirectorFramework), nameof(AppendDirectorEntry)));
                _npcInstalled = GameDirectorScenarioNpcHook.Install(_harmony);
                _conversationInstalled = GameDirectorConversationGuard.Install(_harmony);
                _extender = UIExtender.Create("BannerlordAnimationRender");
                // Register only our two declared UI extensions, not every type from this DLL.
                _extender.Register(new[] { typeof(GameDirectorEscapeMixin), typeof(GameDirectorEscapeHintPatch) });
                _extender.Enable();
                _installed = true;
                InitializeServices(owner);
                SubModule.Log("Four-framework director integration installed; managed Esc target=" + target.DeclaringType.FullName + "." + target.Name);
            }
            catch
            {
                Uninstall();
                throw;
            }
        }

        public static void InitializeServices(SubModule owner)
        {
            if (!_installed || owner == null) return;
            if (!_npcInstalled) _npcInstalled = GameDirectorScenarioNpcHook.Install(_harmony);
            if (!_conversationInstalled) _conversationInstalled = GameDirectorConversationGuard.Install(_harmony);
            // ButterLib creates its permanent provider before the initial screen.
            // OnSubModuleLoad may be earlier; retry once from that lifecycle callback.
            if (_logger == null)
            {
                IServiceProvider provider = owner.GetServiceProvider();
                var factory = provider == null ? null : provider.GetService(typeof(ILoggerFactory)) as ILoggerFactory;
                if (factory != null) _logger = factory.CreateLogger("BannerlordAnimationRender.Director");
            }
            if (_openHotKey == null)
            {
                ButterHotKeyManager manager = ButterHotKeyManager.CreateWithOwnCategory(HotKeyCategoryId, "导演模式");
                if (manager != null)
                {
                    DirectorOpenHotKey hotKey = manager.Add(new DirectorOpenHotKey());
                    try { manager.Build(); }
                    catch { hotKey.IsEnabled = false; throw; }
                    _openHotKey = hotKey;
                }
            }
            else _openHotKey.IsEnabled = true;
        }

        public static GameKeyContext GetHotKeyCategory()
        {
            return _openHotKey == null ? null : NativeHotKeyManager.GetCategory(HotKeyCategoryId);
        }

        public static bool IsOpenKeyPressed(IInputContext input)
        {
            return _installed && input != null && input.IsHotKeyPressed<DirectorOpenHotKey>();
        }

        // True means handled, including a deliberately disabled diagnostic setting.
        // False asks SubModule to use its existing file logger without recursing here.
        public static bool TryLog(string message)
        {
            if (!_installed || _logger == null) return false;
            try
            {
                if (GameDirectorDefaults.Read().DiagnosticLogging)
                    _logger.LogInformation("{DirectorMessage}", message);
                return true;
            }
            catch { return false; }
        }

        public static void Uninstall()
        {
            _installed = false;
            _npcInstalled = false;
            _conversationInstalled = false;
            if (_openHotKey != null) _openHotKey.IsEnabled = false;
            // ButterLib's public manager has no unregister API. Keep the disabled
            // object until process exit; do not edit its private global collection.
            try { if (_extender != null) _extender.Deregister(); }
            finally
            {
                _extender = null;
                if (_harmony != null) _harmony.UnpatchAll(PatchId);
                _harmony = null;
                _logger = null;
            }
        }

        private static void AppendDirectorEntry(MissionGauntletSingleplayerEscapeMenu __instance,
            List<EscapeMenuItemVM> __result)
        {
            try
            {
                Mission mission = __instance == null ? null : __instance.Mission;
                if (!_installed || GameNetwork.IsMultiplayer || mission == null || __result == null ||
                    !ReferenceEquals(Mission.Current, mission) || !GameDirectorDefaults.Read().EnableMissionEntry) return;
                if (__result.Any(item => item is GameDirectorEscapeMenuItem)) return;
                __result.Insert(Math.Min(1, __result.Count), new GameDirectorEscapeMenuItem(mission));
            }
            catch (Exception error) { SubModule.Log("Director Esc refresh failed; original items retained: " + error); }
        }
    }

    public sealed class DirectorOpenHotKey : HotKeyBase
    {
        public DirectorOpenHotKey() : base("OpenDirector", "打开导演模式", "在当前单人场景打开导演面板。", InputKey.F10, "")
        {
            Predicate = () => !GameNetwork.IsMultiplayer && Mission.Current != null;
        }
    }

    // Type identity is our deduplication marker; no game-private identifier field.
    public sealed class GameDirectorEscapeMenuItem : EscapeMenuItemVM
    {
        public GameDirectorEscapeMenuItem(Mission mission) : base(new TextObject("导演模式"),
            ignored => GameDirectorEntry.OpenInExistingMission(mission), mission,
            () => new Tuple<bool, TextObject>(mission == null || !ReferenceEquals(Mission.Current, mission) || GameNetwork.IsMultiplayer,
                new TextObject("当前单人场景已结束。")), false) { }
    }
}
