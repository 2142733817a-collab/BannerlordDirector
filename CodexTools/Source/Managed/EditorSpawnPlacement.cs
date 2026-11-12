using System;

namespace BannerlordAnimationRender
{
    // Pure placement math; item scaling/tilt must not scale or tilt a new actor.
    internal static class EditorSpawnPlacement
    {
        internal static float[] Beside(float x, float y, float z, float sideX, float sideY)
        {
            if (!Finite(x) || !Finite(y) || !Finite(z))
                throw new InvalidOperationException("选中对象的位置无效，未创建人物。");
            double length = Math.Sqrt((double)sideX * sideX + (double)sideY * sideY);
            if (!Finite(sideX) || !Finite(sideY) || length < 0.0001)
            { sideX = 1f; sideY = 0f; length = 1.0; }
            float px = x + (float)(sideX / length * 2.0);
            float py = y + (float)(sideY / length * 2.0);
            if (!Finite(px) || !Finite(py))
                throw new InvalidOperationException("选中对象的位置超出支持范围，未创建人物。");
            return new[] { px, py, z };
        }
        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
