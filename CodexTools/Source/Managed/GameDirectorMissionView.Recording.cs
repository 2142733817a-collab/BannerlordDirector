using System;
using System.Collections.Generic;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using RawInput = TaleWorlds.InputSystem.Input;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorMissionView
    {
        private readonly Dictionary<Widget, bool> _recordingHiddenRoots = new Dictionary<Widget, bool>();
        private bool _recordingUiHidden;
        private bool HandleRecordingPresentation(float dt)
        {
            if (_runtime == null || !_runtime.RecordingPresentationActive)
            {
                RestoreRecordingPresentation(); return false;
            }
            try
            {
                CancelGizmoCapture(true); _cameraDragging = false;
                if (_vm != null) { _vm.ClearGizmoOverlay(); _vm.ClearRouteOverlay(); _vm.ClearCameraHelpers(); _vm.ClearSelectedActorOverlay(); }
                // Preserve each root's own visibility; do not remove, deactivate,
                // rebuild or pause any native Mission view or scene behavior.
                foreach (var layer in MissionScreen.Layers)
                {
                    var gauntlet = layer as GauntletLayer;
                    var root = gauntlet == null || gauntlet.UIContext == null ? null : gauntlet.UIContext.EventManager.Root;
                    if (root == null) continue;
                    if (!_recordingHiddenRoots.ContainsKey(root)) _recordingHiddenRoots.Add(root, root.IsVisible);
                    root.IsVisible = false;
                }
                _recordingUiHidden = true;
                if (_layer != null) _layer.InputRestrictions.SetInputRestrictions(false, InputUsageMask.All);
                _runtime.ApplyCamera(MissionScreen, dt, Vec2.Zero, Vec3.Zero);
                _runtime.RecordingPresentationReady();
                if (RawInput.IsKeyReleased(InputKey.F9) || RawInput.IsKeyReleased(InputKey.Escape))
                {
                    _runtime.StopWindowRecording(); _ignoreNativeEscapeThisFrame = true;
                }
                return true;
            }
            catch (Exception error)
            {
                _runtime.StopWindowRecording(); RestoreRecordingPresentation();
                if (_vm != null) _vm.ShowError("录像画面准备失败：" + error.Message);
                SubModule.Log("Recording presentation failed: " + error); return true;
            }
        }
        private void RestoreRecordingPresentation()
        {
            if (!_recordingUiHidden && _recordingHiddenRoots.Count == 0) return;
            foreach (var saved in _recordingHiddenRoots) saved.Key.IsVisible = saved.Value;
            _recordingHiddenRoots.Clear(); _recordingUiHidden = false;
            if (_layer != null) _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
        }
    }
}
