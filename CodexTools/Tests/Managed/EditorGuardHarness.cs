// Compiled together with the production EditorRecordingMissionTester.cs only.
// These inert API stand-ins do not load, create, or execute a Bannerlord game.
namespace TaleWorlds.MountAndBlade
{
    public interface IEditorMissionTester
    {
        void StartMissionForEditor(string mission, string scene, string levels);
        void StartMissionForReplayEditor(string mission, string scene, string levels,
            string file, bool record, float start, float end);
    }

    public sealed class Module
    {
        public static Module CurrentModule = new Module();
        private IEditorMissionTester _editorMissionTester;
        public IEditorMissionTester CurrentTester { get { return _editorMissionTester; } }
        public void SetEditorMissionTester(IEditorMissionTester tester) { _editorMissionTester = tester; }
    }
}

namespace BannerlordAnimationRender
{
    internal static class AnimationRenderMissions
    {
        internal const string MissionName = "AnimationRenderRecord";
        internal const string MenuName = "AnimationRenderRecord[AnimationRenderMissions]";
    }

    internal static class SubModule
    {
        internal static bool IsEditorHost = true;
        internal static bool NativeReady;
        internal static bool RateReady;
        internal static int Checks;
        internal static int Configurations;
        internal static int Refusals;
        internal static bool LastRefusalPreview;
        internal static string LastRefusalReason;
        internal static readonly System.Collections.Generic.List<string> Logs = new System.Collections.Generic.List<string>();
        internal static readonly System.Collections.Generic.List<string> Events = new System.Collections.Generic.List<string>();
        internal static bool CheckRecordingReady(out string reason)
        {
            Checks++;
            Events.Add("check");
            reason = NativeReady ? "ready" : "test: replay manager absent";
            return NativeReady;
        }
        internal static bool PrepareRecording(out string reason)
        {
            if (!CheckRecordingReady(out reason)) return false;
            Configurations++;
            Events.Add("configure");
            reason = RateReady ? "test: 60 fps configured" : "test: recording rate initialization refused";
            return RateReady;
        }
        internal static void ShowRecordingRefusal(string reason, bool preview)
        {
            Refusals++;
            LastRefusalPreview = preview;
            LastRefusalReason = reason;
        }
        internal static void Log(string value) { Logs.Add(value); }
    }
}

namespace BannerlordAnimationRender.Tests
{
    public static class EditorGuardHarness
    {
        private sealed class OriginalTester : TaleWorlds.MountAndBlade.IEditorMissionTester
        {
            internal int GameManagerStarts;
            internal int ReplayStarts;
            internal object[] Arguments;
            public void StartMissionForEditor(string mission, string scene, string levels)
            {
                SubModule.Events.Add("original");
                GameManagerStarts++;
                Arguments = new object[] { mission, scene, levels };
            }
            public void StartMissionForReplayEditor(string mission, string scene, string levels,
                string file, bool record, float start, float end)
            {
                SubModule.Events.Add("replay");
                ReplayStarts++;
                Arguments = new object[] { mission, scene, levels, file, record, start, end };
            }
        }

        private static void Check(bool value, string message, System.Collections.Generic.List<string> passed)
        {
            if (!value) throw new System.InvalidOperationException("FAIL: " + message);
            passed.Add(message);
        }

