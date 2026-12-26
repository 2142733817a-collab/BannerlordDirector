using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BannerlordAnimationRender
{
    // Receives only this game's client-area frames from the owned WGC helper.
    // No engine calls, window screenshots or pipe writes occur on the game tick.
    // A one-frame mailbox deliberately replaces stale frames instead of allowing
    // capture latency to grow. Every replacement is reported in SkippedFrames.
    public sealed class GameDirectorWindowCapture : IDisposable
    {
        private const long MaxPixels = 33177600;
        private const int StartupTimeoutSeconds = 15, FrameTimeoutSeconds = 10, StopTimeoutSeconds = 5;
        private readonly object _gate = new object(), _processGate = new object();
        private readonly Stack<byte[]> _pool = new Stack<byte[]>();
        private readonly HashSet<byte[]> _owned = new HashSet<byte[]>(), _pooled = new HashSet<byte[]>(), _leased = new HashSet<byte[]>();
        private readonly StringBuilder _diagnostics = new StringBuilder();
        private readonly Task _worker;
        private readonly Timer _watchdog;
        private Process _process;
        private byte[] _latest;
        private double _latestTime;
        private long _lastProgress, _stopAt, _committedAudioBytes;
        private int _width, _height, _frameBytes, _received, _skipped, _heartbeats;
        private volatile bool _ready, _complete, _stopRequested, _disposed;
        private string _error;

        public int Width { get { return Volatile.Read(ref _width); } }
        public int Height { get { return Volatile.Read(ref _height); } }
        public bool IsReady { get { return _ready; } }
        public bool IsComplete { get { return _complete; } }
        public bool IsStopping { get { return _stopRequested; } }
        public int ReceivedFrames { get { return Volatile.Read(ref _received); } }
        public int SkippedFrames { get { return Volatile.Read(ref _skipped); } }
        public int HeartbeatCount { get { return Volatile.Read(ref _heartbeats); } }
        public string Error { get { lock (_gate) return _error ?? ""; } }
        public string Diagnostics { get { lock (_gate) return _diagnostics.ToString(); } }

        // Only the successful, closed PCM file is eligible for mux or cleanup.
        public long CommittedAudioBytes { get { return _complete ? Interlocked.Read(ref _committedAudioBytes) : 0; } }
        internal static long ReadAudioCommit(string line)
        {
            if (line == null || !line.StartsWith("BARA complete frames=", StringComparison.Ordinal)) return 0;
            var fields = line.Split(' ');
            long frames, bytes;
            if (fields.Length < 4 || !fields[3].StartsWith("bytes=", StringComparison.Ordinal) ||
                !long.TryParse(fields[2].Substring(7), NumberStyles.None, CultureInfo.InvariantCulture, out frames) ||
                !long.TryParse(fields[3].Substring(6), NumberStyles.None, CultureInfo.InvariantCulture, out bytes) ||
                frames < 1 || frames > 86460L * 48000 || bytes != frames * 4) return 0;
            return bytes;
        }

        public GameDirectorWindowCapture(string helperExecutable, IntPtr window, int processId, int fps, string audioPcm = null)
        {
            if (string.IsNullOrWhiteSpace(helperExecutable) || !File.Exists(helperExecutable)) throw new FileNotFoundException("缺少游戏窗口采集程序。", helperExecutable);
            if (window == IntPtr.Zero) throw new ArgumentException("尚未找到游戏窗口。", "window");
            // The helper also validates HWND ownership immediately before capture.
            // This API cannot be used to capture a different process/window.
            using (Process current = Process.GetCurrentProcess())
                if (processId != current.Id) throw new ArgumentException("只允许采集当前游戏进程的窗口。", "processId");
            if (fps < 1 || fps > 60) throw new ArgumentOutOfRangeException("fps");
            string executable = Path.GetFullPath(helperExecutable);
            string arguments = "--hwnd " + unchecked((ulong)window.ToInt64()).ToString(CultureInfo.InvariantCulture) +
                " --pid " + processId.ToString(CultureInfo.InvariantCulture) + " --fps " + fps.ToString(CultureInfo.InvariantCulture);
            if (audioPcm != null)
            {
                if (!Path.IsPathRooted(audioPcm) || audioPcm.Length > 245 || audioPcm.StartsWith(@"\\", StringComparison.Ordinal) ||
                    audioPcm.IndexOfAny(new[] { '"', '\r', '\n', '\0' }) >= 0 || audioPcm.IndexOf(':', 2) >= 0 ||
                    !audioPcm.EndsWith(".pcm", StringComparison.OrdinalIgnoreCase) || File.Exists(audioPcm))
                    throw new ArgumentException("音频缓存路径无效或已存在。");
                arguments += " --audio-pcm \"" + Path.GetFullPath(audioPcm) + "\"";
            }
            _lastProgress = Stopwatch.GetTimestamp();
            _watchdog = new Timer(CheckProgress, null, 250, 250);
            _worker = Task.Run(() => Receive(executable, arguments));
        }

        public bool TryTakeFrame(out byte[] pixels, out double timestamp)
        {
            lock (_gate)
            {
                pixels = _latest; timestamp = _latestTime;
                _latest = null;
                if (pixels != null) _leased.Add(pixels);
                return pixels != null;
            }
        }

        // Ownership transfers to the consumer until it has finished all repeats
        // of this frame. The encoder returns it after replacing its previous frame.
        public void ReturnFrame(byte[] pixels)
        {
            if (pixels == null) return;
            lock (_gate)
            {
                if (!_owned.Contains(pixels) || !_leased.Remove(pixels)) return;
                RecycleLocked(pixels);
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                if (_complete || _stopRequested) return;
                Interlocked.Exchange(ref _stopAt, Stopwatch.GetTimestamp()); _stopRequested = true;
            }
            // A blocked stdin or slow helper must not block the mission thread.
            Task.Run((Action)SendStop);
        }

        public bool WaitForCompletion(int milliseconds) { return _worker.Wait(milliseconds); }

        // Native stderr is kept in CaptureDiagnostics even when capture fails
        // before its binary header. Show the actual failure in the short UI row.
        internal static string CaptureFailure(string fallback, string diagnostics)
        {
            if (string.IsNullOrWhiteSpace(diagnostics)) return fallback;
            const string prefix = "BARC error: ";
            int index = diagnostics.LastIndexOf(prefix, StringComparison.Ordinal);
            if (index < 0)
                return diagnostics.StartsWith("BARC ", StringComparison.Ordinal) ? fallback : fallback + " " + diagnostics.Trim();
            string reason = diagnostics.Substring(index + prefix.Length).Split('\r', '\n')[0].Trim();
            switch (reason)
            {
                case "target PID is not a Bannerlord game process":
                    return "未识别到骑砍 2 游戏进程，请从游戏内的导演模式录制。";
                case "launcher game engine is not loaded":
                    return "启动器尚未载入游戏引擎，请进入场景后再录制。";
                case "cannot verify launcher engine modules":
                case "cannot inspect requested game process":
                case "cannot read target process image":
                    return "无法确认游戏进程，请重新启动游戏后再录制。";
                case "target HWND no longer belongs to requested game PID":
                case "target game process exited":
                    return "游戏窗口已失效，请回到游戏后重新录制。";
                case "target game window is hidden":
                case "target game window is minimized":
                case "target game window is cloaked":
                    return "请将游戏窗口恢复到前台后重新录制。";
                case "HDR/advanced-color output is not supported by BGRA8 capture; use SDR before recording":
                    return "当前录制仅支持 SDR，请关闭 HDR 后重试。";
                case "WGC size does not match measured window bounds; refusing an uncertain crop":
                case "client area outside capture bounds":
                case "game client resized or DPI changed; restart recording":
                case "captured window resized; restart recording":
                    return "游戏窗口尺寸不匹配，请切换到无边框窗口并保持分辨率不变。";
                case "Windows Graphics Capture is unavailable":
                    return "系统未提供 Windows 窗口采集功能。";
                case "WGC produced no initial pixel frame within fifteen seconds":
                    return "15 秒内未收到首帧，请保持游戏窗口可见后重试。";
                default:
                    return reason.Length == 0 ? fallback : "窗口采集失败。" + reason;
            }
        }

        private void Receive(string executable, string arguments)
        {
            Process process = null;
            try
            {
                if (_stopRequested) return;
                process = new Process { StartInfo = new ProcessStartInfo {
                    FileName = executable, Arguments = arguments, UseShellExecute = false,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
                } };
                process.ErrorDataReceived += (sender, e) => {
                    if (e.Data == null) return;
                    long bytes = ReadAudioCommit(e.Data);
                    if (bytes > 0) Interlocked.Exchange(ref _committedAudioBytes, bytes);
                    lock (_gate) if (_diagnostics.Length < 16384) _diagnostics.AppendLine(e.Data.Substring(0, Math.Min(e.Data.Length, 16384 - _diagnostics.Length)));
                };
                lock (_processGate)
                {
                    if (_stopRequested) return;
                    if (!process.Start()) throw new IOException("游戏窗口采集程序启动失败。");
                    _process = process;
                }
                process.BeginErrorReadLine();
                if (_stopRequested) SendStop();
                Stream output = process.StandardOutput.BaseStream;
                byte[] header = new byte[16]; ReadExactly(output, header, 0, header.Length);
                if (header[0] != 'B' || header[1] != 'A' || header[2] != 'R' || header[3] != 'C' || ReadInt32(header, 4) != 2)
                    throw new IOException("游戏窗口采集协议无效。");
                int width = ReadInt32(header, 8), height = ReadInt32(header, 12);
                if (width < 2 || height < 2 || width > 16384 || height > 16384 || (long)width * height > MaxPixels)
                    throw new IOException("游戏窗口尺寸无效或过大，请降低窗口分辨率。");
                _frameBytes = checked(width * height * 4); _width = width; _height = height; _ready = true;
                Interlocked.Exchange(ref _lastProgress, Stopwatch.GetTimestamp());
                long lastTimestamp = -1;
                byte[] frameHeader = new byte[12];
                while (ReadFrameHeader(output, frameHeader))
                {
                    int bytes = ReadInt32(frameHeader, 0); long microseconds = ReadInt64(frameHeader, 4);
                    if (bytes != 0 && bytes != _frameBytes) throw new IOException("窗口尺寸或采集帧长度发生变化，录像已停止。");
                    if (microseconds < 0 || microseconds <= lastTimestamp || microseconds > 86410000000L)
                        throw new IOException("采集帧时间戳无效或倒退。");
                    // BARC v2: an idle WGC window need not produce fresh pixels.
                    // A zero-length packet proves helper liveness only; it is
                    // never counted, allocated or delivered as a source frame.
                    if (bytes == 0)
                    {
                        lastTimestamp = microseconds;
                        Interlocked.Increment(ref _heartbeats);
                        Interlocked.Exchange(ref _lastProgress, Stopwatch.GetTimestamp());
                        continue;
                    }
                    byte[] pixels = Rent();
                    try { ReadExactly(output, pixels, 0, bytes); }
                    catch { lock (_gate) RecycleLocked(pixels); throw; }
                    lastTimestamp = microseconds;
                    lock (_gate)
                    {
                        if (_disposed) RecycleLocked(pixels);
                        else
                        {
                            if (_latest != null) { RecycleLocked(_latest); _skipped++; }
                            _latest = pixels; _latestTime = microseconds / 1000000.0;
                        }
                        _received++;
                    }
                    Interlocked.Exchange(ref _lastProgress, Stopwatch.GetTimestamp());
                }
                if (!process.WaitForExit(5000)) throw new IOException("采集程序关闭输出后未退出。");
                process.WaitForExit(); // Drain asynchronous diagnostic output.
                if (process.ExitCode != 0) throw new IOException("游戏窗口采集失败（" + process.ExitCode + "）。");
                if (!_stopRequested) throw new IOException("采集程序意外结束。");
            }
            catch (Exception error)
            {
                // Stopping before the header is produced is valid. A partial
                // frame never enters the mailbox, even during a failed stop.
                bool cleanPreheaderStop = false;
                try
                {
                    // A failed WGC initialization emits its useful reason on
                    // stderr, then closes stdout without a header. Drain that
                    // message before reporting the generic truncated protocol.
                    if (process != null && error is EndOfStreamException && process.WaitForExit(1000))
                    {
                        process.WaitForExit();
                        cleanPreheaderStop = _stopRequested && !_ready && process.ExitCode == 0;
                    }
                }
                catch (InvalidOperationException) { }
                if (!cleanPreheaderStop) SetError(CaptureFailure(error.Message, Diagnostics));
                KillOwnedProcess();
            }
            finally
            {
                lock (_processGate)
                {
                    if (process != null)
                    {
                        try { if (_process != null && !process.HasExited) process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                        process.Dispose();
                    }
                    _process = null;
                }
                _complete = true; _watchdog.Dispose();
                lock (_gate)
                {
                    // Frames already delivered to the encoder stay valid. Their
                    // later ReturnFrame simply releases the ownership reference.
                    while (_pool.Count > 0) _owned.Remove(_pool.Pop());
                    _pooled.Clear();
                }
            }
        }

        private byte[] Rent()
        {
            lock (_gate)
            {
                if (_pool.Count > 0) { byte[] reused = _pool.Pop(); _pooled.Remove(reused); return reused; }
                var pixels = new byte[_frameBytes]; _owned.Add(pixels); return pixels;
            }
        }
        private void RecycleLocked(byte[] pixels)
        {
            if (!_complete && !_disposed && _pool.Count < 3) { _pool.Push(pixels); _pooled.Add(pixels); }
            else _owned.Remove(pixels);
        }
        private void SendStop()
        {
            try
            {
                Process process; lock (_processGate) process = _process;
                if (process != null) { process.StandardInput.WriteLine("stop"); process.StandardInput.Flush(); }
            }
            catch (InvalidOperationException) { } catch (IOException) { }
        }
        private void CheckProgress(object ignored)
        {
            if (_complete) return;
            long now = Stopwatch.GetTimestamp();
            if (_stopRequested)
            {
                if ((now - Interlocked.Read(ref _stopAt)) / (double)Stopwatch.Frequency <= StopTimeoutSeconds) return;
                SetError("游戏窗口采集程序停止超时，已结束此采集进程。"); KillOwnedProcess(); return;
            }
            double elapsed = (now - Interlocked.Read(ref _lastProgress)) / (double)Stopwatch.Frequency;
            if (elapsed <= (_ready ? FrameTimeoutSeconds : StartupTimeoutSeconds)) return;
            SetError(_ready ? "游戏窗口采集连续 10 秒没有响应，录像已停止。请保持窗口可见且未最小化。" : "游戏窗口采集 15 秒内未就绪。");
            KillOwnedProcess();
        }
        private void SetError(string error) { lock (_gate) if (_error == null) _error = error; }
        private void KillOwnedProcess()
        {
            lock (_processGate)
                try { if (_process != null && !_process.HasExited) _process.Kill(); }
                catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        }
        private static bool ReadFrameHeader(Stream stream, byte[] bytes)
        {
            int first = stream.ReadByte(); if (first < 0) return false;
            bytes[0] = (byte)first; ReadExactly(stream, bytes, 1, bytes.Length - 1); return true;
        }
        private static void ReadExactly(Stream stream, byte[] bytes, int offset, int count)
        {
            while (count > 0)
            {
                int read = stream.Read(bytes, offset, count);
                if (read <= 0) throw new EndOfStreamException("游戏窗口采集数据不完整。");
                offset += read; count -= read;
            }
        }
        private static int ReadInt32(byte[] bytes, int offset)
        { return bytes[offset] | bytes[offset + 1] << 8 | bytes[offset + 2] << 16 | bytes[offset + 3] << 24; }
        private static long ReadInt64(byte[] bytes, int offset)
        { return unchecked((long)((ulong)(uint)ReadInt32(bytes, offset) | ((ulong)(uint)ReadInt32(bytes, offset + 4) << 32))); }
        public void Dispose()
        {
            _disposed = true; Stop();
            lock (_gate)
            {
                if (_latest != null) { _owned.Remove(_latest); _latest = null; }
                while (_pool.Count > 0) _owned.Remove(_pool.Pop());
                _pooled.Clear();
            }
        }
    }
}
