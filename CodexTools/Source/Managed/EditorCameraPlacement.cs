using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    internal static class EditorCameraPlacement
    {
        internal static MatrixFrame GetFrame(Scene scene, string placement)
        {
            SceneView view = MBEditor.GetEditorSceneView();
            var camera = new float[6];
            if (view == null || view.Pointer == UIntPtr.Zero || !SubModule.TryReadEditorCamera(view.Pointer, camera))
                throw new InvalidOperationException("当前编辑器镜头尚未就绪，未创建人物；请等关卡加载完成后重试。");
            Vec3 position = new Vec3(camera[0], camera[1], camera[2]);
            Vec3 direction = new Vec3(camera[3], camera[4], camera[5]);
            if (!EditorDirectorRuntime.Finite(direction.LengthSquared) || direction.LengthSquared < 0.000001f)
                throw new InvalidOperationException("当前镜头方向无效，未创建人物。");
            direction = direction.NormalizedCopy();
            Vec3 spawn;
            float distance;
            if (placement == "camera_center")
            {
                if (!scene.RayCastForClosestEntityOrTerrain(position, position + direction * 10000f, out distance, out spawn))
                {
                    // A view into the sky has no central surface. Place on the
                    // ground a short distance ahead, never at world origin.
                    Vec3 ahead = position + direction * 5f;
                    spawn = GroundBelow(scene, ahead);
                }
            }
            else if (placement == "camera_ground") spawn = GroundBelow(scene, position);
            else throw new InvalidOperationException("生成人物的位置选项无效。");
            if (!EditorDirectorRuntime.Finite(spawn.x) || !EditorDirectorRuntime.Finite(spawn.y) || !EditorDirectorRuntime.Finite(spawn.z))
                throw new InvalidOperationException("镜头对应的位置无效，未创建人物。");
            MatrixFrame frame = MatrixFrame.Identity;
            frame.origin = spawn;
            return frame;
        }
        private static Vec3 GroundBelow(Scene scene, Vec3 position)
        {
            float distance; Vec3 ground;
            Vec3 top = position + new Vec3(0f, 0f, 0.1f);
            if (scene.RayCastForClosestEntityOrTerrain(top, position - new Vec3(0f, 0f, 10000f), out distance, out ground)) return ground;
            float height = position.z;
            if (scene.GetHeightAtPoint(new Vec2(position.x, position.y), BodyFlags.CommonFocusRayCastExcludeFlags, ref height) && EditorDirectorRuntime.Finite(height))
                return new Vec3(position.x, position.y, height);
            throw new InvalidOperationException("镜头下方没有找到可放置人物的地面，请把镜头移到关卡地面上方。");
        }
    }
}
