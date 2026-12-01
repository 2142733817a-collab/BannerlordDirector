using System;
using System.IO;
using System.Linq;
using BannerlordAnimationRender;
using TaleWorlds.Library;

// Actual bank scheduler with synthetic capture/encoder peers. Never opens a window.
internal static class CameraBankSelectionHarness
{
    private static int _checks;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); _checks++; Console.WriteLine("PASS: " + name); }
    public static int Main(string[] args)
    {
        string root = Path.Combine(args[0], Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        string helper = Path.Combine(root, "fake-helper"); File.WriteAllText(helper, "inert test peer");
        try
        {
            using (var bank = new GameDirectorCameraBank(new TaleWorlds.MountAndBlade.Mission(), id => null, root, helper, helper))
            {
                int first = bank.Add(new GameDirectorCameraDefinition { Name = "first" });
                int second = bank.Add(new GameDirectorCameraDefinition { Name = "second" });
                bank.StartSelected(second);
                Check(bank.GetStatuses().Single(s => s.Id == first).State == "configured", "Selecting camera leaves all peers unarmed");
                Check(bank.ActiveCameraId == second && bank.NeedsPresentation, "Only selected camera requests presentation");
                Check(bank.Definitions.All(x => x.Trigger == "on_start"), "Manual capture preserves saved trigger types");
                bool rejected = false; try { bank.StartSelected(first); } catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "Concurrent second capture rejected before any window capture starts");
                bank.StopAll(); bank.Tick(0);
                Check(!bank.NeedsPresentation && !bank.IsRecording, "Cancel before presentation ends without creating capture");
                rejected = false; try { bank.ArmAll(); } catch (InvalidOperationException) { rejected = true; }
                Check(rejected && !bank.IsArmed, "Legacy multi-camera arm cannot silently start several main-view captures");
                var d = bank.Definitions.Single(x => x.Id == second); d.Trigger = "delay"; d.Delay = 86400; bank.Update(d);
                bank.ArmSelected(second); var epoch = bank.SessionStartedUtc;
                Check(bank.GetStatuses().Single(x => x.Id == first).State == "configured" || bank.GetStatuses().Single(x => x.Id == first).State == "stopped", "Trigger plan arms only its selected camera");
                Check(!bank.NeedsPresentation && bank.IsArmed, "Delayed trigger keeps editing view until activation");
                bank.StartSelected(second);
                Check(bank.SessionStartedUtc == epoch && bank.ActiveCameraId == second && bank.Definitions.Single(x => x.Id == second).Trigger == "delay", "Manual release preserves plan epoch and saved delay");
                bank.StopAll(); bank.Tick(0);
                d = bank.Definitions.Single(x => x.Id == first); d.Mode = "path"; d.Path = new[] { new[] {0f,0f,2f}, new[] {10f,0f,2f} }; d.PathDuration = 10; bank.Update(d);
                Check(Math.Abs(bank.GetPreviewFrame(first,5).origin.x - 5) < .001, "Camera path midpoint remains correct");
                Check(Math.Abs(bank.GetPreviewFrame(first,20).origin.x - 10) < .001, "Camera path holds its endpoint");
                // Configured cameras no longer allocate simultaneous rendering targets.
                for (int i=0;i<6;i++) bank.Add(new GameDirectorCameraDefinition { Name = "4K-"+i, Width=3840,Height=2160 });
                Check(bank.Definitions.Length == 8, "Eight saved 4K cameras are permitted because only one records at a time");
                bank.Remove(first);
                var ids = bank.Definitions.Select(x => x.Id).ToArray();
                string nextFolder = Path.Combine(root, "next"); Directory.CreateDirectory(nextFolder);
                bank.SetOutputDirectory(nextFolder);
                Check(bank.OutputRoot == nextFolder && ids.SequenceEqual(bank.Definitions.Select(x => x.Id)), "changing the capture folder preserves sparse camera IDs");
                bank.StartSelected(second);
                Check(bank.ActiveCameraId == second && Directory.GetDirectories(nextFolder).Length == 1, "next recording uses the selected camera and new folder");
            }
            CaptureLifecycle(root, helper);
            foreach (double screenAspect in new[] { 4.0 / 3, 16.0 / 9, 21.0 / 9, 9.0 / 16 })
            foreach (double outputAspect in new[] { 4.0 / 3, 16.0 / 9, 9.0 / 16 })
            {
                var fit = GameDirectorPreviewMath.Fit(outputAspect, screenAspect);
                double fov = GameDirectorPreviewMath.VerticalFovRadians(60, outputAspect, screenAspect);
                double outputHalf = Math.Tan(Math.PI / 6);
                Check(Math.Abs(Math.Tan(fov / 2) * fit[3] - outputHalf) < 1e-10 && Math.Abs(Math.Tan(fov / 2) * screenAspect * fit[2] - outputHalf * outputAspect) < 1e-10, "Preview frustum matches recording at screen/output aspects " + screenAspect + "/" + outputAspect);
            }
            bool invalidAspect = false; try { GameDirectorPreviewMath.Fit(double.NaN, 1); } catch (ArgumentOutOfRangeException) { invalidAspect = true; }
            Check(invalidAspect, "Preview rejects invalid viewport aspect");
            bool invalidFov = false; try { GameDirectorPreviewMath.VerticalFovRadians(180, 1, 1); } catch (ArgumentOutOfRangeException) { invalidFov = true; }
            Check(invalidFov, "Preview rejects FOV outside recording range");
            Console.WriteLine("Camera bank and preview isolated checks passed: " + _checks + "; native rendering and encoding were not called."); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    private static void CaptureLifecycle(string root, string helper)
    {
        using (var bank = new GameDirectorCameraBank(new TaleWorlds.MountAndBlade.Mission(), id => null, root, helper, helper))
        {
            int id = bank.Add(new GameDirectorCameraDefinition { Name = "window-capture" });
            bank.StartSelected(id); GameDirectorWindowCapture.Last = null;
            TaleWorlds.Engine.Utilities.EngineFrameNo += 10; bank.RenderTick();
            Check(GameDirectorWindowCapture.Last == null, "No capture before UI and camera presentation handshake");
            bank.MarkPresentationReady(new IntPtr(42), 123);
            bank.RenderTick(); TaleWorlds.Engine.Utilities.EngineFrameNo++; bank.RenderTick();
            Check(GameDirectorWindowCapture.Last == null, "Waits two rendered engine frames after hiding UI");
            TaleWorlds.Engine.Utilities.EngineFrameNo++; bank.RenderTick();
            var capture = GameDirectorWindowCapture.Last;
            Check(capture != null && bank.NeedsPresentation, "Starts capture without creating SceneView or Texture");
            Check(GameDirectorRecordingEncoder.Last.SourceWidth == 1920 && GameDirectorRecordingEncoder.Last.SourceHeight == 1080, "Encoder receives actual client dimensions independently of output size");
            capture.Frame(1.25); bank.RenderTick();
            Check(bank.GetStatuses().Single().Frames == 1 && GameDirectorRecordingEncoder.Last.LastTime == 0, "First genuine capture defines zero recording time, no startup duplicate padding");
            bank.StopAll();
            Check(bank.NeedsPresentation && capture.IsStopping, "Stop keeps hidden presentation until helper confirms capture end");
            capture.End(); bank.RenderTick(); bank.Tick(0);
            Check(!bank.NeedsPresentation && bank.GetStatuses().Single().State == "complete", "Helper completion releases presentation and finalizes video");
            Check(capture.Returned == 1, "Submitted raw frame ownership returns after encoding");
            bank.StartSelected(id); bank.MarkPresentationReady(new IntPtr(42),123); TaleWorlds.Engine.Utilities.EngineFrameNo += 2; bank.RenderTick();
            capture = GameDirectorWindowCapture.Last; bank.StopAll(); capture.Frame(2); capture.End(); bank.RenderTick(); bank.Tick(0);
            Check(!bank.NeedsPresentation && GameDirectorRecordingEncoder.Last.SourceFrames == 0, "Stop before first frame cannot reactivate recording during drain");
            bank.StartSelected(id); bank.MarkPresentationReady(new IntPtr(42),123); TaleWorlds.Engine.Utilities.EngineFrameNo += 2; bank.RenderTick();
            capture = GameDirectorWindowCapture.Last; capture.Error = "resize"; bank.RenderTick(); bank.Tick(0);
            Check(!bank.NeedsPresentation && bank.GetStatuses().Single().State == "error" && capture.IsStopping, "Capture failure stops owned helper and releases camera presentation");
            Check(Directory.GetFiles(root,"camera_*.json",SearchOption.AllDirectories).Any(x => File.ReadAllText(x).Contains("windows_graphics_capture_game_client_bgra")), "Evidence identifies actual window capture backend");
        }
    }
}
namespace TaleWorlds.MountAndBlade
{
    public sealed class Mission { public TaleWorlds.Engine.Scene Scene = new TaleWorlds.Engine.Scene(); }
    public sealed class Agent { public Vec3 Position; public Vec3 LookDirection = new Vec3(0,1,0); public bool IsActive() { return true; } public Vec3 GetEyeGlobalPosition() { return Position; } }
}
namespace TaleWorlds.Engine
{
    public static class Utilities { public static int EngineFrameNo = 1; }
    public sealed class Scene { public bool RayCastForClosestEntityOrTerrain(Vec3 a,Vec3 b,out float d,out Vec3 h) { d=0;h=Vec3.Zero;return false; } }
}
namespace BannerlordAnimationRender
{
    public sealed class GameDirectorWindowCapture : IDisposable
    {
        public static GameDirectorWindowCapture Last;
        public int Width=1920,Height=1080,SkippedFrames,Returned,HeartbeatCount;
        public bool IsReady=true,IsComplete,IsStopping;
        public string Error=""; public string Diagnostics="synthetic";
        private byte[] _frame; private double _time;
        public GameDirectorWindowCapture(string exe,IntPtr hwnd,int pid,int fps) { Last=this; }
        public void Frame(double t) { _time=t;_frame=new byte[4]; }
        public bool TryTakeFrame(out byte[] p,out double t) { p=_frame;t=_time;_frame=null;return p!=null; }
        public void ReturnFrame(byte[] p) { Returned++; }
        public void Stop() { IsStopping=true; }
        public void End() { IsComplete=true; }
        public void Dispose() { Stop(); }
    }
    public sealed class GameDirectorRecordingEncoder
    {
        public static GameDirectorRecordingEncoder Last;
        public int SourceWidth,SourceHeight; public double LastTime;
        public GameDirectorRecordingEncoder(string e,string o,int w,int h,int fps,bool flip,bool png,string dir,int sw,int sh) { OutputPath=o;SourceWidth=sw;SourceHeight=sh;Last=this; }
        public int SourceFrames { get; private set; } public int DuplicatedFrames { get { return 0; } } public int EncodedFrames { get { return SourceFrames; } }
        public int SkippedFrames { get { return 0; } } public double SourceFramesPerSecond { get { return 30; } }
        public bool IsComplete { get; private set; } public bool Success { get { return IsComplete && Error == ""; } } public string Error { get; private set; } = ""; public string OutputPath { get; private set; }
        public bool TrySubmit(byte[] p,double t,Action<byte[]> release) { LastTime=t;SourceFrames++;release(p);return true; }
        public void Complete(double d) { IsComplete=true; } public void Cancel(string reason) { Error=reason;IsComplete=true; }
        public bool WaitForCompletion(int ms) { return IsComplete; }
    }
}
