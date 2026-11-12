using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using BannerlordAnimationRender;
internal static class GizmoTransactionHarness
{
    private static int _checks;
    private static void Check(bool value,string message){if(!value)throw new Exception(message);_checks++;Console.WriteLine("PASS: "+message);}
    private static bool Reject(Action action){try{action();return false;}catch(ArgumentException){return true;}catch(InvalidOperationException){return true;}}
    public static int Main()
    {
        var history=new GameDirectorEditHistory();var drag=new GameDirectorGizmoTransaction();
        var initial=new GameDirectorTransformSnapshot{ActorId=1,X=10,Y=20,Z=30,Yaw=40,HoldPosition=true};
        drag.Begin(initial);initial.Z=100;Check(drag.Original.Z==30&&drag.Original.HoldPosition,"drag copies original elevated pose and prior gravity hold");
        for(int i=1;i<=30;i++){var p=drag.Current;p.Z=30+i;p.HoldPosition=true;drag.AcceptPreview(p);}
        Check(!history.CanUndo&&drag.Current.Z==60,"thirty preview samples do not enter undo history");
        drag.Commit(history);Check(!drag.Active&&history.CanUndo&&history.Target(false).Z==30&&history.Expected(false).Z==60,"commit creates one complete Z-axis edit");
        history.Commit(false);Check(!history.CanUndo&&history.CanRedo,"one undo consumes the entire drag");
        drag.Commit(history);Check(!history.CanUndo,"duplicate commit cannot create another entry");
        var original=new GameDirectorTransformSnapshot{ActorId=1,Z=80,HoldPosition=true};drag.Begin(original);var next=drag.Current;next.Z=90;drag.AcceptPreview(next);
        var restore=drag.Original;drag.Clear();Check(restore.Z==80&&restore.HoldPosition&&!drag.Active,"cancel restores earlier committed floating pose instead of dropping to ground");
        Check(history.CanRedo,"cancel does not erase redo history");
        drag.Begin(new GameDirectorTransformSnapshot{ActorId=1,Z=2,HoldPosition=false});next=drag.Current;next.X=3;next.HoldPosition=true;drag.AcceptPreview(next);restore=drag.Original;drag.Clear();Check(!restore.HoldPosition&&restore.X==0,"cancel can restore unheld original actor state");
        drag.Begin(new GameDirectorTransformSnapshot{ActorId=1});next=drag.Current;next.ActorId=2;Check(Reject(()=>drag.AcceptPreview(next)),"transaction rejects retargeting during drag");
        next=drag.Current;next.Z=float.NaN;Check(Reject(()=>drag.AcceptPreview(next))&&drag.Current.Z==0,"invalid preview leaves last accepted pose intact");
        next=drag.Current;next.Z=5;drag.AcceptPreview(next);next.Z=99;Check(drag.Current.Z==5,"preview copies caller data");
        drag.Clear();Check(!new GameDirectorTransformSnapshot{ActorId=1,HoldPosition=true}.Matches(new GameDirectorTransformSnapshot{ActorId=1,HoldPosition=false}),"stale-state guard includes owned gravity state");
        Check(new GameDirectorTransformSnapshot{ActorId=1,Yaw=180}.SamePose(new GameDirectorTransformSnapshot{ActorId=1,Yaw=-180,HoldPosition=true}),"zero-motion test tolerates wrapped yaw but ignores provisional hold");
        var min=new float[]{-100,-100,0};var max=new float[]{100,100,50};var position=new float[]{10,20,75};
        GameDirectorAuthoredPositionPolicy.ValidateBounds(position,min,max,true);GameDirectorAuthoredPositionPolicy.ValidateGround(position[2],3);Check(position[2]==75,"valid elevated Z survives validation without ground snapping");
        Check(Reject(()=>GameDirectorAuthoredPositionPolicy.ValidateGround(2,3)),"below-ground movement is rejected instead of clamped");
        Check(Reject(()=>GameDirectorAuthoredPositionPolicy.ValidateGround(5,float.NaN)),"missing ground is rejected");
        Check(Reject(()=>GameDirectorAuthoredPositionPolicy.ValidateBounds(new float[]{101,0,5},min,max,true)),"outside scene XY is rejected");
        Check(Reject(()=>GameDirectorAuthoredPositionPolicy.ValidateBounds(new float[]{0,0,151},min,max,true)),"vertical safety ceiling is rejected");
        Check(Reject(()=>GameDirectorAuthoredPositionPolicy.ValidateBounds(position,min,max,false)),"mission boundary remains authoritative");
        history.Clear();var fine=new GameDirectorTransformSnapshot{ActorId=1,Z=10,Yaw=20,HoldPosition=true};var fineAfter=fine.Copy();fineAfter.Z+=.01f;
        Check(!fine.SameAuthoredPose(fineAfter)&&fine.Matches(fineAfter),"centimeter Z edit is distinct while external-state tolerance remains stable");
        drag.Begin(fine);drag.AcceptPreview(fineAfter);drag.Commit(history);Check(history.CanUndo&&history.Expected(false).Z>10,"small Z drag creates an undoable transaction");
        history.Clear();fineAfter=fine.Copy();fineAfter.Yaw+=.2f;drag.Begin(fine);drag.AcceptPreview(fineAfter);drag.Commit(history);Check(history.CanUndo&&history.Expected(false).Yaw>20,"subdegree yaw drag is retained in authored history");
        Check(!fine.SameAuthoredPose(fineAfter),"subdegree yaw is not canceled as zero-motion");
        var serializer=new DataContractJsonSerializer(typeof(GameDirectorActorInfo));
        using(var stream=new MemoryStream())
        {
            serializer.WriteObject(stream,new GameDirectorActorInfo{Id=4,Owned=true,Position=new float[]{10,20,75},Yaw=135,HoldPosition=true});stream.Position=0;
            var restored=(GameDirectorActorInfo)serializer.ReadObject(stream);Check(restored.HoldPosition&&restored.Position[2]==75&&restored.Yaw==135,"saved actor data preserves elevated XYZ yaw and gravity hold");
            var state=new GameDirectorState{Actors=new[]{restored}};var copied=state.Copy();Check(copied.Actors[0].HoldPosition&&copied.Actors[0].Position[2]==75,"published copied state preserves held transform");
        }
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes("{\"Id\":4,\"Position\":[1,2,3]}")))
        {var legacy=(GameDirectorActorInfo)serializer.ReadObject(stream);Check(!legacy.HoldPosition&&legacy.Yaw==90,"legacy plans do not silently enable gravity exclusion");}
        Console.WriteLine("Checks passed: "+_checks);return 0;
    }
}
