using System;
using TaleWorlds.InputSystem;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        // Called only with keyboard focus in the workspace. Route editing and
        // camera captures own their keys before this dispatcher is considered.
        internal bool HandleEditorShortcut(Func<InputKey, bool> pressed, bool ctrl, bool alt, bool awaitingPlacement = false)
        {
            if (!WorkspaceEnabled || EditorMenuVisible || CameraPreviewActive || (ctrl && alt)) return false;
            // V always has the same effect as the selection button, including
            // when the pending operation is drawing or ground placement.
            if (!ctrl && !alt && pressed(InputKey.V)) { ExecuteCancelTool(); return true; }
            if (DrawingRoute || awaitingPlacement) return false;
            if (alt)
            {
                if (pressed(InputKey.L)) SetEditorAxes(true);
                else if (pressed(InputKey.W)) SetEditorAxes(false);
                else if (pressed(InputKey.D2)) ExecuteEditorSave();
                else if (pressed(InputKey.D3)) ExecuteFileMenu();
                else if (pressed(InputKey.D6)) ExecuteScenePage();
                else return false;
            }
            else if (ctrl)
            {
                if (pressed(InputKey.Z)) ExecuteUndoEdit();
                else if (pressed(InputKey.Y)) ExecuteRedoEdit();
                else if (pressed(InputKey.S)) ExecuteEditorSave();
                else return false;
            }
            else if (pressed(InputKey.H)) ExecuteToggleEditorHelpers();
            else if (pressed(InputKey.F) && HasSceneActor) ExecuteFocusActor();
            else if (pressed(InputKey.Space) && RoutePage) ExecuteContinueRoute();
            else if (pressed(InputKey.Space) && CameraPage && CameraUsesPath) ExecuteContinueCameraRoute();
            else if ((pressed(InputKey.T) || pressed(InputKey.W)) && CanTransformSelectedActor) ExecuteBeginMoveActor();
            else if ((pressed(InputKey.R) || pressed(InputKey.E)) && CanTransformSelectedActor) ExecuteBeginRotateActor();
            else return false;
            return true;
        }
    }
}
