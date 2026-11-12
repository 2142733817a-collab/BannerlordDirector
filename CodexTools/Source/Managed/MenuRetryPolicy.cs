namespace BannerlordAnimationRender
{
    internal static class MenuRetryPolicy
    {
        // A queued request is not an installed menu. Once it has failed, allow
        // an explicit retry without recreating an active panel or pending job.
        internal static bool ShouldInitialize(bool editor, bool nativeActive,
            bool accepting, bool configured, int status)
        {
            return editor && nativeActive && accepting
                && !(configured && (status == 1 || status == 2));
        }
    }
}
