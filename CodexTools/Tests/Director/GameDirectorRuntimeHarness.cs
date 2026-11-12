using System;
using BannerlordAnimationRender;

internal static class GameDirectorRuntimeHarness
{
    private static int _checks;
    private static void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); _checks++; Console.WriteLine("PASS: " + name); }
    private static void Reject(Action action, string name) { try { action(); } catch (ArgumentException) { Check(true, name); return; } throw new Exception("FAIL: " + name); }
    private static GameDirectorCommand Basic() { return new GameDirectorCommand { Op = "spawn_actor", CharacterId = "lord_1_1" }; }
    public static int Main()
    {
        try
        {
            GameDirectorCommand original = Basic(); original.EquipmentIds = new string[9]; original.EquipmentIds[0] = "helmet";
            original.Position = new[] { 1f, 2f, 3f }; original.Points = new[] { new[] { 4f, 5f, 6f } };
            original.Steps = new[] { new DirectorRouteStep { EndPercent = 100, Duration = 2, Animation = "act_stand" } };
            GameDirectorCommand copy = original.Copy();
            Check(!ReferenceEquals(original, copy), "commands own a separate DTO");
            Check(!ReferenceEquals(original.EquipmentIds, copy.EquipmentIds), "equipment array copied");
            Check(!ReferenceEquals(original.Position, copy.Position), "position array copied");
            Check(!ReferenceEquals(original.Points, copy.Points) && !ReferenceEquals(original.Points[0], copy.Points[0]), "waypoint arrays deeply copied");
            Check(!ReferenceEquals(original.Steps, copy.Steps) && !ReferenceEquals(original.Steps[0], copy.Steps[0]), "route steps deeply copied");
            original.EquipmentIds[0] = "changed"; original.Position[0] = 99; original.Points[0][0] = 99; original.Steps[0].Duration = 99;
            Check(copy.EquipmentIds[0] == "helmet" && copy.Position[0] == 1 && copy.Points[0][0] == 4 && copy.Steps[0].Duration == 2, "caller mutation cannot change queued command");
            Check(Basic().Copy().Position == null && Basic().Copy().EquipmentIds == null, "pending placement and original equipment supported");
            var pause = new GameDirectorCommand { Op = "set_time_scale", TimeScale = 0 }; Check(pause.Copy().TimeScale == 0, "zero time request admitted for recoverable pause");
            Reject(() => new GameDirectorCommand { Op = null }.Copy(), "null operation rejected");
            Reject(() => new GameDirectorCommand { Op = "bad\noperation" }.Copy(), "control characters rejected");
            Reject(() => new GameDirectorCommand { Op = "spawn_actor", ActorId = -1 }.Copy(), "negative actor rejected");
            Reject(() => new GameDirectorCommand { Op = "spawn_actor", EquipmentIds = new string[8] }.Copy(), "wrong equipment slot count rejected");
            Reject(() => new GameDirectorCommand { Op = "spawn_actor", Position = new[] { 1f, 2f } }.Copy(), "wrong position dimension rejected");
            Reject(() => new GameDirectorCommand { Op = "spawn_actor", Position = new[] { float.NaN, 2f, 3f } }.Copy(), "NaN coordinate rejected");
            Reject(() => new GameDirectorCommand { Op = "spawn_actor", Points = new float[0][] }.Copy(), "empty explicit waypoint list rejected");
            Reject(() => new GameDirectorCommand { Op = "start_route", Points = new float[65][] }.Copy(), "waypoint count bounded");
            Reject(() => new GameDirectorCommand { Op = "set_time_scale", TimeScale = 2 }.Copy(), "unsupported speedup rejected");
            Reject(() => new GameDirectorCommand { Op = "set_camera", Speed = float.PositiveInfinity }.Copy(), "infinite camera speed rejected");
            Reject(() => new GameDirectorCommand { Op = "play_action", Duration = 0 }.Copy(), "zero duration rejected");
            Reject(() => new GameDirectorCommand { Op = "studio_camera_remove", CameraId = -1 }.Copy(), "negative camera identity refused");
            Reject(() => new GameDirectorCommand { Op = "studio_camera_add", StudioPayload = new string('x',32769) }.Copy(), "unbounded studio payload refused before queue admission");
            var studio = new GameDirectorCommand { Op = "studio_camera_update", CameraId = 4, StudioPayload = "{\"Name\":\"镜头甲\"}" }.Copy();
            Check(studio.CameraId == 4 && studio.StudioPayload.Contains("镜头甲"), "studio command preserves immutable camera and JSON identity");
            var actor = new GameDirectorActorInfo { Id = 7, Position = new[] { 1f, 2f, 3f }, EquipmentIds = new string[9] };
            var state = new GameDirectorState { Actors = new[] { actor }, DraftPlanRevision = "revision", DraftCameraMode = "path", DraftRouteMode = "exact",
                DraftPoints = new[] { new[] { 3f, 4f, 5f } }, DraftSteps = new[] { new DirectorRouteStep { EndPercent = 100, Duration = 4 } } };
            var snapshot = state.Copy();
            Check(!ReferenceEquals(state.Actors, snapshot.Actors) && !ReferenceEquals(actor, snapshot.Actors[0]), "published actors are copied");
            snapshot.Actors[0].Position[0] = 9; snapshot.Actors[0].EquipmentIds[0] = "other";
            Check(state.Actors[0].Position[0] == 1 && state.Actors[0].EquipmentIds[0] == null, "reader cannot mutate owned actor data");
            snapshot.DraftPoints[0][0] = 9; snapshot.DraftSteps[0].Duration = 9;
            Check(state.DraftPoints[0][0] == 3 && state.DraftSteps[0].Duration == 4, "reader cannot mutate plan draft");
            Check(snapshot.DraftCameraMode == "path" && snapshot.DraftRouteMode == "exact" && snapshot.DraftPlanRevision == "revision", "saved camera draft kept separate from active camera");
            state.RecordingActive = true; state.IsStandaloneScenario = true; state.CameraPayload = "[]"; state.ScenarioPayload = "{}"; state.StudioCameras = new[] {"one"}; snapshot = state.Copy(); snapshot.StudioCameras[0] = "other";
            Check(state.StudioCameras[0] == "one" && snapshot.RecordingActive && snapshot.IsStandaloneScenario && snapshot.CameraPayload == "[]" && snapshot.ScenarioPayload == "{}", "recording and scene snapshots preserve flags without exposing mutable arrays");
            var clock = new EditorRouteClock(new[] { new DirectorRouteStep { EndPercent = 50, Duration = 2 }, new DirectorRouteStep { EndPercent = 100, Duration = 3 } });
            Check(clock.Advance(1).Percent == 25, "exact route interpolates by declared duration");
            Check(clock.Advance(1).StepIndex == 1 && clock.Sample.Percent == 50, "clock enters next step at endpoint");
            Check(clock.Advance(3).Completed && clock.Sample.Percent == 100, "clock ends once at final endpoint");
            Check(clock.Advance(100).Percent == 100, "completed route remains stable");
            var catalog = EditorResourceCatalog.From(new[] { new DirectorResourceInfo { Kind = "character", Id = "lord_1_1", Name = "Lord" } });
            var page = catalog.GetPage("character", 0, 64); page[0].Id = "changed";
            Check(catalog.GetPage("character", 0, 1)[0].Id == "lord_1_1", "resource pages own their strings DTO");
            Check(catalog.Count("character", "Lord") == 1, "resource name search works without engine");
            Check(GameDirectorNavSampling.NextPercent(0, 100, 100, true) == 1, "navigation advances approximately one meter forward");
            Check(GameDirectorNavSampling.NextPercent(50, 0, 100, true) == 49, "navigation advances approximately one meter backward");
            Check(GameDirectorNavSampling.NextPercent(50, 50, 100, true) == 50, "navigation supports unchanged endpoint");
            Check(GameDirectorNavSampling.NextPercent(0, 100, 100, false) == 0, "first navigation target is authored path start");
            Check(GameDirectorNavSampling.NextPercent(99.8f, 100, 100, true) == 100, "navigation clamps final short segment");
            Check(GameDirectorNavSampling.NextPercent(10, 50, 0, true) == 50, "zero length route handles stationary target");
            Reject(() => GameDirectorNavSampling.NextPercent(50, 100, float.MaxValue, true), "unrepresentable navigation progress fails closed");
            Reject(() => GameDirectorNavSampling.NextPercent(0, 100, -1, true), "negative route length rejected");
            Check(GameDirectorNavSampling.TargetLimit == 16384, "total navigation target submissions bounded");
            Console.WriteLine("Checks passed: " + _checks); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
