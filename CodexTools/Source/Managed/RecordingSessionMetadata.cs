using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace BannerlordAnimationRender
{
    // Evidence of this mission's configuration and the native result. A configured
    // timestep is not a measured cache frame rate and is never exported as one.
    [DataContract]
    internal sealed class RecordingSessionMetadata
    {
        [DataMember(Name = "schema_version", Order = 0)] public int SchemaVersion = 1;
        [DataMember(Name = "session_id", Order = 1)] public string SessionId = Guid.NewGuid().ToString("N");
        [DataMember(Name = "started_utc", Order = 2)] public string StartedUtc = DateTimeOffset.UtcNow.ToString("O");
        [DataMember(Name = "finalized_utc", Order = 3)] public string FinalizedUtc;
        [DataMember(Name = "scene_name", Order = 4)] public string SceneName;
        [DataMember(Name = "scene_levels", Order = 5)] public string SceneLevels;
        [DataMember(Name = "configured_dt", Order = 6)] public double? ConfiguredDeltaTime;
        [DataMember(Name = "cache_fps", Order = 7)] public double? CacheFps;
        [DataMember(Name = "owner_bound", Order = 8)] public bool OwnerBound;
        [DataMember(Name = "native_result_json", Order = 9)] public string NativeResultJson;
        [DataMember(Name = "camera_initial_position", Order = 10)] public double[] CameraInitialPosition;
        [DataMember(Name = "camera_initial_rotation", Order = 11)] public double[] CameraInitialRotation;
        [DataMember(Name = "video_export", Order = 12)] public string VideoExport = "unverified";
        [DataMember(Name = "configured_sampler_fps", Order = 13)] public double? ConfiguredSamplerFps;

        internal RecordingSessionMetadata(string scene, string levels)
        {
            SceneName = scene;
            SceneLevels = levels;
            CacheFps = null;
            CameraInitialPosition = null;
            CameraInitialRotation = null;
        }

        internal void Save()
        {
            try
            {
                FinalizedUtc = DateTimeOffset.UtcNow.ToString("O");
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "Logs");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "BannerlordAnimationRender.session-"
                    + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "-" + SessionId + ".json");
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                    new DataContractJsonSerializer(typeof(RecordingSessionMetadata)).WriteObject(stream, this);
                SubModule.Log("Recording session metadata=" + path + "; cache_fps=unknown; video_export=unverified");
            }
            catch (Exception ex)
            {
                SubModule.Log("Recording session metadata failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
