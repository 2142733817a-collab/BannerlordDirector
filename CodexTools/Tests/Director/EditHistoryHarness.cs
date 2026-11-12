using System;
using BannerlordAnimationRender;
internal static class EditHistoryHarness
{
    static int checks;
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS: "+message);}
    public static int Main()
    {
        var h=new GameDirectorEditHistory();var a=new GameDirectorTransformSnapshot{ActorId=1,X=1,Yaw=179};var b=a.Copy();b.X=2;
        h.Push(a,b);a.X=99;b.X=99;Check(h.Target(false).X==1 && h.Expected(false).X==2,"history copies caller state");
        var target=h.Target(false);target.X=42;Check(h.Target(false).X==1,"history does not expose internal snapshots");
        h.Commit(false);Check(!h.CanUndo&&h.CanRedo&&h.Target(true).X==2,"undo moves exact edit to redo");
        h.Commit(true);Check(h.CanUndo&&!h.CanRedo,"redo restores undo availability");
        h.Commit(false);var c=new GameDirectorTransformSnapshot{ActorId=1,X=1};var d=c.Copy();d.Y=5;h.Push(c,d);Check(!h.CanRedo,"new edit discards redo branch");
        Check(!h.Expected(false).Matches(c),"stale current transform can be rejected before applying undo");
        Check(new GameDirectorTransformSnapshot{ActorId=1,Yaw=180}.Matches(new GameDirectorTransformSnapshot{ActorId=1,Yaw=-180}),"heading comparison wraps at 180 degrees");
        h.Clear();for(int i=0;i<100;i++)h.Push(new GameDirectorTransformSnapshot{ActorId=1,X=i},new GameDirectorTransformSnapshot{ActorId=1,X=i+1});int count=0;while(h.CanUndo){h.Commit(false);count++;}Check(count==64,"history is bounded to 64 authored transforms");
        h.Clear();Check(!h.CanUndo&&!h.CanRedo,"simulation invalidation clears both history directions");
        Console.WriteLine("Checks passed: "+checks);return 0;
    }
}
