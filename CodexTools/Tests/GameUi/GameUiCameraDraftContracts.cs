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
        var legacy = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>("{\"Id\":7,\"Mode\":\"third\",\"ActorId\":1}");
        check(legacy.FollowDistance == 3, "legacy shot without distance keeps its original framing");
        var follow = new GameDirectorCameraDefinition { Id = 7, Mode = "third", ActorId = 1, FollowDistance = 5.5f };
        var followSession = new Session();
        followSession.State.CameraPayload = GameDirectorProjectStorage.Serialize(new[] { follow, new GameDirectorCameraDefinition { Id = 8 } });
        var followVm = new GameDirectorUiVM(followSession, null);
        followVm.StudioCameras[0].ExecuteSelect();
        check(followVm.CameraUsesDistance && followVm.CameraDistanceField.Single().Value == "5.5", "per-shot distance restores on selection");
        check(!legacy.RecordGameAudio && !followVm.RecordGameAudio && followVm.GameAudioCaption.Contains("关闭"), "old plans default to video only");
        followVm.ExecuteToggleGameAudio();
        check(followVm.RecordGameAudio && followVm.GameAudioCaption.Contains("开启"), "game audio toggle follows selected shot");
        followVm.CameraDistanceField[0].Value = "7.5";
        followVm.StudioCameras[1].ExecuteSelect();
        check(!followVm.RecordGameAudio, "game audio setting is isolated to one shot");
        followVm.StudioCameras[0].ExecuteSelect(); followVm.ExecuteUpdateCamera();
        check(followVm.RecordGameAudio && GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(followSession.Last.StudioPayload).RecordGameAudio,
            "returning to a shot restores and saves the game audio draft");
        check(GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(followSession.Last.StudioPayload).FollowDistance == 7.5f,
            "switching shots preserves unsaved independent follow distances");
        foreach (float invalid in new[] { 0, .49f, 12.1f, float.NaN, float.PositiveInfinity })
        {
            follow.FollowDistance = invalid;
            bool rejected = false;
            try { follow.Validate(); } catch (ArgumentException) { rejected = true; }
            check(rejected, "loaded invalid follow distance rejected: " + invalid);
        }
        var first = new GameDirectorCameraDefinition { Id = 3, Name = "甲镜头", ActorId = 2, Mode = "path", Path = new[] { new[] { 20f, 0f, 2f }, new[] { 30f, 0f, 2f } } };
        var second = new GameDirectorCameraDefinition { Id = 4, Name = "乙镜头", ActorId = 1, Path = null };
        var session = new Session(); session.State.CameraPayload = GameDirectorProjectStorage.Serialize(new[] { first, second });
        var vm = new GameDirectorUiVM(session, null);
        typeof(GameDirectorUiVM).GetProperty("OutputVisible").SetValue(vm, false, null);
        var row = vm.StudioCameras[0]; var triggerControl = vm.TriggerControls[0]; vm.Tick(.5f);
        check(ReferenceEquals(row, vm.StudioCameras[0]) && ReferenceEquals(triggerControl, vm.TriggerControls[0]), "idle polling preserves tappable camera rows and trigger controls");
        check(!vm.HasSelectedCamera && !vm.NoStudioCameras, "existing camera list prompts for an explicit recording target");
        vm.ExecuteDrawRoute(); vm.AddGroundPoint(new[] { 1f, 0f, 0f }); vm.AddGroundPoint(new[] { 2f, 0f, 0f }); vm.ExecuteFinishRoute();
        vm.StudioCameras[0].ExecuteSelect(); vm.ExecuteSave();
        check(vm.HasSelectedCamera && vm.CameraUsesPath && vm.StudioCameras[0].IsSelected && !vm.StudioCameras[1].IsSelected && vm.RecordingTargetSummary.Contains("甲镜头"), "recording target and path controls follow the selected camera immediately");
        check(session.Last.ActorId == 1 && session.Last.Points[0][0] == 1, "Selecting camera preserves actor selection and actor route");
        vm.ExecuteUpdateCamera(); var draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(draft.ActorId == 2 && draft.Path[0][0] == 20, "Selected camera preserves its own follow actor and path");
        vm.CameraFields.First(f => f.Label == "镜头名称").Value = "甲未保存修改";
        vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value = "未输完";
        int count = session.Commands.Count; vm.ExecuteRecordManual(); vm.ExecuteArmAll();
        check(session.Commands.Count == count && vm.Status.Contains("帧率"), "invalid active draft cannot start a recording of the older saved camera");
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
        vm.StudioCameras[1].ExecuteSelect(); vm.ExecuteRecordManual();
        check(session.Last.CameraId == 4 && session.Last.StudioPayload == null, "unchanged camera starts directly, including when waiting for a manual trigger");
        vm.RecordingTimeField[0].Value = "-"; vm.RecordingProximityFields[0].Value = "unfinished";
        vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value = "24";
        vm.CameraFields.First(f => f.Label.StartsWith("镜头路线完整时长")).Value = "unfinished";
        vm.ExecuteRecordManual(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(session.Last.Op == "studio_record_manual" && session.Last.CameraId == 4 && draft.Fps == 24, "record uses edited active settings in a single command and ignores hidden trigger and path fields");
        vm.TriggerControls[0].ExecuteSelect(); vm.RecordingTimeField[0].Value = "7";
        vm.ExecuteArmAll(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(vm.RecordingUsesTime && !vm.RecordingUsesProximity && session.Last.Op == "studio_arm_all" && draft.Trigger == "delay" && draft.Delay == 7, "arming the selected camera applies its current trigger draft");
        vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value = "-";
        vm.RouteTriggerActorControls[0].ExecuteSelect(); vm.Choices[1].ExecuteSelect();
        vm.RouteProximityFields.First(f => f.Label.Contains("半径")).Value = "9";
        vm.ExecuteAddWalkingStep(); vm.ExecuteArmRoute(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(vm.RouteUsesProximity && vm.RecordingUsesTime && session.Last.Op == "studio_route_prepare" && draft.TriggerActorId == 2 && draft.TriggerRadius == 9, "route trigger has independent visibility, actor, values and validation");
        vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value = "24";
        vm.ExecuteAddCamera(); draft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        check(draft.Name != second.Name && draft.Position == null && draft.Target == null, "adding from a selected camera defaults to a fresh name and current viewpoint");
        draft.Id = 6; session.State.CameraCreationRevision++; session.State.LastCreatedCameraId = draft.Id;
        session.State.CameraPayload = GameDirectorProjectStorage.Serialize(new[] { first, second, draft }); vm.Tick(.5f);
        check(vm.StudioCameras[2].IsSelected && vm.StudioCameras.Count(c => c.IsSelected) == 1 && vm.RecordingTargetSummary.Contains(draft.Name), "runtime acknowledges the created ID and selects exactly that camera");
        session.State.CameraPayload = GameDirectorProjectStorage.Serialize(new[] { first, second }); vm.Tick(.5f); count = session.Commands.Count; vm.ExecuteRecordManual();
        check(!vm.HasSelectedCamera && session.Commands.Count == count, "removing selected camera clears recording target without silently choosing another");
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
