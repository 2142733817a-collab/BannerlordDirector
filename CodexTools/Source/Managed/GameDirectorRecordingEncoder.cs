using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BannerlordAnimationRender
{
    // A bounded producer/consumer pipe. The render thread only submits a complete
    // owned frame; all pipe writes, process waiting, encoding and finalization run
    // on the worker. Over-rate and back-pressure drops are counted, never allowed
    // to block the game or grow an unbounded queue. Submitted byte arrays are owned
    // by this encoder and must not be reused by the producer.
    public sealed class GameDirectorRecordingEncoder : IDisposable
    {
        private sealed class Frame { public byte[] Pixels; public string File; public double Time; public Action<byte[]> Release; }
        private readonly BlockingCollection<Frame> _frames;
        private readonly Process _process;
        private readonly Task _worker;
        private readonly object _sync = new object();
        private readonly StringBuilder _stderr = new StringBuilder();
        private readonly int _frameBytes, _fps;
        private readonly string _partialPath, _finalPath;
        private readonly bool _inputPng;
        private readonly string _frameDirectory;
        private readonly int _width, _height;
        private readonly int _sourceWidth, _sourceHeight;
        private volatile string _error;
        private volatile bool _complete, _accepting = true, _success;
        private double _endTime;
        private int _sourceFrames, _encodedFrames, _duplicates, _receivedFrames, _sameBucketSkipped, _queueSkipped, _terminalSkipped, _releasedBuffers;
        private int _lastQueuedBucket = -1;
        private double _lastReceivedTime = -1;
        private readonly Timer _watchdog;
        private long _lastProgress;
        public int SourceFrames { get { return Volatile.Read(ref _sourceFrames); } }
        public int EncodedFrames { get { return Volatile.Read(ref _encodedFrames); } }
        public int DuplicatedFrames { get { return Volatile.Read(ref _duplicates); } }
        public int ReceivedFrames { get { return Volatile.Read(ref _receivedFrames); } }
        public int SameBucketSkippedFrames { get { return Volatile.Read(ref _sameBucketSkipped); } }
        public int QueueSkippedFrames { get { return Volatile.Read(ref _queueSkipped); } }
        public int TerminalSkippedFrames { get { return Volatile.Read(ref _terminalSkipped); } }
        public int SkippedFrames { get { return SameBucketSkippedFrames + QueueSkippedFrames + TerminalSkippedFrames; } }
        public int ReleasedBuffers { get { return Volatile.Read(ref _releasedBuffers); } }
        public double SourceFramesPerSecond { get { lock (_sync) { return _sourceFrames / SampleDuration(); } } }
        public double ReceivedFramesPerSecond { get { lock (_sync) { return _receivedFrames / SampleDuration(); } } }
        public string EncoderName { get { return "libx264/ultrafast"; } }
        public bool IsComplete { get { return _complete; } }
        public bool Success { get { return _success; } }
        public string Error { get { return _error ?? ""; } }
        public string OutputPath { get { return _success ? _finalPath : _partialPath; } }

        public GameDirectorRecordingEncoder(string executable, string outputPath, int width, int height, int fps, bool flipVertical = false, bool inputPng = false, string frameDirectory = null, int sourceWidth = 0, int sourceHeight = 0)
        {
            if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) throw new FileNotFoundException("找不到视频编码器。", executable);
            if (width < 2 || height < 2 || width % 2 != 0 || height % 2 != 0 || (long)width * height > 8294400 || fps < 1 || fps > 60) throw new ArgumentException("编码分辨率或帧率无效。");
            _finalPath = Path.GetFullPath(outputPath); _partialPath = _finalPath + ".partial.mp4";
            if (!string.Equals(Path.GetExtension(_finalPath), ".mp4", StringComparison.OrdinalIgnoreCase) || File.Exists(_finalPath) || File.Exists(_partialPath)) throw new IOException("视频目标须为尚不存在的 MP4 文件。");
            if (!Directory.Exists(Path.GetDirectoryName(_finalPath))) throw new DirectoryNotFoundException("视频目标文件夹不存在。");
            if (sourceWidth == 0) sourceWidth = width;
            if (sourceHeight == 0) sourceHeight = height;
            if (sourceWidth < 2 || sourceHeight < 2 || sourceWidth > 16384 || sourceHeight > 16384 || (long)sourceWidth * sourceHeight > 33177600) throw new ArgumentException("采集窗口分辨率无效。");
            if (inputPng && (sourceWidth != width || sourceHeight != height)) throw new ArgumentException("旧 PNG 管道须使用相同的采集与输出分辨率。");
            _frameBytes = checked(sourceWidth * sourceHeight * 4); _fps = fps;
            _width = width; _height = height; _inputPng = inputPng;
            _sourceWidth = sourceWidth; _sourceHeight = sourceHeight;
            if (inputPng && frameDirectory != null) _frameDirectory = Path.GetFullPath(frameDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            _frames = new BlockingCollection<Frame>(Math.Max(2, Math.Min(6, 33554432 / _frameBytes)));
            var args = new StringBuilder("-hide_banner -loglevel warning -nostdin -n -filter_threads 2 ");
            if (inputPng) args.Append("-f image2pipe -vcodec png");
            else args.Append("-f rawvideo -pixel_format bgra -video_size ").Append(sourceWidth.ToString(CultureInfo.InvariantCulture)).Append('x').Append(sourceHeight.ToString(CultureInfo.InvariantCulture));
            args.Append(" -framerate ").Append(fps.ToString(CultureInfo.InvariantCulture)).Append(" -i pipe:0 -an ");
            // WGC delivers top-down full-range BGRA in the SDR sRGB transfer curve.
            // Convert the actual transfer curve as well as the RGB/YUV matrix;
            // tagging already converted pixels alone is insufficient. The main
            // camera compensates its FOV for the window aspect. Center crop to the
            // saved camera aspect before scaling, so output preserves that frustum.
            int cropWidth = Math.Max(2, Math.Min(sourceWidth, (int)((long)sourceHeight * width / height)) & ~1);
            int cropHeight = Math.Max(2, Math.Min(sourceHeight, (int)((long)sourceWidth * height / width)) & ~1);
            var filter = new StringBuilder();
            if (flipVertical) filter.Append("vflip,");
            filter.Append("crop=").Append(cropWidth.ToString(CultureInfo.InvariantCulture)).Append(':').Append(cropHeight.ToString(CultureInfo.InvariantCulture)).Append(":(iw-ow)/2:(ih-oh)/2,")
                .Append("scale=").Append(width.ToString(CultureInfo.InvariantCulture)).Append(':').Append(height.ToString(CultureInfo.InvariantCulture))
                .Append(":flags=fast_bilinear:in_range=pc:out_range=pc,format=gbrp,")
                .Append("zscale=matrixin=gbr:transferin=iec61966-2-1:primariesin=709:rangein=full:matrix=709:transfer=709:primaries=709:range=limited,format=yuv420p,")
                .Append("setsar=1");
            args.Append("-vf ").Append(Quote(filter.ToString())).Append(" -c:v libx264 -preset ultrafast -crf 18 -threads 2 -pix_fmt yuv420p -color_range tv -colorspace bt709 -color_trc bt709 -color_primaries bt709 -movflags +faststart -f mp4 ").Append(Quote(_partialPath));
            _process = new Process { StartInfo = new ProcessStartInfo {
                FileName = Path.GetFullPath(executable), Arguments = args.ToString(), UseShellExecute = false,
                RedirectStandardInput = true, RedirectStandardError = true, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            } };
            _process.ErrorDataReceived += (sender, e) => { if (e.Data == null) return; lock (_sync) { if (_stderr.Length < 8192) _stderr.AppendLine(e.Data); } };
            try { if (!_process.Start()) throw new IOException("视频编码器未能启动。"); _process.BeginErrorReadLine(); }
            catch { _frames.Dispose(); _process.Dispose(); throw; }
            _lastProgress = Stopwatch.GetTimestamp();
            _watchdog = new Timer(Watchdog, null, 1000, 1000);
            _worker = Task.Run((Action)Encode);
        }

        public bool TrySubmit(byte[] pixels, double timestamp)
        {
            return TrySubmit(pixels, timestamp, null);
        }
        // After a normal return (including false), ownership passes here. A thrown
        // argument-validation exception leaves ownership with the caller. The
        // previous frame stays leased until all CFR repeats using it are written.
        public bool TrySubmit(byte[] pixels, double timestamp, Action<byte[]> releaseBuffer)
        {
            if (pixels == null || (!_inputPng && pixels.Length != _frameBytes) || !GameDirectorCameraDefinition.Range(timestamp, 0, 86410)) throw new ArgumentException("视频帧大小或时间戳无效。");
            if (_inputPng) GameDirectorRecordingPng.Validate(pixels, _width, _height);
            return Submit(new Frame { Pixels = pixels, Time = timestamp, Release = releaseBuffer });
        }
        public bool TrySubmitPngFile(string path, double timestamp)
        {
            if (!_inputPng || _frameDirectory == null) throw new InvalidOperationException("此录像编码器未配置原生 PNG 帧目录。");
            string full = Path.GetFullPath(path);
            if (!full.StartsWith(_frameDirectory, StringComparison.OrdinalIgnoreCase) || !string.Equals(Path.GetDirectoryName(full) + Path.DirectorySeparatorChar, _frameDirectory, StringComparison.OrdinalIgnoreCase) || !string.Equals(Path.GetExtension(full), ".png", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("原生录像帧超出当前镜头的专属帧目录。");
            if (!GameDirectorCameraDefinition.Range(timestamp, 0, 86410)) throw new ArgumentException("视频时间戳无效。");
            return Submit(new Frame { File = full, Time = timestamp });
        }
        private bool Submit(Frame frame)
        {
            lock (_sync)
            {
                if (!_accepting || _complete || _error != null) { ReleaseFrame(frame); return false; }
                if (frame.Time < _lastReceivedTime) throw new ArgumentException("视频帧时间戳倒退。");
                _lastReceivedTime = frame.Time;
                Interlocked.Increment(ref _receivedFrames);
                int bucket = TimeBucket(frame.Time);
                if (bucket <= _lastQueuedBucket) { Interlocked.Increment(ref _sameBucketSkipped); DiscardOwnedPng(frame); ReleaseFrame(frame); return true; }
                try
                {
                    if (_frames.TryAdd(frame)) { _lastQueuedBucket = bucket; Interlocked.Increment(ref _sourceFrames); return true; }
                    Interlocked.Increment(ref _queueSkipped); DiscardOwnedPng(frame); ReleaseFrame(frame); return true;
                }
                catch (InvalidOperationException) { ReleaseFrame(frame); return false; }
            }
        }
        // Nearest-slot assignment tolerates normal capture jitter around n/fps.
        // Floor alone drops alternate frames in a 30 fps stream at 0,.032,.067,.099.
        private int TimeBucket(double timestamp) { return (int)Math.Floor(timestamp * _fps + .5 + .000001); }
        private double SampleDuration() { return Math.Max(1.0 / _fps, _endTime > 0 ? _endTime : _lastReceivedTime + 1.0 / _fps); }
        private static void DiscardOwnedPng(Frame frame)
        {
            if (frame.File == null) return;
            try { File.Delete(frame.File); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        private void ReleaseFrame(Frame frame)
        {
            if (frame == null || frame.Release == null) return;
            Action<byte[]> release = frame.Release; frame.Release = null;
            try { release(frame.Pixels); }
            catch (Exception ex) { lock (_sync) { if (_error == null) _error = "采集缓冲归还失败：" + ex.Message; } }
            finally { Interlocked.Increment(ref _releasedBuffers); }
        }

        public void Complete(double duration)
        {
            if (!GameDirectorCameraDefinition.Range(duration, 0, 86410)) throw new ArgumentException("视频时长无效。");
            lock (_sync)
            {
                if (!_accepting) return;
                if (duration + .000001 < _lastReceivedTime) throw new ArgumentException("视频结束时间不能早于最后采集帧。");
                // A static WGC window may send only idle heartbeats for minutes.
                // Final CFR filling is fresh work, not a pipe stalled since its
                // last changed pixel. Reset the timeout before publishing draining.
                Interlocked.Exchange(ref _lastProgress, Stopwatch.GetTimestamp());
                _endTime = duration; _accepting = false; _frames.CompleteAdding();
            }
        }

        public void Cancel(string reason)
        {
            Fail(string.IsNullOrWhiteSpace(reason) ? "录像已取消。" : reason);
            KillOwnedProcess();
        }

        private void Fail(string reason)
        {
            lock (_sync) { if (_error == null) _error = reason; if (_accepting) { _accepting = false; _frames.CompleteAdding(); } }
        }

        private void Encode()
        {
            byte[] previous = null, candidatePixels = null;
            Frame previousFrame = null, candidateFrame = null, pendingFrame = null;
            int nextFrame = 0; double previousTime = -1;
            try
            {
                Stream pipe = _process.StandardInput.BaseStream;
                foreach (Frame frame in _frames.GetConsumingEnumerable())
                {
                    pendingFrame = frame;
                    byte[] pixels = frame.Pixels;
                    if (frame.File != null)
                    {
                        pixels = GameDirectorRecordingPng.ReadComplete(frame.File, _width, _height);
                        File.Delete(frame.File); // only files from our dedicated current-session frame directory
                    }
                    if (frame.Time <= previousTime) throw new IOException("视频帧时间戳倒退或重复。");
                    previousTime = frame.Time;
                    // Retain one candidate until the next slot or final duration is
                    // known. Rounding a 60 fps source's last sample at .9833s to
                    // slot 30 must not make a 1s/30fps recording contain 31 frames.
                    if (candidateFrame != null) WriteSample(pipe, candidateFrame, candidatePixels, TimeBucket(candidateFrame.Time), ref previous, ref previousFrame, ref nextFrame);
                    candidateFrame = frame; candidatePixels = pixels; pendingFrame = null;
                }
                int target = (int)Math.Ceiling(_endTime * _fps - .000001);
                if (candidateFrame != null)
                {
                    int desired = TimeBucket(candidateFrame.Time);
                    if (desired < target || (previous == null && target > 0))
                        WriteSample(pipe, candidateFrame, candidatePixels, Math.Min(desired, target - 1), ref previous, ref previousFrame, ref nextFrame);
                    else
                    {
                        Interlocked.Decrement(ref _sourceFrames); Interlocked.Increment(ref _terminalSkipped); ReleaseFrame(candidateFrame);
                    }
                    candidateFrame = null; candidatePixels = null;
                }
                if (nextFrame > target) throw new IOException("视频帧数量超出结束时间。");
                while (previous != null && nextFrame < target) { Write(pipe, previous); nextFrame++; Interlocked.Increment(ref _duplicates); }
                ReleaseFrame(previousFrame); previousFrame = null;
                _process.StandardInput.Close();
                if (!_process.WaitForExit(30000)) { KillOwnedProcess(); throw new IOException("视频编码收尾超时。"); }
                _process.WaitForExit(); // drain asynchronous stderr after exit
                if (_process.ExitCode != 0) { string details; lock (_sync) details = _stderr.ToString(); throw new IOException("FFmpeg 编码失败（" + _process.ExitCode + "）：" + details); }
                if (_sourceFrames == 0 || !File.Exists(_partialPath) || new FileInfo(_partialPath).Length <= 32) throw new IOException("没有捕获到有效画面，未生成视频。");
                if (_error == null) { PromoteCompletedOutput(); _success = true; }
            }
            catch (Exception ex) { Fail(ex.Message); KillOwnedProcess(); }
            finally
            {
                _accepting = false;
                ReleaseFrame(pendingFrame); ReleaseFrame(candidateFrame); ReleaseFrame(previousFrame);
                Frame remaining;
                while (_frames.TryTake(out remaining)) { DiscardOwnedPng(remaining); ReleaseFrame(remaining); }
                _complete = true; _watchdog.Dispose(); _process.Dispose(); _frames.Dispose();
            }
        }
        private void WriteSample(Stream pipe, Frame frame, byte[] pixels, int desired, ref byte[] previous, ref Frame previousFrame, ref int nextFrame)
        {
            if (desired < nextFrame) throw new IOException("视频采样时序无效。");
            // CFR repeats preserve time; they are not reported as new captures.
            if (previous == null) previous = pixels;
            while (nextFrame < desired) { Write(pipe, previous); nextFrame++; Interlocked.Increment(ref _duplicates); }
            Write(pipe, pixels); nextFrame++;
            ReleaseFrame(previousFrame); previous = pixels; previousFrame = frame;
        }
        private void Write(Stream pipe, byte[] pixels)
        {
            pipe.Write(pixels, 0, pixels.Length); Interlocked.Increment(ref _encodedFrames);
            Interlocked.Exchange(ref _lastProgress, Stopwatch.GetTimestamp());
        }
        private void PromoteCompletedOutput()
        {
            // A just-closed MP4 may briefly be held by a Windows indexer/AV reader.
            // Retry only sharing/lock violations, on this worker, without replacing
            // an existing destination or masking permissions/disk errors.
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(_partialPath, _finalPath); return; }
                catch (IOException ex)
                {
                    int code = ex.HResult & 0xffff;
                    if ((code != 32 && code != 33) || attempt >= 19) throw;
                    Thread.Sleep(50);
                }
            }
        }
        private void Watchdog(object state)
        {
            // Read phase and progress under Complete's lock: otherwise an old
            // idle timestamp read just before Complete can cancel fresh draining.
            lock (_sync)
            {
                if (_complete || _error != null) return;
                double stalled = (Stopwatch.GetTimestamp() - Interlocked.Read(ref _lastProgress)) / (double)Stopwatch.Frequency;
                try { if ((_frames.Count > 0 || !_accepting) && stalled > 30) Cancel("视频编码器 30 秒没有进展，已停止此镜头。"); }
                catch (ObjectDisposedException) { /* Worker completed between the check and queue access. */ }
            }
        }
        private void KillOwnedProcess() { try { if (!_process.HasExited) _process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
        public bool WaitForCompletion(int milliseconds) { return _worker.Wait(milliseconds); }
        public void Dispose() { if (!_complete) Cancel("录像服务已释放。"); }

        // ProcessStartInfo launches the exact executable directly, without a shell.
        // Windows command-line quoting handles spaces, Unicode and trailing slashes.
        internal static string Quote(string value)
        {
            if (value == null || value.IndexOf('\0') >= 0 || value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0) throw new ArgumentException("路径包含无效字符。");
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') result.Append('\\', slashes * 2 + 1).Append('"');
                else result.Append('\\', slashes).Append(c);
                slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }
    }
}
