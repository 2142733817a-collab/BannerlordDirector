using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace BannerlordAnimationRender
{
    public sealed class ReplayCacheChoice
    {
        public string Path { get; internal set; }
        public string Name { get; internal set; }
        public override string ToString() { return Name; }
    }

    public sealed class ReplayCacheInfo
    {
        internal string HeaderStamp;
        internal string IpoStamp;
        public string Path { get; internal set; }
        public long FrameCount { get; internal set; }
        public long HeaderBytes { get; internal set; }
        public long IpoBytes { get; internal set; }
        public double FirstSceneTime { get; internal set; }
        public double LastSceneTime { get; internal set; }
        public long RepeatedTimeCount { get; internal set; }
        public long BackwardTimeCount { get; internal set; }
        public bool NonUniformSceneTimes { get; internal set; }
        public string[] Warnings { get; internal set; }
    }

    [DataContract]
    public sealed class RecordingSessionInfo
    {
        internal string SourceStamp;
        [DataMember(Name = "source_path")] public string Path { get; internal set; }
        [DataMember(Name = "session_id")] public string SessionId { get; internal set; }
        [DataMember(Name = "scene_name")] public string SceneName { get; internal set; }
        [DataMember(Name = "scene_levels")] public string SceneLevels { get; internal set; }
        [DataMember(Name = "cache_path")] public string CachePath { get; internal set; }
        [DataMember(Name = "frame_count")] public long FrameCount { get; internal set; }
    }

    [DataContract]
    public sealed class SavedCameraInfo
    {
        [DataMember(Name = "index")] public int Index { get; internal set; }
        [DataMember(Name = "name")] public string Name { get; internal set; }
        [DataMember(Name = "position")] public double[] Position { get; internal set; }
        [DataMember(Name = "rotation_euler")] public double[] RotationEuler { get; internal set; }
        [DataMember(Name = "scale")] public double[] Scale { get; internal set; }
        [DataMember(Name = "is_top_level")] public bool IsTopLevel { get; internal set; }
        [DataMember(Name = "transform_source")] public string TransformSource { get; internal set; }
        public override string ToString() { return Name; }
    }

    public sealed class SavedSceneInfo
    {
        internal string SourceStamp;
        public string Path { get; internal set; }
        public string Name { get; internal set; }
        public string Sha256 { get; internal set; }
        public string[] Levels { get; internal set; }
        public SavedCameraInfo[] Cameras { get; internal set; }
    }

    [DataContract]
    public sealed class RenderJobSettings
    {
        [DataMember(Name = "cache_path")] public string CachePath { get; set; }
        [DataMember(Name = "saved_scene_path")] public string SavedScenePath { get; set; }
        [DataMember(Name = "camera_index")] public int CameraIndex { get; set; }
        [DataMember(Name = "start_frame")] public long StartFrame { get; set; }
        [DataMember(Name = "end_frame")] public long EndFrame { get; set; }
        [DataMember(Name = "output_fps")] public double OutputFps { get; set; } = 60;
        [DataMember(Name = "output_directory")] public string OutputDirectory { get; set; }
        [DataMember(Name = "width")] public int Width { get; set; } = 1920;
        [DataMember(Name = "height")] public int Height { get; set; } = 1080;
        [DataMember(Name = "scene_levels")] public string[] SceneLevels { get; set; }
        [DataMember(Name = "session_logs_directory")] public string SessionLogsDirectory { get; set; }
    }

    // File-only planning API. Nothing here calls the engine, Native bridge or UI.
    public static class RenderPanelData
    {
        private const long MaxHeaderBytes = 128L * 1024 * 1024;
        private const int MaxSceneBytes = 16 * 1024 * 1024;
        private const int MaxSessionBytes = 2 * 1024 * 1024;
        private const long MaxFrames = 1000000;
        public static string DefaultCacheRoot { get { return DocumentPath("Recordings", "Replays"); } }
        public static string DefaultLogsRoot { get { return DocumentPath("Logs"); } }

        private static string DocumentPath(params string[] parts)
        {
            string path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mount and Blade II Bannerlord");
            foreach (string part in parts) path = System.IO.Path.Combine(path, part);
            return path;
        }

        private static string AbsolutePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("必须选择明确的绝对文件路径。");
            string root = System.IO.Path.GetPathRoot(value);
            bool drive = root != null && root.Length == 3 && root[1] == ':' && (root[2] == '\\' || root[2] == '/');
            bool unc = root != null && root.StartsWith("\\\\", StringComparison.Ordinal) && root.Trim('\\').IndexOf('\\') > 0;
            if (!drive && !unc) throw new InvalidDataException("不接受相对路径或驱动器相对路径：" + value);
            string full = System.IO.Path.GetFullPath(value);
            return full.Length == System.IO.Path.GetPathRoot(full).Length ? full : full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        }

        private static bool SamePath(string left, string right) { return string.Equals(AbsolutePath(left), AbsolutePath(right), StringComparison.OrdinalIgnoreCase); }
        private static bool Inside(string path, string directory)
        {
            return SamePath(path, directory) || AbsolutePath(path).StartsWith(AbsolutePath(directory) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        private static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        private static void Need(bool condition, string reason) { if (!condition) throw new InvalidDataException(reason); }
        private static string Stamp(string path) { var value = new FileInfo(path); return value.Length + ":" + value.LastWriteTimeUtc.Ticks; }

        public static IReadOnlyList<ReplayCacheChoice> EnumerateCaches(string cacheRoot = null)
        {
            string root = AbsolutePath(cacheRoot ?? DefaultCacheRoot);
            var result = new List<ReplayCacheChoice>();
            if (!Directory.Exists(root)) return result.AsReadOnly();
            int visited = 0;
            foreach (string path in Directory.EnumerateDirectories(root))
            {
                Need(++visited <= 4096, "缓存目录数量超过只读枚举上限 4096。");
                if (File.Exists(System.IO.Path.Combine(path, "header_data.bin")) && File.Exists(System.IO.Path.Combine(path, "ipo_data.bin")))
                    result.Add(new ReplayCacheChoice { Path = AbsolutePath(path), Name = System.IO.Path.GetFileName(path) });
            }
            result.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name));
            return result.AsReadOnly();
        }

        public static ReplayCacheInfo ReadCache(string cachePath)
        {
            string cache = AbsolutePath(cachePath);
            string header = System.IO.Path.Combine(cache, "header_data.bin"), ipo = System.IO.Path.Combine(cache, "ipo_data.bin");
            string headerStamp = Stamp(header), ipoStamp = Stamp(ipo);
            var result = new ReplayCacheInfo { Path = cache, HeaderBytes = new FileInfo(header).Length, IpoBytes = new FileInfo(ipo).Length };
            Need(result.HeaderBytes <= MaxHeaderBytes, "缓存头超过 128 MiB 的检查上限。");
            using (var stream = new FileStream(header, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(stream, Encoding.UTF8))
            {
                Need(Encoding.ASCII.GetString(reader.ReadBytes(13)) == "ReplayVersion", "缓存头标识不是 ReplayVersion。");
                Need(reader.ReadByte() == 1, "仅支持 ReplayVersion 1；未知版本已拒绝。");
                ulong count = reader.ReadUInt64();
                Need(count > 0 && count <= MaxFrames, "帧数为零或超过只读检查上限。");
                result.FrameCount = (long)count;
                Need(result.HeaderBytes >= 22 + result.FrameCount * 12, "缓存头中的偏移/时间数组被截断。");
                ulong previousEnd = 0;
                for (long i = 0; i < result.FrameCount; i++)
                {
                    ulong end = reader.ReadUInt64();
                    Need(end > previousEnd && end <= (ulong)result.IpoBytes, "IPO END 偏移必须严格递增且不能越过文件末尾。");
                    previousEnd = end;
                }
                Need(previousEnd == (ulong)result.IpoBytes, "最后一个 IPO END 偏移与文件长度不符。");
                double previousTime = 0, minPositive = double.MaxValue, maxPositive = 0;
                for (long i = 0; i < result.FrameCount; i++)
                {
                    double time = reader.ReadSingle();
                    Need(Finite(time), "缓存包含非有限 sceneTime，已拒绝。");
                    if (i == 0) result.FirstSceneTime = time;
                    else
                    {
                        double delta = time - previousTime;
                        if (delta == 0) result.RepeatedTimeCount++;
                        else if (delta < 0) result.BackwardTimeCount++;
                        else { minPositive = Math.Min(minPositive, delta); maxPositive = Math.Max(maxPositive, delta); }
                    }
                    previousTime = time;
                }
                result.LastSceneTime = previousTime;
                result.NonUniformSceneTimes = result.RepeatedTimeCount != 0 || result.BackwardTimeCount != 0
                    || (maxPositive > 0 && maxPositive - minPositive > Math.Max(0.00001, minPositive * 0.01));
            }
            Need(headerStamp == Stamp(header) && ipoStamp == Stamp(ipo), "检查期间缓存发生变化；请等待录制保存完成。");
            result.HeaderStamp = headerStamp;
            result.IpoStamp = ipoStamp;
            var warnings = new List<string> { "仅核对头部前缀、END 偏移及时间；未验证 LZ4、资源文件或游戏载入。", "物理帧索引与原生播放索引的对应尚未实测；输出 FPS 不是实测缓存 FPS。" };
            if (result.RepeatedTimeCount > 0) warnings.Add("sceneTime 含重复时间：" + result.RepeatedTimeCount + " 次。");
            if (result.BackwardTimeCount > 0) warnings.Add("sceneTime 含倒退时间：" + result.BackwardTimeCount + " 次。");
            if (result.NonUniformSceneTimes) warnings.Add("sceneTime 不是均匀采样，不能把缓存直接视为均匀 60 FPS。");
            result.Warnings = warnings.ToArray();
            return result;
        }

        [DataContract] private sealed class SessionFile
        {
            [DataMember(Name = "schema_version")] public int Version { get; set; }
            [DataMember(Name = "session_id")] public string Id { get; set; }
            [DataMember(Name = "scene_name")] public string Scene { get; set; }
            [DataMember(Name = "scene_levels")] public string Levels { get; set; }
            [DataMember(Name = "owner_bound")] public bool OwnerBound { get; set; }
            [DataMember(Name = "native_result_json")] public string NativeJson { get; set; }
        }
        [DataContract] private sealed class NativeSessionResult
        {
            [DataMember(Name = "schema_version")] public int Version { get; set; }
            [DataMember(Name = "state")] public string State { get; set; }
            [DataMember(Name = "cache_path")] public string Cache { get; set; }
            [DataMember(Name = "frame_count")] public long Frames { get; set; }
            [DataMember(Name = "header_size")] public long HeaderSize { get; set; }
            [DataMember(Name = "ipo_size")] public long IpoSize { get; set; }
        }
        private static T ReadJson<T>(byte[] bytes)
        {
            using (var input = new MemoryStream(bytes, false))
                return (T)new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 65536 }).ReadObject(input);
        }
        private static byte[] ReadBounded(string path, int limit)
        {
            string stamp = Stamp(path);
            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Need(stream.Length <= limit, "文件超过只读检查上限：" + System.IO.Path.GetFileName(path));
                bytes = new byte[(int)stream.Length];
                int position = 0, read;
                while (position < bytes.Length && (read = stream.Read(bytes, position, bytes.Length - position)) != 0) position += read;
                Need(position == bytes.Length, "文件读取被截断。");
            }
            Need(stamp == Stamp(path), "读取期间文件发生变化。");
            return bytes;
        }
        private static bool ReadFailure(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is UnauthorizedAccessException || error is ArgumentException
                || error is SerializationException || error is XmlException || error is NotSupportedException;
        }

        public static RecordingSessionInfo FindMatchingSession(string cachePath, string logsDirectory = null)
        {
            return FindMatchingSession(ReadCache(cachePath), logsDirectory);
        }
        private static RecordingSessionInfo FindMatchingSession(ReplayCacheInfo cache, string logsDirectory)
        {
            string logs = AbsolutePath(logsDirectory ?? DefaultLogsRoot);
            if (!Directory.Exists(logs)) return null;
            RecordingSessionInfo result = null;
            int visited = 0;
            foreach (string path in Directory.EnumerateFiles(logs, "BannerlordAnimationRender.session-*.json", SearchOption.TopDirectoryOnly))
            {
                Need(++visited <= 1024, "会话日志数量超过 1024；请明确使用独立的日志目录。");
                SessionFile session;
                NativeSessionResult native;
                string stamp;
                try
                {
                    stamp = Stamp(path);
                    session = ReadJson<SessionFile>(ReadBounded(path, MaxSessionBytes));
                    if (session == null || session.Version != 1 || !session.OwnerBound || string.IsNullOrWhiteSpace(session.NativeJson)) continue;
                    native = ReadJson<NativeSessionResult>(Encoding.UTF8.GetBytes(session.NativeJson));
                    if (native == null || native.Version != 1 || native.State != "saved" || !SamePath(native.Cache, cache.Path)) continue;
                    Need(stamp == Stamp(path), "会话读取期间发生变化。");
                }
                catch (Exception error) when (ReadFailure(error)) { continue; }
                // Never borrow the most recent session. Even a matching path must
                // also agree with this saved cache's sizes and sample count.
                if (native.Frames != cache.FrameCount || native.HeaderSize != cache.HeaderBytes || native.IpoSize != cache.IpoBytes
                    || string.IsNullOrWhiteSpace(session.Scene) || string.IsNullOrWhiteSpace(session.Id)) continue;
                Need(result == null, "有多个会话匹配此缓存，不能自动判定来源；请使用独立日志目录。");
                result = new RecordingSessionInfo { Path = AbsolutePath(path), SessionId = session.Id, SceneName = session.Scene,
                    SceneLevels = session.Levels ?? string.Empty, CachePath = cache.Path, FrameCount = native.Frames, SourceStamp = stamp };
            }
            return result;
        }

        private static double[] Vector(string text, string name)
        {
            string[] parts = (text ?? string.Empty).Split(',');
            Need(parts.Length == 3, "相机 " + name + " 必须有三个明确数值。");
            var values = new double[3];
            for (int i = 0; i < 3; i++)
                Need(double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) && Finite(values[i]), "相机 " + name + " 包含非法或非有限数值。");
            return values;
        }

        public static SavedSceneInfo ReadSavedScene(string scenePath)
        {
            string path = AbsolutePath(scenePath);
            Need(string.Equals(System.IO.Path.GetExtension(path), ".xscene", StringComparison.OrdinalIgnoreCase), "请选择已保存的 .xscene 场景文件。");
            string stamp = Stamp(path);
            byte[] bytes = ReadBounded(path, MaxSceneBytes);
            var document = new XmlDocument { XmlResolver = null };
            using (var input = new MemoryStream(bytes, false))
            using (var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxSceneBytes })) document.Load(reader);
            XmlElement root = document.DocumentElement;
            Need(root != null && root.Name == "scene" && root.NamespaceURI.Length == 0 && root.GetAttribute("name").Length > 0, "场景根节点/name 不符合已保存 xscene 格式。");
            var levels = new List<string>();
            foreach (XmlElement level in root.SelectNodes("levels/level")) if (level.GetAttribute("name").Length > 0) levels.Add(level.GetAttribute("name"));
            var cameras = new List<SavedCameraInfo>();
            foreach (XmlElement entity in root.GetElementsByTagName("game_entity"))
            {
                if (entity.GetAttribute("prefab") != "camera_static") continue;
                Need(cameras.Count < 256, "场景相机数量超过检查上限 256。");
                XmlElement transform = entity.SelectSingleNode("transform") as XmlElement;
                Need(transform != null, "camera_static 没有明确保存 transform。");
                bool top = entity.ParentNode == root.SelectSingleNode("entities");
                cameras.Add(new SavedCameraInfo { Index = cameras.Count,
                    Name = entity.GetAttribute("name").Length > 0 ? entity.GetAttribute("name") : "camera_static #" + cameras.Count,
                    Position = Vector(transform.GetAttribute("position"), "position"),
                    RotationEuler = Vector(transform.GetAttribute("rotation_euler"), "rotation_euler"),
                    Scale = transform.HasAttribute("scale") ? Vector(transform.GetAttribute("scale"), "scale") : new double[] { 1, 1, 1 },
                    IsTopLevel = top, TransformSource = top ? "saved_xscene_top_level_entity_transform" : "saved_xscene_nested_local_transform_not_world" });
            }
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            Need(stamp == Stamp(path), "场景读取期间发生变化。");
            return new SavedSceneInfo { Path = path, Name = root.GetAttribute("name"), Sha256 = hash, Levels = levels.ToArray(), Cameras = cameras.ToArray(), SourceStamp = stamp };
        }

        [DataContract] private sealed class RenderPlan
        {
            [DataMember(Name = "schema_version")] public int Version = 1;
            [DataMember(Name = "kind")] public string Kind = "render_plan_only";
            [DataMember(Name = "native_loaded")] public bool NativeLoaded = false;
            [DataMember(Name = "rendered")] public bool Rendered = false;
            [DataMember(Name = "created_utc")] public string CreatedUtc = DateTimeOffset.UtcNow.ToString("O");
            [DataMember(Name = "settings")] public RenderJobSettings Settings;
            [DataMember(Name = "scene_name")] public string SceneName;
            [DataMember(Name = "scene_sha256")] public string SceneHash;
            [DataMember(Name = "scene_source")] public string SceneSource = "explicit_saved_xscene_file";
            [DataMember(Name = "camera")] public SavedCameraInfo Camera;
            [DataMember(Name = "matching_recording_session")] public RecordingSessionInfo Session;
            [DataMember(Name = "cache_frame_count")] public long Frames;
            [DataMember(Name = "measured_cache_fps")] public double? MeasuredFps = null;
            [DataMember(Name = "frame_range_semantics")] public string Range = "inclusive physical source indices; native playback mapping unverified";
            [DataMember(Name = "warnings")] public string[] Warnings;
        }

        private static RenderPlan BuildPlan(RenderJobSettings settings, List<string> errors)
        {
            if (settings == null) { errors.Add("缺少渲染计划设置。"); return null; }
            if (!Finite(settings.OutputFps) || settings.OutputFps < 1 || settings.OutputFps > 240) errors.Add("输出 FPS 必须是 1..240 的有限数值。");
            if (settings.Width < 16 || settings.Width > 8192 || settings.Height < 16 || settings.Height > 8192 || settings.Width % 2 != 0 || settings.Height % 2 != 0) errors.Add("输出尺寸须为 16..8192 的偶数。");
            if (settings.StartFrame < 0 || settings.EndFrame < settings.StartFrame) errors.Add("帧范围必须满足 0 <= 起始帧 <= 结束帧。");
            if (errors.Count != 0) return null;
            try
            {
                ReplayCacheInfo cache = ReadCache(settings.CachePath);
                Need(settings.EndFrame < cache.FrameCount, "结束帧越过缓存帧数。");
                SavedSceneInfo scene = ReadSavedScene(settings.SavedScenePath);
                Need(settings.CameraIndex >= 0 && settings.CameraIndex < scene.Cameras.Length, "必须选择该保存场景中明确存在的 camera_static。");
                SavedCameraInfo camera = scene.Cameras[settings.CameraIndex];
                Need(camera.IsTopLevel, "嵌套相机只有局部变换，尚未验证世界变换；请选择顶层 camera_static。");
                string output = AbsolutePath(settings.OutputDirectory);
                Need(!Inside(output, cache.Path), "输出目录不能位于只读缓存目录内。");
                RecordingSessionInfo session = FindMatchingSession(cache, settings.SessionLogsDirectory);
                Need(session == null || scene.Name == session.SceneName, "已保存场景名称与严格匹配的录制会话不一致。");
                string[] levels = settings.SceneLevels ?? (session == null ? scene.Levels : session.SceneLevels.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
                foreach (string level in levels) Need(!string.IsNullOrWhiteSpace(level) && Array.IndexOf(scene.Levels, level) >= 0, "选择的 levels 不存在于已保存场景：" + level);
                var warnings = new List<string>(cache.Warnings) { "仅读取磁盘保存状态；不读取当前窗口或未保存修改。", "保存的 Euler 变换尚未确认为 Replay 控制器坐标；计划不会生成 REP 或调用渲染。" };
                if (session == null) warnings.Add("无严格匹配的成功会话；场景/相机来自用户明确选择的保存文件，未证明与录制现场相同。");
                if (settings.EndFrame == cache.FrameCount - 1) warnings.Add("结束帧使用最后物理索引；原生播放末端 N-2/N-1 的对应尚未实测。");
                Need(cache.HeaderStamp == Stamp(System.IO.Path.Combine(cache.Path, "header_data.bin")) && cache.IpoStamp == Stamp(System.IO.Path.Combine(cache.Path, "ipo_data.bin"))
                    && scene.SourceStamp == Stamp(scene.Path) && (session == null || session.SourceStamp == Stamp(session.Path)), "计划校验期间来源文件发生变化，请重新选择。");
                return new RenderPlan { Settings = new RenderJobSettings { CachePath = cache.Path, SavedScenePath = scene.Path, CameraIndex = camera.Index,
                        StartFrame = settings.StartFrame, EndFrame = settings.EndFrame, OutputFps = settings.OutputFps, OutputDirectory = output,
                        Width = settings.Width, Height = settings.Height, SceneLevels = (string[])levels.Clone(), SessionLogsDirectory = AbsolutePath(settings.SessionLogsDirectory ?? DefaultLogsRoot) },
                    SceneName = scene.Name, SceneHash = scene.Sha256, Camera = camera, Session = session, Frames = cache.FrameCount, Warnings = warnings.ToArray() };
            }
            catch (Exception error) when (ReadFailure(error)) { errors.Add(error.Message); return null; }
        }

        public static IReadOnlyList<string> ValidateSettings(RenderJobSettings settings)
        {
            var errors = new List<string>(); BuildPlan(settings, errors); return errors.AsReadOnly();
        }

        public static string SavePlan(RenderJobSettings settings, string planPath)
        {
            var errors = new List<string>(); RenderPlan plan = BuildPlan(settings, errors);
            Need(errors.Count == 0, string.Join(Environment.NewLine, errors));
            string output = AbsolutePath(planPath);
            Need(string.Equals(System.IO.Path.GetExtension(output), ".json", StringComparison.OrdinalIgnoreCase), "计划文件必须使用 .json 扩展名。");
            Need(!Inside(output, plan.Settings.CachePath), "不能把计划写入只读缓存目录。");
            byte[] bytes;
            using (var buffer = new MemoryStream()) { new DataContractJsonSerializer(typeof(RenderPlan)).WriteObject(buffer, plan); bytes = buffer.ToArray(); }
            // CreateNew never overwrites a saved scene, cache, existing plan or log.
            using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) stream.Write(bytes, 0, bytes.Length);
            return output;
        }
    }
}
