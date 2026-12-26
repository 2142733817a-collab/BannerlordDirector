using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;
using RawInput = TaleWorlds.InputSystem.Input;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorMissionView : MissionView
    {
        private sealed class Session : IGameDirectorUiSession
        {
            private readonly GameDirectorRuntime _runtime;
            internal Session(GameDirectorRuntime runtime) { _runtime = runtime; }
            public GameDirectorState ReadState() { return _runtime.ReadState(); }
            public GameDirectorResourcePage ReadResources(string kind, int offset, int limit, string search, int actorId) { return _runtime.ReadResources(kind, offset, limit, search, actorId); }
            public string Enqueue(GameDirectorCommand command) { return _runtime.Enqueue(command); }
        }
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private GameDirectorRuntime _runtime;
        private GameDirectorUiVM _vm;
        private int _handledEscapeFrame = -1;
        private bool _finalizing, _cameraDragging, _panning;
        private static readonly Func<InputKey, bool> KeyPressed = RawInput.IsKeyPressed;
        private readonly GameDirectorMissionEntry _entry = new GameDirectorMissionEntry();
        private readonly bool _openOnInitialize;
        public GameDirectorMissionView() : this(true) { }
        internal GameDirectorMissionView(bool openOnInitialize)
        {
            _openOnInitialize = openOnInitialize;
            ViewOrderPriority = 1;
        }
        public static void ShowFor(Mission mission)
        {
            if (mission == null) return;
            var view = mission.GetMissionBehavior<GameDirectorMissionView>();
            if (view != null) { view.Open(); return; }
            var screen = ScreenManager.TopScreen as MissionScreen;
            if (screen == null || screen.Mission != mission)
            { InformationManager.DisplayMessage(new InformationMessage("当前任务界面尚未就绪。")); return; }
            screen.AddMissionView(new GameDirectorMissionView());
        }
        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            _entry.Bind(MissionScreen);
            if (_openOnInitialize) Open();
        }
        public override void OnSceneRenderingStarted()
        {
            base.OnSceneRenderingStarted();
            if (_openOnInitialize) SubModule.Log("Director scene rendering started; panel=" + (_layer != null));
        }
        private void Open()
        {
            if (_layer != null || MissionScreen == null) return;
            string stage = "mission session";
            try
            {
                _runtime = GameDirectorRuntime.For(Mission);
                if (_vm == null) _vm = new GameDirectorUiVM(new Session(_runtime), Close);
                _vm.ConfigureCharacterEditor(_runtime);
                stage = "native UI resources";
                GameDirectorUiResources.LoadRequiredCategory("ui_group1");
                GameDirectorUiResources.LoadRequiredCategory("ui_textures");
                stage = "create layer";
                _layer = new GauntletLayer("BARGameDirector", 100001, false) { IsFocusLayer = true };
                stage = "load BARGameDirector movie";
                _movie = _layer.LoadMovie("BARGameDirector", _vm);
                stage = "register input";
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                stage = "attach mission layer";
                MissionScreen.AddLayer(_layer); ScreenManager.TrySetFocus(_layer);
                stage = "resume director";
                _runtime.Enqueue(new GameDirectorCommand { Op = "resume_director" });
            }
            catch (Exception ex)
            {
                SubModule.Log("Director panel open failed; stage=" + stage + Environment.NewLine + ex);
                InformationManager.DisplayMessage(new InformationMessage("导演面板加载失败：" + ex.Message));
                try { Close(); }
                catch (Exception cleanupError) { SubModule.Log("Director panel failure cleanup failed: " + cleanupError); }
            }
        }
        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            BeginGizmoInputFrame();
            if (ScreenManager.TopScreen != MissionScreen || MissionScreen.IsFocusLost)
            {
                CancelGizmoCapture(true); if (_vm != null) _vm.ClearGizmoOverlay(); _cameraDragging = false;
                if (_runtime != null) _runtime.PumpStoppedWindowRecording();
                if (_runtime == null || !_runtime.RecordingPresentationActive) RestoreRecordingPresentation();
                return;
            }
            if (_runtime != null) _runtime.RenderStudio(dt);
            if (HandleRecordingPresentation(dt)) return;
            if (_layer == null)
            {
                if (_entry.IsOpenKeyPressed(Input)) Open();
                return;
            }
            if (OtherLayerHasFocus())
            {
                CancelGizmoCapture(true);
                return;
            }
            _vm.Tick(dt);
            bool scenePointerHandled = _vm.ConsumeScenePointerHandled();
            if (RawInput.IsKeyReleased(InputKey.Escape)) { OnEscape(); return; }
            try
            {
                Vec2 mouse = RawInput.MousePositionRanged;
                // Native hit-testing uses the actual scaled widget bounds, so an
                // ultrawide/4:3 sidebar click cannot leak into a ground raycast.
                bool modal = _vm.PickerVisible || _vm.OutputVisible || _vm.CharacterComposerVisible;
                bool overUi = IsMouseOverDirectorUi(mouse);
                // A preset has no manual editor docks. Preserve free camera
                // navigation over the exposed scene, but isolate editing tools.
                bool film = _vm.FilmWorkspaceVisible;
                bool insideScene = GameDirectorUiInputPolicy.AllowsGroundInput(mouse.x, mouse.y, false, false) &&
                    (film || IsInsideSceneViewport(mouse));
                bool rightDown = RawInput.IsKeyDown(InputKey.RightMouseButton);
                bool rightPressed = RawInput.IsKeyPressed(InputKey.RightMouseButton);
                bool leftPressed = RawInput.IsKeyPressed(InputKey.LeftMouseButton);
                bool middleDown = RawInput.IsKeyDown(InputKey.MiddleMouseButton);
                bool middlePressed = RawInput.IsKeyPressed(InputKey.MiddleMouseButton);
                bool ctrl = RawInput.IsKeyDown(InputKey.LeftControl) || RawInput.IsKeyDown(InputKey.RightControl);
                bool alt = RawInput.IsKeyDown(InputKey.LeftAlt) || RawInput.IsKeyDown(InputKey.RightAlt);
                bool dismissedMenu = _vm.EditorMenuVisible && !overUi && insideScene &&
                    (leftPressed || rightPressed || middlePressed);
                if (dismissedMenu) { _vm.ExecuteCloseEditorMenu(); _vm.ConsumeScenePointerHandled(); }
                bool viewportBlocked = modal || _vm.EditorMenuVisible || dismissedMenu || _runtime.IsStudioCameraPreviewActive;
                // Starting a camera gesture in the viewport commits the old text
                // edit and releases its keyboard focus, as in the scene editor.
                if (!viewportBlocked && insideScene && !overUi && (rightPressed || leftPressed || middlePressed))
                    _layer.UIContext.EventManager.ClearFocus();
                bool editingText = _layer.IsFocusedOnInput();
                bool inputFree = !viewportBlocked && !editingText && !overUi;
                bool gizmoConsumed = HandleGizmoInput(mouse, insideScene, overUi, viewportBlocked || film, editingText,
                    scenePointerHandled || dismissedMenu, rightDown || middleDown || alt);
                _cameraDragging = !GizmoInputCaptured && !_panning && GameDirectorUiInputPolicy.CaptureCamera(_cameraDragging, rightDown, rightPressed, viewportBlocked, editingText, insideScene, overUi);
                _panning = !GizmoInputCaptured && !rightDown && alt && !ctrl &&
                    GameDirectorUiInputPolicy.CaptureCamera(_panning, middleDown, middlePressed, viewportBlocked, editingText, insideScene, overUi);
                var gesture = new GameDirectorCameraGesture();
                if (inputFree && insideScene && !GizmoInputCaptured && !scenePointerHandled)
                {
                    float scroll = RawInput.DeltaMouseScroll;
                    if (ctrl && !alt && (scroll != 0 || middlePressed))
                        _vm.SetNavigationSpeed(GameDirectorCameraPolicy.AdjustSpeed(_vm.NavigationSpeed, scroll, middlePressed));
                    else if (alt && !ctrl) gesture.Zoom = scroll;
                }
                if (!film && !viewportBlocked && !editingText && !rightDown && !middleDown && !GizmoInputCaptured && !leftPressed)
                {
                    if (!_vm.HandleEditorShortcut(KeyPressed, ctrl, alt, _runtime.AwaitingGroundPlacement) && _vm.DrawingRoute)
                    {
                        if (!ctrl && !alt && (RawInput.IsKeyPressed(InputKey.Space) ||
                            RawInput.IsKeyPressed(InputKey.Enter) || RawInput.IsKeyPressed(InputKey.NumpadEnter))) _vm.ExecuteFinishRoute();
                        else if (!alt && (RawInput.IsKeyPressed(InputKey.BackSpace) || (ctrl && RawInput.IsKeyPressed(InputKey.Z)))) _vm.ExecuteUndoRoutePoint();
                    }
                }
                Vec2 look = Vec2.Zero; Vec3 movement = Vec3.Zero;
                if (!film && leftPressed && inputFree && insideScene && !rightDown && !middleDown && !alt && !scenePointerHandled && !gizmoConsumed && !GizmoInputCaptured)
                {
                    if (_vm.DrawingRoute)
                    {
                        float[] point;
                        if (_runtime.TryReadGroundPosition(MissionScreen, mouse, out point)) _vm.AddGroundPoint(point);
                        else _vm.ShowError("没有命中地面，请点击场景中的可见地面。");
                    }
                    else if (_runtime.TryGroundClick(MissionScreen, mouse)) _vm.RefreshSelection();
                }
                // A gesture starts only over the scene, then retains capture
                // until RMB is released so crossing a tool window cannot freeze
                // the camera halfway through a turn. Route drawing stays active.
                if (_panning)
                {
                    gesture.PanX = RawInput.GetMouseMoveX();
                    gesture.PanY = RawInput.GetMouseMoveY();
                }
                else if (_cameraDragging && alt && !film)
                {
                    if (_vm.HasSceneActor)
                    {
                        gesture.Orbit = true;
                        look = new Vec2(RawInput.GetMouseMoveX(), RawInput.GetMouseMoveY());
                    }
                    else if (rightPressed) _vm.ShowError("先选中一个人物，再按 Alt + 右键环绕。");
                }
                else if (_cameraDragging)
                {
                    look = new Vec2(RawInput.GetMouseMoveX(), RawInput.GetMouseMoveY());
                    var defaults = GameDirectorDefaults.Read();
                    float speed = defaults.FreeCameraSpeed * _vm.NavigationSpeed * (RawInput.IsKeyDown(InputKey.LeftShift) || RawInput.IsKeyDown(InputKey.RightShift) ? defaults.FastCameraMultiplier : 1);
                    float x, y, z;
                    GameDirectorCameraPolicy.Movement(RawInput.IsKeyDown(InputKey.W), RawInput.IsKeyDown(InputKey.S),
                        RawInput.IsKeyDown(InputKey.A), RawInput.IsKeyDown(InputKey.D), RawInput.IsKeyDown(InputKey.E), RawInput.IsKeyDown(InputKey.Q),
                        speed, out x, out y, out z);
                    movement = new Vec3(x, y, z);
                }
                // Mission logic owns Tick. This callback supplies only camera/input.
                _runtime.ApplyCamera(MissionScreen, dt, look, movement, gesture);
                UpdateRouteOverlay();
                if (film) _vm.ClearGizmoOverlay();
                else RefreshGizmoOverlay(mouse);
            }
            catch (Exception ex) { CancelGizmoCapture(true); _cameraDragging = false; _vm.ShowError("场景操作失败：" + ex.Message); }
        }
        private bool OtherLayerHasFocus()
        {
            var focused = ScreenManager.FocusedLayer;
            return focused != null && focused.IsActive && !focused.IsFinalized &&
                focused != _layer && focused != MissionScreen.SceneLayer &&
                (focused.IsFocusLayer || focused.IsFocusedOnInput());
        }
        private bool IsMouseOverDirectorUi(Vec2 mouse)
        {
            if (_layer.UIContext == null || _movie == null || _movie.Movie == null) return true;
            // EventManager.Root is an event-accepting full-screen engine host.
            // The native GauntletLayer hit test starts at each movie's root;
            // starting at the engine host would block every point in the scene.
            return GameDirectorUiInputPolicy.BlocksSceneInput(_movie.Movie.RootWidget,
                mouse.x * TaleWorlds.Engine.Screen.RealScreenResolutionWidth,
                mouse.y * TaleWorlds.Engine.Screen.RealScreenResolutionHeight, ReadUiHitState, ReadUiHitChild);
        }
        private static GameDirectorUiHitState ReadUiHitState(Widget widget)
        {
            // Left/Top are parent-relative. The cursor and projected overlays
            // are in physical screen pixels, even for nested/scrolling panels.
            var origin = widget.GlobalPosition;
            return new GameDirectorUiHitState { Left = origin.X, Top = origin.Y, Right = origin.X + widget.Size.X, Bottom = origin.Y + widget.Size.Y,
                Visible = widget.IsVisible, Enabled = widget.IsEnabled, AcceptsEvents = !widget.DoNotAcceptEvents,
                PassesEventsToChildren = !widget.DoNotPassEventsToChildren, ChildCount = widget.ChildCount };
        }
        private static Widget ReadUiHitChild(Widget widget, int index) { return widget.GetChild(index); }
        private void UpdateRouteOverlay()
        {
            var camera = MissionScreen.CustomCamera ?? MissionScreen.CombatCamera;
            var sceneView = MissionScreen.SceneView;
            if (camera == null || sceneView == null || _layer.UIContext == null) { _vm.ClearRouteOverlay(); _vm.ClearCameraHelpers(); _vm.ClearSelectedActorOverlay(); return; }
            float width = TaleWorlds.Engine.Screen.RealScreenResolutionWidth, height = TaleWorlds.Engine.Screen.RealScreenResolutionHeight;
            _vm.RefreshCameraPreviewOverlay(_runtime.IsStudioCameraPreviewActive, _runtime.StudioPreviewWidth, _runtime.StudioPreviewHeight, width, height, _layer.UIContext.CustomInverseScale);
            if (_runtime.IsStudioCameraPreviewActive || !_vm.HelpersVisible || _vm.FilmWorkspaceVisible) { _vm.ClearRouteOverlay(); _vm.ClearCameraHelpers(); _vm.ClearSelectedActorOverlay(); return; }
            Vec3 origin = camera.Frame.origin, forward = camera.Direction;
            var selectedMarker = _runtime.ReadSelectedActorMarker();
            if (selectedMarker == null) _vm.ClearSelectedActorOverlay();
            else
            {
                var projectedMarker = new float[2][];
                for (int i = 0; i < 2; i++)
                {
                    Vec3 point = new Vec3(selectedMarker[i][0], selectedMarker[i][1], selectedMarker[i][2]);
                    Vec2 projected = sceneView.WorldPointToScreenPoint(point);
                    projectedMarker[i] = new[] { projected.x * width, projected.y * height, Vec3.DotProduct(point - origin, forward) };
                }
                _vm.RefreshSelectedActorOverlay(projectedMarker[0], projectedMarker[1], width, height, _layer.UIContext.CustomInverseScale);
            }
            _vm.RefreshRouteOverlay(point =>
            {
                Vec3 world = new Vec3(point[0], point[1], point[2] + .12f);
                float depth = Vec3.DotProduct(world - origin, forward);
                if (depth <= .05f) return null;
                Vec2 screen = sceneView.WorldPointToScreenPoint(world);
                return new[] { screen.x * width, screen.y * height, depth };
            }, width, height, _layer.UIContext.CustomInverseScale);
            if (!_vm.CameraPage) { _vm.ClearCameraHelpers(); return; }
            // Camera helper points describe the real lens frame; unlike route
            // points they must not be raised above the ground for readability.
            _vm.RefreshCameraHelpers(_runtime.ReadCameraHelpers(), point =>
            {
                Vec3 world = new Vec3(point[0], point[1], point[2]);
                float depth = Vec3.DotProduct(world - origin, forward);
                if (depth <= .05f) return null;
                Vec2 projected = sceneView.WorldPointToScreenPoint(world);
                return new[] { projected.x * width, projected.y * height, depth };
            }, width, height, _layer.UIContext.CustomInverseScale,
                new[] { origin.x, origin.y, origin.z }, new[] { forward.x, forward.y, forward.z });
        }
        public override bool OnEscape()
        {
            // The engine callback and our raw release poll can arrive in either order.
            int frame = TaleWorlds.Engine.Utilities.EngineFrameNo;
            if (_handledEscapeFrame == frame) return true;
            if (_layer == null && (_runtime == null || !_runtime.RecordingPresentationActive)) return false;
            _handledEscapeFrame = frame;
            if (_runtime != null && _runtime.RecordingPresentationActive) { _runtime.StopWindowRecording(); return true; }
            if (_gizmoCapture || (_runtime != null && _runtime.IsGizmoDragging)) { CancelGizmoCapture(true); return true; }
            if (_vm.PickerVisible) _vm.ExecuteClosePicker();
            else if (_vm.OutputVisible) _vm.ExecuteCloseOutput();
            else if (_vm.CharacterComposerVisible) _vm.ExecuteCloseCharacterComposer();
            else if (_layer.IsFocusedOnInput()) _layer.UIContext.EventManager.ClearFocus();
            else if (_vm.EditorMenuVisible) _vm.ExecuteCloseEditorMenu();
            else if (_vm.DrawingRoute) _vm.ExecuteCancelRoute();
            else if (_runtime != null && _runtime.HasPendingSceneTool) { _runtime.CancelSceneTool(); _vm.RefreshSelection(); }
            else if (_runtime != null && _runtime.IsStudioCameraPreviewActive) _runtime.EndStudioCameraPreview();
            else Close();
            return true;
        }
        public override bool IsOpeningEscapeMenuOnFocusChangeAllowed() { return _layer == null; }
        private void Close()
        {
            if (_runtime != null) _runtime.StopWindowRecording();
            RestoreRecordingPresentation();
            CancelGizmoCapture(false);
            _cameraDragging = false;
            if (_vm != null) _vm.ExecuteCloseEditorMenu();
            try { if (!_finalizing && _runtime != null && MissionScreen != null) _runtime.SuspendDirector(MissionScreen); }
            catch (Exception ex) { InformationManager.DisplayMessage(new InformationMessage("恢复游戏视角时遇到问题：" + ex.Message)); }
            finally
            {
                if (_vm != null)
                {
                    if (_vm.DrawingRoute) { _vm.FinishDrawing(); if (_vm.DrawingRoute) _vm.ExecuteCancelRoute(); }
                    _vm.ClearRouteOverlay();
                    _vm.ClearCameraHelpers();
                    _vm.ClearSelectedActorOverlay();
                    _vm.RefreshCameraPreviewOverlay(false, 0, 0, 1, 1, 1);
                }
                if (_layer != null)
                {
                    var layer = _layer; var movie = _movie; _layer = null; _movie = null;
                    layer.InputRestrictions.ResetInputRestrictions(); layer.IsFocusLayer = false;
                    try { if (movie != null) layer.ReleaseMovie(movie); }
                    finally { if (MissionScreen != null) MissionScreen.RemoveLayer(layer); }
                }
            }
            // Closing an attached panel returns to this exact mission; actors and
            // configuration remain owned by its runtime until explicitly reset.
        }
        public override void OnMissionScreenFinalize()
        {
            _finalizing = true;
            _entry.Unbind();
            Close();
            if (_vm != null) { _vm.OnFinalize(); _vm = null; }
            base.OnMissionScreenFinalize();
        }
    }
}
