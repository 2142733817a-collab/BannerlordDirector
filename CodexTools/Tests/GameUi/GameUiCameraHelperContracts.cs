using System;
using System.Linq;
using BannerlordAnimationRender;
internal static class GameUiCameraHelperContracts
{
    private sealed class Session : IGameDirectorUiSession
    {
        internal GameDirectorState State = new GameDirectorState { Actors = new GameDirectorActorInfo[0], CatalogState = "ready" };
        public GameDirectorState ReadState() { return State; }
        public GameDirectorResourcePage ReadResources(string kind,int offset,int limit,string search,int actorId) { return new GameDirectorResourcePage {State="ready",Items=new DirectorResourceInfo[0]}; }
        public string Enqueue(GameDirectorCommand c) {return "queued";}
    }
    internal static void Verify(Action<bool,string> check)
    {
        var session=new Session(); var vm=new GameDirectorUiVM(session,null);
        typeof(GameDirectorUiVM).GetProperty("OutputVisible").SetValue(vm,false,null);
        var shot=new GameDirectorCameraHelperSnapshot {Id=1,Name="测试镜头",Origin=new[]{0f,10f,0f},Forward=new[]{0f,1f,0f},Right=new[]{1f,0f,0f},Up=new[]{0f,0f,1f},VerticalFov=60,Width=1280,Height=720};
        var shots=new[]{shot};float[] eye={0f,0f,0f},forward={0f,1f,0f};
        Func<float[],float[]> project=p=>new[]{400+p[0]*8,300-p[2]*8,p[1]};
        Action refresh=()=>vm.RefreshCameraHelpers(shots,project,800,600,1,eye,forward);
        refresh();
        check(vm.CameraHelpers.Count>12&&vm.CameraHelpers.Any(p=>p.IsPoint&&p.Label.Contains("测试镜头")&&p.Label.Contains("60°")),"Saved camera renders labeled body and FOV wireframe in scene overlay");
        check(vm.CameraHelpers.All(p=>p.X>=0&&p.Y>=0&&p.Width>0&&p.Height>0),"Camera helper geometry is clipped and finite inside target viewport");
        var original=vm.CameraHelpers[0];float oldWidth=original.Width;
        vm.RefreshCameraHelpers(shots,project,800,600,.5f,eye,forward);
        check(object.ReferenceEquals(original,vm.CameraHelpers[0])&&Math.Abs(vm.CameraHelpers[0].Width-oldWidth*.5f)<.01,"Camera helper widgets reused while DPI scales line geometry");
        check(vm.CameraHelpers.Where(p=>p.IsPoint).All(p=>p.Width==240&&p.Height==24),"Camera name labels retain bounded UI dimensions at high DPI");
        foreach(string modal in new[]{"OutputVisible","PickerVisible","CharacterComposerVisible"}) {
            typeof(GameDirectorUiVM).GetProperty(modal).SetValue(vm,true,null); refresh();check(vm.CameraHelpers.Count==0,"Camera helpers hidden behind modal "+modal);
            typeof(GameDirectorUiVM).GetProperty(modal).SetValue(vm,false,null);
        }
        session.State.RecordingActive=true;vm.Tick(.5f);refresh();check(vm.CameraHelpers.Count==0,"Recording mode hides camera helper HUD");
        session.State.RecordingActive=false;vm.Tick(.5f);refresh();check(vm.CameraHelpers.Count>0,"Camera helpers return when recording stops");
        vm.RefreshCameraHelpers(new GameDirectorCameraHelperSnapshot[0],project,800,600,1,eye,forward);check(vm.CameraHelpers.Count==0,"Deleting cameras removes stale helper geometry");
        shot.Origin=new[]{0f,-30f,0f};refresh();check(vm.CameraHelpers.Count==0,"Cameras fully behind viewer do not draw mirrored geometry");
        shot.Origin=new[]{0f,10f,0f};refresh();vm.ClearCameraHelpers();check(vm.CameraHelpers.Count==0,"Closing panel can clear all camera helpers");
        vm.RefreshCameraHelpers(shots,project,float.NaN,600,1,eye,forward);check(vm.CameraHelpers.Count==0,"Invalid viewport clears camera helpers");
        check(vm.CameraHelperHint.Contains("10 米")&&vm.CameraHelperHint.Contains("不表示遮挡"),"Camera helper UI distinguishes angle/aspect diagram from visibility and far distance");
    }
}
