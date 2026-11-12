namespace BannerlordAnimationRender
{
    internal static class GameDirectorRecordingLifecycle
    {
        // A queued native PNG still owns a texture reference. Treat draining
        // exactly like capture when deciding whether editing/rearming is safe.
        internal static bool IsBusy(string state)
        {
            return state == "preparing" || state == "recording" || state == "draining" || state == "finishing";
        }
    }
}
