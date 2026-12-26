using System;
using System.Diagnostics;
using System.Threading;
using BannerlordAnimationRender;

public static class WindowCaptureReceiverHarness
{
    private static int _tests;
    private static string _helper;
    private static void Assert(bool condition, string label) { if (!condition) throw new Exception(label); _tests++; Console.WriteLine("PASS " + label); }
    private static void Until(Func<bool> condition, string label, int timeout = 7500)
    {
        var clock = Stopwatch.StartNew(); while (!condition()) { if (clock.ElapsedMilliseconds > timeout) throw new Exception("Timeout: " + label); Thread.Sleep(5); }
    }
    private static GameDirectorWindowCapture Capture(int mode)
    { return new GameDirectorWindowCapture(_helper, new IntPtr(1), Process.GetCurrentProcess().Id, mode); }
    private static void Fault(int mode, string label)
    {
        using (var capture = Capture(mode))
        {
            Until(() => capture.IsComplete, label); Assert(capture.Error.Length > 0, label);
        }
    }
    public static int Main(string[] args)
    {
        _helper = args[0];
        try
        {
            Assert(GameDirectorWindowCapture.ReadAudioCommit("BARA complete frames=48000 bytes=192000 packets=100")==192000,
                "only full stereo PCM commit accepted");
            foreach (string bad in new[] { null, "BARA ready", "BARA complete frames=0 bytes=0", "BARA complete frames=1 bytes=8",
                "BARA complete frames=-1 bytes=-4", "BARA complete frames=9223372036854775807 bytes=4", "BARA failed" })
                Assert(GameDirectorWindowCapture.ReadAudioCommit(bad)==0,"invalid helper audio commit rejected");
            using (var capture = Capture(1))
            {
                Until(() => capture.ReceivedFrames == 1, "partial frame read");
                Assert(capture.IsReady && capture.Width == 2 && capture.Height == 2, "header dimensions");
                byte[] frame; double time;
                Assert(capture.TryTakeFrame(out frame, out time) && frame.Length == 16 && frame[15] == 15 && time == 0, "partial pipe reads preserve exact BGRA");
                capture.ReturnFrame(frame);
                Assert(!capture.TryTakeFrame(out frame, out time), "mailbox transfers ownership once");
                capture.Stop(); Until(() => capture.IsComplete, "normal stop"); Assert(capture.Error.Length == 0, "graceful stop succeeds");
            }
            Fault(2, "invalid magic rejected"); Fault(3, "oversized dimensions rejected before allocation");
            Fault(4, "wrong payload length rejected"); Fault(5, "non-monotonic timestamps rejected");
            Fault(6, "unexpected EOF rejected"); Fault(7, "nonzero helper exit rejected");
            Fault(8, "truncated pixel payload rejected"); Fault(11, "partial frame header rejected"); Fault(12, "negative timestamp rejected");
            Fault(16, "heartbeat cannot mask invalid pixel length"); Fault(17, "out-of-order heartbeat rejected");
            Fault(18, "old protocol version rejected"); Fault(19, "pixels must advance past heartbeat timestamp");
            using (var capture = Capture(14))
            {
                Until(() => capture.IsComplete, "initialization failure");
                Assert(capture.Error.Contains("Synthetic HDR rejection"), "initialization stderr survives missing header");
            }
            using (var capture = Capture(20))
            {
                Until(() => capture.IsComplete, "v0.9.2 PID error");
                Assert(!capture.IsReady && capture.ReceivedFrames == 0, "no invented frame on host rejection");
                Assert(capture.Error.Contains("未识别") && !capture.Error.Contains("不完整") && !capture.Error.Contains("BARC"),
                    "game host error replaces misleading truncated-stream notice");
                Assert(capture.Diagnostics.Contains("target PID is not a Bannerlord game process"), "original native error retained");
            }
            using (var capture = Capture(21))
            {
                Until(() => capture.IsComplete, "unloaded launcher");
                Assert(capture.Error.Contains("启动器尚未载入游戏引擎"), "bare launcher is rejected with specific message");
            }
            using (var capture = Capture(22))
            {
                Until(() => capture.ReceivedFrames == 1, "launcher game first frame");
                capture.Stop(); Until(() => capture.IsComplete, "launcher game stop");
                Assert(capture.Error.Length == 0 && capture.IsReady && capture.Diagnostics.Contains("host=launcher-engine"),
                    "launcher diagnostic does not pollute the binary stream");
            }
            Assert(GameDirectorWindowCapture.CaptureFailure("short", "BARC host=launcher-engine pid=1\r\nBARC error: target game window is minimized\r\nBARC stats written=0").Contains("前台"),
                "native error is extracted between diagnostic lines");
            Assert(GameDirectorWindowCapture.CaptureFailure("short", "BARC host=direct pid=1") == "short",
                "a successful identity check cannot hide a later protocol failure");
            Assert(GameDirectorWindowCapture.CaptureFailure("short", "BARC error: unexpected test").Contains("unexpected test"),
                "unknown errors still have a readable reason");
            using (var capture = Capture(9))
            {
                Until(() => capture.ReceivedFrames == 100, "rapid frames");
                Assert(capture.SkippedFrames == 99, "single mailbox counts all overwritten frames");
                byte[] frame; double time;
                Assert(capture.TryTakeFrame(out frame, out time) && frame[0] == 99 && Math.Abs(time - 3.299967) < .000001, "mailbox delivers newest frame and its timestamp");
                capture.ReturnFrame(frame); capture.ReturnFrame(frame); Assert(true, "duplicate return is harmless");
                capture.Stop(); Until(() => capture.IsComplete, "rapid capture stop");
                capture.ReturnFrame(frame); Assert(capture.Error.Length == 0, "return after completion is safe");
            }
            using (var capture = Capture(10))
            {
                Assert(!capture.IsReady && !capture.IsComplete, "constructor does not wait for header");
                capture.Stop(); Until(() => capture.IsComplete, "preheader stop"); Assert(capture.Error.Length == 0, "stop before header is allowed");
            }
            using (var capture = Capture(13))
            {
                Until(() => capture.ReceivedFrames == 1, "noncooperative helper ready");
                var clock = Stopwatch.StartNew(); capture.Stop();
                Assert(clock.ElapsedMilliseconds < 200, "stop does not block the caller");
                Until(() => capture.IsComplete, "noncooperative helper timeout");
                Assert(capture.Error.Contains("超时"), "stop watchdog ends only owned helper with explicit error");
            }
            using (var capture = Capture(15))
            {
                Until(() => capture.HeartbeatCount == 24, "idle heartbeats beyond frame timeout", 15000);
                Assert(!capture.IsComplete && capture.Error.Length == 0, "idle heartbeat keeps a static capture alive beyond 10 seconds");
                Assert(capture.ReceivedFrames == 1 && capture.SkippedFrames == 0, "heartbeat does not inflate source or skipped frame counts");
                byte[] frame; double time;
                Assert(capture.TryTakeFrame(out frame, out time) && frame[15] == 15 && time == 0, "heartbeat leaves the last pixel frame and timestamp unchanged");
                capture.ReturnFrame(frame);
                Assert(!capture.TryTakeFrame(out frame, out time), "heartbeat never becomes a pixel frame");
                capture.Stop(); Until(() => capture.IsComplete, "idle heartbeat stop"); Assert(capture.Error.Length == 0, "idle heartbeat capture stops cleanly");
            }
            bool denied = false;
            try { using (new GameDirectorWindowCapture(_helper, new IntPtr(1), -1, 30)) { } } catch (ArgumentException) { denied = true; }
            Assert(denied, "another process cannot be targeted");
            denied = false;
            try { using (new GameDirectorWindowCapture(_helper, IntPtr.Zero, Process.GetCurrentProcess().Id, 30)) { } } catch (ArgumentException) { denied = true; }
            Assert(denied, "zero window rejected");
            Console.WriteLine("Window capture receiver: " + _tests + " checks passed; synthetic protocol only, no window captured."); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
