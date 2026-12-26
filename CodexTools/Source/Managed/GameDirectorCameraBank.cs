using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace BannerlordAnimationRender
{
    // Capture the final game-window image. No additional SceneView shares the
    // Mission's culling / LOD / temporal state, and no PNG runs on its render thread.
    public sealed class GameDirectorCameraBank : IDisposable
    {
        private sealed class Slot
        {
            public GameDirectorCameraDefinition Definition;
            public GameDirectorRecordingTrigger Trigger;
            public GameDirectorWindowCapture Capture;
            public GameDirectorRecordingEncoder Encoder;
            public string State = "configured", Error = "", Output = "";
            public double StartedAt, StoppedAt, TriggeredAt, FirstTimestamp = -1, LastFrameTime;
            public int PresentationFrame = -1;
            public IntPtr Window;
            public int ProcessId;
            public bool SidecarWritten, Film;
            public string AudioPath, AudioWarning = "";
        }
        private readonly Mission _mission;
        private readonly Func<int, Agent> _resolve;
        private string _outputRoot;
        private readonly string _encoderPath, _capturePath;
        private readonly int _threadId;
        private Slot _lastManualSlot;
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly Stopwatch _epoch = new Stopwatch();
        private int _nextId = 1;
        private bool _armed, _disposed;
        private string _sessionFolder;
        public double ElapsedSeconds { get { return _epoch.Elapsed.TotalSeconds; } }
        public string SessionStartedUtc { get; private set; }
        public bool IsArmed { get { return _armed; } }
        public bool IsRecording { get { return _slots.Any(s => GameDirectorRecordingLifecycle.IsBusy(s.State)); } }
        private Slot Active { get { return _slots.FirstOrDefault(s => s.State == "preparing" || s.State == "recording" || s.State == "draining"); } }
        public bool NeedsPresentation { get { return Active != null; } }
        internal bool ActiveFilm { get { var s = Active; return s != null && s.Film; } }
        internal bool FilmCapturing { get { var s = Active; return s != null && s.Film && s.State == "recording" && s.FirstTimestamp >= 0; } }
        internal double FilmTime
        {
            get
            {
                var s = Active;
                if (s == null || !s.Film || s.FirstTimestamp < 0) return 0;
                double elapsed = (s.StoppedAt > 0 ? s.StoppedAt : _epoch.Elapsed.TotalSeconds) - s.StartedAt;
                return Math.Min(s.Definition.Duration, Math.Max(0, elapsed));
            }
        }
        internal string FilmPhase
        {
            get
            {
                var film = _slots.FirstOrDefault(s => s.Film);
                if (film == null) return "";
                switch (film.State)
                {
                    case "preparing": case "waiting": case "recording": return "recording";
                    case "draining": case "finishing": return "encoding";
                    case "complete": case "stopped": case "error": return film.State;
                    default: return "";
                }
            }
        }
        internal string FilmResult
        {
            get
            {
                var film = _slots.FirstOrDefault(s => s.Film);
                if (film == null) return "";
                if (film.State == "error") return "短片录制失败。" + film.Error;
                if (film.State == "complete") return film.Encoder != null && film.Encoder.HasAudio ? "有声 MP4 已保存。" : "无声 MP4 已保存。" + film.AudioWarning;
                return StateText(film);
            }
        }
        public int ActiveCameraId { get { var s = Active; return s == null ? 0 : s.Definition.Id; } }
        public GameDirectorCameraDefinition ActiveDefinition { get { var s = Active; return s == null ? null : s.Definition.Copy(); } }
        public bool EncoderAvailable { get { return File.Exists(_encoderPath) && File.Exists(_capturePath); } }
        public string OutputRoot { get { return _outputRoot; } }
        public GameDirectorCameraDefinition[] Definitions { get { AssertThread(); return _slots.Where(s => !s.Film).Select(s => s.Definition.Copy()).ToArray(); } }
        private Slot CurrentManualSlot
        {
            get { return _lastManualSlot != null && _lastManualSlot.State != "configured" && _slots.Contains(_lastManualSlot) ? _lastManualSlot : null; }
        }
        internal string ManualPhase { get { return CurrentManualSlot?.State ?? ""; } }
        internal int WaitingCameraId
        {
            get
            {
                var slot = CurrentManualSlot;
                return _armed && slot != null && slot.State == "waiting" && slot.Definition.Trigger == "manual"
                    ? slot.Definition.Id : 0;
            }
        }
        public string Status
        {
            get
            {
                var current = CurrentManualSlot;
                if (current == null) return "";
                string detail = !string.IsNullOrEmpty(current.Error) ? current.Error : current.AudioWarning;
                return current.Definition.Name + " · " + StateText(current) +
                    (string.IsNullOrWhiteSpace(detail) ? "" : "。" + detail);
            }
        }
        public GameDirectorCameraBank(Mission mission, Func<int, Agent> resolve, string outputRoot, string encoderPath = null, string capturePath = null)
        {
            if (mission == null || mission.Scene == null || resolve == null) throw new ArgumentNullException("mission");
            _mission = mission; _resolve = resolve; _threadId = Thread.CurrentThread.ManagedThreadId;
            _outputRoot = GameDirectorRecordingPaths.ValidateRoot(outputRoot, true);
            string helpers = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(GameDirectorCameraBank).Assembly.Location), "..", "..", "tools"));
            _encoderPath = Path.GetFullPath(encoderPath ?? Path.Combine(helpers, "ffmpeg.exe"));
            _capturePath = Path.GetFullPath(capturePath ?? Path.Combine(helpers, "BarWindowCapture.exe"));
        }
        public int Add(GameDirectorCameraDefinition definition)
        {
            AssertThread(); RequireEditable(); if (definition == null) throw new ArgumentNullException("definition");
            if (_slots.Count(s => !s.Film) >= 8) throw new InvalidOperationException("最多可配置 8 个镜头，每次录制所选的一个。");
            var copy = definition.Copy(); copy.Id = _nextId++; copy.Validate();
            _slots.Add(new Slot { Definition = copy }); return copy.Id;
        }
        public void SetOutputDirectory(string directory)
        {
            AssertThread();
            // An active capture already owns its session folder. Only a future
            // StartSession reads this root, so all saved slot IDs stay valid.
            _outputRoot = GameDirectorRecordingPaths.ValidateRoot(directory, true);
        }
        public void Update(GameDirectorCameraDefinition definition)
        {
            AssertThread(); RequireEditable(); if (definition == null) throw new ArgumentNullException("definition");
            definition.Validate(); Slot slot = Find(definition.Id);
            slot.Definition = definition.Copy(); slot.State = "configured"; slot.Error = "";
        }
        public void Remove(int id) { AssertThread(); RequireEditable(); _slots.Remove(Find(id)); }
        public MatrixFrame GetPreviewFrame(int id) { AssertThread(); Slot s = Find(id); return EvaluateFrame(s.Definition, s.Trigger != null && s.Trigger.Started ? Math.Max(0, _epoch.Elapsed.TotalSeconds - s.TriggeredAt) : 0); }
        public MatrixFrame GetPreviewFrame(int id, double elapsed) { AssertThread(); if (!GameDirectorCameraDefinition.Range(elapsed, 0, 1e12)) throw new ArgumentOutOfRangeException("elapsed"); return EvaluateFrame(Find(id).Definition, elapsed); }
        public MatrixFrame GetRecordingFrame() { AssertThread(); Slot s = Active; if (s == null) throw new InvalidOperationException("没有正在录制的镜头。"); return EvaluateFrame(s.Definition, s.FirstTimestamp < 0 ? 0 : Math.Max(0, _epoch.Elapsed.TotalSeconds - s.StartedAt)); }
        public GameDirectorCameraStatus[] GetStatuses()
        {
            AssertThread(); double now = _epoch.Elapsed.TotalSeconds;
            return _slots.Select(s => new GameDirectorCameraStatus { Id = s.Definition.Id, Name = s.Definition.Name, State = s.State,
                Frames = s.Encoder == null ? 0 : s.Encoder.SourceFrames, Elapsed = s.FirstTimestamp < 0 ? 0 : Math.Max(0, (s.StoppedAt > 0 ? s.StoppedAt : now) - s.StartedAt),
                OutputPath = s.Encoder == null ? s.Output : s.Encoder.OutputPath, Error = s.Error }).ToArray();
        }
        public void ArmAll()
        {
            AssertThread(); if (_slots.Count(s => !s.Film) != 1) throw new InvalidOperationException("稳定录像一次只使用一个镜头，请选择镜头后启动其触发计划。");
            ArmSelected(_slots.First(s => !s.Film).Definition.Id);
        }
        // The film owns one continuous capture. Cut points change the live
        // camera, never the encoder, and use none of the eight editable slots.
        internal void StartFilm(GameDirectorCameraDefinition definition, string presetJson = null)
        {
            AssertThread(); RequireEditable();
            var copy = definition.Copy();
            copy.Id = 0; copy.RecordGameAudio = true;
            copy.Validate();
            _slots.RemoveAll(s => s.Film);
            var film = new Slot { Definition = copy, Film = true };
            _slots.Add(film);
            try { StartSession(film, true); }
            catch { _slots.Remove(film); throw; }
            // Keep a reusable data-only preset next to the take. Never copy
            // arbitrary bytes from the imported file or overwrite a file.
            if (!string.IsNullOrEmpty(presetJson))
            {
                try
                {
                    var bytes = new System.Text.UTF8Encoding(false, true).GetBytes(presetJson);
                    if (bytes.Length > 16384) throw new InvalidDataException("Preset exceeds the import size limit.");
                    using (var stream = new FileStream(Path.Combine(_sessionFolder, "preset.json"), FileMode.CreateNew, FileAccess.Write))
                        stream.Write(bytes, 0, bytes.Length);
                }
                catch (Exception e) { LogCapture(film, "preset-write-skipped", e.Message); }
            }
        }
        public void ArmSelected(int id)
        {
            AssertThread(); RequireEditable(); StartSession(Find(id), false);
        }
        private void StartSession(Slot s, bool manual)
        {
            s.Definition.Validate();
            if (!EncoderAvailable) throw new FileNotFoundException("录像组件缺失，请重新安装完整 Mod（FFmpeg 与窗口采集器）。");
            _sessionFolder = GameDirectorRecordingPaths.NewSessionDirectory(_outputRoot);
            if (!s.Film) _lastManualSlot = s;
            s.State = "waiting"; s.Error = ""; s.Output = ""; s.Encoder = null; s.Capture = null;
            s.StartedAt = s.StoppedAt = s.TriggeredAt = s.LastFrameTime = 0; s.FirstTimestamp = -1;
            s.AudioPath = null; s.AudioWarning = "";
            s.SidecarWritten = false; s.PresentationFrame = -1; s.Window = IntPtr.Zero; s.ProcessId = 0;
            var definition = s.Definition.Copy(); if (manual) definition.Trigger = "manual";
            s.Trigger = new GameDirectorRecordingTrigger(definition); if (manual) s.Trigger.RequestManual();
            SessionStartedUtc = DateTime.UtcNow.ToString("o"); _epoch.Restart(); _armed = true; Tick(0);
        }
        public void StartManual(int id)
        {
            AssertThread(); Slot s = Find(id);
            if (!_armed || s.State != "waiting" || s.Definition.Trigger != "manual") throw new InvalidOperationException("该镜头不在等待手动触发。");
            s.Trigger.RequestManual(); Tick(0);
        }
        public void StartSelected(int id)
        {
            AssertThread(); Slot s = Find(id);
            if (_armed)
            {
                if (s.State != "waiting" || IsRecording) throw new InvalidOperationException("正在录制其他镜头或收尾，请先停止并等待完成。");
                var manual = s.Definition.Copy(); manual.Trigger = "manual";
                s.Trigger = new GameDirectorRecordingTrigger(manual); s.Trigger.RequestManual(); Tick(0);
            }
            else { RequireEditable(); StartSession(s, true); }
        }
        public void StopAll()
        {
            AssertThread(); double now = _epoch.Elapsed.TotalSeconds;
            foreach (Slot s in _slots)
            {
                if (s.State == "waiting") s.State = "stopped";
                else if (s.State == "preparing" || s.State == "recording") Finish(s, now);
            }
            _armed = false;
        }
        public void Tick(float realtimeDt)
        {
            AssertThread(); if (float.IsNaN(realtimeDt) || float.IsInfinity(realtimeDt) || realtimeDt < 0) return;
            double now = _epoch.Elapsed.TotalSeconds;
            foreach (Slot s in _slots)
            {
                try
                {
                    if (s.State == "finishing")
                    {
                        if (s.Encoder.IsComplete) FinalizeOutput(s);
                        continue;
                    }
                    if (!_armed) continue;
                    if (s.State == "waiting")
                    {
                        Agent triggerAgent = s.Definition.Trigger == "proximity" ? Resolve(s.Definition.TriggerActorId) : null;
                        if (s.Trigger.TryStart(now, triggerAgent == null ? null : Point(triggerAgent.Position)))
                        {
                            if (Active != null) throw new InvalidOperationException("同一时间只能录制一个镜头。");
                            s.TriggeredAt = now; s.State = "preparing"; LogCapture(s, "prepare-main-view");
                        }
                    }
                    if (s.State == "preparing" || s.State == "recording")
                    {
                        if (s.Encoder != null && (s.Encoder.IsComplete || !string.IsNullOrEmpty(s.Encoder.Error))) { Fail(s, s.Encoder.Error); continue; }
                        if (s.FirstTimestamp >= 0 && now - s.StartedAt >= s.Definition.Duration) Finish(s, s.StartedAt + s.Definition.Duration);
                    }
                }
                catch (Exception ex) { Fail(s, ex.Message); }
            }
            if (_armed && _slots.All(s => s.State != "waiting" && s.State != "preparing" && s.State != "recording")) _armed = false;
        }
        // The UI calls this only AFTER hiding the HUD and applying the saved lens.
        // Two further engine frames exclude the old UI/camera from the first sample.
        public void MarkPresentationReady(IntPtr window, int processId)
        {
            AssertThread(); Slot s = Active; if (s == null || s.State != "preparing" || s.PresentationFrame >= 0) return;
            if (window == IntPtr.Zero || processId <= 0) throw new InvalidOperationException("没有找到当前游戏窗口，无法录像。");
            s.Window = window; s.ProcessId = processId; s.PresentationFrame = Utilities.EngineFrameNo;
        }
        public void RenderTick()
        {
            AssertThread(); Slot s = Active; if (s == null) return;
            double now = _epoch.Elapsed.TotalSeconds;
            try
            {
                if (s.Capture == null)
                {
                    if (s.State == "draining") { CompleteCapture(s); return; }
                    if (now - s.TriggeredAt > 15) throw new IOException("录像视角 15 秒内未准备完成。");
                    if (s.PresentationFrame < 0 || Utilities.EngineFrameNo < s.PresentationFrame + 2) return;
                    if (s.Definition.RecordGameAudio)
                        s.AudioPath = Path.Combine(_sessionFolder, "game_" + Guid.NewGuid().ToString("N").Substring(0, 16) + ".pcm");
                    s.Capture = new GameDirectorWindowCapture(_capturePath, s.Window, s.ProcessId, s.Definition.Fps, s.AudioPath);
                    LogCapture(s, "window-capture-start", "pid=" + s.ProcessId + "; fps=" + s.Definition.Fps);
                }
                if (!string.IsNullOrEmpty(s.Capture.Error)) throw new IOException(s.Capture.Error);
                if (s.Capture.IsReady && s.Encoder == null && s.State != "draining")
                {
                    s.Output = GameDirectorRecordingPaths.CameraFile(_sessionFolder, s.Definition.Id, s.Definition.Name);
                    s.Encoder = new GameDirectorRecordingEncoder(_encoderPath, s.Output, s.Definition.Width, s.Definition.Height, s.Definition.Fps,
                        s.Definition.FlipVertical, false, null, s.Capture.Width, s.Capture.Height);
                    LogCapture(s, "encoder-start", s.Capture.Width + "x" + s.Capture.Height + " BGRA -> " + s.Definition.Width + "x" + s.Definition.Height + " BT.709");
                }
                byte[] pixels; double timestamp;
                if (s.Capture.TryTakeFrame(out pixels, out timestamp))
                {
                    bool transferred = false;
                    try
                    {
                        if (s.Encoder != null && !(s.State == "draining" && s.FirstTimestamp < 0))
                        {
                            if (s.FirstTimestamp < 0) { s.FirstTimestamp = timestamp; s.StartedAt = now; s.State = "recording"; LogCapture(s, "first-frame-submitted"); }
                            double time = timestamp - s.FirstTimestamp;
                            if (time <= s.Definition.Duration && (s.State != "draining" || time <= Math.Max(0, s.StoppedAt - s.StartedAt)))
                            {
                                bool accepted = s.Encoder.TrySubmit(pixels, time, s.Capture.ReturnFrame); transferred = true;
                                if (!accepted) throw new IOException(s.Encoder.Error);
                                s.LastFrameTime = time;
                            }
                        }
                    }
                    finally { if (!transferred) s.Capture.ReturnFrame(pixels); }
                }
                if (s.State == "draining" && s.Capture.IsComplete) { CompleteCapture(s); return; }
                if (s.Capture.IsComplete) throw new IOException("游戏窗口采集提前结束。");
                if (s.FirstTimestamp < 0 && now - s.TriggeredAt > 15) throw new IOException("15 秒内未收到游戏窗口画面；请使用窗口或无边框模式。");
            }
            catch (Exception ex) { LogCapture(s, "capture-failed", ex.ToString()); Fail(s, ex.Message); }
        }
        private void Finish(Slot s, double now)
        {
            LogCapture(s, "stop-capture"); s.StoppedAt = now;
            if (s.Capture == null) { s.State = "stopped"; SaveEvidence(s); return; }
            s.State = "draining"; s.Capture.Stop();
        }
        private void CompleteCapture(Slot s)
        {
            if (s.Capture != null) s.Capture.Dispose();
            if (s.Encoder == null) { s.State = "stopped"; SaveEvidence(s); return; }
            s.State = "finishing";
            double duration = Math.Min(s.Definition.Duration, Math.Max(s.LastFrameTime + 1.0 / s.Definition.Fps, s.StoppedAt - s.StartedAt));
            if (s.AudioPath != null && s.FirstTimestamp >= 0)
            {
                if (HasAudioFile(s)) s.Encoder.CompleteWithAudio(duration, s.AudioPath, s.FirstTimestamp);
                else
                {
                    s.AudioWarning = s.Capture.Diagnostics.Contains("reason=no-game-audio") ? "未检测到游戏声音。" : "游戏声音采集不可用。";
                    s.Encoder.Complete(duration);
                }
            }
            else s.Encoder.Complete(duration);
        }
        private static bool HasAudioFile(Slot s)
        {
            try
            {
                if (s.AudioPath == null || s.Capture == null || s.Capture.CommittedAudioBytes <= 0) return false;
                var f = new FileInfo(s.AudioPath);
                return f.Exists && (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length == s.Capture.CommittedAudioBytes;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        private void FinalizeOutput(Slot s)
        {
            s.State = s.Encoder.Success ? "complete" : "error";
            s.Error = s.Encoder.Error;
            if (!string.IsNullOrEmpty(s.Encoder.AudioWarning)) s.AudioWarning = s.Encoder.AudioWarning;
            SaveEvidence(s);
        }
        private void Fail(Slot s, string reason)
        {
            s.Error = string.IsNullOrWhiteSpace(reason) ? "录像失败。" : reason; s.StoppedAt = _epoch.Elapsed.TotalSeconds;
            if (s.Capture != null) s.Capture.Dispose();
            if (s.Encoder != null) s.Encoder.Cancel(s.Error);
            s.State = s.Encoder != null && !s.Encoder.IsComplete ? "finishing" : "error";
            if (s.State == "error") SaveEvidence(s);
        }
        private MatrixFrame EvaluateFrame(GameDirectorCameraDefinition d, double elapsed)
        {
            Vec3 position = Vec(d.Position), target = Vec(d.Target);
            if (d.Mode == "third" || d.Mode == "first")
            {
                Agent agent = Resolve(d.ActorId); if (agent == null) throw new InvalidOperationException("镜头跟随人物已不在场景中。");
                Vec3 eye = agent.GetEyeGlobalPosition(), direction = agent.LookDirection;
                if (direction.LengthSquared < .000001f) direction = new Vec3(0, 1, 0); else direction.Normalize();
                if (d.Mode == "first") { position = eye + direction * .08f; target = eye + direction * 5; }
                else
                {
                    position = eye - direction * d.FollowDistance + Vec3.Up; target = eye + direction;
                    float distance; Vec3 hit; if (_mission.Scene.RayCastForClosestEntityOrTerrain(eye, position, out distance, out hit)) position = eye + (hit - eye) * .9f;
                }
            }
            else if (d.Mode == "path")
            {
                position = Vec(GameDirectorCameraMath.SamplePath(d.Path, elapsed / d.PathDuration));
                Vec3 next = Vec(GameDirectorCameraMath.SamplePath(d.Path, Math.Min(1, elapsed / d.PathDuration + .001)));
                target = (next - position).LengthSquared > .000001f ? next : position + (Vec(d.Target) - Vec(d.Position));
            }
            return GameDirectorCameraMath.LookAt(position, target);
        }
        private Agent Resolve(int id) { Agent agent = _resolve(id); return agent != null && agent.IsActive() ? agent : null; }
        private Slot Find(int id) { Slot slot = _slots.FirstOrDefault(s => !s.Film && s.Definition.Id == id); if (slot == null) throw new ArgumentException("镜头不存在。"); return slot; }
        private void RequireEditable() { if (_armed || IsRecording) throw new InvalidOperationException("录像或等待触发时不能编辑镜头，请先停止。"); }
        private void AssertThread() { if (_disposed) throw new ObjectDisposedException("GameDirectorCameraBank"); if (_threadId != Thread.CurrentThread.ManagedThreadId) throw new InvalidOperationException("镜头只能在 Mission 主线程操作。"); }
        private static Vec3 Vec(float[] p) { return new Vec3(p[0], p[1], p[2]); }
        private static float[] Point(Vec3 p) { return new float[] { p.x, p.y, p.z }; }
        private static string StateText(Slot s)
        {
            switch (s.State) { case "configured": return "已配置"; case "waiting": return "等待触发"; case "preparing": return "准备游戏窗口采集"; case "recording": return "录像中"; case "draining": return "正在停止采集"; case "finishing": return "视频收尾中"; case "complete": return s.Encoder != null && s.Encoder.HasAudio ? "有声 MP4 已生成" : "无声 MP4 已生成"; case "stopped": return "已停止等待"; default: return "录像失败"; }
        }
        private void SaveEvidence(Slot s)
        {
            if (s.SidecarWritten || string.IsNullOrEmpty(_sessionFolder)) return;
            if (HasAudioFile(s) && (s.Encoder == null || s.Encoder.IsComplete))
            {
                try { File.Delete(s.AudioPath); }
                catch (IOException) { s.AudioWarning += "音频缓存正在使用，未能清理。"; }
                catch (UnauthorizedAccessException) { s.AudioWarning += "音频缓存无删除权限。"; }
            }
            try
            {
                double duration = s.FirstTimestamp < 0 ? 0 : Math.Max(0, s.StoppedAt - s.StartedAt);
                string path = Path.Combine(_sessionFolder, "camera_" + s.Definition.Id + ".json");
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                    new DataContractJsonSerializer(typeof(GameDirectorRecordingEvidence)).WriteObject(stream, new GameDirectorRecordingEvidence {
                        Camera = s.Definition.Copy(), State = s.State, Error = s.Error, Output = s.Encoder == null ? s.Output : s.Encoder.OutputPath,
                        CapturedFrames = s.Encoder == null ? 0 : s.Encoder.SourceFrames, EncodedFrames = s.Encoder == null ? 0 : s.Encoder.EncodedFrames,
                        DuplicatedFrames = s.Encoder == null ? 0 : s.Encoder.DuplicatedFrames, RealDuration = duration,
                        CaptureSkippedFrames = s.Capture == null ? 0 : s.Capture.SkippedFrames,
                        IdleHeartbeats = s.Capture == null ? 0 : s.Capture.HeartbeatCount,
                        EncoderSkippedFrames = s.Encoder == null ? 0 : s.Encoder.SkippedFrames,
                        SourceWidth = s.Capture == null ? 0 : s.Capture.Width, SourceHeight = s.Capture == null ? 0 : s.Capture.Height,
                        ActualCaptureFps = s.Encoder == null ? 0 : s.Encoder.SourceFramesPerSecond,
                        LowCaptureRate = s.Encoder != null && duration > 2 && s.Encoder.SourceFramesPerSecond < s.Definition.Fps * .8 && (s.Capture == null || s.Capture.HeartbeatCount == 0),
                        CaptureDiagnostics = s.Capture == null ? "" : s.Capture.Diagnostics,
                        Capture = "windows_graphics_capture_game_client_bgra", Color = "full-range BGRA/sRGB to BT.709 limited YUV420P", Clock = "capture_monotonic_seconds", Audio = s.Encoder != null && s.Encoder.HasAudio ? "game_process_loopback_48k_stereo_aac" : "none",
                        AudioWarning = s.AudioWarning, FirstVideoSeconds = s.FirstTimestamp, Film = s.Film, CreatedUtc = DateTime.UtcNow.ToString("o") });
                s.SidecarWritten = true; LogCapture(s, "finished", s.State + "; " + s.Error);
            }
            catch (IOException ex) { s.Error += "；录像报告写入失败：" + ex.Message; }
            catch (UnauthorizedAccessException ex) { s.Error += "；录像报告写入失败：" + ex.Message; }
        }
        private void LogCapture(Slot s, string stage, string detail = "")
        {
            if (string.IsNullOrEmpty(_sessionFolder)) return;
            // Native render-thread faults bypass managed catch blocks. Flush
            // startup / first-frame milestones, not a per-frame log, so the next
            // crash report still identifies the last completed capture phase.
            try
            {
                string path = Path.Combine(_sessionFolder, "camera_" + s.Definition.Id + ".capture.log");
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(stream, System.Text.Encoding.UTF8))
                {
                    writer.WriteLine(DateTime.UtcNow.ToString("o") + " " + stage + " " + detail);
                    writer.Flush(); stream.Flush(true);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        public void Dispose()
        {
            if (_disposed) return; AssertThread(); StopAll();
            foreach (Slot s in _slots)
            {
                if (s.Capture != null) s.Capture.Dispose();
                if (!s.SidecarWritten && (s.Encoder != null || s.State == "draining"))
                {
                    Slot completed = s;
                    Task.Run(() => {
                        try
                        {
                            if (completed.State == "draining")
                            {
                                if (completed.Capture != null && !completed.Capture.WaitForCompletion(7000))
                                    throw new TimeoutException("退出场景后等待采集收尾超时。");
                                CompleteCapture(completed);
                            }
                            if (completed.Encoder == null) return;
                            if (!completed.Encoder.WaitForCompletion(70000)) { completed.Encoder.Cancel("退出场景后编码收尾超时。"); completed.Encoder.WaitForCompletion(2000); }
                            FinalizeOutput(completed);
                        }
                        catch (Exception error) { completed.Encoder?.Cancel(error.Message); completed.State = "error"; completed.Error = error.Message; SaveEvidence(completed); }
                    });
                }
            }
            _disposed = true;
        }
    }
    [DataContract]
    internal sealed class GameDirectorRecordingEvidence
    {
        [DataMember] public GameDirectorCameraDefinition Camera;
        [DataMember] public string State, Error, Output, Capture, CaptureDiagnostics, Color, Clock, Audio, CreatedUtc;
        [DataMember] public int CapturedFrames, EncodedFrames, DuplicatedFrames, CaptureSkippedFrames, EncoderSkippedFrames, SourceWidth, SourceHeight, IdleHeartbeats;
        [DataMember] public double RealDuration, ActualCaptureFps;
        [DataMember] public bool LowCaptureRate, Film;
        [DataMember] public string AudioWarning;
        [DataMember] public double FirstVideoSeconds;
    }
}
