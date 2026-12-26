using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private GameDirectorFilmCamera _filmCamera;
        private bool _filmStarted, _filmBattleStarted, _filmHasTake;
        private float _filmPriorTime = 1;
        private string _filmFailure = "", _filmResultNote = "";
        private readonly List<SoundEvent> _filmSounds = new List<SoundEvent>();
        private SoundEvent _filmBell;

        private void RestageFilm()
        {
            if (_cameraBank != null && (_cameraBank.IsArmed || _cameraBank.IsRecording))
                throw new InvalidOperationException("请先停止录像并等待收尾。");
            ScenarioLogic.StageFilm();
            EndStudioCameraPreview();
            _cameraMode = "free"; _cameraRoute = null; _filmOpeningPending = true;
            _filmHasTake = false; _filmFailure = _filmResultNote = "";
            _status = "正在恢复预设阵容。";
        }

        private void RecordFilm()
        {
            var scenario = ScenarioLogic;
            var film = scenario.Film;
            if (film == null || !scenario.IsStandalone || !scenario.FilmReady)
                throw new InvalidOperationException("请先载入短片预设，等待双方就位。");
            var bank = CameraBank;
            if (bank.IsRecording || bank.IsArmed || _filmCamera != null)
                throw new InvalidOperationException("已有录制任务，请先等待结束。");
            var camera = new GameDirectorFilmCamera(film);
            var take = new GameDirectorCameraDefinition {
                Name = film.Name, Mode = "fixed", Trigger = "manual",
                Position = FromVec3(camera.Position), Target = FromVec3(camera.Target),
                Fov = camera.Fov, Width = 1920, Height = 1080, Fps = 30, Duration = film.Duration, RecordGameAudio = true
            };
            take.Validate();
            bank.StartFilm(take, GameDirectorProjectStorage.Serialize(film));
            _filmOpeningPending = false;
            _filmCamera = camera; _filmHasTake = true; _filmFailure = _filmResultNote = "";
            _filmStarted = _filmBattleStarted = false;
            _filmPriorTime = _requestedTime;
            _studioClock.Stop(); ResumeControl();
            _status = "正在准备短片。首帧就绪后自动开始。";
        }

        private MatrixFrame SampleFilmFrame(GameDirectorFilmCamera camera, double elapsed)
        {
            double fraction;
            int index = ScenarioLogic.Film.ShotAt(elapsed, out fraction);
            string kind = ScenarioLogic.Film.Shots[index].Kind;
            Vec3 focus;
            Vec3? live = kind != "wide" && ScenarioLogic.TryFilmFocus(kind == "clash", out focus) ? (Vec3?)focus : null;
            camera.Sample(elapsed, live);
            Vec3 position = camera.Position, target = camera.Target;
            if (kind != "wide")
            {
                float distance; Vec3 hit;
                if (_mission.Scene.RayCastForClosestEntityOrTerrain(target, position, out distance, out hit) &&
                    Finite(hit) && distance > 1.0f && distance * distance < (position - target).LengthSquared)
                    position = target + (hit - target) * .9f;
            }
            return GameDirectorCameraMath.LookAt(position, target);
        }
        private void ApplyFilmCamera(GameDirectorFilmCamera camera, double elapsed, float aspect)
        {
            MatrixFrame frame = SampleFilmFrame(camera, elapsed);
            _ownCamera.SetFovVertical((float)GameDirectorPreviewMath.VerticalFovRadians(camera.Fov, 16.0 / 9, aspect),
                aspect, .05f, 2000);
            _ownCamera.Frame = frame;
        }

        private SoundEvent PlayFilmSound(string id, Vec3? position)
        {
            try
            {
                var sound = StartNativeSound(id, position);
                _filmSounds.Add(sound);
                return sound;
            }
            catch (Exception error)
            {
                // A missing optional ambient event never cancels a take or
                // silences the base game's actual footsteps and action sounds.
                SubModule.Log("Film ambient event skipped: " + id + " " + error.Message);
                return null;
            }
        }
        private static void StopFilmSound(SoundEvent sound)
        {
            try { if (sound != null && sound.IsValid) sound.Stop(); }
            catch (Exception error) { SubModule.Log("Film sound cleanup: " + error.Message); }
        }

        private void AdvanceFilm()
        {
            if (_filmCamera == null) return;
            if (_cameraBank == null || !_cameraBank.ActiveFilm) { FinishFilm(); return; }
            if (!_cameraBank.FilmCapturing) return;
            var film = ScenarioLogic.Film;
            double elapsed = _cameraBank.FilmTime;
            try
            {
                if (!_filmStarted)
                {
                    _filmStarted = true;
                    SetTimeScale(1);
                    Vec3 point = ToVec3(film.Defenders.Position);
                    foreach (string id in film.Ambience ?? new string[0])
                        PlayFilmSound(id, id.StartsWith("event:/mission/ambient/area/", StringComparison.Ordinal) ? (Vec3?)null : point);
                    if (film.BellSeconds > 0)
                        _filmBell = PlayFilmSound("event:/mission/ambient/detail/warning_bells", point);
                }
                if (_filmBell != null && elapsed >= film.BellSeconds)
                {
                    StopFilmSound(_filmBell); _filmSounds.Remove(_filmBell); _filmBell = null;
                }
                if (!_filmBattleStarted && elapsed >= film.ChargeAt)
                {
                    ScenarioLogic.BeginFilmBattle();
                    _filmBattleStarted = true;
                }
                if (_filmBattleStarted) ScenarioLogic.AdvanceFilmBattle(elapsed - film.ChargeAt);
            }
            catch (Exception e)
            {
                _filmFailure = "短片已中止。" + e.Message;
                SubModule.Log("Film playback failed: " + e);
                _cameraBank.StopAll();
            }
        }

        private void FinishFilm()
        {
            if (_filmCamera == null) return;
            _filmCamera = null;
            foreach (var sound in _filmSounds) StopFilmSound(sound);
            _filmSounds.Clear(); _filmBell = null;
            if (_filmStarted && IsLive && _mission.CurrentState != TaleWorlds.MountAndBlade.Mission.State.Over)
            {
                try
                {
                    if (_filmBattleStarted && ScenarioLogic.IsStandalone)
                    {
                        ScenarioLogic.StopBattle();
                        _filmResultNote = ScenarioLogic.FilmBattleNote;
                    }
                    else if (string.IsNullOrEmpty(_filmFailure)) _filmResultNote = "这次拍摄在开战之前结束了。";
                }
                catch (Exception error) { SubModule.Log("Film actor cleanup: " + error.Message); }
                finally { if (!_suspended) SetTimeScale(_filmPriorTime); }
            }
            _filmStarted = _filmBattleStarted = false;
            _status = string.IsNullOrEmpty(_filmFailure) ? "短片采集结束，请等待编码。再次拍摄前可重新布置预设。" : _filmFailure;
        }

        private void PublishFilm(GameDirectorState state, GameDirectorScenarioState scenario)
        {
            if (!scenario.IsStandalone || scenario.Options.Film == null) return;
            state.FilmReady = ScenarioLogic.FilmReady;
            string phase = _filmHasTake && _cameraBank != null ? _cameraBank.FilmPhase : "";
            if (!string.IsNullOrEmpty(_filmFailure) && !state.RecordingActive) phase = "error";
            if (string.IsNullOrEmpty(phase))
                phase = state.FilmReady ? "ready" : ScenarioLogic.FilmBlocked ? "blocked" :
                    ScenarioLogic.FilmStaging ? "staging" : "reset";
            state.FilmResultNote = _filmResultNote;
            state.FilmPhase = phase;
            state.FilmProgress = !string.IsNullOrEmpty(_filmFailure) ? _filmFailure :
                _filmHasTake && _cameraBank != null ? _cameraBank.FilmResult : scenario.Message;
        }
    }
}
