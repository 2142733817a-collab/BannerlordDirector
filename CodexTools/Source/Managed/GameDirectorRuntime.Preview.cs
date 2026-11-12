using System;
using System.Linq;
using System.Diagnostics;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private Camera _studioEditorCameraSnapshot;
        private MatrixFrame _studioEditorFrame;
        private int _studioPreviewCameraId;
        private GameDirectorCameraBank _studioPreviewBank;
        private GameDirectorCameraDefinition _studioPreviewDefinition;
        private readonly Stopwatch _studioPreviewClock = new Stopwatch();
        public bool IsStudioCameraPreviewActive { get { return _studioPreviewCameraId > 0; } }
        public int StudioPreviewWidth { get; private set; }
        public int StudioPreviewHeight { get; private set; }
        private void BeginStudioCameraPreview(int id)
        {
            if (_ownCamera == null) throw new InvalidOperationException("导演视角尚未准备好，请稍后预览。");
            var definition = CameraBank.Definitions.FirstOrDefault(d => d.Id == id);
            if (definition == null) throw new ArgumentException("请先选择录像镜头。");
            // Resolve the frame before changing state: a missing followed actor
            // cannot leave the editor trapped in an invalid preview.
            CameraBank.GetPreviewFrame(id);
            _pendingPlacement = null; _battlePlacement = null; _placementOptions = null; _transformActorId = 0;
            if (!IsStudioCameraPreviewActive)
            {
                _studioEditorCameraSnapshot = Camera.CreateCamera();
                _studioEditorCameraSnapshot.FillParametersFrom(_ownCamera); _studioEditorFrame = _ownCamera.Frame;
            }
            _studioPreviewCameraId = id; _studioPreviewBank = _cameraBank; _studioPreviewDefinition = definition;
            _studioPreviewClock.Restart(); StudioPreviewWidth = definition.Width; StudioPreviewHeight = definition.Height;
            if (TryApplyStudioCameraPreview()) _status = "镜头预览：" + definition.Name + " · " + definition.Width + "×" + definition.Height + " · 垂直视角 " + definition.Fov + "°；Esc 返回编辑视角。";
        }
        private bool TryApplyStudioCameraPreview()
        {
            if (!IsStudioCameraPreviewActive || _ownCamera == null) return false;
            try
            {
                var definition = _studioPreviewDefinition;
                if (definition == null || !ReferenceEquals(_studioPreviewBank, _cameraBank)) { EndStudioCameraPreview(); return false; }
                StudioPreviewWidth = definition.Width; StudioPreviewHeight = definition.Height;
                float screenAspect = Screen.AspectRatio;
                _ownCamera.SetFovVertical((float)GameDirectorPreviewMath.VerticalFovRadians(definition.Fov, definition.Width / (double)definition.Height, screenAspect), screenAspect, .05f, 2000);
                _ownCamera.Frame = CameraBank.GetPreviewFrame(_studioPreviewCameraId, _studioPreviewClock.Elapsed.TotalSeconds); return true;
            }
            catch (Exception error) { EndStudioCameraPreview(); _status = "镜头预览已退出：" + error.Message; return false; }
        }
        public void EndStudioCameraPreview()
        {
            AssertThread(); if (!IsStudioCameraPreviewActive && _studioEditorCameraSnapshot == null) return;
            _studioPreviewCameraId = 0; _studioPreviewClock.Stop(); StudioPreviewWidth = 0; StudioPreviewHeight = 0;
            _studioPreviewBank = null; _studioPreviewDefinition = null;
            var saved = _studioEditorCameraSnapshot; _studioEditorCameraSnapshot = null;
            try { if (_ownCamera != null && saved != null) { _ownCamera.FillParametersFrom(saved); _ownCamera.Frame = _studioEditorFrame; } }
            finally { if (saved != null) saved.ReleaseCamera(); }
            _status = "已退出镜头预览，恢复编辑视角。";
        }
    }
}
