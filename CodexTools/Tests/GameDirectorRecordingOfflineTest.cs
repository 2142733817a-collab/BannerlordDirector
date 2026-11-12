using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Reflection;
using BannerlordAnimationRender;
using TaleWorlds.Library;

internal static class GameDirectorRecordingOfflineTest
{
    private static readonly List<string> Checks = new List<string>();
    private static string _ffmpeg, _ffprobe, _fixture, _root;
    private static readonly List<object> Media = new List<object>();
    private static readonly List<object> Performance = new List<object>();
    private static int Main(string[] args)
    {
        _ffmpeg=args[0]; _ffprobe=args[1]; _fixture=args[2]; _root=args[3]; Directory.CreateDirectory(_root);
        try
        {
            DataAndTriggers(); PathAndTransforms(); Paths(); CaptureLifecycleAndFiles(); Video(); RawWindowContract(); JitterResampling(); IdleFinalizationAndPacedEncoding(); PngVideo(); ErrorPaths();
            var report = new { Passed=true, Count=Checks.Count, Checks, Media, Performance,
                Scope="isolated deterministic code and synthetic pixel encoding; no Bannerlord application/native rendering or window control",
                EngineRenderingVerified=false, ActualMultiCameraRecordingVerified=false, CreatedUtc=DateTime.UtcNow.ToString("o") };
            File.WriteAllText(Path.Combine(_root,"recording-offline.json"),new JavaScriptSerializer().Serialize(report));
            Console.WriteLine("PASS " + Checks.Count + " recording checks; " + Media.Count + " actual synthetic MP4 outputs"); return 0;
        }
        catch(Exception ex)
        {
            File.WriteAllText(Path.Combine(_root,"recording-offline-failure.json"),new JavaScriptSerializer().Serialize(new {
                Passed=false, Count=Checks.Count, Checks, Media, Performance, Error=ex.ToString(), CreatedUtc=DateTime.UtcNow.ToString("o"),
                Scope="isolated synthetic encoding; failure evidence retained, no Bannerlord rendering" }));
            Console.Error.WriteLine(ex); return 1;
        }
    }
    private static void Check(bool value,string name) { if(!value) throw new Exception("FAILED: "+name); Checks.Add(name); }
    private static void Reject(Action action,string name) { bool caught=false;try{action();}catch(ArgumentException){caught=true;}catch(IOException){caught=true;} Check(caught,name); }
    private static GameDirectorCameraDefinition Definition(string trigger) { return new GameDirectorCameraDefinition { Trigger=trigger, Duration=2 }; }
    private static void DataAndTriggers()
    {
        var original=Definition("on_start");original.Validate();Check(true,"default camera valid");
        var copy=original.Copy();copy.Position[0]=99;Check(original.Position[0]==0,"definition copy owns coordinates");
        copy=original.Copy();copy.Position[0]=float.NaN;Reject(copy.Validate,"NaN camera rejected");
        copy=original.Copy();copy.Target=(float[])copy.Position.Clone();Reject(copy.Validate,"zero camera direction rejected");
        copy=original.Copy();copy.Width=321;Reject(copy.Validate,"odd resolution rejected");
        copy=original.Copy();copy.Duration=double.PositiveInfinity;Reject(copy.Validate,"infinite duration rejected");
        copy=original.Copy();copy.Trigger="unknown";Reject(copy.Validate,"unknown trigger rejected");
        copy=original.Copy();copy.Mode="third";Reject(copy.Validate,"follow actor required");
        var onStart=new GameDirectorRecordingTrigger(original);Check(onStart.TryStart(0,null),"on_start at common epoch");Check(!onStart.TryStart(1,null),"trigger one-shot");Check(!onStart.IsDueToStop(1.99)&&onStart.IsDueToStop(2),"duration boundary");
        var manual=new GameDirectorRecordingTrigger(Definition("manual"));Check(!manual.TryStart(5,null),"manual does not auto-start");manual.RequestManual();Check(manual.TryStart(5,null)&&manual.StartedAt==5,"manual starts at requested real time");
        var delayDef=Definition("delay");delayDef.Delay=3;var delay=new GameDirectorRecordingTrigger(delayDef);Check(!delay.TryStart(2.999,null)&&delay.TryStart(3,null),"delay starts at exact boundary");
        var timedDef=Definition("timed");timedDef.StartAt=7;var timed=new GameDirectorRecordingTrigger(timedDef);Check(!timed.TryStart(6.999,null)&&timed.TryStart(7,null),"timed starts at common epoch offset");
        var proximityDef=Definition("proximity");proximityDef.TriggerActorId=1;proximityDef.TriggerCenter=new float[]{10,10,2};proximityDef.TriggerRadius=3;var proximity=new GameDirectorRecordingTrigger(proximityDef);
        Check(!proximity.TryStart(0,null),"missing trigger actor waits");Check(!proximity.TryStart(0,new float[]{14,10,2}),"outside proximity waits");Check(proximity.TryStart(1,new float[]{13,10,2}),"inclusive proximity radius triggers");
        var invalidNow=new GameDirectorRecordingTrigger(original);Check(!invalidNow.TryStart(double.NaN,null)&&!invalidNow.TryStart(-1,null),"nonfinite/negative trigger timestamps refused");
    }
    private static void PathAndTransforms()
    {
        float[][] points={new float[]{0,0,0},new float[]{1,0,0},new float[]{10,0,0}};
        Check(Math.Abs(GameDirectorCameraMath.SamplePath(points,.5)[0]-5)<.00001,"path arc length midpoint");
        Check(GameDirectorCameraMath.SamplePath(points,-1)[0]==0&&GameDirectorCameraMath.SamplePath(points,2)[0]==10,"path endpoints clamp");
        float[][] repeated={new float[]{0,0,0},new float[]{0,0,0},new float[]{5,0,0}};Check(GameDirectorCameraMath.SamplePath(repeated,.5)[0]==2.5,"path duplicate waypoint safe");
        float[][] stationary={new float[]{3,4,5},new float[]{3,4,5}};Check(GameDirectorCameraMath.SamplePath(stationary,.7)[2]==5,"stationary path safe");
        Reject(()=>GameDirectorCameraMath.SamplePath(points,double.NaN),"nonfinite path clock rejected");
        var frame=GameDirectorCameraMath.LookAt(new Vec3(3,4,5),new Vec3(3,5,5));Check((frame.origin-new Vec3(3,4,5)).LengthSquared<.000001,"camera keeps world position");Check((-frame.rotation.u-new Vec3(0,1,0)).LengthSquared<.000001,"Bannerlord camera negative u is forward");
        Check(Math.Abs(Vec3.DotProduct(frame.rotation.s,frame.rotation.f))<.000001,"camera axes orthogonal");
        frame=GameDirectorCameraMath.LookAt(new Vec3(0,0,0),new Vec3(0,0,1));Check(Math.Abs(frame.rotation.s.Length-1)<.000001&&Math.Abs(frame.rotation.f.Length-1)<.000001,"vertical camera avoids singularity");
        Reject(()=>GameDirectorCameraMath.LookAt(Vec3.Zero,Vec3.Zero),"zero camera target rejected");
    }
    private static void Paths()
    {
        Check(GameDirectorRecordingPaths.ValidateRoot(_root,true)==Path.GetFullPath(_root),"Unicode output directory write probe");
        Reject(()=>GameDirectorRecordingPaths.ValidateRoot("relative\\out"),"relative output path refused");
        Reject(()=>GameDirectorRecordingPaths.ValidateRoot("C:\\"),"drive root refused");
        Reject(()=>GameDirectorRecordingPaths.ValidateRoot("\\\\server\\share"),"network output refused");
        Reject(()=>GameDirectorRecordingPaths.ValidateRoot(_root+"\n"),"newline injection refused");
        var session=GameDirectorRecordingPaths.NewSessionDirectory(_root);var file=GameDirectorRecordingPaths.CameraFile(session,1,"..\\..\\bad:camera/");
        Check(file.StartsWith(session+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&Path.GetExtension(file)==".mp4","camera filename sanitizes traversal");
        Check(Directory.GetFiles(_root,".bar-write-*").Length==0,"write probe cleans itself");
        string longRoot=Path.Combine(_root,new string('l',180-_root.Length-1));Directory.CreateDirectory(longRoot);string longSession=GameDirectorRecordingPaths.NewSessionDirectory(longRoot);string longFile=GameDirectorRecordingPaths.CameraFile(longSession,999999,"very long camera name " + new string('z',60));Check(longFile.Length<=240&&longFile.StartsWith(longSession+Path.DirectorySeparatorChar),"long valid root reserves temporary filename space");
        Check(GameDirectorRecordingEncoder.Quote("a b") == "\"a b\"","process space quoting");
        Check(GameDirectorRecordingEncoder.Quote("C:\\folder\\") == "\"C:\\folder\\\\\"","process trailing slash quoting");
        Reject(()=>GameDirectorRecordingEncoder.Quote("bad\npath"),"process newline quote refused");
    }
    private static byte[] Pixels(byte b,byte g,byte r)
    {
        var p=new byte[320*240*4];for(int i=0;i<p.Length;i+=4){p[i]=b;p[i+1]=g;p[i+2]=r;p[i+3]=255;}return p;
    }
    private static void CaptureLifecycleAndFiles()
    {
        foreach(string state in new[]{"preparing","recording","draining","finishing"})Check(GameDirectorRecordingLifecycle.IsBusy(state),"recording lifecycle blocks edits during "+state);
        Check(!GameDirectorRecordingLifecycle.IsBusy("configured")&&!GameDirectorRecordingLifecycle.IsBusy("complete")&&!GameDirectorRecordingLifecycle.IsBusy("error"),"finished capture permits camera configuration");
        string directory=Path.Combine(_root,"cleanup_owned_frames");Directory.CreateDirectory(directory);
        string native=GameDirectorRecordingPng.NativeFile(directory,1);Check(Path.GetFileName(native)=="frame_00000001.png","unique sequence creates native frame pathname");
        Reject(()=>GameDirectorRecordingPng.NativeFile(directory,-1),"invalid native frame sequence refused");
        Reject(()=>GameDirectorRecordingPng.NativeFile(Path.Combine(_root,new string('界',70)),0),"UTF8 native path bound checked before creating pending job");
        WritePng(native,Pixels(0,200,0));string locked=GameDirectorRecordingPng.NativeFile(directory,2);WritePng(locked,Pixels(0,200,0));
        string marker=Path.Combine(directory,"keep.txt"),other=Path.Combine(directory,"frame_notours.png");File.WriteAllText(marker,"keep");File.WriteAllText(other,"keep");
        using(var writer=new FileStream(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            GameDirectorRecordingPng.CleanupClosedFrames(directory);Check(!File.Exists(native)&&File.Exists(locked),"cleanup removes closed own frame but keeps native writer's pending file");
            Check(File.Exists(marker)&&File.Exists(other),"cleanup preserves unrelated files in owned frame directory");
        }
        GameDirectorRecordingPng.CleanupClosedFrames(directory);Check(!File.Exists(locked)&&File.Exists(marker)&&File.Exists(other),"cleanup removes final frame only after writer closes");
    }
    private static byte[] MovingPixels(int frame)
    {
        byte[] p=Pixels(0,0,230);int start=frame*12;
        for(int y=60;y<100;y++)for(int x=start;x<start+16;x++){int i=(y*320+x)*4;p[i]=0;p[i+1]=230;p[i+2]=0;}
        return p;
    }
    private static void Video()
    {
        string a=Path.Combine(_root,"镜头一 & 正常.mp4"),b=Path.Combine(_root,"镜头二 蓝色.mp4");
        using(var ea=new GameDirectorRecordingEncoder(_ffmpeg,a,320,240,20))
        using(var eb=new GameDirectorRecordingEncoder(_ffmpeg,b,320,240,20))
        {
            for(int i=0;i<20;i++){Check(ea.TrySubmit(MovingPixels(i),i/20.0),"camera A frame "+i);Check(eb.TrySubmit(Pixels(230,0,0),i/20.0),"camera B frame "+i);Thread.Sleep(50);}
            ea.Complete(1);eb.Complete(1);Check(ea.WaitForCompletion(10000)&&eb.WaitForCompletion(10000),"two encoders asynchronous completion");Check(ea.Success&&eb.Success,"two genuine MP4 outputs: A="+ea.Error+" B="+eb.Error);Check(ea.SourceFrames==20&&ea.EncodedFrames==20&&ea.DuplicatedFrames==0,"camera A frame accounting");Check(eb.SourceFrames==20&&eb.EncodedFrames==20,"camera B frame accounting");
        }
        Probe(a,20,1);Probe(b,20,1);DecodedColor(a,true);DecodedColor(b,false);DecodedMotion(a);
        string gap=Path.Combine(_root,"低帧率时长保留.mp4");
        using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,gap,320,240,10))
        {
            Check(encoder.TrySubmit(Pixels(0,200,0),0),"gap first frame");Thread.Sleep(200);
            Check(encoder.TrySubmit(Pixels(0,150,0),.2),"gap second frame");Thread.Sleep(200);
            Check(encoder.TrySubmit(Pixels(0,100,0),.4),"gap third frame");encoder.Complete(.5);
            var completionClock=Stopwatch.StartNew();bool finished=encoder.WaitForCompletion(10000);
            Check(finished&&encoder.Success,"gap video completion: wait="+finished+", elapsed_ms="+completionClock.ElapsedMilliseconds+", complete="+encoder.IsComplete+", sources="+encoder.SourceFrames+", encoded="+encoder.EncodedFrames+", duplicates="+encoder.DuplicatedFrames+", error="+encoder.Error+", output="+encoder.OutputPath);
            Check(encoder.SourceFrames==3&&encoder.EncodedFrames==5&&encoder.DuplicatedFrames==2,"slow render repeats are explicitly counted");
        }
        Probe(gap,5,.5);
    }
    private static void Probe(string path,int expectedFrames,double duration,int width=320,int height=240)
    {
        string output=Run(_ffprobe,"-v error -select_streams v:0 -show_entries stream=codec_name,width,height,nb_frames,duration -of json "+GameDirectorRecordingEncoder.Quote(path));
        var json=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(output);var streams=(System.Collections.IList)json["streams"];var s=(Dictionary<string,object>)streams[0];
        int count=int.Parse(s["nb_frames"].ToString(),CultureInfo.InvariantCulture);double seconds=double.Parse(s["duration"].ToString(),CultureInfo.InvariantCulture);
        Check(s["codec_name"].ToString()=="h264"&&(int)s["width"]==width&&(int)s["height"]==height,"ffprobe H264 dimensions "+Path.GetFileName(path));Check(count==expectedFrames&&Math.Abs(seconds-duration)<.01,"ffprobe count/duration "+Path.GetFileName(path));
        Media.Add(new {Path=path,Codec=s["codec_name"],Width=s["width"],Height=s["height"],Frames=count,Duration=seconds,Bytes=new FileInfo(path).Length});
    }
    private static void RawWindowContract()
    {
        string landscape=Path.Combine(_root,"窗口640x360到320x240.mp4");
        int released=0;var seen=new HashSet<byte[]>();Action<byte[]> release=p=>{lock(seen){if(!seen.Add(p))throw new Exception("buffer returned twice");}Interlocked.Increment(ref released);};
        using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,landscape,320,240,30,false,false,null,640,360))
        {
            Reject(()=>encoder.TrySubmit(Pixels(0,0,0),0),"raw validates source dimensions rather than output dimensions");
            double[] times={0,.012,1.0/30,.04,2.0/30,.07,.1,.1};
            foreach(double time in times){Check(encoder.TrySubmit(WindowPixels(640,360),time,release),"window frame accepted or explicitly skipped at "+time);Thread.Sleep(40);}
            encoder.Complete(4.0/30);
            Check(encoder.WaitForCompletion(10000)&&encoder.Success,"window resize and timestamp resampling finalize: "+encoder.Error);
            Check(encoder.ReceivedFrames==8&&encoder.SourceFrames==4&&encoder.EncodedFrames==4&&encoder.DuplicatedFrames==0,"over-rate source does not alter output duration");
            Check(encoder.SameBucketSkippedFrames==4&&encoder.QueueSkippedFrames==0&&encoder.SkippedFrames==4,"same-bucket and duplicate-timestamp skips counted");
            Check(Math.Abs(encoder.SourceFramesPerSecond-30)<.001&&Math.Abs(encoder.ReceivedFramesPerSecond-60)<.001,"received and usable source rates remain distinct");
            Check(released==8&&encoder.ReleasedBuffers==8,"all accepted skipped and retained previous buffers returned exactly once");
        }
        Probe(landscape,4,4.0/30);ColorMetadata(landscape);CheckCenterCrop(landscape);
        string portrait=Path.Combine(_root,"竖向窗口到横向输出.mp4");
        using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,portrait,320,240,10,false,false,null,240,320))
        {encoder.TrySubmit(WindowPixels(240,320),0);encoder.Complete(.1);Check(encoder.WaitForCompletion(10000)&&encoder.Success,"portrait source center crops without stretching: "+encoder.Error);}
        Probe(portrait,1,.1);ColorMetadata(portrait);CheckCenterCrop(portrait);
        Reject(()=>new GameDirectorRecordingEncoder(_ffmpeg,Path.Combine(_root,"invalid-source.mp4"),320,240,30,false,false,null,1,360),"invalid raw source dimension rejected");
        Reject(()=>new GameDirectorRecordingEncoder(_ffmpeg,Path.Combine(_root,"invalid-png-source.mp4"),320,240,30,false,true,null,640,360),"legacy PNG dimensions cannot silently disagree");
    }
    private static byte[] WindowPixels(int width,int height)
    {
        var p=new byte[width*height*4];
        int cropWidth=Math.Min(width,height*4/3),cropHeight=Math.Min(height,width*3/4),left=(width-cropWidth)/2,top=(height-cropHeight)/2;
        int squareHalf=Math.Min(cropWidth,cropHeight)/10;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            int i=(y*width+x)*4;bool right=x>=width/2,bottom=y>=height/2;
            p[i]=(byte)(bottom?230:0);p[i+1]=(byte)(right?230:0);p[i+2]=(byte)(right==bottom?230:0);p[i+3]=255;
            if(x<left||x>=left+cropWidth||y<top||y>=top+cropHeight){p[i]=230;p[i+1]=0;p[i+2]=230;}
            if(Math.Abs(x-width/2)<squareHalf&&Math.Abs(y-height/2)<squareHalf){p[i]=128;p[i+1]=128;p[i+2]=128;}
        }
        return p;
    }
    private static void JitterResampling()
    {
        foreach(double jitter in new[]{.002,.008})
        {
            string path=Path.Combine(_root,"30fps抖动"+(jitter*1000).ToString(CultureInfo.InvariantCulture)+"ms.mp4");
            int returned=0;
            using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,path,320,240,30))
            {
                for(int i=0;i<60;i++)
                {
                    double timestamp=i==0?0:i/30.0+(i%2==0?jitter:-jitter);
                    Check(encoder.TrySubmit(MovingPixels(i%20),timestamp,p=>Interlocked.Increment(ref returned)),"30fps jitter source "+jitter+" frame "+i);Thread.Sleep(20);
                }
                encoder.Complete(2);
                Check(encoder.WaitForCompletion(10000)&&encoder.Success,"jittered stream finalizes: "+encoder.Error);
                Check(encoder.ReceivedFrames==60&&encoder.SourceFrames==60&&encoder.EncodedFrames==60,"30fps jitter retains every genuine sample at "+jitter);
                Check(encoder.DuplicatedFrames==0&&encoder.SkippedFrames==0,"30fps jitter does not artificially halve cadence at "+jitter);
                Check(returned==60&&encoder.ReleasedBuffers==60,"jitter pending and previous buffers released once");
            }
            Probe(path,60,2);
        }
        string explicitPath=Path.Combine(_root,"边界抖动032067099.mp4");
        using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,explicitPath,320,240,30))
        {
            foreach(double t in new[]{0,.032,.067,.099}){encoder.TrySubmit(Pixels(0,120,0),t);Thread.Sleep(20);}
            encoder.Complete(4.0/30);Check(encoder.WaitForCompletion(10000)&&encoder.Success&&encoder.SourceFrames==4&&encoder.DuplicatedFrames==0&&encoder.SkippedFrames==0,"reported boundary jitter keeps all four samples");
        }
        Probe(explicitPath,4,4.0/30);
        string overRate=Path.Combine(_root,"完整60fps输入到30fps.mp4");int returnedOverRate=0;
        using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,overRate,320,240,30))
        {
            for(int i=0;i<120;i++){encoder.TrySubmit(MovingPixels(i%20),i/60.0,p=>Interlocked.Increment(ref returnedOverRate));Thread.Sleep(10);}
            encoder.Complete(2);Check(encoder.WaitForCompletion(10000)&&encoder.Success,"60fps source finalizes at exact duration: "+encoder.Error);
            Check(encoder.ReceivedFrames==120&&encoder.SourceFrames==60&&encoder.EncodedFrames==60&&encoder.DuplicatedFrames==0,"60fps source produces exactly 60 frames in two seconds");
            Check(encoder.SameBucketSkippedFrames==59&&encoder.TerminalSkippedFrames==1&&encoder.QueueSkippedFrames==0&&encoder.SkippedFrames==60,"nearest-slot end boundary is explicitly trimmed instead of adding an extra frame");
            Check(encoder.SourceFrames+encoder.SkippedFrames==encoder.ReceivedFrames&&returnedOverRate==120,"end-boundary trim preserves accounting and returns all pooled buffers");
        }
        Probe(overRate,60,2);
        string delayed=Path.Combine(_root,"首帧接近结束边界.mp4");
        using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,delayed,320,240,30))
        {
            encoder.TrySubmit(Pixels(150,0,0),.099);encoder.Complete(.1);
            Check(encoder.WaitForCompletion(10000)&&encoder.Success&&encoder.SourceFrames==1&&encoder.EncodedFrames==3&&encoder.DuplicatedFrames==2,"single late first sample clamps within real duration rather than exporting an empty video");
        }
        Probe(delayed,3,.1);
    }
    private static void ColorMetadata(string path)
    {
        string json=Run(_ffprobe,"-v error -select_streams v:0 -show_entries stream=pix_fmt,color_range,color_space,color_transfer,color_primaries,sample_aspect_ratio -of json "+GameDirectorRecordingEncoder.Quote(path));
        var probe=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);var streams=(System.Collections.IList)probe["streams"];var s=(Dictionary<string,object>)streams[0];
        Check((string)s["pix_fmt"]=="yuv420p"&&(string)s["color_range"]=="tv"&&(string)s["color_space"]=="bt709"&&(string)s["color_transfer"]=="bt709"&&(string)s["color_primaries"]=="bt709","explicit BT709 limited metadata matches converted pixels");
        Check((string)s["sample_aspect_ratio"]=="1:1","output has square pixels");
    }
    private static void IdleFinalizationAndPacedEncoding()
    {
        string idle=Path.Combine(_root,"静止60秒后收尾.mp4");int returned=0;
        using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,idle,320,240,30))
        {
            encoder.TrySubmit(Pixels(30,60,90),0,p=>Interlocked.Increment(ref returned));Thread.Sleep(100);
            var progress=typeof(GameDirectorRecordingEncoder).GetField("_lastProgress",BindingFlags.Instance|BindingFlags.NonPublic);
            var watchdog=typeof(GameDirectorRecordingEncoder).GetMethod("Watchdog",BindingFlags.Instance|BindingFlags.NonPublic);
            progress.SetValue(encoder,Stopwatch.GetTimestamp()-Stopwatch.Frequency*60);
            encoder.Complete(31);
            Check(Stopwatch.GetTimestamp()-(long)progress.GetValue(encoder)<Stopwatch.Frequency*2,"idle-to-draining transition starts a fresh progress deadline");
            watchdog.Invoke(encoder,new object[]{null});
            Check(encoder.WaitForCompletion(15000)&&encoder.Success,"60-second-idle clock cannot falsely cancel fresh finalization: "+encoder.Error);
            Check(encoder.SourceFrames==1&&encoder.EncodedFrames==930&&encoder.DuplicatedFrames==929&&returned==1,"31-second static CFR output counts every repeat and returns retained frame");
        }
        Probe(idle,930,31);
        string paced=Path.Combine(_root,"720p30_3秒离线节奏编码.mp4");
        var pool=new ConcurrentQueue<byte[]>();for(int i=0;i<6;i++)pool.Enqueue(new byte[1280*720*4]);
        byte[] template=WindowPixels(1280,720);int released=0;var clock=Stopwatch.StartNew();
        using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,paced,1280,720,30))
        {
            clock.Restart();
            for(int i=0;i<90;i++)
            {
                double due=i/30.0;
                while(clock.Elapsed.TotalSeconds<due)Thread.Sleep(1);
                byte[] pixels;Check(pool.TryDequeue(out pixels),"720p source pool available at frame "+i);
                Buffer.BlockCopy(template,0,pixels,0,template.Length);
                int barX=i*12;for(int y=260;y<460;y++)for(int x=barX;x<barX+24;x++){int at=(y*1280+x)*4;pixels[at]=0;pixels[at+1]=230;pixels[at+2]=0;}
                Check(encoder.TrySubmit(pixels,due,p=>{pool.Enqueue(p);Interlocked.Increment(ref released);}),"720p paced frame "+i);
            }
            while(clock.Elapsed.TotalSeconds<3)Thread.Sleep(1);
            double productionSeconds=clock.Elapsed.TotalSeconds;var drainClock=Stopwatch.StartNew();encoder.Complete(3);
            bool finished=encoder.WaitForCompletion(15000);double drainSeconds=drainClock.Elapsed.TotalSeconds;
            Performance.Add(new {Kind="paced_synthetic_B G R A".Replace(" ",""),Width=1280,Height=720,RequestedFps=30,RequestedSeconds=3,ProductionSeconds=productionSeconds,FinalizeSeconds=drainSeconds,
                Received=encoder.ReceivedFrames,Accepted=encoder.SourceFrames,Encoded=encoder.EncodedFrames,Skipped=encoder.SkippedFrames,Duplicated=encoder.DuplicatedFrames,Encoder=encoder.EncoderName,
                Scope="synthetic pixel generation, pool and FFmpeg only; no game/WGC/FPS measurement"});
            Check(finished&&encoder.Success,"paced 720p encoder finalizes: "+encoder.Error);
            Check(encoder.SourceFrames==90&&encoder.EncodedFrames==90&&encoder.SkippedFrames==0&&encoder.DuplicatedFrames==0,"this machine encoded all 90 paced 720p frames without backlog drops");
            Check(released==90&&pool.Count==6,"720p pooled buffers all returned after finalization");
        }
        Probe(paced,90,3,1280,720);ColorMetadata(paced);
    }
    private static void CheckCenterCrop(string path)
    {
        string output=path+".bgra";Run(_ffmpeg,"-v error -nostdin -n -i "+GameDirectorRecordingEncoder.Quote(path)+" -frames:v 1 -f rawvideo -pix_fmt bgra "+GameDirectorRecordingEncoder.Quote(output));byte[] p=File.ReadAllBytes(output);
        int topLeft=(10*320+10)*4,bottomRight=(230*320+310)*4;
        Check(p[topLeft+2]>210&&p[topLeft]<15&&p[bottomRight]>210&&p[bottomRight+1]>210,"center crop excludes magenta outside-frustum sentinel without adding black bars");
        int red=(60*320+100)*4,green=(60*320+220)*4,blue=(180*320+100)*4,white=(180*320+220)*4;
        Check(p[red+2]>210&&p[red]<15&&p[red+1]<15,"BGRA red survives SDR color conversion without red blue swap");
        Check(p[green+1]>210&&p[green]<15&&p[green+2]<15,"BGRA green survives SDR color conversion");
        Check(p[blue]>210&&p[blue+1]<15&&p[blue+2]<15,"BGRA blue survives SDR color conversion without red blue swap");
        Check(p[white]>210&&p[white+1]>210&&p[white+2]>210,"neutral white remains neutral after matrix and range conversion");
        int squareWidth=0,squareHeight=0;for(int x=0;x<320;x++){int i=(120*320+x)*4;if(p[i]>90&&p[i]<140&&Math.Abs(p[i]-p[i+1])<5&&Math.Abs(p[i]-p[i+2])<5)squareWidth++;}
        for(int y=0;y<240;y++){int i=(y*320+160)*4;if(p[i]>90&&p[i]<140&&Math.Abs(p[i]-p[i+1])<5&&Math.Abs(p[i]-p[i+2])<5)squareHeight++;}
        Check(squareWidth>40&&Math.Abs(squareWidth-squareHeight)<=2,"center square keeps equal width and height after crop and resize");
        int center=(120*320+160)*4;Check(Math.Abs(p[center]-128)>3,"sRGB midtone is transformed rather than only retagged");
        string srgb=path+".srgb.bgra";
        Run(_ffmpeg,"-v error -nostdin -n -i "+GameDirectorRecordingEncoder.Quote(path)+" -frames:v 1 -vf "+GameDirectorRecordingEncoder.Quote("zscale=matrixin=709:transferin=709:primariesin=709:rangein=limited:matrix=gbr:transfer=iec61966-2-1:primaries=709:range=full,format=gbrp,format=bgra")+" -f rawvideo -pix_fmt bgra "+GameDirectorRecordingEncoder.Quote(srgb));
        byte[] restored=File.ReadAllBytes(srgb);Check(Math.Abs(restored[center]-128)<=3&&Math.Abs(restored[center+1]-128)<=3&&Math.Abs(restored[center+2]-128)<=3,"tagged BT709 transfer round-trips back to original sRGB neutral midtone");
    }
    private static void DecodedColor(string path,bool red)
    {
        string output=path+".bgra";Run(_ffmpeg,"-v error -nostdin -n -i "+GameDirectorRecordingEncoder.Quote(path)+" -frames:v 1 -f rawvideo -pix_fmt bgra "+GameDirectorRecordingEncoder.Quote(output));
        byte[] p=File.ReadAllBytes(output);Check(p.Length==320*240*4,"decoded pixel buffer size");Check(red ? p[2]>180&&p[0]<30 : p[0]>180&&p[2]<30,"independent camera color content");
    }
    private static void DecodedMotion(string path)
    {
        string output=path+".all.bgra";Run(_ffmpeg,"-v error -nostdin -n -i "+GameDirectorRecordingEncoder.Quote(path)+" -f rawvideo -pix_fmt bgra "+GameDirectorRecordingEncoder.Quote(output));
        byte[] p=File.ReadAllBytes(output);int frameBytes=320*240*4,last=19*frameBytes;
        Check(p.Length==20*frameBytes,"all changing frames decoded");int left=(80*320+8)*4,right=(80*320+236)*4;
        Check(p[left+1]>180&&p[left+2]<30,"first frame contains starting moving object");
        Check(p[last+right+1]>180&&p[last+right+2]<30&&p[last+left+2]>180,"last frame contains moved object and previous position cleared");
    }
    private static void WritePng(string path,byte[] pixels)
    {
        using(var bitmap=new Bitmap(320,240,PixelFormat.Format32bppArgb))
        {
            var data=bitmap.LockBits(new Rectangle(0,0,320,240),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{Marshal.Copy(pixels,0,data.Scan0,pixels.Length);}finally{bitmap.UnlockBits(data);}
            bitmap.Save(path,ImageFormat.Png);
        }
    }
    private static void PngVideo()
    {
        string framesA=Path.Combine(_root,"native png frames A"),framesB=Path.Combine(_root,"native png frames B");Directory.CreateDirectory(framesA);Directory.CreateDirectory(framesB);
        string a=Path.Combine(_root,"原生 PNG 管道镜头A.mp4"),b=Path.Combine(_root,"原生 PNG 管道镜头B.mp4");
        using(var ea=new GameDirectorRecordingEncoder(_ffmpeg,a,320,240,10,false,true,framesA))
        using(var eb=new GameDirectorRecordingEncoder(_ffmpeg,b,320,240,10,false,true,framesB))
        {
            for(int i=0;i<5;i++)
            {
                string pa=Path.Combine(framesA,"frame_"+i+".png"),pb=Path.Combine(framesB,"frame_"+i+".png");WritePng(pa,MovingPixels(i));WritePng(pb,Pixels(230,0,0));
                Check(GameDirectorRecordingPng.IsReady(pa,320,240)&&GameDirectorRecordingPng.IsReady(pb,320,240),"complete native PNG files detected "+i);
                Check(ea.TrySubmitPngFile(pa,i*.1)&&eb.TrySubmitPngFile(pb,i*.1),"two PNG file pipelines frame "+i);Thread.Sleep(100);
            }
            Reject(()=>ea.TrySubmitPngFile(Path.Combine(_root,"outside.png"),.6),"PNG encoder refuses files outside owned frame directory");
            ea.Complete(.5);eb.Complete(.5);Check(ea.WaitForCompletion(10000)&&eb.WaitForCompletion(10000)&&ea.Success&&eb.Success,"two native PNG pipeline MP4 outputs: "+ea.Error+eb.Error);
            Check(ea.SourceFrames==5&&ea.EncodedFrames==5&&eb.SourceFrames==5&&eb.EncodedFrames==5,"PNG pipeline frame accounting");
        }
        Check(Directory.GetFiles(framesA).Length==0&&Directory.GetFiles(framesB).Length==0,"only consumed owned frame files cleaned");Probe(a,5,.5);Probe(b,5,.5);DecodedColor(a,true);DecodedColor(b,false);
        string truncated=Path.Combine(framesA,"unfinished.png"),original=Path.Combine(framesA,"original.png");WritePng(original,Pixels(0,200,0));byte[] full=File.ReadAllBytes(original);var incomplete=new byte[full.Length-12];Array.Copy(full,incomplete,incomplete.Length);File.WriteAllBytes(truncated,incomplete);Check(!GameDirectorRecordingPng.IsReady(truncated,320,240),"unfinished PNG not accepted");
        Check(!GameDirectorRecordingPng.IsReady(original,640,480),"PNG dimensions checked before acceptance");
        Reject(()=>GameDirectorRecordingPng.ReadComplete(truncated,320,240),"PNG worker rejects incomplete input");
        string locked=Path.Combine(framesA,"locked.png");WritePng(locked,Pixels(0,200,0));using(var stream=new FileStream(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None))Check(!GameDirectorRecordingPng.IsReady(locked,320,240),"native writer still-open file not accepted");
        Check(GameDirectorRecordingPng.IsReady(locked,320,240),"native writer closed complete file accepted");
    }
    private static void ErrorPaths()
    {
        Reject(()=>new GameDirectorRecordingEncoder("missing.exe",Path.Combine(_root,"missing.mp4"),320,240,30),"missing encoder refuses recording");
        Reject(()=>new GameDirectorRecordingEncoder(_ffmpeg,Path.Combine(_root,"镜头一 & 正常.mp4"),320,240,20),"existing video never overwritten");
        string empty=Path.Combine(_root,"empty.mp4");using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,empty,320,240,20)){encoder.Complete(0);Check(encoder.WaitForCompletion(10000)&&!encoder.Success&&!File.Exists(empty),"zero capture never claims video");}
        string cancelled=Path.Combine(_root,"cancelled.mp4");using(var encoder=new GameDirectorRecordingEncoder(_ffmpeg,cancelled,320,240,20)){Reject(()=>encoder.TrySubmit(new byte[3],0),"wrong frame size refused");encoder.TrySubmit(Pixels(0,0,0),0);encoder.Cancel("test cancellation");Check(encoder.WaitForCompletion(10000)&&!encoder.Success&&!File.Exists(cancelled),"cancel does not promote unfinished file");}
        string full=Path.Combine(_root,"queuefull.mp4");int returned=0;
        using(var encoder=new GameDirectorRecordingEncoder(_fixture,full,320,240,20))
        {
            var clock=Stopwatch.StartNew();for(int i=0;i<30;i++)Check(encoder.TrySubmit(Pixels(0,0,0),i/20.0,p=>Interlocked.Increment(ref returned)),"saturated queue remains nonblocking "+i);
            Check(clock.ElapsedMilliseconds<2000&&encoder.QueueSkippedFrames>0&&encoder.Error=="","bounded backlog drops are explicit and do not stall game thread");
            Check(encoder.SourceFrames+encoder.SkippedFrames==encoder.ReceivedFrames&&encoder.ReceivedFrames==30,"queue drop accounting remains complete");
            encoder.Cancel("queue saturation fixture");Check(encoder.WaitForCompletion(10000)&&!encoder.Success,"blocked encoder cancellation cleans owned process");
            Check(returned==30&&encoder.ReleasedBuffers==30,"cancel releases retained pending and queued pooled buffers");
            Check(!encoder.TrySubmit(Pixels(0,0,0),2,p=>Interlocked.Increment(ref returned))&&returned==31,"stopped encoder returns incoming pooled buffer");
        }
    }
    private static string Run(string executable,string arguments)
    {
        using(var process=new Process {StartInfo=new ProcessStartInfo {FileName=executable,Arguments=arguments,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true,RedirectStandardError=true}})
        {process.Start();string stdout=process.StandardOutput.ReadToEnd();string stderr=process.StandardError.ReadToEnd();if(!process.WaitForExit(15000)){process.Kill();throw new Exception("tool timeout");}if(process.ExitCode!=0)throw new Exception(stderr);return stdout;}
    }
}
