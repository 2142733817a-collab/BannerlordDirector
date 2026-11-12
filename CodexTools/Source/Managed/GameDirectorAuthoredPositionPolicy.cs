using System;

namespace BannerlordAnimationRender
{
    public static class GameDirectorAuthoredPositionPolicy
    {
        public static void ValidateBounds(float[] position,float[] minimum,float[] maximum,bool insideMission)
        {
            ValidateVector(position);ValidateVector(minimum);ValidateVector(maximum);
            if(position[0]<minimum[0]||position[0]>maximum[0]||position[1]<minimum[1]||position[1]>maximum[1]||position[2]<minimum[2]-.05f||position[2]>maximum[2]+100)
                throw new ArgumentException("人物位置超出场景范围（垂直上限为场景最高处上方100米）。");
            if(!insideMission)throw new ArgumentException("人物位置超出当前 Mission 的可用范围。");
        }
        public static void ValidateGround(float z,float groundZ)
        {
            if(!Finite(z)||!Finite(groundZ)||z<groundZ-.05f)throw new ArgumentException("人物不能移动到可识别地面以下。");
        }
        private static void ValidateVector(float[] value)
        {
            if(value==null||value.Length!=3)throw new ArgumentException("位置必须包含三个坐标。");
            foreach(float number in value)if(!Finite(number)||Math.Abs(number)>1000000)throw new ArgumentException("人物位置必须为支持范围内的有限坐标。");
        }
        private static bool Finite(float value){return !float.IsNaN(value)&&!float.IsInfinity(value);}
    }
}
