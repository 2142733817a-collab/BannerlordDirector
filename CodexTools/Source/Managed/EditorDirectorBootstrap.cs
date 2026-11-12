using System;
using System.Collections.Generic;
using System.Threading;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Scripts;

namespace BannerlordAnimationRender
{
    // Opening the Qt panel requests this pure flag. Entity creation occurs only
    // on the host's official application callback, never on the Qt thread.
    internal static class EditorDirectorBootstrap
    {
        private static int _requested, _applicationThread;
        private static UIntPtr _scene, _createdScene;
        private static int _editorThread;
        internal static void Request() { Volatile.Write(ref _requested, 1); }
        internal static void Tick()
        {
            if (Volatile.Read(ref _requested) == 0 || !SubModule.CanUseEditorActors) return;
            int thread = Thread.CurrentThread.ManagedThreadId;
            if (_applicationThread == 0) _applicationThread = thread;
            if (thread != _applicationThread) return;
            Scene scene = MBEditor._editorScene;
            if (scene == null || scene.Pointer == UIntPtr.Zero || MBEditor._isEditorMissionOn || !scene.IsEditorScene()) return;
            if (_scene != scene.Pointer)
            { _scene = scene.Pointer; _createdScene = UIntPtr.Zero; _editorThread = 0; }
            if (_editorThread != 0 && _editorThread != thread) return;
            if (_createdScene == _scene) return;
            // Respect a manually installed controller from earlier versions.
            List<GameEntity> roots = EditorDirectorScript.CollectCurrentEntities(scene);
            foreach (GameEntity entity in roots)
                if (entity != null && entity.GetFirstScriptOfType<EditorDirectorScript>() != null)
                { _createdScene = _scene; return; }
            GameEntity control = null;
            try
            {
                // AddScript in an editor scene requires a template-derived
                // entity. CreateEmpty lacks that original editor marker and
                // trips the confirmed native +962370 assertion.
                const string prefab = "character_portrait_pose";
                if (!GameEntity.PrefabExists(prefab)) throw new InvalidOperationException("原版编辑器人物预设不可用。");
                control = GameEntity.Instantiate(scene, prefab, callScriptCallbacks: false, createPhysics: false);
                if (control == null || control.Pointer == UIntPtr.Zero || control.ChildCount > 32)
                    throw new InvalidOperationException("自动控制器预设结构无效。");
                while (control.ChildCount > 0) control.RemoveChild(control.GetChild(control.ChildCount - 1), false, false, false, 0);
                CharacterSpawner original = control.GetFirstScriptOfType<CharacterSpawner>();
                if (original != null && original.ScriptComponent != null) control.RemoveScriptComponent(original.ScriptComponent.Pointer, 0);
                control.EntityFlags |= EntityFlags.DontSaveToScene | EntityFlags.IsHelper | EntityFlags.NonModifiableFromEditor;
                control.Name = "BAR_AutomaticDirector";
                control.SetVisibilityExcludeParents(false);
                control.CreateAndAddScriptComponent("EditorDirectorScript", callScriptCallbacks: true);
                if (control.GetFirstScriptOfType<EditorDirectorScript>() == null)
                    throw new InvalidOperationException("自动编排组件未加载。");
                _createdScene = _scene;
                MBEditor.UpdateSceneTree(doNextFrame: true);
                SubModule.Log("Automatic scene director attached: application_thread=" + thread + "; scene=" + scene.GetName());
            }
            catch (Exception ex)
            {
                _createdScene = _scene; // Fail closed once for this loaded scene.
                if (control != null) { try { control.Remove(0); } catch (Exception) { } }
                SubModule.Log("Automatic scene director refused: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        internal static void ConfirmEditorThread(int thread, UIntPtr scene)
        {
            if (Volatile.Read(ref _requested) == 0 || scene != _scene) return;
            if (_editorThread == 0)
            {
                _editorThread = thread;
                SubModule.Log("Scene director thread confirmation: application_thread=" + _applicationThread + "; editor_thread=" + thread);
            }
            if (_applicationThread != thread || _editorThread != thread)
                throw new InvalidOperationException("自动连接的编辑器线程与应用回调线程不一致，已停止场景操作。");
        }
    }
}
