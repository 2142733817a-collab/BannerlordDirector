using System;

namespace BannerlordAnimationRender
{
    public static class GameDirectorPreviewMath
    {
        // Keep the output frustum inside the fullscreen frustum without scaling
        // either axis independently. The UI masks the extra part of that image.
        public static double VerticalFovRadians(double degrees, double outputAspect, double screenAspect)
        {
            Validate(outputAspect); Validate(screenAspect);
            if (double.IsNaN(degrees) || double.IsInfinity(degrees) || degrees < 10 || degrees > 120) throw new ArgumentOutOfRangeException("degrees");
            double half = degrees * Math.PI / 360;
            return 2 * Math.Atan(Math.Tan(half) * Math.Max(1, outputAspect / screenAspect));
        }
        // Rectangle in normalized screen coordinates: x, y, width, height.
        public static double[] Fit(double outputAspect, double screenAspect)
        {
            Validate(outputAspect); Validate(screenAspect);
            double width = Math.Min(1, outputAspect / screenAspect), height = Math.Min(1, screenAspect / outputAspect);
            return new[] { (1 - width) / 2, (1 - height) / 2, width, height };
        }
        private static void Validate(double value) { if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0) throw new ArgumentOutOfRangeException("aspect"); }
    }
}
