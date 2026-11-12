using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BannerlordAnimationRender
{
    // Pure file-service protocol. The interop adapter must require the full fixed
    // ResponseCapacity BEFORE calling Handle, then invoke it exactly once. There
    // is no length-probe/retry protocol or save idempotency cache in this class.
    public static class RenderPanelService
    {
        public const int MaxRequestChars = 65536;
        public const int MaxResponseChars = 262143;
        public const int ResponseCapacity = MaxResponseChars + 1;
        private const int MaxListedCaches = 256;

        [DataContract] private sealed class Request
        {
            [DataMember(Name = "schema_version")] public int Version { get; set; }
            [DataMember(Name = "action")] public string Action { get; set; }
            [DataMember(Name = "cache_root")] public string CacheRoot { get; set; }
            [DataMember(Name = "cache_path")] public string CachePath { get; set; }
            [DataMember(Name = "logs_directory")] public string LogsDirectory { get; set; }
            [DataMember(Name = "saved_scene_path")] public string SavedScenePath { get; set; }
            [DataMember(Name = "settings")] public RenderJobSettings Settings { get; set; }
            [DataMember(Name = "plan_path")] public string PlanPath { get; set; }
        }

        [DataContract] private sealed class Response
        {
            [DataMember(Name = "ok", Order = 0)] public bool Ok;
            [DataMember(Name = "action", Order = 1)] public string Action;
            [DataMember(Name = "message", Order = 2)] public string Message;
            [DataMember(Name = "errors", Order = 3)] public string[] Errors = new string[0];
            [DataMember(Name = "warnings", Order = 4)] public string[] Warnings = new string[0];
            [DataMember(Name = "native_loaded", Order = 5)] public bool NativeLoaded = false;
            [DataMember(Name = "rendered", Order = 6)] public bool Rendered = false;
            [DataMember(Name = "default_cache_root", EmitDefaultValue = false)] public string DefaultCacheRoot;
            [DataMember(Name = "default_logs_directory", EmitDefaultValue = false)] public string DefaultLogsDirectory;
            [DataMember(Name = "default_output_directory", EmitDefaultValue = false)] public string DefaultOutputDirectory;
            [DataMember(Name = "caches", EmitDefaultValue = false)] public CacheChoice[] Caches;
            [DataMember(Name = "cache", EmitDefaultValue = false)] public CacheInfo Cache;
            [DataMember(Name = "session")] public RecordingSessionInfo Session;
            [DataMember(Name = "suggested_scene_path")] public string SuggestedScenePath;
            [DataMember(Name = "scene", EmitDefaultValue = false)] public SceneInfo Scene;
            [DataMember(Name = "valid", EmitDefaultValue = false)] public bool? Valid;
            [DataMember(Name = "plan_path", EmitDefaultValue = false)] public string PlanPath;
        }

        [DataContract] private sealed class CacheChoice
        {
            [DataMember(Name = "path")] public string Path;
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "modified_utc")] public string ModifiedUtc;
            internal long ModifiedTicks;
        }
        [DataContract] private sealed class CacheInfo
        {
            [DataMember(Name = "path")] public string Path;
            [DataMember(Name = "frame_count")] public long FrameCount;
            [DataMember(Name = "header_bytes")] public long HeaderBytes;
            [DataMember(Name = "ipo_bytes")] public long IpoBytes;
            [DataMember(Name = "first_scene_time")] public double FirstSceneTime;
            [DataMember(Name = "last_scene_time")] public double LastSceneTime;
            [DataMember(Name = "repeated_time_count")] public long RepeatedTimeCount;
            [DataMember(Name = "backward_time_count")] public long BackwardTimeCount;
            [DataMember(Name = "non_uniform_scene_times")] public bool NonUniformSceneTimes;
            [DataMember(Name = "validation_scope")] public string Scope = "header_prefix_only";
            internal CacheInfo(ReplayCacheInfo value)
            {
                Path = value.Path; FrameCount = value.FrameCount; HeaderBytes = value.HeaderBytes; IpoBytes = value.IpoBytes;
                FirstSceneTime = value.FirstSceneTime; LastSceneTime = value.LastSceneTime; RepeatedTimeCount = value.RepeatedTimeCount;
                BackwardTimeCount = value.BackwardTimeCount; NonUniformSceneTimes = value.NonUniformSceneTimes;
            }
        }
        [DataContract] private sealed class CameraInfo
        {
            [DataMember(Name = "index")] public int Index;
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "position")] public double[] Position;
            [DataMember(Name = "rotation_euler")] public double[] RotationEuler;
            [DataMember(Name = "scale")] public double[] Scale;
            [DataMember(Name = "is_top_level")] public bool IsTopLevel;
            [DataMember(Name = "usable_for_plan")] public bool Usable;
            [DataMember(Name = "transform_source")] public string Source;
            [DataMember(Name = "replay_coordinates_verified")] public bool ReplayCoordinatesVerified = false;
            internal CameraInfo(SavedCameraInfo value)
            {
                Index = value.Index; Name = value.Name; Position = value.Position; RotationEuler = value.RotationEuler;
                Scale = value.Scale; IsTopLevel = value.IsTopLevel; Usable = value.IsTopLevel; Source = value.TransformSource;
            }
        }
        [DataContract] private sealed class SceneInfo
        {
            [DataMember(Name = "path")] public string Path;
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "sha256")] public string Hash;
            [DataMember(Name = "levels")] public string[] Levels;
            [DataMember(Name = "cameras")] public CameraInfo[] Cameras;
            internal SceneInfo(SavedSceneInfo value)
            {
                Path = value.Path; Name = value.Name; Hash = value.Sha256; Levels = value.Levels;
                Cameras = new CameraInfo[value.Cameras.Length];
                for (int i = 0; i < Cameras.Length; i++) Cameras[i] = new CameraInfo(value.Cameras[i]);
            }
        }

        private static string Short(string text, int length = 1024)
        {
            if (text == null) return string.Empty;
            if (text.Length <= length) return text;
            if (length > 0 && char.IsHighSurrogate(text[length - 1])) length--;
            return text.Substring(0, length) + "…";
        }
        private static string[] Texts(IEnumerable<string> values)
        {
            var result = new List<string>();
            foreach (string value in values) { if (result.Count == 16) break; result.Add(Short(value)); }
            return result.ToArray();
        }
        private static Response Error(string action, string message)
        {
            string reason = Short(message);
            return new Response { Ok = false, Action = Short(action, 64), Message = reason, Errors = new[] { reason } };
        }
        private static string Encode(Response response)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(Response)).WriteObject(stream, response);
                string text = Encoding.UTF8.GetString(stream.ToArray());
                if (text.Length <= MaxResponseChars) return text;
            }
            // A bounded error replaces oversized read results; it is never used
            // as a signal to repeat a save. Save acknowledgements stay small.
            return Encode(Error(response.Action, "返回数据超过面板容量；请缩小缓存目录或场景数据范围。"));
        }

        private static bool SimpleSceneName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 128) return false;
            foreach (char value in name)
                if (!(value >= 'a' && value <= 'z') && !(value >= 'A' && value <= 'Z')
                    && !(value >= '0' && value <= '9') && value != '_' && value != '-') return false;
            return true;
        }
        private static string SceneCandidate(string gameRoot, string scene, List<string> warnings)
        {
            if (!SimpleSceneName(scene)) { warnings.Add("会话场景名不是安全的简单名称，请手动选择保存的场景文件。"); return null; }
            if (string.IsNullOrWhiteSpace(gameRoot)) return null;
            string root = Path.GetPathRoot(gameRoot);
            bool drive = root != null && root.Length == 3 && root[1] == ':';
            bool unc = root != null && root.StartsWith("\\\\", StringComparison.Ordinal) && root.Trim('\\').IndexOf('\\') > 0;
            if (!drive && !unc) { warnings.Add("游戏根目录不是绝对路径，未自动查找场景。"); return null; }
            string modules = Path.Combine(Path.GetFullPath(gameRoot), "Modules");
            if (!Directory.Exists(modules)) return null;
            string found = null;
            int count = 0;
            foreach (string module in Directory.EnumerateDirectories(modules))
            {
                if (++count > 512) { warnings.Add("模块数量超过场景查找上限，请手动选择场景。"); return null; }
                string candidate = Path.Combine(module, "SceneObj", scene, "scene.xscene");
                if (!File.Exists(candidate)) continue;
                if (found != null) { warnings.Add("多个模块包含同名场景，未自动选择来源。"); return null; }
                found = Path.GetFullPath(candidate);
            }
            return found;
        }

        private static Response ListCaches(Request request)
        {
            var choices = new List<CacheChoice>();
            foreach (ReplayCacheChoice value in RenderPanelData.EnumerateCaches(request.CacheRoot))
            {
                DateTime modified = Directory.GetLastWriteTimeUtc(value.Path);
                choices.Add(new CacheChoice { Path = value.Path, Name = value.Name, ModifiedUtc = modified.ToString("O"), ModifiedTicks = modified.Ticks });
            }
            choices.Sort((left, right) => { int time = right.ModifiedTicks.CompareTo(left.ModifiedTicks); return time != 0 ? time : StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name); });
            var warnings = new List<string> { "此列表只发现磁盘缓存目录，尚未检查其内容或载入引擎。" };
            if (choices.Count > MaxListedCaches) { choices.RemoveRange(MaxListedCaches, choices.Count - MaxListedCaches); warnings.Add("仅列出最近的 256 个缓存目录。"); }
            return new Response { Ok = true, Action = request.Action, Message = choices.Count == 0 ? "未发现缓存目录。" : "已刷新磁盘缓存列表。",
                Caches = choices.ToArray(), Warnings = Texts(warnings), DefaultCacheRoot = RenderPanelData.DefaultCacheRoot,
                DefaultLogsDirectory = RenderPanelData.DefaultLogsRoot,
                DefaultOutputDirectory = Path.Combine(Path.GetDirectoryName(RenderPanelData.DefaultLogsRoot), "Recordings", "RenderedVideos") };
        }

        private static Response InspectCache(Request request, string gameRoot)
        {
            ReplayCacheInfo cache = RenderPanelData.ReadCache(request.CachePath);
            RecordingSessionInfo session = RenderPanelData.FindMatchingSession(cache.Path, request.LogsDirectory);
            var warnings = new List<string>(cache.Warnings);
            if (session == null) warnings.Add("没有与该缓存路径、帧数及文件大小严格匹配的成功会话，请明确选择保存的场景。");
            string scenePath = session == null ? null : SceneCandidate(gameRoot, session.SceneName, warnings);
            return new Response { Ok = true, Action = request.Action, Message = "已检查缓存头部前缀；这不代表游戏载入或渲染成功。",
                Cache = new CacheInfo(cache), Session = session, SuggestedScenePath = scenePath, Warnings = Texts(warnings) };
        }

        private static Response ReadScene(Request request)
        {
            SavedSceneInfo scene = RenderPanelData.ReadSavedScene(request.SavedScenePath);
            return new Response { Ok = true, Action = request.Action, Message = "已读取保存场景的 camera_static。", Scene = new SceneInfo(scene),
                Warnings = new[] { "只读取磁盘保存状态，不读取当前窗口或未保存修改。", "顶层实体变换来自保存场景；嵌套相机只含局部变换，不能作为计划世界相机。", "Euler 变换尚未转换或验证为 Replay 控制器坐标。" } };
        }

        private static Response CheckTask(Request request)
        {
            IReadOnlyList<string> errors = RenderPanelData.ValidateSettings(request.Settings);
            if (errors.Count != 0) return new Response { Ok = false, Action = request.Action, Valid = false, Message = "计划检查未通过。", Errors = Texts(errors) };
            ReplayCacheInfo cache = RenderPanelData.ReadCache(request.Settings.CachePath);
            var warnings = new List<string>(cache.Warnings) { "检查仅验证计划输入，不会加载 Native、生成 REP 或开始渲染。" };
            if (RenderPanelData.FindMatchingSession(cache.Path, request.Settings.SessionLogsDirectory) == null)
                warnings.Add("没有严格匹配的会话；保存场景来自明确选择，尚未证明与录制现场完全一致。");
            return new Response { Ok = true, Action = request.Action, Valid = true, Message = "计划输入检查通过，渲染尚未执行。", Warnings = Texts(warnings) };
        }

        private static Response SaveTask(Request request)
        {
            string path = RenderPanelData.SavePlan(request.Settings, request.PlanPath);
            return new Response { Ok = true, Action = request.Action, Valid = true, PlanPath = path,
                Message = "已保存 JSON 计划；尚未加载或渲染。",
                Warnings = new[] { "此文件是计划，不是 REP、图片或视频。", "输出 FPS 是计划设置，不是实测缓存 FPS。" } };
        }

        public static string Handle(string request, string gameRoot)
        {
            string action = string.Empty;
            try
            {
                if (string.IsNullOrWhiteSpace(request) || request.Length > MaxRequestChars) return Encode(Error(action, "请求为空或超过 65536 字符上限。"));
                Request value;
                using (var input = new MemoryStream(Encoding.UTF8.GetBytes(request), false))
                    value = (Request)new DataContractJsonSerializer(typeof(Request), new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 65536 }).ReadObject(input);
                if (value == null) return Encode(Error(action, "缺少 JSON 请求对象。"));
                action = value.Action;
                if (value.Version != 0 && value.Version != 1) return Encode(Error(action, "不支持该面板协议版本。"));
                Response response;
                switch (action)
                {
                    case "list_caches": response = ListCaches(value); break;
                    case "inspect_cache": response = InspectCache(value, gameRoot); break;
                    case "refresh_scene": response = ReadScene(value); break;
                    case "check_task": response = CheckTask(value); break;
                    case "save_task": response = SaveTask(value); break;
                    default: response = Error(action, "未知面板请求；渲染命令尚未提供。"); break;
                }
                return Encode(response);
            }
            catch (Exception error) { return Encode(Error(action, error.Message)); }
        }
    }
}
