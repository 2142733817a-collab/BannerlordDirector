using System;
using System.Diagnostics;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private Camera _recordEditorSnapshot;
        private MatrixFrame _recordEditorFrame;
        public bool RecordingPresentationActive { get { return _cameraBank != null && _cameraBank.NeedsPresentation; } }
        public void StopWindowRecording()
        {
            AssertThread(); if (_cameraBank != null) _cameraBank.StopAll(); _studioClock.Stop();
            _status = "录像正在停止；采集结束后恢复编辑界面。";
        }
        public void RecordingPresentationReady()
        {
            AssertThread(); if (!RecordingPresentationActive) return;
            if (_suspended || _ownCamera == null || _recordEditorSnapshot == null || _cameraScreen == null || _cameraScreen.CustomCamera != _ownCamera)
                throw new InvalidOperationException("录像镜头未取得主视角，已停止采集以免录入错误画面。");
            using (var process = Process.GetCurrentProcess())
                _cameraBank.MarkPresentationReady(process.MainWindowHandle, process.Id);
        }
        public void PumpStoppedWindowRecording()
        {
            AssertThread();
            if (_cameraBank == null) return;
            // Never activate a delayed/proximity trigger while another screen owns
            // focus. Only drain an already stopped helper and finish its encoder.
            _studioClock.Stop(); _cameraBank.StopAll(); _cameraBank.RenderTick(); _cameraBank.Tick(0);
            if (!RecordingPresentationActive) { FinishFilm(); RestoreRecordingCamera(); }
        }
        private bool TryApplyRecordingCamera()
        {
            if (!RecordingPresentationActive) { RestoreRecordingCamera(); return false; }
            if (_ownCamera == null) return false;
            if (_recordEditorSnapshot == null)
            {
                // A recording always returns to the editing camera, even if it
                // was started while the user was previewing a saved lens.
                EndStudioCameraPreview();
                _recordEditorSnapshot = Camera.CreateCamera();
                _recordEditorSnapshot.FillParametersFrom(_ownCamera); _recordEditorFrame = _ownCamera.Frame;
            }
            if (_filmCamera != null && _cameraBank.ActiveFilm)
            {
                ApplyFilmCamera(_filmCamera, _cameraBank.FilmTime, Screen.AspectRatio);
                return true;
            }
            var definition = _cameraBank.ActiveDefinition;
            float screenAspect = Screen.AspectRatio;
            _ownCamera.SetFovVertical((float)GameDirectorPreviewMath.VerticalFovRadians(definition.Fov,
                definition.Width / (double)definition.Height, screenAspect), screenAspect, .05f, 2000);
            _ownCamera.Frame = _cameraBank.GetRecordingFrame();
            return true;
        }
        private void RestoreRecordingCamera()
        {
            var snapshot = _recordEditorSnapshot; _recordEditorSnapshot = null;
            if (snapshot == null) return;
            try { if (_ownCamera != null) { _ownCamera.FillParametersFrom(snapshot); _ownCamera.Frame = _recordEditorFrame; } }
            finally { snapshot.ReleaseCamera(); }
        }
        private void ReleaseFinalCameraResources()
        {
            // Mission may already be Over. Release owned cameras without querying
            // scene frames or restoring any deleted scene/agent state.
            var record = _recordEditorSnapshot; _recordEditorSnapshot = null;
            var preview = _studioEditorCameraSnapshot; _studioEditorCameraSnapshot = null;
            var camera = _ownCamera; _ownCamera = null;
            try
            {
                if (_cameraScreen != null && camera != null && _cameraScreen.CustomCamera == camera)
                { _cameraScreen.CustomCamera = _priorCustomCamera; _cameraScreen.AllowInputWithCustomCamera = _priorAllowInput; }
            }
            finally
            {
                _cameraScreen = null; _priorCustomCamera = null; _cameraCaptured = false;
                try { if (record != null) record.ReleaseCamera(); }
                finally { try { if (preview != null) preview.ReleaseCamera(); } finally { if (camera != null) camera.ReleaseCamera(); } }
            }
        }
    }
}
