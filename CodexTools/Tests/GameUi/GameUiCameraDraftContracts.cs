using System;
using System.Collections.Generic;
using System.Linq;
using BannerlordAnimationRender;

internal static class GameUiCameraDraftContracts
{
    private sealed class Session : IGameDirectorUiSession
    {
        internal GameDirectorState State = new GameDirectorState { Actors = new[] { new GameDirectorActorInfo { Id = 1, Name = "人物1" }, new GameDirectorActorInfo { Id = 2, Name = "人物2" } }, SelectedActorId = 1, CatalogState = "ready" };
        internal List<GameDirectorCommand> Commands = new List<GameDirectorCommand>();
        public GameDirectorState ReadState() { return State; }
        public GameDirectorResourcePage ReadResources(string kind, int offset, int limit, string search, int actorId) { return new GameDirectorResourcePage { State = "ready", Items = new DirectorResourceInfo[0] }; }
        public string Enqueue(GameDirectorCommand command) { Commands.Add(command.Copy()); return "queued"; }
        internal GameDirectorCommand Last { get { return Commands.Last(); } }
    }
    internal static void Verify(Action<bool, string> check)
    {
        var first = new GameDirectorCameraDefinition { Id = 3, Name = "甲镜头", ActorId = 2, Mode = "path", Path = new[] { new[] { 20f, 0f, 2f }, new[] { 30f, 0f, 2f } } };
        var second = new GameDirectorCameraDefinition { Id = 4, Name = "乙镜头", ActorId = 1, Path = null };
        var session = new Session(); session.State.CameraPayload = GameDirectorProjectStorage.Serialize(new[] { first, second });
        var vm = new GameDirectorUiVM(session, null);
        typeof(GameDirectorUiVM).GetProperty("OutputVisible").SetValue(vm, false, null);
        vm.ExecuteDrawRoute(); vm.AddGroundPoint(new[] { 1f, 0f, 0f }); vm.AddGroundPoint(new[] { 2f, 0f, 0f }); vm.ExecuteFinishRoute();
        vm.StudioCameras[0].ExecuteSelect(); vm.ExecuteSave();
        check(session.Last.ActorId == 1 && session.Last.Points[0][0] == 1, "Selecting camera preserves actor selection and actor route");
        vm.ExecuteUpdateCamera(); var draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(draft.ActorId == 2 && draft.Path[0][0] == 20, "Selected camera preserves its own follow actor and path");
        vm.CameraFields.First(f => f.Label == "镜头名称").Value = "甲未保存修改";
        vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value = "未输完";
        vm.StudioCameras[1].ExecuteSelect(); vm.ExecuteUpdateCamera(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(draft.Path.Length == 0 && draft.ActorId == 1, "Pathless camera clears prior camera route without actor contamination");
        vm.StudioCameras[0].ExecuteSelect();
        check(vm.CameraFields.First(f => f.Label == "镜头名称").Value == "甲未保存修改" && vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value == "未输完", "Switching cameras restores raw incomplete per-camera fields");
        vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value = "30";
        vm.ExecuteDrawCameraRoute(); vm.AddGroundPoint(new[] { 40f, 0f, 3f }); vm.AddGroundPoint(new[] { 50f, 0f, 3f }); vm.ExecuteFinishRoute();
        vm.ExecuteUpdateCamera(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(draft.Path[0][0] == 40, "Camera drawing writes the camera route");
        vm.ExecuteSave(); check(session.Last.Points[0][0] == 1, "Camera drawing leaves actor save payload unchanged");
        vm.ExecuteDrawCameraRoute(); vm.AddGroundPoint(new[] { 60f, 0f, 3f }); vm.ExecuteCancelRoute(); vm.ExecuteUpdateCamera(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(draft.Path[0][0] == 40, "Camera route cancellation restores its own previous path");
        vm.ExecuteCopyActorRouteToCamera(); vm.ExecuteUpdateCamera(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(draft.Path[0][0] == 1, "Explicit actor route copy populates independent camera buffer");
        vm.ExecuteClearCameraRoute(); vm.ExecuteSave(); check(session.Last.Points.Length == 2, "Clearing camera path cannot erase actor path");
        first.Name = "已载入甲"; first.Path[0][0] = 90; session.State.CameraPayload = GameDirectorProjectStorage.Serialize(new[] { first, second }); vm.Tick(.5f); vm.ExecuteUpdateCamera(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(draft.Name == "已载入甲" && draft.Path[0][0] == 90, "Changed runtime camera definition replaces stale local camera draft after load/update");
        foreach (double screenAspect in new[] { 4.0 / 3, 16.0 / 9, 21.0 / 9, 9.0 / 16 })
        foreach (double outputAspect in new[] { 4.0 / 3, 16.0 / 9, 9.0 / 16 })
        {
            var fit = GameDirectorPreviewMath.Fit(outputAspect, screenAspect);
            double fov = GameDirectorPreviewMath.VerticalFovRadians(60, outputAspect, screenAspect);
            double outputHalf = Math.Tan(Math.PI / 6);
            check(Math.Abs(Math.Tan(fov / 2) * fit[3] - outputHalf) < 1e-10 && Math.Abs(Math.Tan(fov / 2) * screenAspect * fit[2] - outputHalf * outputAspect) < 1e-10, "Letterbox preserves recording frustum at screen/output aspects " + screenAspect + "/" + outputAspect);
        }
        vm.RefreshCameraPreviewOverlay(true, 1920, 1080, 800, 600, 1);
        check(vm.PreviewBars.Count == 4 && Math.Abs(vm.PreviewBars[2].Height - 75) < .01, "4:3 screen receives correct 16:9 top/bottom masks");
        vm.RefreshCameraPreviewOverlay(false, 0, 0, 800, 600, 1); check(vm.PreviewBars.Count == 0, "Leaving preview clears the mask");
    }
}
