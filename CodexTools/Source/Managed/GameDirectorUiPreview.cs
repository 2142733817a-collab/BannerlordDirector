using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        [DataSourceProperty] public MBBindingList<GameDirectorRouteOverlayVM> PreviewBars { get; private set; } = new MBBindingList<GameDirectorRouteOverlayVM>();
        [DataSourceProperty] public bool CameraPreviewActive { get; private set; }
        public void RefreshCameraPreviewOverlay(bool active, int outputWidth, int outputHeight, float width, float height, float inverseScale)
        {
            if (CameraPreviewActive != active)
            {
                CameraPreviewActive = active;
                OnPropertyChanged("CameraPreviewActive"); NotifySceneTool();
            }
            if (!active || outputWidth <= 0 || outputHeight <= 0 || !FinitePositive(width) || !FinitePositive(height) || !FinitePositive(inverseScale)) { if (PreviewBars.Count != 0) PreviewBars.Clear(); return; }
            var fit = GameDirectorPreviewMath.Fit(outputWidth / (double)outputHeight, width / height);
            float x = (float)fit[0] * width * inverseScale, y = (float)fit[1] * height * inverseScale;
            float w = width * inverseScale, h = height * inverseScale;
            while (PreviewBars.Count < 4) PreviewBars.Add(new GameDirectorRouteOverlayVM());
            PreviewBars[0].Update(0, 0, x, h, 0, ""); PreviewBars[1].Update(w - x, 0, x, h, 0, "");
            PreviewBars[2].Update(x, 0, w - 2 * x, y, 0, ""); PreviewBars[3].Update(x, h - y, w - 2 * x, y, 0, "");
        }
    }
}
