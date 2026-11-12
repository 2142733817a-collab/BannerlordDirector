using System;
using System.Globalization;
using System.Linq;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        private string _actorPositionX="0",_actorPositionY="0",_actorPositionZ="0",_actorYaw="0";
        private int _editingActorId=-1;
        private long _editingTransformRevision=-1;
        [DataSourceProperty] public string ActorPositionX { get{return _actorPositionX;} set{_actorPositionX=BoundTransformText(value);OnPropertyChanged("ActorPositionX");} }
        [DataSourceProperty] public string ActorPositionY { get{return _actorPositionY;} set{_actorPositionY=BoundTransformText(value);OnPropertyChanged("ActorPositionY");} }
        [DataSourceProperty] public string ActorPositionZ { get{return _actorPositionZ;} set{_actorPositionZ=BoundTransformText(value);OnPropertyChanged("ActorPositionZ");} }
        [DataSourceProperty] public string ActorYaw { get{return _actorYaw;} set{_actorYaw=BoundTransformText(value);OnPropertyChanged("ActorYaw");} }
        [DataSourceProperty] public bool CanTransformSelectedActor { get { var a=EditingActor();return a!=null && a.Owned && !a.RouteRunning && string.IsNullOrEmpty(a.ActionId) && !_state.EditingPlaybackBlocked; } }
        [DataSourceProperty] public bool CanUndoEdit { get{return _state!=null && _state.CanUndoEdit;} }
        [DataSourceProperty] public bool CanRedoEdit { get{return _state!=null && _state.CanRedoEdit;} }
        [DataSourceProperty] public string ActorTransformHint { get{return CanTransformSelectedActor?"W 移动轴 / E 旋转环 · 拖拽实时预览，松手应用 · Ctrl 吸附 0.1 米 / 15° · Esc 取消拖拽 · Ctrl+Z 撤销 · 先停止人物动作":"原场景人物不可变换；请先停止人物动作、路线、战斗和录像。";} }
        private GameDirectorActorInfo EditingActor(){return _state==null || _state.Actors==null?null:_state.Actors.FirstOrDefault(a=>a.Id==_actorId);}
        private static string BoundTransformText(string value){value=value??"";return value.Substring(0,Math.Min(value.Length,32));}
        internal void RefreshActorEditing()
        {
            var a=EditingActor();
            if(a!=null && (_editingActorId!=a.Id || _editingTransformRevision!=_state.TransformRevision))
            {
                _editingActorId=a.Id;_editingTransformRevision=_state.TransformRevision;
                if(a.Position!=null){ActorPositionX=a.Position[0].ToString("0.###",CultureInfo.InvariantCulture);ActorPositionY=a.Position[1].ToString("0.###",CultureInfo.InvariantCulture);ActorPositionZ=a.Position[2].ToString("0.###",CultureInfo.InvariantCulture);}
                ActorYaw=a.Yaw.ToString("0.##",CultureInfo.InvariantCulture);
            }
            foreach(string property in new[]{"CanTransformSelectedActor","CanUndoEdit","CanRedoEdit","ActorTransformHint"})OnPropertyChanged(property);
        }
        public void PreparePlacementTool(){if(_drawingRoute)ExecuteCancelRoute();Send(new GameDirectorCommand{Op="cancel_tool"});MarkScenePointerHandled();}
        public void ExecuteCancelTool(){if(_drawingRoute)ExecuteCancelRoute();Send(new GameDirectorCommand{Op="cancel_tool"});MarkScenePointerHandled();}
        public void ExecuteCancelOutput(){ExecuteCloseOutput();}
        public void ExecuteCloseOutput(){OutputDirectory=GameDirectorProjectStorage.VideoDirectory;OutputVisible=false;MarkScenePointerHandled();}
        public void ExecuteFocusActor(){Send(new GameDirectorCommand{Op="focus_actor",ActorId=_actorId});}
        public void ExecuteUndoEdit(){Send(new GameDirectorCommand{Op="undo_edit"});}
        public void ExecuteRedoEdit(){Send(new GameDirectorCommand{Op="redo_edit"});}
        public void ExecuteBeginMoveActor(){PreparePlacementTool();Send(new GameDirectorCommand{Op="begin_move_actor",ActorId=_actorId});}
        public void ExecuteBeginRotateActor(){PreparePlacementTool();Send(new GameDirectorCommand{Op="begin_rotate_actor",ActorId=_actorId});}
        public void ExecuteApplyActorTransform()
        {
            try {Send(new GameDirectorCommand{Op="transform_actor",ActorId=_actorId,Position=new[]{TransformNumber(ActorPositionX),TransformNumber(ActorPositionY),TransformNumber(ActorPositionZ)},ActorYaw=TransformNumber(ActorYaw)});}
            catch(Exception error){Status=error.Message;}
        }
        private static float TransformNumber(string value){float result;if(!float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out result)||!GameDirectorCommand.Finite(result))throw new ArgumentException("位置与朝向请输入有效数字（小数点使用 .）。");return result;}
    }
}
