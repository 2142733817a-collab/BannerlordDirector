using System;
using System.Reflection;
using TaleWorlds.MountAndBlade;
using Module = TaleWorlds.MountAndBlade.Module;

namespace BannerlordAnimationRender
{
    // Reject before SandBoxEditorMissionTester creates its GameManager. A null
    // Mission returned later from a MissionMethod is not a safe cancellation API.
    internal sealed class EditorRecordingMissionTester : IEditorMissionTester
    {
        private readonly IEditorMissionTester _original;
        private static EditorRecordingMissionTester _installed;
        internal static bool IsInstalled { get { return _installed != null; } }

        internal EditorRecordingMissionTester(IEditorMissionTester original)
        {
            if (original == null) throw new ArgumentNullException("original");
            _original = original;
        }

        internal static bool TryInstall()
        {
            if (!SubModule.IsEditorHost) return false;
            try
            {
                Module module = Module.CurrentModule;
                FieldInfo field = typeof(Module).GetField("_editorMissionTester", BindingFlags.Instance | BindingFlags.NonPublic);
                if (module == null || field == null || field.FieldType != typeof(IEditorMissionTester))
                    throw new InvalidOperationException("Exact Module._editorMissionTester contract is unavailable.");
                var current = field.GetValue(module) as IEditorMissionTester;
                if (current is EditorRecordingMissionTester)
                {
                    _installed = (EditorRecordingMissionTester)current;
                    return true;
                }
                if (current == null) throw new InvalidOperationException("Original editor mission tester has not been installed.");
                var wrapper = new EditorRecordingMissionTester(current);
                module.SetEditorMissionTester(wrapper);
                if (!ReferenceEquals(field.GetValue(module), wrapper))
                    throw new InvalidOperationException("Editor mission tester setter did not retain the wrapper.");
                _installed = wrapper;
                SubModule.Log("Editor recording start guard installed; original_tester=" + current.GetType().FullName);
                return true;
            }
            catch (Exception ex)
            {
                _installed = null;
                SubModule.Log("Editor recording start guard unavailable: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        public void StartMissionForEditor(string missionName, string sceneName, string levels)
        {
            if (IsRecordingMission(missionName))
            {
                string reason;
                if (!SubModule.PrepareRecording(out reason))
                {
                    SubModule.Log("Editor recording start refused before GameManager creation; mission=" + missionName
                        + "; reason=" + reason + "; original_dispatch=false");
                    SubModule.ShowRecordingRefusal(reason, false);
                    return;
                }
                SubModule.Log("Editor recording preflight ready; mission=" + missionName + "; original_dispatch=true");
            }
            _original.StartMissionForEditor(missionName, sceneName, levels);
        }

        public void StartMissionForReplayEditor(string missionName, string sceneName, string levels,
            string fileName, bool record, float startTime, float endTime)
        {
            _original.StartMissionForReplayEditor(missionName, sceneName, levels, fileName, record, startTime, endTime);
        }

        private static bool IsRecordingMission(string name)
        {
            return string.Equals(name, AnimationRenderMissions.MissionName, StringComparison.Ordinal)
                || string.Equals(name, AnimationRenderMissions.MenuName, StringComparison.Ordinal);
        }
    }
}
