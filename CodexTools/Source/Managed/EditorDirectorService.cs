using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BannerlordAnimationRender
{
    // No engine getters or calls are permitted here, including for status.
    public static class EditorDirectorService
    {
        public const int MaxRequestChars = 65536;
        public const int MaxResponseChars = 262143;
        public const int ResponseCapacity = 262144;
        [DataContract] private sealed class Request
        {
            [DataMember(Name = "schema_version")] internal int Version { get; set; }
            [DataMember(Name = "action")] internal string Action { get; set; }
            [DataMember(Name = "resource_kind")] internal string ResourceKind { get; set; }
            [DataMember(Name = "offset")] internal int Offset { get; set; }
            [DataMember(Name = "limit")] internal int? Limit { get; set; }
            [DataMember(Name = "search")] internal string Search { get; set; }
            [DataMember(Name = "equipment")] internal string[] Equipment { get; set; }
            [DataMember(Name = "placement")] internal string Placement { get; set; }
            [DataMember(Name = "path")] internal string Path { get; set; }
            [DataMember(Name = "steps")] internal DirectorRouteStep[] Steps { get; set; }
            [DataMember(Name = "asset")] internal string Asset { get; set; }
            [DataMember(Name = "target_id")] internal string TargetId { get; set; }
            [DataMember(Name = "speed")] internal float? Speed { get; set; }
            [DataMember(Name = "loop")] internal bool? Loop { get; set; }
            [DataMember(Name = "duration")] internal float? Duration { get; set; }
            [DataMember(Name = "dx")] internal float? Dx { get; set; }
            [DataMember(Name = "dy")] internal float? Dy { get; set; }
            [DataMember(Name = "dz")] internal float? Dz { get; set; }
        }
        [DataContract] private sealed class Response
        {
            [DataMember(Name = "schema_version")] internal int Version = 2;
            [DataMember(Name = "ok")] internal bool Ok;
            [DataMember(Name = "action")] internal string Action;
            [DataMember(Name = "message")] internal string Message;
            [DataMember(Name = "errors")] internal string[] Errors = new string[0];
            [DataMember(Name = "state")] internal string State;
            [DataMember(Name = "command_id")] internal string CommandId;
            [DataMember(Name = "connected")] internal bool Connected;
            [DataMember(Name = "connection_message")] internal string ConnectionMessage;
            [DataMember(Name = "scene_name")] internal string SceneName;
            [DataMember(Name = "scene_revision")] internal string SceneRevision;
            [DataMember(Name = "selected_object_id")] internal string SelectedObjectId = "";
            [DataMember(Name = "objects")] internal DirectorObjectInfo[] Objects;
            [DataMember(Name = "commands")] internal DirectorCommandStatus[] Commands;
            [DataMember(Name = "camera_playing")] internal bool CameraPlaying;
            [DataMember(Name = "sound_playing")] internal bool SoundPlaying;
            [DataMember(Name = "resource_revision")] internal string ResourceRevision = "";
            [DataMember(Name = "resource_state")] internal string ResourceState = "loading";
            [DataMember(Name = "resource_message")] internal string ResourceMessage = "";
            [DataMember(Name = "resource_total")] internal int ResourceTotal;
            [DataMember(Name = "resource_scanned")] internal int ResourceScanned;
            [DataMember(Name = "resource_offset")] internal int ResourceOffset;
            [DataMember(Name = "resources")] internal DirectorResourceInfo[] Resources = new DirectorResourceInfo[0];
        }
        public static string Handle(string request)
        {
            string action = "";
            try
            {
                if (string.IsNullOrWhiteSpace(request) || request.Length > MaxRequestChars) return Error(action, "请求为空或超过长度限制。");
                Request value;
                using (MemoryStream input = new MemoryStream(Encoding.UTF8.GetBytes(request)))
                    value = (Request)new DataContractJsonSerializer(typeof(Request)).ReadObject(input);
                if (value == null || value.Version != 2) return Error(action, "编排请求必须使用 schema_version=2。");
                action = EditorDirectorRuntime.Bound(value.Action, 64);
                if (action == "director_status") return Serialize(Make(true, action, "当前场景编排状态。", null, "snapshot"));
                if (action == "director_resources") {
                    DirectorResourcePage page = EditorDirectorRuntime.ReadResources(value.ResourceKind, value.Offset, value.Limit ?? 128, value.Search, value.TargetId);
                    Response response = Make(true, action, page.Message, null, "catalog", page.Snapshot);
                    response.ResourceRevision = page.Revision; response.ResourceState = page.State; response.ResourceMessage = page.Message;
                    response.ResourceTotal = page.Total; response.ResourceScanned = page.Scanned; response.ResourceOffset = page.Offset; response.Resources = page.Resources;
                    return Serialize(response);
                }
                if (string.IsNullOrEmpty(value.Action) || value.Action != action) return Error(action, "命令名无效。");
                DirectorCommand command = new DirectorCommand {
                    Action = action, Asset = value.Asset == null ? null : value.Asset.Trim(), TargetId = value.TargetId,
                    Speed = value.Speed ?? 1f, Loop = value.Loop ?? true, Duration = value.Duration ?? 1f,
                    Dx = value.Dx ?? 0f, Dy = value.Dy ?? 0f, Dz = value.Dz ?? 0f, Equipment = value.Equipment,
                    Placement = value.Placement ?? "camera_ground", Path = value.Path, Steps = value.Steps
                };
                DirectorEnqueueResult result = EditorDirectorRuntime.Enqueue(command);
                return result.Accepted ? Serialize(Make(true, action, result.Message, result.Id, "queued")) : Error(action, result.Message);
            }
            catch (Exception ex) { return Error(action, "请求处理失败：" + EditorDirectorRuntime.Bound(ex.Message, 400)); }
        }
        private static Response Make(bool ok, string action, string message, string commandId, string state, DirectorSnapshot snapshot = null)
        {
            if (snapshot == null) snapshot = EditorDirectorRuntime.Snapshot();
            return new Response {
                Ok = ok, Action = action, Message = message, CommandId = commandId, State = state,
                Connected = snapshot.Connected, ConnectionMessage = snapshot.ConnectionMessage, SceneName = snapshot.SceneName,
                SceneRevision = snapshot.SceneRevision, SelectedObjectId = snapshot.SelectedObjectId,
                Objects = snapshot.Objects, Commands = snapshot.Commands, CameraPlaying = snapshot.CameraPlaying, SoundPlaying = snapshot.SoundPlaying
            };
        }
        private static string Error(string action, string message)
        {
            Response value = Make(false, action, EditorDirectorRuntime.Bound(message, 512), null, "rejected");
            value.Errors = new[] { value.Message };
            return Serialize(value);
        }
        private static string Serialize(Response value)
        {
            using (MemoryStream output = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(Response)).WriteObject(output, value);
                string result = Encoding.UTF8.GetString(output.ToArray());
                return result.Length <= MaxResponseChars ? result : "{\"schema_version\":2,\"ok\":false,\"state\":\"rejected\",\"errors\":[\"响应超过长度限制\"],\"message\":\"响应超过长度限制\"}";
            }
        }
    }
}
