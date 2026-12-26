using System;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private MissionScreen _cameraScreen;
        private Camera _ownCamera, _priorCustomCamera;
        private bool _priorAllowInput, _cameraCaptured, _filmOpeningPending;
        private string _cameraMode = "free";
        private int _cameraActorId;
        private float _cameraSpeed = 1;
        private Route _cameraRoute;
        private Vec3? _fixedCameraPosition;
        private MatrixFrame? _standaloneDirectorFrame;
        private void SetCamera(GameDirectorCommand c)
        {
            EndStudioCameraPreview();
            if (c.CameraMode != "fixed" && c.CameraMode != "free" && c.CameraMode != "third" && c.CameraMode != "first" && c.CameraMode != "path") throw new ArgumentException("镜头模式无效。 ");
            if (c.CameraMode == "third" || c.CameraMode == "first") RequireActor(c.ActorId);
            Route route = null;
            if (c.CameraMode == "path")
            {
                GameDirectorCommand copy = c.Copy(); copy.RouteMode = "exact";
                Vec3 start = _ownCamera == null ? _mission.GetCameraFrame().origin : _ownCamera.Frame.origin;
                route = PrepareRoute(copy, start);
            }
            _cameraMode = c.CameraMode; _cameraActorId = c.ActorId; _cameraSpeed = c.Speed;
            _cameraRoute = route; _fixedCameraPosition = c.Position == null ? (Vec3?)null : ToVec3(c.Position);
            ResumeControl(); _status = "已切换导演镜头。";
        }
        private void AdvanceCameraPlan(float dt) { if (!IsStudioCameraPreviewActive && !RecordingPresentationActive && _cameraRoute != null) _cameraRoute.Clock.Advance(dt); }
        public void ApplyCamera(MissionScreen screen, float dt, Vec2 lookDelta, Vec3 localMove,
            GameDirectorCameraGesture gesture = default(GameDirectorCameraGesture))
        {
            AssertThread(); if (!IsLive || _suspended || screen == null || !ReferenceEquals(screen.Mission, _mission) || screen.CombatCamera == null) return;
            if (!GameDirectorCommand.Finite(dt) || dt < 0 || !GameDirectorCommand.Finite(lookDelta.x) || !GameDirectorCommand.Finite(lookDelta.y) || !Finite(localMove)) return;
            if (!_cameraCaptured)
            {
                _cameraScreen = screen; _priorCustomCamera = screen.CustomCamera; _priorAllowInput = screen.AllowInputWithCustomCamera;
                _ownCamera = Camera.CreateCamera(); _ownCamera.FillParametersFrom(_priorCustomCamera ?? screen.CombatCamera); _cameraCaptured = true;
                InitializeStandaloneCamera();
            }
            else if (!ReferenceEquals(_cameraScreen, screen)) throw new InvalidOperationException("导演镜头属于另一 MissionScreen。 ");
            // A new external custom camera has priority; never silently overwrite it.
            if (screen.CustomCamera != null && screen.CustomCamera != _ownCamera && screen.CustomCamera != _priorCustomCamera) { _status = "其他模块已接管镜头；导演镜头暂停。"; return; }
            if (_filmOpeningPending && !RecordingPresentationActive && !IsStudioCameraPreviewActive)
                TrySetFilmOpening(ScenarioLogic);
            if (TryApplyRecordingCamera()) { screen.CustomCamera = _ownCamera; screen.AllowInputWithCustomCamera = false; return; }
            if (TryApplyStudioCameraPreview()) { screen.CustomCamera = _ownCamera; screen.AllowInputWithCustomCamera = false; return; }
            if (_cameraMode == "free")
            {
                MatrixFrame frame = _ownCamera.Frame; Vec3 direction = _ownCamera.Direction;
                if (!GameDirectorCommand.Finite(gesture.PanX) || !GameDirectorCommand.Finite(gesture.PanY)) return;
                bool pan = gesture.PanX != 0 || gesture.PanY != 0;
                if (gesture.Orbit || pan || gesture.Zoom != 0)
                {
                    Actor subject;
                    bool selected = _actors.TryGetValue(_selectedActorId, out subject) && subject.Agent.IsActive();
                    Vec3 pivot = selected ? subject.Agent.GetEyeGlobalPosition() : frame.origin + direction * 5;
                    if (!Finite(pivot)) return;
                    Vec3 offset = pivot - frame.origin;
                    float depth = Vec3.DotProduct(offset, direction);
                    if (!selected || depth <= 0) depth = 5;
                    if (gesture.Orbit && selected && offset.LengthSquared > .01f)
                    {
                        float radius = offset.Length;
                        direction = offset * (1 / radius);
                        frame = RotateEditorView(frame.origin, direction, lookDelta);
                        frame.origin = pivot + frame.rotation.u * radius;
                        direction = -frame.rotation.u;
                        depth = radius;
                        lookDelta = Vec2.Zero;
                    }
                    if (pan)
                    {
                        float units = GameDirectorCameraPolicy.PanScale(depth, _ownCamera.GetFovVertical(), Screen.RealScreenResolutionHeight);
                        frame.origin += (frame.rotation.f * gesture.PanY - frame.rotation.s * gesture.PanX) * units;
                    }
                    if (gesture.Zoom != 0)
                        frame.origin += direction * GameDirectorCameraPolicy.ZoomDistance(depth, gesture.Zoom);
                }
                Vec3 move = frame.rotation.s * localMove.x + direction * localMove.y + Vec3.Up * localMove.z;
                if (move.LengthSquared > 57600) { move.Normalize(); move *= 240; }
                frame.origin += move * Math.Min(dt, .1f) * _cameraSpeed;
                // Leave a stationary frame alone. Rebuilding a view every tick
                // previously discarded roll or clamped a steep imported camera.
                if (lookDelta.x != 0 || lookDelta.y != 0) frame = RotateEditorView(frame.origin, direction, lookDelta);
                if (Finite(frame.origin)) _ownCamera.Frame = frame;
            }
            else if (_cameraMode == "fixed" && _fixedCameraPosition.HasValue)
            { MatrixFrame frame = _ownCamera.Frame; frame.origin = _fixedCameraPosition.Value; _ownCamera.Frame = frame; }
            else if (_cameraMode == "third" || _cameraMode == "first")
            {
                Actor actor; if (!_actors.TryGetValue(_cameraActorId, out actor) || !actor.Agent.IsActive()) { _status = "跟随人物已不可用。"; return; }
                Vec3 eye = actor.Agent.GetEyeGlobalPosition(); Vec3 direction = actor.Agent.LookDirection;
                if (direction.LengthSquared < .001f) direction = new Vec3(0, 1, 0); else direction.Normalize();
                if (_cameraMode == "first") _ownCamera.LookAt(eye + direction * .08f, eye + direction * 5, Vec3.Up);
                else
                {
                    Vec3 desired = eye - direction * GameDirectorDefaults.Read().FollowDistance + Vec3.Up; float distance; Vec3 hit;
                    if (_mission.Scene.RayCastForClosestEntityOrTerrain(eye, desired, out distance, out hit)) desired = eye + (hit - eye) * .9f;
                    _ownCamera.LookAt(desired, eye + direction, Vec3.Up);
                }
            }
            else if (_cameraMode == "path" && _cameraRoute != null)
            {
                float percent = _cameraRoute.Clock.Sample.Percent; Vec3 position = RoutePosition(_cameraRoute, percent);
                Vec3 next = RoutePosition(_cameraRoute, Math.Min(100, percent + .2f));
                if ((next - position).LengthSquared < .00001f) next = position + _ownCamera.Direction;
                _ownCamera.LookAt(position, next, Vec3.Up);
            }
            screen.CustomCamera = _ownCamera; screen.AllowInputWithCustomCamera = false;
        }
        private static MatrixFrame RotateEditorView(Vec3 origin, Vec3 direction, Vec2 delta)
        {
            // Match MissionScreen's pixel-to-radian coefficient and bearing convention.
            float bearing = direction.AsVec2.RotationInRadians - delta.x * .0035f;
            float elevation = Math.Max(-1.55f, Math.Min(1.55f,
                (float)Math.Asin(Math.Max(-1, Math.Min(1, direction.z))) - delta.y * .0035f));
            return Camera.ConstructCameraFromPositionElevationBearing(origin, elevation, bearing);
        }
        private bool TrySetFilmOpening(GameDirectorScenarioLogic scenario)
        {
            if (scenario.Film == null || !scenario.FilmStaged ||
                (scenario.Film.Shots[0].Kind != "wide" && !scenario.FilmReady)) return false;
            _filmOpeningPending = false;
            // Frame the stage from the opening mark without borrowing its
            // cinematic lens. Only an actual take should use the shot FOV.
            _ownCamera.Frame = SampleFilmFrame(new GameDirectorFilmCamera(scenario.Film), 0);
            SubModule.Log("Director entry camera: film opening; editor FOV=" + GameDirectorCameraPolicy.EditorFovDegrees + "; scene=" + _mission.SceneName);
            return true;
        }
        private void InitializeStandaloneCamera()
        {
            var scenario = _mission.GetMissionBehavior<GameDirectorScenarioLogic>();
            // Existing campaign missions keep their actual current camera and
            // main agent. A standalone scene has no player to initialize it.
            if (scenario == null || !scenario.IsStandalone || _priorCustomCamera != null) return;
            // Establish the native, unzoomed view before all entry paths,
            // including reopening the editor and waiting for actors to spawn.
            _ownCamera.SetFovVertical(GameDirectorCameraPolicy.EditorFovRadians, Screen.AspectRatio, .05f, 12500f);
            if (_standaloneDirectorFrame.HasValue) { _ownCamera.Frame = _standaloneDirectorFrame.Value; return; }
            if (scenario.Film != null)
            {
                _filmOpeningPending = true;
                if (TrySetFilmOpening(scenario)) return;
            }
            Agent player = _mission.MainAgent;
            if (player != null && player.IsActive() && Finite(player.GetEyeGlobalPosition()) && Finite(player.LookDirection) && player.LookDirection.LengthSquared > .001f)
            {
                Vec3 eye = player.GetEyeGlobalPosition(); _ownCamera.LookAt(eye, eye + player.LookDirection, Vec3.Up);
                SubModule.Log("Director entry camera: active player; scene=" + _mission.SceneName); return;
            }
            var options = scenario.Options;
            foreach (string tag in GameDirectorCameraPolicy.PlayerSpawnTags(options.Kind, options.IsSiege, options.TimeOfDay >= 6 && options.TimeOfDay < 20))
            {
                GameEntity entry = _mission.Scene.FindEntityWithTag(tag);
                if (entry != null && TrySetCameraAtPlayerEntry(entry.GetGlobalFrame()))
                { SubModule.Log("Director entry camera: " + tag + "; scene=" + _mission.SceneName); return; }
            }
            // Native field battles derive their player deployment from the
            // initialized spawn path. Do not invent an origin or spawn an agent.
            if (options.IsBattle && _mission.HasSpawnPath)
            {
                BattleSideEnum side = _mission.PlayerTeam == null ? BattleSideEnum.Attacker : _mission.PlayerTeam.Side;
                if (side != BattleSideEnum.Attacker && side != BattleSideEnum.Defender) side = BattleSideEnum.Attacker;
                WorldFrame pathFrame = _mission.GetSpawnPathFrame(side);
                if (pathFrame.IsValid && TrySetCameraAtPlayerEntry(pathFrame.ToGroundMatrixFrame()))
                { SubModule.Log("Director entry camera: native battle spawn path; scene=" + _mission.SceneName); return; }
            }
            // Some decorative/test scenes contain no player entry at all. Keep
            // the engine camera and record that fallback rather than teleporting
            // to zero or claiming a player position that does not exist.
            SubModule.Log("Director entry camera: no player spawn found; keeping native camera; scene=" + _mission.SceneName);
        }
        private bool TrySetCameraAtPlayerEntry(MatrixFrame entry)
        {
            Vec3 direction = entry.rotation.f; direction.z = 0;
            if (!Finite(entry.origin) || !Finite(direction) || direction.LengthSquared < .001f) return false;
            direction.Normalize();
            Vec3 eye = entry.origin + Vec3.Up * 1.65f;
            _ownCamera.LookAt(eye, eye + direction, Vec3.Up);
            return true;
        }
        public void RestoreCamera(MissionScreen screen)
        {
            AssertThread(); RestoreRecordingCamera(); EndStudioCameraPreview(); if (!_cameraCaptured) return;
            MissionScreen owner = _cameraScreen;
            try
            {
                if (owner != null && (screen == null || ReferenceEquals(screen, owner)) && owner.CustomCamera == _ownCamera)
                { owner.CustomCamera = _priorCustomCamera; owner.AllowInputWithCustomCamera = _priorAllowInput; }
            }
            finally
            {
                var scenario = _mission.GetMissionBehavior<GameDirectorScenarioLogic>();
                if (_ownCamera != null && scenario != null && scenario.IsStandalone) _standaloneDirectorFrame = _ownCamera.Frame;
                Camera owned = _ownCamera; _ownCamera = null; _cameraScreen = null; _priorCustomCamera = null; _cameraCaptured = false;
                if (owned != null) owned.ReleaseCamera();
            }
        }
        private bool TryScreenRay(MissionScreen screen, Vec2 normalized, out Vec3 begin, out Vec3 end)
        {
            begin = Vec3.Invalid; end = Vec3.Invalid;
            if (!IsLive || screen == null || !ReferenceEquals(screen.Mission, _mission) || screen.SceneView == null || screen.CombatCamera == null ||
                !GameDirectorCommand.Finite(normalized.x) || !GameDirectorCommand.Finite(normalized.y) || normalized.x < 0 || normalized.x > 1 || normalized.y < 0 || normalized.y > 1) return false;
            Vec2 viewport = screen.SceneView.ScreenPointToViewportPoint(normalized);
            (_ownCamera ?? screen.CustomCamera ?? screen.CombatCamera).ViewportPointToWorldRay(ref begin, ref end, viewport);
            return Finite(begin) && Finite(end);
        }
        public bool TryReadGroundPosition(MissionScreen screen, Vec2 normalized, out float[] position)
        {
            AssertThread(); position = null; Vec3 begin, end;
            if (!TryScreenRay(screen, normalized, out begin, out end)) return false;
            float distance; Vec3 hit;
            if (!_mission.Scene.RayCastForClosestEntityOrTerrain(begin, end, out distance, out hit)) return false;
            var world = new WorldPosition(_mission.Scene, hit); Vec3 ground = world.GetGroundVec3();
            if (!Finite(ground) || Math.Abs(ground.z - hit.z) > .6f) return false;
            position = FromVec3(ground); return true;
        }
        private long _selectedActorRevision;
        public bool TryGroundClick(MissionScreen screen, Vec2 normalized)
        {
            AssertThread(); CancelGizmoDrag(); Vec3 begin, end; if (!TryScreenRay(screen, normalized, out begin, out end)) return false;
            if (_battlePlacement != null)
            {
                float[] ground; if (!TryReadGroundPosition(screen, normalized, out ground)) { _status = "请点击可行走的地面。"; return false; }
                try { bool placed = TryBattlePlacement(ground); Publish(); return placed; }
                catch (Exception error) { _status = "布阵失败：" + error.Message; Publish(); return false; }
            }
            if (_pendingPlacement != null)
            {
                float[] ground; if (!TryReadGroundPosition(screen, normalized, out ground)) { _status = "请点击可识别的地面。"; return false; }
                GameDirectorCommand placement = _pendingPlacement;
                try { SpawnActor(placement.CharacterId, placement.EquipmentIds, ToVec3(ground), placement.CharacterAppearance); Publish(); return true; }
                catch (Exception ex) { _status = "放置失败：" + ex.Message; Publish(); return false; }
            }
            float agentDistance; Agent hitAgent = _mission.RayCastForClosestAgent(begin, end, -1, .15f, out agentDistance);
            if (hitAgent == null) return false;
            float geometryDistance; Vec3 geometry;
            if (_mission.Scene.RayCastForClosestEntityOrTerrain(begin, end, out geometryDistance, out geometry) && geometryDistance + .25f < agentDistance) return false;
            Actor actor = _actors.Values.FirstOrDefault(x => ReferenceEquals(x.Agent, hitAgent));
            if (actor == null) actor = AdoptActor(hitAgent);
            if (!actor.Agent.IsActive()) return false;
            _selectedActorId = actor.Id;
            if (_transformActorId > 0) _transformActorId = actor.Owned ? actor.Id : 0;
            // A fresh click is meaningful even when it selects the same actor:
            // the UI may currently be inspecting another object or route.
            _selectedActorRevision++;
            _status = "已选择人物：" + actor.Name; Publish(); return true;
        }
        private Actor AdoptActor(Agent agent)
        {
            if (agent == null || !agent.IsHuman || !agent.IsActive() || _actors.Count >= 64) throw new InvalidOperationException("无法选择此人物。");
            var slots = new[] { 5, 6, 7, 8, 9, 0, 1, 2, 3 };
            var actor = new Actor { Id = _nextActorId++, Agent = agent, Owned = false, OriginalController = agent.Controller,
                CharacterId = agent.Character.StringId, Name = agent.Name + "（原场景人物）",
                EquipmentIds = slots.Select(slot => agent.Equipment[(TaleWorlds.Core.EquipmentIndex)slot].Item == null ? "__none__" : agent.Equipment[(TaleWorlds.Core.EquipmentIndex)slot].Item.StringId).ToArray() };
            _actors.Add(actor.Id, actor); EnsureActionMap(agent.ActionSet); return actor;
        }
        private static bool Finite(Vec3 v) { return GameDirectorCommand.Finite(v.x) && GameDirectorCommand.Finite(v.y) && GameDirectorCommand.Finite(v.z); }
    }
}
