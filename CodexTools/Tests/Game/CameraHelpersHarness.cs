using System;
using System.Linq;
using BannerlordAnimationRender;
internal static class CameraHelpersHarness
{
    static int checks;
    static void Check(bool ok,string message) { if(!ok) throw new Exception(message); checks++; Console.WriteLine("PASS: "+message); }
    static GameDirectorCameraHelperSnapshot Shot() { return new GameDirectorCameraHelperSnapshot {Id=1,Name="Test",Origin=new[]{0f,0f,0f},Forward=new[]{0f,1f,0f},Right=new[]{1f,0f,0f},Up=new[]{0f,0f,1f},VerticalFov=60,Width=1280,Height=720}; }
    static bool Near(double a,double b) {return Math.Abs(a-b)<.001;}
    public static int Main() {
        try {
            var shot=Shot();var lines=GameDirectorCameraHelperGeometry.Build(shot);
            Check(lines.Length==23,"Camera body, up marker and frustum have bounded wire geometry");
            var corner=lines[0].B;double h=Math.Tan(Math.PI/6)*10;
            Check(Near(corner[1],10)&&Near(corner[2],h)&&Near(corner[0],-h*1280/720),"Recording vertical FOV and actual output aspect determine cone corners");
            Check(Near(Math.Atan2(corner[2],corner[1])*180/Math.PI,30),"Half angle equals actual vertical recording half-FOV");
            shot.Width=720;shot.Height=1280;var portrait=GameDirectorCameraHelperGeometry.Build(shot)[0].B;
            Check(Near(portrait[2],h)&&Near(portrait[0],-h*720/1280),"Portrait aspect changes horizontal cone only");
            shot=Shot();shot.Origin=new[]{10f,20f,30f};shot.Forward=new[]{1f,0f,0f};shot.Right=new[]{0f,-1f,0f};
            corner=GameDirectorCameraHelperGeometry.Build(shot)[0].B;
            Check(Near(corner[0],20)&&Near(corner[1],20+h*1280/720)&&Near(corner[2],30+h),"Transformed recording frame changes all world corner coordinates correctly");
            foreach(double fov in new[]{10d,60d,120d}) { shot=Shot();shot.VerticalFov=fov;var c=GameDirectorCameraHelperGeometry.Build(shot)[0].B;Check(Near(c[2],Math.Tan(fov*Math.PI/360)*10),"Valid lens angle "+fov+" follows tangent projection"); }
            foreach(double fov in new[]{double.NaN,double.PositiveInfinity,0d,180d}) {shot=Shot();shot.VerticalFov=fov;Check(GameDirectorCameraHelperGeometry.Build(shot).Length==0,"Invalid FOV fails closed "+fov);}
            shot=Shot();shot.Forward=new[]{0f,0f,0f};Check(GameDirectorCameraHelperGeometry.Build(shot).Length==0,"Zero camera forward rejected");
            shot=Shot();shot.Right=shot.Forward;Check(GameDirectorCameraHelperGeometry.Build(shot).Length==0,"Nonorthogonal camera frame rejected");
            shot=Shot();shot.Origin=new[]{float.NaN,0f,0f};Check(GameDirectorCameraHelperGeometry.Build(shot).Length==0,"Nonfinite world point rejected");
            shot=Shot();shot.Height=0;Check(GameDirectorCameraHelperGeometry.Build(shot).Length==0,"Invalid aspect rejected without division");
            Check(GameDirectorCameraHelperGeometry.Build(null).Length==0,"Missing camera produces no geometry");
            float[] eye={0f,0f,0f},forward={0f,1f,0f},a={0f,-2f,0f},b={4f,2f,0f};
            Check(GameDirectorCameraHelperGeometry.ClipNearPlane(ref a,ref b,eye,forward)&&Near(a[1],.06)&&Near(a[0],2.06)&&Near(b[0],4),"Crossing edge clips in world space to viewer near plane before perspective projection");
            a=new[]{0f,-2f,0f};b=new[]{0f,-1f,0f};Check(!GameDirectorCameraHelperGeometry.ClipNearPlane(ref a,ref b,eye,forward),"Fully behind camera edges excluded");
            a=new[]{0f,2f,0f};b=new[]{0f,3f,0f};var original=a;Check(GameDirectorCameraHelperGeometry.ClipNearPlane(ref a,ref b,eye,forward)&&object.ReferenceEquals(a,original),"Fully front edges remain unchanged");
            Check(lines.All(l=>GameDirectorCameraHelperGeometry.Point(l.A)&&GameDirectorCameraHelperGeometry.Point(l.B)),"All output points finite and bounded");
            Console.WriteLine("SUMMARY: "+checks+" pure camera geometry checks; no native rendering or windows read.");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
