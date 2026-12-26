using System;
using TaleWorlds.Library;
using TaleWorlds.Engine;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private readonly GameDirectorGizmoTransaction _gizmoDrag = new GameDirectorGizmoTransaction();
        public bool IsGizmoDragging { get { return _gizmoDrag.Active; } }
        public GameDirectorGizmoTarget ReadGizmoTarget(bool constrained = false)
        {
            AssertThread();
            int id = _transformActorId > 0 ? _transformActorId : (constrained || IsGizmoDragging ? _selectedActorId : 0);
            if(!IsLive || _suspended || id<=0 || AwaitingGroundPlacement || IsStudioCameraPreviewActive || EditingPlaybackBlocked)return null;
            Actor actor;
            if(!_actors.TryGetValue(id,out actor) || !actor.Owned || !actor.Agent.IsActive())return null;
            try { RequireEditableActor(actor.Id); } catch { return null; }
            var pose=CaptureTransform(actor);
            return new GameDirectorGizmoTarget { ActorId=actor.Id,Position=new[]{pose.X,pose.Y,pose.Z},Yaw=pose.Yaw,Rotate=_transformActorId > 0 && _rotateActorTool };
        }
        public void BeginGizmoDrag(int actorId)
        {
            AssertThread();
            int target = _transformActorId > 0 ? _transformActorId : _selectedActorId;
            if (!IsLive || _suspended || actorId != target || AwaitingGroundPlacement || IsStudioCameraPreviewActive)
                throw new InvalidOperationException("请先选择可编辑演员。");
            var actor=RequireEditableActor(actorId); CancelGizmoDrag();
            _gizmoDrag.Begin(CaptureTransform(actor)); _status="拖拽变换：松开左键确认，Esc 取消本次拖拽。";
            Publish();
        }
        public void PreviewGizmoDrag(float[] position,float yaw)
        {
            AssertThread(); if(!IsGizmoDragging)return;
            if(!IsLive){CancelGizmoDrag();return;}
            try
            {
                var actor=RequireEditableActor(_gizmoDrag.Original.ActorId);
                var point=GameDirectorCommand.CopyPosition(position,false);
                if(!GameDirectorCommand.Finite(yaw)||Math.Abs(yaw)>36000)throw new ArgumentException("旋转角度超出有效范围。");
                var preview=new GameDirectorTransformSnapshot {ActorId=actor.Id,X=point[0],Y=point[1],Z=point[2],Yaw=yaw,HoldPosition=true};
                if (_gizmoDrag.Current.SameAuthoredPose(preview)) return;
                ApplyTransformSnapshot(actor,preview); _gizmoDrag.AcceptPreview(CaptureTransform(actor));
                Publish();
            }
            catch(Exception error){_status="此变换位置不可用："+error.Message;Publish();}
        }
        public void CommitGizmoDrag()
        {
            AssertThread();if(!IsGizmoDragging)return;
            if(!IsLive){CancelGizmoDrag();return;}
            try
            {
                var actor=RequireEditableActor(_gizmoDrag.Original.ActorId);
                var actual=CaptureTransform(actor);
                if(!_gizmoDrag.Current.Matches(actual))throw new InvalidOperationException("拖拽期间演员被其他操作改变。");
                if(_gizmoDrag.Original.SameAuthoredPose(actual)){CancelGizmoDrag();return;}
                _gizmoDrag.AcceptPreview(actual); _gizmoDrag.Commit(_editHistory);_status="演员变换已确认，可继续拖拽；Ctrl+Z 撤销。";Publish();
            }
            catch {CancelGizmoDrag();throw;}
        }
        public void CancelGizmoDrag()
        {
            AssertThread();if(!IsGizmoDragging)return;
            var original=_gizmoDrag.Original;
            // Clear before restoring so teardown cannot re-enter the transaction.
            _gizmoDrag.Clear();Actor actor;
            if(IsLive && _actors.TryGetValue(original.ActorId,out actor) && actor.Owned && actor.Agent.IsActive())ApplyTransformSnapshot(actor,original,false);
            _status="已取消本次拖拽，恢复拖拽前位置与朝向。";if(IsLive)Publish();
        }
        private Vec3 ValidateAuthoredPosition(Vec3 position)
        {
            if(!Finite(position))throw new ArgumentException("人物位置必须为有限坐标。");
            Vec3 minimum,maximum;_mission.Scene.GetSceneLimits(out minimum,out maximum);
            GameDirectorAuthoredPositionPolicy.ValidateBounds(FromVec3(position),FromVec3(minimum),FromVec3(maximum),
                _mission.Boundaries.Count==0 || _mission.IsPositionInsideBoundaries(position.AsVec2));
            var world=new WorldPosition(_mission.Scene,position);Vec3 ground=world.GetGroundVec3();
            GameDirectorAuthoredPositionPolicy.ValidateGround(position.z,ground.z);
            return position; // XYZ is preserved; an invalid position is rejected, never clamped.
        }
        private Vec3 GroundForLoadedActor(float[] position)
        {
            var authored=ValidateAuthoredPosition(ToVec3(GameDirectorCommand.CopyPosition(position,false)));
            return ValidateSpawnPosition(new WorldPosition(_mission.Scene,authored).GetGroundVec3());
        }
        private void SetActorPositionHold(Actor actor,bool hold)
        {
            if(!actor.Owned)return;
            if(!IsLive){actor.HoldPosition=false;return;}
            if(!actor.Agent.IsActive())return;
            if(actor.HoldPosition==hold)return;
            actor.Agent.SetExcludedFromGravity(hold,false);actor.HoldPosition=hold;
        }
        private void ReleaseActorPositionHold(Actor actor){SetActorPositionHold(actor,false);}
        private void ReleaseAllActorPositionHolds()
        {
            foreach(var actor in _actors.Values)ReleaseActorPositionHold(actor);
            _editHistory.Clear();
        }
        private void ValidateGizmoOwnership()
        {
            if(!IsGizmoDragging)return;
            try { RequireEditableActor(_gizmoDrag.Original.ActorId); }
            catch { CancelGizmoDrag(); }
        }
        private void PrepareGizmoForCommand(GameDirectorCommand command)
        {
            // Every queued user command ends a provisional drag first, including
            // save/load, selection, playback, removal and external tool switches.
            CancelGizmoDrag();
        }
    }
}