        public static string[] Run()
        {
            var passed = new System.Collections.Generic.List<string>();
            SubModule.IsEditorHost = true;
            SubModule.NativeReady = false;
            SubModule.RateReady = false;
            SubModule.Checks = SubModule.Configurations = SubModule.Refusals = 0;
            SubModule.LastRefusalPreview = false;
            SubModule.LastRefusalReason = null;
            SubModule.Logs.Clear();
            SubModule.Events.Clear();
            var module = TaleWorlds.MountAndBlade.Module.CurrentModule;
            var original = new OriginalTester();
            module.SetEditorMissionTester(original);
            Check(EditorRecordingMissionTester.TryInstall(), "Production wrapper installs over the original tester", passed);
            var installed = module.CurrentTester;
            Check(EditorRecordingMissionTester.TryInstall() && object.ReferenceEquals(installed, module.CurrentTester),
                "Repeated install retains the same wrapper without nesting", passed);

            SubModule.NativeReady = false;
            installed.StartMissionForEditor(AnimationRenderMissions.MenuName, "temp_mission_scene", "base");
            Check(original.GameManagerStarts == 0 && SubModule.Checks == 1 && SubModule.Refusals == 1,
                "Missing manager refuses own menu before original GameManager dispatch", passed);
            Check(SubModule.Configurations == 0 && string.Join(",", SubModule.Events.ToArray()) == "check",
                "Failed readiness never configures a recorder or dispatches the original tester", passed);
            Check(!SubModule.LastRefusalPreview && SubModule.Logs.Exists(value => value.Contains("original_dispatch=false")),
                "Early refusal announces failure and does not silently preview", passed);
            installed.StartMissionForEditor(AnimationRenderMissions.MissionName, "scene", "level");
            Check(original.GameManagerStarts == 0 && SubModule.Checks == 2,
                "Short own mission name uses the same readiness guard", passed);

            SubModule.NativeReady = true;
            SubModule.RateReady = false;
            SubModule.Events.Clear();
            installed.StartMissionForEditor(AnimationRenderMissions.MenuName, "rate_scene", "rate_levels");
            Check(original.GameManagerStarts == 0 && SubModule.Checks == 3 && SubModule.Configurations == 1
                && SubModule.Refusals == 3 && !SubModule.LastRefusalPreview,
                "Ready manager with refused FPS configuration still prevents GameManager dispatch", passed);
            Check(SubModule.LastRefusalReason == "test: recording rate initialization refused"
                && string.Join(",", SubModule.Events.ToArray()) == "check,configure",
                "FPS refusal keeps its distinct native reason and stops after configuration", passed);

            SubModule.Events.Clear();
            installed.StartMissionForEditor("AnimationRenderRecordExtra", null, "base \" test");
            Check(original.GameManagerStarts == 1 && SubModule.Checks == 3 && SubModule.Configurations == 1
                && string.Join(",", SubModule.Events.ToArray()) == "original"
                && original.Arguments[0].Equals("AnimationRenderRecordExtra")
                && original.Arguments[1] == null && original.Arguments[2].Equals("base \" test"),
                "Unrelated mission bypasses readiness and FPS configuration with exact arguments", passed);

            SubModule.RateReady = true;
            SubModule.Events.Clear();
            installed.StartMissionForEditor(AnimationRenderMissions.MenuName, "scene_a", "level_a");
            Check(original.GameManagerStarts == 2 && SubModule.Checks == 4 && SubModule.Configurations == 2
                && original.Arguments[1].Equals("scene_a")
                && original.Arguments[2].Equals("level_a"), "Ready own mission dispatches exactly once with unchanged arguments", passed);
            Check(string.Join(",", SubModule.Events.ToArray()) == "check,configure,original",
                "Successful start checks readiness then configures FPS before original GameManager dispatch", passed);
            SubModule.Events.Clear();
            installed.StartMissionForReplayEditor("ReplayMission", "replay_scene", "replay_levels", "capture.rec", true, 1.25f, 9.5f);
            Check(original.ReplayStarts == 1 && SubModule.Checks == 4 && SubModule.Configurations == 2
                && string.Join(",", SubModule.Events.ToArray()) == "replay" && original.Arguments[0].Equals("ReplayMission")
                && original.Arguments[1].Equals("replay_scene") && original.Arguments[2].Equals("replay_levels")
                && original.Arguments[3].Equals("capture.rec") && (bool)original.Arguments[4]
                && (float)original.Arguments[5] == 1.25f && (float)original.Arguments[6] == 9.5f,
                "Replay interface preserves every argument without readiness or FPS configuration", passed);

            module.SetEditorMissionTester(null);
            Check(!EditorRecordingMissionTester.TryInstall() && !EditorRecordingMissionTester.IsInstalled,
                "Missing original tester fails visibly without a false installed state", passed);
            module.SetEditorMissionTester(original);
            SubModule.IsEditorHost = false;
            Check(!EditorRecordingMissionTester.TryInstall() && object.ReferenceEquals(module.CurrentTester, original),
                "Ordinary client host never installs an editor wrapper", passed);
            return passed.ToArray();
        }
    }
}
