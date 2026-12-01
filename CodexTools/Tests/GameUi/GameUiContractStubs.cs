// Compile-only peers: no native session, game or mission is created by this probe.
// The full production build verifies these calls against the actual runtime.
using System;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
namespace BannerlordAnimationRender
{
    internal static class SubModule
    {
        internal static void Log(string message) { }
    }
    public sealed class GameDirectorRuntime : IGameDirectorCharacterEditor
    {
        public static GameDirectorRuntime For(Mission mission) { throw new NotSupportedException("Offline UI contract probe"); }
        public GameDirectorState ReadState() { throw new NotSupportedException(); }
        public GameDirectorResourcePage ReadResources(string kind, int offset, int limit, string search = null, int actorId = 0) { throw new NotSupportedException(); }
        public string Enqueue(GameDirectorCommand command) { throw new NotSupportedException(); }
        public bool TryReadGroundPosition(MissionScreen screen, Vec2 normalized, out float[] position) { position = null; throw new NotSupportedException(); }
        public void TryGroundClick(MissionScreen screen, Vec2 normalized) { throw new NotSupportedException(); }
        public void ApplyCamera(MissionScreen screen, float dt, Vec2 look, Vec3 movement) { throw new NotSupportedException(); }
        public void SuspendDirector(MissionScreen screen) { throw new NotSupportedException(); }
        public float[][] ReadSelectedActorMarker() { return null; }
        public bool HasPendingSceneTool { get { return false; } }
        internal bool AwaitingGroundPlacement { get { return false; } }
        public GameDirectorGizmoTarget ReadGizmoTarget() { throw new NotSupportedException(); }
        public bool IsGizmoDragging { get { return false; } }
        public void BeginGizmoDrag(int actorId) { throw new NotSupportedException(); }
        public void PreviewGizmoDrag(float[] position, float yaw) { throw new NotSupportedException(); }
        public void CommitGizmoDrag() { throw new NotSupportedException(); }
        public void CancelGizmoDrag() { throw new NotSupportedException(); }
        public void CancelSceneTool() { throw new NotSupportedException(); }
        public bool IsStudioCameraPreviewActive { get { return false; } }
        public int StudioPreviewWidth { get { return 1280; } }
        public int StudioPreviewHeight { get { return 720; } }
        public void EndStudioCameraPreview() { throw new NotSupportedException(); }
        public bool RecordingPresentationActive { get { return false; } }
        public void PumpStoppedWindowRecording() { throw new NotSupportedException(); }
        public void StopWindowRecording() { throw new NotSupportedException(); }
        public void RecordingPresentationReady() { throw new NotSupportedException(); }
        public void RenderStudio(float dt) { throw new NotSupportedException(); }
        public GameDirectorCameraHelperSnapshot[] ReadCameraHelpers() { throw new NotSupportedException(); }
        public TaleWorlds.Core.ViewModelCollection.CharacterViewModel CreateCharacterPreview(string id, string[] equipment, GameDirectorCharacterAppearance appearance, out GameDirectorCharacterAppearance resolved) { resolved = null; throw new NotSupportedException(); }
        public void EditCharacterFace(string id, string[] equipment, GameDirectorCharacterAppearance appearance, Action<GameDirectorCharacterAppearance> completed) { throw new NotSupportedException(); }
    }
    public static class GameDirectorEntry
    {
        public static string[] GetSceneNames() { throw new NotSupportedException(); }
        public static void StartStandaloneScene(string name) { throw new NotSupportedException(); }
        public static void StartStandaloneScene(GameDirectorScenarioOptions options) { throw new NotSupportedException(); }
    }
    public static class GameDirectorScenarioCatalog
    {
        public static GameDirectorScenarioDescriptor Classify(string name) { return new GameDirectorScenarioDescriptor { SceneName = name, SupportsWallLevels = name.StartsWith("town_", StringComparison.Ordinal) || name.StartsWith("castle_", StringComparison.Ordinal), Kind = name.StartsWith("battle_terrain_", StringComparison.Ordinal) ? "battle" : name.StartsWith("town_", StringComparison.Ordinal) ? "town" : name.StartsWith("castle_", StringComparison.Ordinal) ? "castle" : name.StartsWith("village_", StringComparison.Ordinal) ? "village" : "scene" }; }
    }
    public static class GameDirectorFramework
    {
        public static TaleWorlds.InputSystem.GameKeyContext GetHotKeyCategory() { throw new NotSupportedException(); }
        public static bool IsOpenKeyPressed(TaleWorlds.InputSystem.IInputContext input) { throw new NotSupportedException(); }
    }
    public static class GameDirectorDefaults
    {
        public static GameDirectorDefaultValues Read() { return GameDirectorSettingsPolicy.Normalize(new GameDirectorDefaultValues()); }
    }
}
