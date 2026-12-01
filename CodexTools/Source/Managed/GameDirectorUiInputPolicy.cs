using System;

namespace BannerlordAnimationRender
{
    public struct GameDirectorUiHitState
    {
        public float Left, Top, Right, Bottom;
        public bool Visible, Enabled, AcceptsEvents, PassesEventsToChildren;
        public int ChildCount;
    }

    public static class GameDirectorUiInputPolicy
    {
        public static bool CaptureCamera(bool captured, bool rightDown, bool rightPressed, bool viewportBlocked, bool editingText, bool insideScene, bool overUi)
        {
            return rightDown && !viewportBlocked && !editingText && (captured || rightPressed && insideScene && !overUi);
        }

        // Native layer.HitTest checks actual widget bounds. The scene viewport
        // must not reserve an old fixed sidebar percentage across resolutions.
        public static bool AllowsGroundInput(float x, float y, bool pickerOpen, bool editingText)
        {
            return !pickerOpen && !editingText && x >= 0 && x <= 1 && y >= 0 && y <= 1;
        }
        // Mirror the native event dispatcher's ancestor clipping, rather than
        // EventManager.HitTest's unbounded AnyWidgetsAt traversal. Scroll items
        // outside their visible panel must not block the exposed scene.
        public static bool BlocksSceneInput<T>(T node, float x, float y,
            Func<T, GameDirectorUiHitState> read, Func<T, int, T> childAt) where T : class
        {
            if (node == null || read == null || childAt == null) return false;
            GameDirectorUiHitState state = read(node);
            if (!state.Visible || !state.Enabled || state.Right <= state.Left || state.Bottom <= state.Top ||
                !(x >= state.Left && x < state.Right && y >= state.Top && y < state.Bottom)) return false;
            if (state.AcceptsEvents) return true;
            if (state.PassesEventsToChildren)
                for (int i = state.ChildCount - 1; i >= 0; i--)
                    if (BlocksSceneInput(childAt(node, i), x, y, read, childAt)) return true;
            return false;
        }
    }
}
