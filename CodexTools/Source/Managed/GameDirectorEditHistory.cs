using System;
using System.Collections.Generic;

namespace BannerlordAnimationRender
{
    // Only authored actor transforms enter this history. Simulation state never does.
    public sealed class GameDirectorTransformSnapshot
    {
        public int ActorId;
        public float X, Y, Z, Yaw;
        public bool HoldPosition;
        public GameDirectorTransformSnapshot Copy() { return (GameDirectorTransformSnapshot)MemberwiseClone(); }
        public bool Matches(GameDirectorTransformSnapshot other) { return other != null && HoldPosition == other.HoldPosition && SamePose(other); }
        public bool SameAuthoredPose(GameDirectorTransformSnapshot other)
        {
            if(other==null || ActorId!=other.ActorId)return false;
            float angle=(Yaw-other.Yaw)%360;if(angle>180)angle-=360;if(angle< -180)angle+=360;
            return Math.Abs(X-other.X)<.0001f && Math.Abs(Y-other.Y)<.0001f && Math.Abs(Z-other.Z)<.0001f && Math.Abs(angle)<.001f;
        }
        public bool SamePose(GameDirectorTransformSnapshot other)
        {
            if (other == null || ActorId != other.ActorId) return false;
            float angle = (Yaw - other.Yaw) % 360; if (angle > 180) angle -= 360; if (angle < -180) angle += 360;
            return Math.Abs(X-other.X) < .02f && Math.Abs(Y-other.Y) < .02f && Math.Abs(Z-other.Z) < .08f && Math.Abs(angle) < 1;
        }
    }
    public sealed class GameDirectorEditHistory
    {
        private sealed class Change { internal GameDirectorTransformSnapshot Before, After; }
        private readonly List<Change> _undo = new List<Change>(), _redo = new List<Change>();
        public bool CanUndo { get { return _undo.Count > 0; } }
        public bool CanRedo { get { return _redo.Count > 0; } }
        public void Push(GameDirectorTransformSnapshot before, GameDirectorTransformSnapshot after)
        {
            if (before == null || after == null || before.ActorId != after.ActorId) throw new ArgumentException("变换历史对象不匹配。");
            if (before.HoldPosition == after.HoldPosition && before.SameAuthoredPose(after)) return;
            _undo.Add(new Change { Before=before.Copy(), After=after.Copy() });
            if (_undo.Count > 64) _undo.RemoveAt(0); _redo.Clear();
        }
        public GameDirectorTransformSnapshot Expected(bool redo) { var s=redo?_redo:_undo; return s.Count==0?null:(redo?s[s.Count-1].Before:s[s.Count-1].After).Copy(); }
        public GameDirectorTransformSnapshot Target(bool redo) { var s=redo?_redo:_undo; return s.Count==0?null:(redo?s[s.Count-1].After:s[s.Count-1].Before).Copy(); }
        public void Commit(bool redo) { var s=redo?_redo:_undo; if(s.Count==0)return; var c=s[s.Count-1]; s.RemoveAt(s.Count-1); (redo?_undo:_redo).Add(c); }
        public void Clear() { _undo.Clear(); _redo.Clear(); }
    }
}
