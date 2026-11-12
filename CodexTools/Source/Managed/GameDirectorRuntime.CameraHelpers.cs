using System;
using System.Collections.Generic;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        public GameDirectorCameraHelperSnapshot[] ReadCameraHelpers()
        {
            AssertThread();
            if (!IsLive || _suspended || _cameraBank == null || _cameraBank.IsArmed || _cameraBank.IsRecording)
                return new GameDirectorCameraHelperSnapshot[0];
            var snapshots = new List<GameDirectorCameraHelperSnapshot>();
            foreach (var definition in _cameraBank.Definitions)
            {
                try
                {
                    // GetPreviewFrame uses the same EvaluateFrame as recording:
                    // fixed/path/follow, actor eye direction and wall collision.
                    var frame = _cameraBank.GetPreviewFrame(definition.Id);
                    snapshots.Add(new GameDirectorCameraHelperSnapshot { Id = definition.Id, Name = definition.Name,
                        Origin = FromVec3(frame.origin), Forward = FromVec3(-frame.rotation.u),
                        Right = FromVec3(frame.rotation.s), Up = FromVec3(frame.rotation.f),
                        VerticalFov = definition.Fov, Width = definition.Width, Height = definition.Height });
                }
                // A missing follow target makes that camera unavailable; a
                // helper failure must not freeze the editor or other cameras.
                catch (InvalidOperationException) { }
                catch (ArgumentException) { }
            }
            return snapshots.ToArray();
        }
    }
}
