using System;
using TaleWorlds.Library;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private readonly GameDirectorEditHistory _editHistory = new GameDirectorEditHistory();
        private int _transformActorId;
        private bool _rotateActorTool;
        private long _transformRevision;
        internal bool AwaitingGroundPlacement { get { return _pendingPlacement != null || _battlePlacement != null; } }
        private GameDirectorSceneTool ActiveSceneTool
        {
            get
            {
                if (_pendingPlacement != null) return GameDirectorSceneTool.PlaceActor;
                if (_battlePlacement == "attack") return GameDirectorSceneTool.DeployAttacker;
                if (_battlePlacement == "defend") return GameDirectorSceneTool.DeployDefender;
                if (_transformActorId > 0) return _rotateActorTool ? GameDirectorSceneTool.RotateActor : GameDirectorSceneTool.MoveActor;
                return GameDirectorSceneTool.Select;
            }
        }
        public bool HasPendingSceneTool { get { if (ActiveSceneTool != GameDirectorSceneTool.Select) return true; lock (_gate) { foreach (var c in _commands) if (c.Op == "spawn_actor" || c.Op == "studio_placement" || c.Op == "begin_move_actor" || c.Op == "begin_rotate_actor") return true; } return false; } }
        public float[][] ReadSelectedActorMarker()
        {
            AssertThread(); Actor actor;
            if (_suspended || (_cameraBank != null && _cameraBank.IsRecording) || !_actors.TryGetValue(_selectedActorId, out actor) || !actor.Agent.IsActive()) return null;
            return new[] { FromVec3(actor.Agent.Position), FromVec3(actor.Agent.GetEyeGlobalPosition() + Vec3.Up * .2f) };
        }
        public void CancelSceneTool()
        {
            AssertThread(); CancelGizmoDrag(); EndStudioCameraPreview(); _pendingPlacement = null; _battlePlacement = null; _placementOptions = null; _transformActorId = 0;
            // Drop only queued tool activations; unrelated project commands are retained.
            lock (_gate) { var commands = _commands.ToArray(); _commands.Clear(); foreach(var c in commands) if(c.Op!="spawn_actor" && c.Op!="studio_placement" && c.Op!="begin_move_actor" && c.Op!="begin_rotate_actor") _commands.Enqueue(c); }
            _status = "已取消场景放置/变换工具。"; Publish();
        }
        private bool EditingPlaybackBlocked { get { return (_cameraBank != null && (_cameraBank.IsRecording || _cameraBank.IsArmed)) || _studioClock.IsRunning || (_scenarioLogic != null && _scenarioLogic.ReadState().BattleRunning); } }
        private Actor RequireEditableActor(int id)
        {
            Actor actor=RequireActor(id);
            if(!actor.Owned) throw new InvalidOperationException("只能移动和旋转本 Mod 创建的演员；原场景人物仅支持选择与聚焦。");
            if(EditingPlaybackBlocked || actor.Route != null || actor.Agent.Controller != AgentControllerType.None || !string.IsNullOrEmpty(actor.ActionId)) throw new InvalidOperationException("请先停止战斗、录像、人物路线及动作，并确保演员未被AI接管，再编辑变换。");
            return actor;
        }
        private GameDirectorTransformSnapshot CaptureTransform(Actor actor)
        {
            Vec3 p=actor.Agent.Position; Vec2 d=actor.Agent.GetMovementDirection();
            return new GameDirectorTransformSnapshot { ActorId=actor.Id, X=p.x,Y=p.y,Z=p.z,Yaw=(float)(Math.Atan2(d.y,d.x)*180/Math.PI),HoldPosition=actor.HoldPosition };
        }
        private void ApplyTransformSnapshot(Actor actor, GameDirectorTransformSnapshot value, bool validatePosition = true)
        {
            Vec3 position=new Vec3(value.X,value.Y,value.Z);
            if(!Finite(position) || !GameDirectorCommand.Finite(value.Yaw) || value.ActorId!=actor.Id)throw new ArgumentException("演员变换快照无效。");
            // Only rollback/undo of a trusted captured native pose bypasses fresh terrain
            // validation: native feet can be slightly below the sampled ground.
            if(validatePosition)position=ValidateAuthoredPosition(position);
            float angle=value.Yaw*(float)Math.PI/180;
            if(value.HoldPosition) SetActorPositionHold(actor,true);
            actor.Agent.TeleportToPosition(position);
            Vec2 direction = new Vec2((float)Math.Cos(angle),(float)Math.Sin(angle));
            actor.Agent.SetMovementDirection(in direction); actor.Agent.LookDirection=new Vec3(direction.x,direction.y,0);
            if(!value.HoldPosition) SetActorPositionHold(actor,false);
            _transformRevision++;
        }
        private void TransformActor(GameDirectorCommand command)
        {
            Actor actor=RequireEditableActor(command.ActorId); var before=CaptureTransform(actor);
            var after=before.Copy(); if(command.Position!=null){after.X=command.Position[0];after.Y=command.Position[1];after.Z=command.Position[2];} after.Yaw=command.ActorYaw; after.HoldPosition=true;
            ApplyTransformSnapshot(actor,after); _editHistory.Push(before,CaptureTransform(actor)); _status="演员 XYZ 位置与朝向已更新；编辑时保持高度，播放路线或退出导演后恢复重力。";
        }
        private void BeginTransformTool(int actorId,bool rotate)
        {
            CancelGizmoDrag(); EndStudioCameraPreview(); RequireEditableActor(actorId); SetCamera(new GameDirectorCommand { CameraMode = "free" }); _pendingPlacement=null; _battlePlacement=null; _placementOptions=null;
            _transformActorId=actorId; _rotateActorTool=rotate;
            _status=rotate?"旋转演员：拖动 Z 轴圆环调整朝向，Esc 取消；直立人物不支持俯仰或翻滚。":"移动演员：拖动 X/Y/Z 轴，松开左键确认，Esc 取消。";
        }
        private void ApplyHistory(bool redo)
        {
            var expected=_editHistory.Expected(redo);if(expected==null){_status=redo?"没有可重做的演员变换。":"没有可撤销的演员变换。";return;}
            Actor actor=RequireEditableActor(expected.ActorId);
            if(!expected.Matches(CaptureTransform(actor))){_editHistory.Clear();throw new InvalidOperationException("演员已被其他操作或场景模拟改变，已清除过期变换历史。");}
            ApplyTransformSnapshot(actor,_editHistory.Target(redo),false);_editHistory.Commit(redo);_status=redo?"已重做演员变换。":"已撤销演员变换。";
        }
        private void FocusActor(int id)
        {
            Actor actor=RequireActor(id); if(_ownCamera==null)throw new InvalidOperationException("导演镜头尚未就绪。");
            SetCamera(new GameDirectorCommand{CameraMode="free"}); Vec3 target=actor.Agent.GetEyeGlobalPosition(), direction=_ownCamera.Direction;
            if(direction.LengthSquared<.001f)direction=new Vec3(0,1,0);else direction.Normalize();
            _ownCamera.LookAt(target-direction*4+Vec3.Up*.5f,target,Vec3.Up);_status="已聚焦选中人物。";
        }
    }
}
