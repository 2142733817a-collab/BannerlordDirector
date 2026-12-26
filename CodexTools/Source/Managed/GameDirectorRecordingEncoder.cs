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
        private readonly string _executable, _partialPath, _finalPath;
        private readonly bool _inputPng;
        private readonly string _frameDirectory;
        private readonly int _width, _height;
        private readonly int _sourceWidth, _sourceHeight;
        private volatile string _error;
        private volatile bool _complete, _accepting = true, _success;
        private const int AudioRate = 48000, AudioFrameBytes = 4; // stereo s16le
        private string _audioPath;
        private double _audioOffset;
        private volatile string _audioWarning;
        private volatile bool _hasAudio;
        private bool _muxing, _publishing;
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
        public bool HasAudio { get { return _hasAudio; } }
        public string AudioWarning { get { return _audioWarning ?? ""; } }
        public string Error { get { return _error ?? ""; } }
        public string OutputPath { get { return _success ? _finalPath : _partialPath; } }

        public GameDirectorRecordingEncoder(string executable, string outputPath, int width, int height, int fps, bool flipVertical = false, bool inputPng = false, string frameDirectory = null, int sourceWidth = 0, int sourceHeight = 0)
        {
            if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) throw new FileNotFoundException("找不到视频编码器。", executable);
            _executable = Path.GetFullPath(executable);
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
                FileName = _executable, Arguments = args.ToString(), UseShellExecute = false,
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
            EndFrames(duration, null, 0);
        }

        // The capture helper must have closed the PCM file. Keep it owned by
        // the caller until IsComplete, including on cancellation or fallback.
        public void CompleteWithAudio(double duration, string pcmPath, double firstTimestamp)
        {
            EndFrames(duration, pcmPath ?? "", firstTimestamp);
        }

        private void EndFrames(double duration, string pcmPath, double firstTimestamp)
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
                _audioPath = pcmPath; _audioOffset = firstTimestamp;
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
            lock (_sync)
            {
                if (_publishing || _success) return;
                if (_error == null) _error = reason;
                if (_accepting) { _accepting = false; _frames.CompleteAdding(); }
            }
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
                if (_error == null) PublishRecording();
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
        private void PublishRecording()
        {
            if (_audioPath != null)
            {
                // Preserve the completed H.264 file throughout the optional
                // second pass. Failure to add audio must not lose the take.
                lock (_sync) { if (_error != null) return; _muxing = true; }
                string muxPath = null;
                try
                {
                    MuxGameAudio(out muxPath);
                    PromoteCompletedOutput(muxPath, true);
                    if (_success) { muxPath = null; DeleteTemporary(_partialPath); }
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is TimeoutException ||
                    ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException ||
                    ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is OperationCanceledException)
                {
                    if (_error != null) return;
                    _audioWarning = (ex is InvalidDataException || ex is TimeoutException ? ex.Message : "无法合入游戏声音。") + "已保留无声画面。";
                }
                finally { if (muxPath != null) DeleteTemporary(muxPath); }
            }
            PromoteCompletedOutput(_partialPath, false);
        }

        private void MuxGameAudio(out string muxPath)
        {
            muxPath = null;
            if (string.IsNullOrWhiteSpace(_audioPath) || !Path.IsPathRooted(_audioPath) ||
                !GameDirectorCameraDefinition.Range(_audioOffset, 0, 86410))
                throw new InvalidDataException("本次没有可用的游戏声音。");
            string input = Path.GetFullPath(_audioPath);
            if (input.StartsWith(@"\\", StringComparison.Ordinal) || input.IndexOf(':', 2) >= 0 || !File.Exists(input) ||
                (File.GetAttributes(input) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("游戏声音文件不可用。");
            long start = (long)Math.Round(_audioOffset * AudioRate, MidpointRounding.AwayFromZero);
            long count = (long)Math.Round(_endTime * AudioRate, MidpointRounding.AwayFromZero);
            // Keep the same bytes read-only between inspection and encoding.
            using (var pcm = RetrySharing(() => new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan)))
            {
                if (pcm.Length % AudioFrameBytes != 0 || pcm.Length <= start * AudioFrameBytes || count == 0)
                    throw new InvalidDataException("游戏声音不完整或与画面没有重叠。");
                pcm.Position = start * AudioFrameBytes;
                if (!HasSignal(pcm, Math.Min(count * AudioFrameBytes, pcm.Length - pcm.Position)))
                    throw new InvalidDataException("录制时段内没有检测到游戏声音。");
                // BARC timestamps start at the helper's epoch. Frames before
                // the first accepted WGC frame (including warm-up) are omitted.
                string filter = string.Format(CultureInfo.InvariantCulture,
                    "atrim=start_sample={0}:end_sample={1},asetpts=PTS-STARTPTS,apad=whole_len={2},atrim=end_sample={2}",
                    start, start + count, count);
                // Stay below MAX_PATH even for a 225-character camera folder.
                string candidate = Path.Combine(Path.GetDirectoryName(_finalPath), "a" + Guid.NewGuid().ToString("N").Substring(0, 20) + ".partial.mp4");
                if (File.Exists(candidate) || Directory.Exists(candidate)) throw new IOException("合成文件名冲突。");
                string args = "-hide_banner -loglevel error -nostdin -n -xerror -abort_on empty_output+empty_output_stream" +
                    " -nostats -progress pipe:2 -filter_threads 1 -i " + Quote(_partialPath) +
                    " -f s16le -ar 48000 -ac 2 -i " + Quote(input) +
                    " -map 0:v:0 -map 1:a:0 -c:v copy -af " + Quote(filter) +
                    " -c:a aac -b:a 192k -threads:a 1 -movflags +faststart -f mp4 " + Quote(candidate);
                muxPath = candidate;
                RunAudioMux(args);
                if (!File.Exists(muxPath) || new FileInfo(muxPath).Length <= 32)
                    throw new InvalidDataException("合成文件不完整。");
            }
        }

        private bool HasSignal(Stream pcm, long bytes)
        {
            var buffer = new byte[65536];
            while (bytes > 0)
            {
                if (_error != null) throw new OperationCanceledException();
                int read = pcm.Read(buffer, 0, (int)Math.Min(bytes, buffer.Length));
                if (read == 0) throw new EndOfStreamException();
                for (int i = 0; i < read; ++i) if (buffer[i] != 0) return true;
                bytes -= read;
            }
            return false;
        }

        private void RunAudioMux(string args)
        {
            if (_error != null) throw new OperationCanceledException();
            using (var mux = new Process { StartInfo = new ProcessStartInfo {
                FileName = _executable, Arguments = args, UseShellExecute = false,
                RedirectStandardError = true, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            } })
            {
                long lastChange = Stopwatch.GetTimestamp(), position = -1;
                mux.ErrorDataReceived += (sender, e) =>
                {
                    const string key = "out_time_us=";
                    long value;
                    if (e.Data != null && e.Data.StartsWith(key, StringComparison.Ordinal) &&
                        long.TryParse(e.Data.Substring(key.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > position)
                    {
                        position = value;
                        Interlocked.Exchange(ref lastChange, Stopwatch.GetTimestamp());
                    }
                };
                if (!mux.Start()) throw new IOException("无法启动音频编码器。");
                try
                {
                    mux.BeginErrorReadLine();
                    while (!mux.WaitForExit(100))
                    {
                        if (_error != null) throw new OperationCanceledException();
                        if (Stopwatch.GetTimestamp() - Interlocked.Read(ref lastChange) > 30L * Stopwatch.Frequency)
                            throw new TimeoutException("游戏声音合成超时。");
                    }
                    mux.WaitForExit();
                    if (mux.ExitCode != 0) throw new InvalidDataException("游戏声音合成失败（" + mux.ExitCode + "）。");
                }
                finally
                {
                    if (!mux.HasExited) { mux.Kill(); mux.WaitForExit(1000); }
                }
            }
        }

        private void PromoteCompletedOutput(string source, bool hasAudio)
        {
            RetrySharing(() =>
            {
                lock (_sync)
                {
                    if (_error != null) return false;
                    _publishing = true;
                }
                try
                {
                    File.Move(source, _finalPath);
                    _hasAudio = hasAudio; _success = true; return true;
                }
                finally { lock (_sync) _publishing = false; }
            });
        }
        private static void DeleteTemporary(string path)
        {
            try { RetrySharing(() => { File.Delete(path); return true; }); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        private static T RetrySharing<T>(Func<T> operation)
        {
            // Indexers can briefly hold a closed MP4 or PCM file. Retry only
            // sharing/lock violations on this worker, never replace a file.
            for (int attempt = 0; ; attempt++)
            {
                try { return operation(); }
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
                // The AAC pass monitors FFmpeg output timestamps separately.
                if (_complete || _error != null || _muxing || _success) return;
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
