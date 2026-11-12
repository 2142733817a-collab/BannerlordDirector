using System.Threading;
internal static class GameDirectorRecordingSlowFixture
{
    // Isolated test helper, never installed: deliberately does not consume stdin.
    private static void Main() { Thread.Sleep(30000); }
}
