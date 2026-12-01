using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using BannerlordAnimationRender;

internal static class GameUiEditingContracts
{
    private sealed class Session : IGameDirectorUiSession
    {
        public readonly List<GameDirectorCommand> Commands=new List<GameDirectorCommand>();
        public readonly GameDirectorState State=new GameDirectorState { SelectedActorId=1, CatalogState="ready", Actors=new[]{new GameDirectorActorInfo{Id=1,Owned=true,Position=new float[]{1,2,3},Yaw=45}} };
        public GameDirectorState ReadState(){return State;}
        public GameDirectorResourcePage ReadResources(string kind,int offset,int limit,string search,int actorId){return new GameDirectorResourcePage{State="ready"};}
        public string Enqueue(GameDirectorCommand c){Commands.Add(c.Copy());return "queued";}
    }
    public static void Verify(Action<bool,string> check)
    {
        var serializer=new DataContractJsonSerializer(typeof(GameDirectorActorInfo));
        using(var stream=new MemoryStream())
        {
            serializer.WriteObject(stream,new GameDirectorActorInfo{Id=7,Position=new float[]{4,5,6},Yaw=127.5f,Owned=true});stream.Position=0;
            var restored=(GameDirectorActorInfo)serializer.ReadObject(stream);check(restored.Yaw==127.5f && restored.Position[2]==6 && restored.Owned,"authored heading and position survive plan actor serialization");
        }
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes("{\"Id\":7,\"Position\":[1,2,3]}")))
        {var legacy=(GameDirectorActorInfo)serializer.ReadObject(stream);check(legacy.Yaw==90,"older plans without heading retain their previous north-facing spawn direction");}
        var s=new Session();var vm=new GameDirectorUiVM(s,null);vm.RefreshActorEditing();
        check(vm.CanTransformSelectedActor && vm.ActorPositionX=="1" && vm.ActorYaw=="45","owned actor transform fields reflect selected snapshot");
        vm.ActorPositionX="10";vm.ActorYaw="90";vm.ExecuteApplyActorTransform();
        check(s.Commands.Last().Op=="transform_actor" && s.Commands.Last().Position[0]==10 && s.Commands.Last().ActorYaw==90,"numeric transform queues isolated command");
        int before=s.Commands.Count;vm.ActorYaw="NaN";vm.ExecuteApplyActorTransform();check(s.Commands.Count==before,"nonfinite numeric transform is rejected");
        vm.ExecuteDrawRoute();vm.AddGroundPoint(new float[]{1,1,0});vm.AddGroundPoint(new float[]{2,2,0});vm.ExecuteFinishRoute();
        vm.ExecuteDrawCameraRoute();vm.AddGroundPoint(new float[]{9,9,0});vm.AddGroundPoint(new float[]{8,8,0});vm.ExecuteFinishRoute();vm.ExecuteSave();
        check(s.Commands.Last().Points[0][0]==1,"camera drawing does not overwrite actor route draft");
        vm.ExecuteDrawRoute();vm.AddGroundPoint(new float[]{3,3,0});vm.PreparePlacementTool();vm.ExecuteSave();
        check(!vm.DrawingRoute && s.Commands.Last().Points[0][0]==1,"placement cancels incomplete drawing and restores previous actor route");
        vm.ExecuteBeginMoveActor();check(s.Commands[s.Commands.Count-2].Op=="cancel_tool" && s.Commands.Last().Op=="begin_move_actor","move tool cancels previous placement first");
        string confirmedDirectory=GameDirectorProjectStorage.VideoDirectory;bool outputWasConfirmed=GameDirectorProjectStorage.OutputConfirmed;before=s.Commands.Count;vm.ExecuteChangeOutput();vm.OutputDirectory="not-confirmed-folder";vm.ExecuteCancelOutput();check(!vm.OutputVisible && vm.OutputDirectory==GameDirectorProjectStorage.VideoDirectory,"output cancel returns to workspace and restores confirmed folder");
        check(s.Commands.Count==before && GameDirectorProjectStorage.VideoDirectory==confirmedDirectory && GameDirectorProjectStorage.OutputConfirmed==outputWasConfirmed && vm.WorkspaceEnabled,"output cancel performs no runtime command or persistence change and restores workspace input");
        s.State.Actors[0].Owned=false;vm.Tick(.5f);check(!vm.CanTransformSelectedActor,"native scene actors cannot expose authored transform editing");
        vm.ExecuteFocusActor();check(s.Commands.Last().Op=="focus_actor","focus remains available independently of transform permissions");
        vm.RefreshSelectedActorOverlay(new float[]{500,500,10},new float[]{500,300,10},1920,1080,1);check(vm.SelectedActorOverlay.Count==8,"selection marker draws eight non-native corner segments");
        vm.ExecuteChangeOutput();vm.RefreshSelectedActorOverlay(new float[]{500,500,10},new float[]{500,300,10},1920,1080,1);check(vm.SelectedActorOverlay.Count==0,"modal hides selection marker");vm.ExecuteCloseOutput();
        s.State.RecordingActive=true;vm.RefreshSelectedActorOverlay(new float[]{500,500,10},new float[]{500,300,10},1920,1080,1);check(vm.SelectedActorOverlay.Count==0,"recording hides selection marker");
        s.State.RecordingActive=false;vm.RefreshSelectedActorOverlay(new float[]{500,500,-1},new float[]{500,300,10},1920,1080,1);check(vm.SelectedActorOverlay.Count==0,"behind-camera selection projection is hidden");
        s.State.SceneTool=GameDirectorSceneTool.DeployDefender;vm.Tick(.5f);
        check(s.State.Copy().SceneTool==GameDirectorSceneTool.DeployDefender && vm.SceneHint.Contains("防守方") && vm.SceneHint.Contains("Esc") && !vm.SelectToolActive,"active deployment side and exit key survive published state");
        vm.RefreshCameraPreviewOverlay(true,1280,720,1920,1080,1);
        check(vm.CameraPreviewActive && vm.SceneHint.Contains("返回编辑视角"),"camera preview owns the viewport hint and exit button");
        vm.RefreshCameraPreviewOverlay(false,0,0,1920,1080,1);
        check(!vm.CameraPreviewActive && vm.SceneHint.Contains("防守方"),"leaving preview restores the current tool hint");
        vm.ExecuteDrawRoute();vm.AddGroundPoint(new float[]{4,3,0});
        check(vm.SceneHint.Contains("人物路线 1/64") && vm.SceneHint.Contains("Ctrl+Z"),"drawing shows point count and route-specific undo");
        vm.ExecuteUndoRoutePoint();check(vm.SceneHint.Contains("人物路线 0/64"),"route undo refreshes the context hint");
        vm.ExecuteCancelRoute();s.State.SceneTool=GameDirectorSceneTool.RotateActor;vm.Tick(.5f);
        check(vm.RotateToolActive && !vm.SelectToolActive && !vm.MoveToolActive,"toolbar highlights only the active actor tool");
        vm.RefreshCameraPreviewOverlay(true,1280,720,1920,1080,1);
        check(!vm.RotateToolActive && !vm.SelectToolActive && !vm.MoveToolActive,"preview suppresses the previous actor tool highlight");
    }
}
