using System;

namespace BannerlordAnimationRender
{
    // The drag preview is provisional. Only Commit creates one authored edit.
    public sealed class GameDirectorGizmoTransaction
    {
        private GameDirectorTransformSnapshot _original, _current;
        public bool Active { get { return _original != null; } }
        public GameDirectorTransformSnapshot Original { get { return _original == null ? null : _original.Copy(); } }
        public GameDirectorTransformSnapshot Current { get { return _current == null ? null : _current.Copy(); } }
        public void Begin(GameDirectorTransformSnapshot value)
        {
            if (Active) throw new InvalidOperationException("已有未结束的拖拽。");
            Validate(value); _original=value.Copy(); _current=value.Copy();
        }
        public void AcceptPreview(GameDirectorTransformSnapshot value)
        {
            if (!Active) throw new InvalidOperationException("拖拽尚未开始。");
            Validate(value); if(value.ActorId!=_original.ActorId)throw new InvalidOperationException("拖拽对象发生改变。");
            _current=value.Copy();
        }
        public void Commit(GameDirectorEditHistory history)
        {
            if (!Active) return;
            if (history == null) throw new ArgumentNullException("history");
            history.Push(_original,_current); Clear();
        }
        public void Clear() { _original=null; _current=null; }
        private static void Validate(GameDirectorTransformSnapshot value)
        {
            if(value==null || value.ActorId<=0)throw new ArgumentException("拖拽对象无效。");
            foreach(float number in new[]{value.X,value.Y,value.Z,value.Yaw})
                if(float.IsNaN(number)||float.IsInfinity(number)||Math.Abs(number)>1000000)throw new ArgumentException("拖拽位置或角度无效。");
        }
    }
}
