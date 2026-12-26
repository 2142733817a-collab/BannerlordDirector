using System;
using System.Linq;
using BannerlordAnimationRender;

internal static class CameraControlsHarness
{
    private sealed class HitNode
    {
        internal GameDirectorUiHitState State;
        internal HitNode[] Children = new HitNode[0];
        internal HitNode(float left, float top, float right, float bottom, bool accept = false)
        { State = new GameDirectorUiHitState { Left=left, Top=top, Right=right, Bottom=bottom, Visible=true, Enabled=true, AcceptsEvents=accept, PassesEventsToChildren=true }; }
    }
    private static GameDirectorUiHitState ReadHit(HitNode n) { var s=n.State; s.ChildCount=n.Children.Length; return s; }
    private static HitNode HitChild(HitNode n,int i) { return n.Children[i]; }
    private static bool Hit(HitNode n,float x,float y) { return GameDirectorUiInputPolicy.BlocksSceneInput(n,x,y,ReadHit,HitChild); }
    private static int _count;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); _count++; Console.WriteLine("PASS: " + name); }
    private static bool Near(float a, float b) { return Math.Abs(a - b) < .0001f; }
    private static int Main()
    {
        try
        {
            Check(Near(GameDirectorCameraPolicy.EditorFovRadians, (float)(65.0 * Math.PI / 180)),
                "standalone editor uses the native unzoomed 65 degree vertical FOV");
            Check(GameDirectorCameraPolicy.PanScale(10, GameDirectorCameraPolicy.EditorFovRadians, 1080) >
                GameDirectorCameraPolicy.PanScale(10, (float)(46 * Math.PI / 180), 1080),
                "editor view is wider than the preset's authored opening lens");
            float speedScale = GameDirectorCameraPolicy.AdjustSpeed(1,120,false);
            Check(Near(speedScale,1.25f) && Near(GameDirectorCameraPolicy.AdjustSpeed(speedScale,-120,false),1), "wheel speed is reversible per 120 units");
            Check(Near(GameDirectorCameraPolicy.AdjustSpeed(7,120,true),1), "middle reset takes priority");
            Check(Near(GameDirectorCameraPolicy.AdjustSpeed(16,120,false),16) &&
                Near(GameDirectorCameraPolicy.AdjustSpeed(.0625f,-120,false),.0625f), "bounded fly speed");
            Check(Near(GameDirectorCameraPolicy.AdjustSpeed(1,float.NaN,false),1), "invalid wheel delta ignored");
            Check(Near(GameDirectorCameraPolicy.PanScale(10,(float)Math.PI/2,1000),.02f) &&
                Near(GameDirectorCameraPolicy.PanScale(20,(float)Math.PI/2,2000),.02f), "screen pan scales with depth and resolution");
            Check(GameDirectorCameraPolicy.PanScale(-1,1,100)==0 && GameDirectorCameraPolicy.PanScale(1,1,0)==0 &&
                GameDirectorCameraPolicy.PanScale(1,float.NaN,100)==0, "invalid projection produces no pan");
            Check(Near(GameDirectorCameraPolicy.ZoomDistance(10,120),2) && Near(GameDirectorCameraPolicy.ZoomDistance(8,-120),-2), "Alt wheel pushes and pulls about subject");
            Check(GameDirectorCameraPolicy.ZoomDistance(.2f,120)==0 && GameDirectorCameraPolicy.ZoomDistance(.2f,-120)<0,
                "stopping at a subject does not prevent zooming back out");
            float x, y, z;
            GameDirectorCameraPolicy.Movement(true,false,false,false,false,false,4,out x,out y,out z);
            Check(Near(x,0) && Near(y,4) && Near(z,0),"W moves forward");
            GameDirectorCameraPolicy.Movement(false,true,false,false,false,false,4,out x,out y,out z);
            Check(Near(y,-4),"S moves backwards");
            GameDirectorCameraPolicy.Movement(false,false,true,false,false,false,4,out x,out y,out z);
            Check(Near(x,-4),"A moves left");
            GameDirectorCameraPolicy.Movement(false,false,false,true,false,false,4,out x,out y,out z);
            Check(Near(x,4),"D moves right");
            GameDirectorCameraPolicy.Movement(false,false,false,false,true,false,4,out x,out y,out z);
            Check(Near(z,4),"E moves upward");
            GameDirectorCameraPolicy.Movement(false,false,false,false,false,true,4,out x,out y,out z);
            Check(Near(z,-4),"Q moves downward");
            GameDirectorCameraPolicy.Movement(true,true,true,true,true,true,4,out x,out y,out z);
            Check(Near(x,0) && Near(y,0) && Near(z,0),"opposing keys cancel");
            GameDirectorCameraPolicy.Movement(true,false,false,true,true,false,4,out x,out y,out z);
            Check(Near(x*x+y*y+z*z,16),"diagonal movement does not move faster");
            foreach (float speed in new[] { .25f, 4f, 12f, 24f, 30f, 240f })
            {
                GameDirectorCameraPolicy.Movement(true,false,false,false,false,false,speed,out x,out y,out z);
                Check(Near(y,speed),"speed and shift boost retained: " + speed);
            }
            foreach (float speed in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -4f })
            {
                GameDirectorCameraPolicy.Movement(true,false,false,true,true,false,speed,out x,out y,out z);
                Check(Near(x,0) && Near(y,0) && Near(z,0),"invalid speed produces no movement: " + speed);
            }
            GameDirectorCameraPolicy.Movement(true,false,false,false,false,false,1000,out x,out y,out z);
            Check(Near(y,240),"speed stays within settings maximum");
            Check(GameDirectorCameraPolicy.PlayerSpawnTags("town",false,true).First() == "spawnpoint_player_outside","day town starts at native outside entry");
            Check(GameDirectorCameraPolicy.PlayerSpawnTags("town",false,false).First() == "spawnpoint_player","night town starts at native standard entry");
            Check(GameDirectorCameraPolicy.PlayerSpawnTags("castle",false,true).Last() == "spawnpoint_player","missing outside entry has standard fallback");
            Check(GameDirectorCameraPolicy.PlayerSpawnTags("interior",false,true).First() == "sp_player_near_arena_master","arena entry takes native override priority");
            Check(GameDirectorCameraPolicy.PlayerSpawnTags("village",false,true).Contains("spawnpoint_player"),"village uses native player tag");
            Check(GameDirectorCameraPolicy.PlayerSpawnTags("town",true,true).First() == "attacker_infantry","siege uses battle entry before peaceful town entry");
            Check(!GameDirectorUiInputPolicy.AllowsGroundInput(.1f,.5f,true,false),"modal blocks left viewport");
            Check(!GameDirectorUiInputPolicy.AllowsGroundInput(.8f,.5f,false,true),"text editing blocks movement");
            Check(GameDirectorUiInputPolicy.AllowsGroundInput(.1f,.5f,false,false),"actual hit test handles variable width panes");
            Check(!GameDirectorUiInputPolicy.AllowsGroundInput(-.01f,.5f,false,false),"outside viewport is rejected");
            Check(!GameDirectorUiInputPolicy.AllowsGroundInput(float.NaN,.5f,false,false),"NaN cursor rejected");
            var root=new HitNode(0,0,1920,1080); var panel=new HitNode(10,50,330,500);
            var longItem=new HitNode(30,70,310,2000,true); panel.Children=new[]{longItem}; root.Children=new[]{panel};
            Check(Hit(root,100,100),"visible nested control blocks ground input");
            Check(!Hit(root,100,800),"long scrolled child outside panel cannot block exposed scene");
            Check(!Hit(root,900,400),"empty central viewport accepts camera and point placement");
            panel.State.Visible=false; Check(!Hit(root,100,100),"hidden window removes descendants from hit test"); panel.State.Visible=true;
            panel.State.Enabled=false; Check(!Hit(root,100,100),"disabled ancestor suppresses descendant hits"); panel.State.Enabled=true;
            panel.State.PassesEventsToChildren=false; Check(!Hit(root,100,100),"non-interactive container may stop event traversal"); panel.State.PassesEventsToChildren=true;
            longItem.State.AcceptsEvents=false; Check(!Hit(root,100,100),"route HUD and its non-interactive marker do not block scene");
            panel.State.AcceptsEvents=true; Check(Hit(root,20,60),"window background prevents click through into world"); panel.State.AcceptsEvents=false;
            longItem.State.AcceptsEvents=true;
            Check(!Hit(root,float.NaN,100) && !Hit(root,float.PositiveInfinity,100),"invalid pixel coordinates never hit controls");
            Check(!Hit(root,100,500),"panel bottom edge does not capture clipped child");
            Check(!Hit(null,100,100),"missing UI tree contains no controls");
            var engineRoot=new HitNode(0,0,1920,1080,true);
            var movieRoot=new HitNode(0,0,1920,1080);
            var leftWindow=new HitNode(10,54,330,798,true);
            var rightWindow=new HitNode(1560,54,1910,798,true);
            var bottomWindow=new HitNode(10,806,1910,1044,true);
            movieRoot.Children=new[]{leftWindow,rightWindow,bottomWindow}; engineRoot.Children=new[]{movieRoot};
            Check(Hit(engineRoot,900,400),"native event-accepting engine root reproduces full-screen blocking");
            Check(!Hit(movieRoot,900,400),"movie-root traversal frees the central scene despite engine host");
            Check(Hit(movieRoot,100,100),"left tool window still blocks world placement");
            Check(Hit(movieRoot,1700,100),"right tool window still blocks world placement");
            Check(Hit(movieRoot,900,900),"bottom tool window still blocks world placement");
            Check(!Hit(movieRoot,900,800),"gap above bottom tool window belongs to scene");
            rightWindow.State.Visible=false;
            Check(!Hit(movieRoot,1700,100),"closing right tool window frees its scene area");
            rightWindow.State.Visible=true;
            Check(GameDirectorUiInputPolicy.CaptureCamera(false,true,true,false,false,true,false),"RMB starts camera in exposed central scene");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(false,true,true,false,false,true,true),"RMB over tools cannot start camera");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(false,true,false,false,false,true,false),"holding RMB across a sidebar or dismissed menu into the scene cannot start a drag");
            Check(GameDirectorUiInputPolicy.CaptureCamera(true,true,false,false,false,true,true),"captured RMB continues while crossing tool windows");
            Check(GameDirectorUiInputPolicy.CaptureCamera(true,true,false,false,false,false,false),"captured RMB continues at viewport edge");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(true,false,false,false,false,true,false),"RMB release ends camera capture");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(true,true,false,true,false,true,false),"opening a modal or entering preview cancels camera capture");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(true,true,false,false,true,true,false),"text input cancels camera capture");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(false,true,true,false,false,false,false),"RMB outside viewport cannot start camera");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(false,false,false,false,false,true,false),"camera remains idle without RMB");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(false,true,true,true,false,true,false),"modal prevents initial camera capture");
            Check(!GameDirectorUiInputPolicy.CaptureCamera(false,true,true,false,true,true,false),"active text edit prevents initial camera capture");
            var scaledRoot=new HitNode(0,0,3840,2160); var scaledPanel=new HitNode(20,100,660,1000); scaledPanel.Children=new[]{new HitNode(60,140,620,4000,true)}; scaledRoot.Children=new[]{scaledPanel};
            Check(Hit(scaledRoot,200,200) && !Hit(scaledRoot,200,1600),"native pixel bounds preserve clipping under high DPI scaling");
            Console.WriteLine("SUMMARY: " + _count + " checks passed; pure policy only, no native engine or windows used."); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
