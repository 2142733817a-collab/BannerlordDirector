using System;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        // A screen-space selection marker, not a collision hull or native contour.
        [DataSourceProperty] public MBBindingList<GameDirectorRouteOverlayVM> SelectedActorOverlay { get; private set; } = new MBBindingList<GameDirectorRouteOverlayVM>();
        internal void ClearSelectedActorOverlay(){if (SelectedActorOverlay.Count != 0) SelectedActorOverlay.Clear();}
        internal void RefreshSelectedActorOverlay(float[] foot,float[] head,float width,float height,float inverseScale)
        {
            if(WorkspaceModalVisible || (_state!=null && _state.RecordingActive) || !ValidRoutePoint(foot) || !ValidRoutePoint(head) || foot[2]<=.05f || head[2]<=.05f || !FinitePositive(width) || !FinitePositive(height) || !FinitePositive(inverseScale)) {ClearSelectedActorOverlay();return;}
            float span=Math.Abs(head[1]-foot[1]);
            if(span<6 || head[0]<0 || head[0]>width || head[1]<0 || head[1]>height || foot[1]<0 || foot[1]>height){ClearSelectedActorOverlay();return;}
            float x=(foot[0]+head[0])*.5f*inverseScale,y=Math.Min(foot[1],head[1])*inverseScale;
            float h=span*inverseScale,w=Math.Max(20,Math.Min(160,h*.45f)),corner=Math.Min(12,w*.3f);int used=0;
            PutSelectionEdge(ref used,x-w*.5f,y,corner,0);PutSelectionEdge(ref used,x+w*.5f-corner,y,corner,0);
            PutSelectionEdge(ref used,x-w*.5f,y+h,corner,0);PutSelectionEdge(ref used,x+w*.5f-corner,y+h,corner,0);
            PutSelectionEdge(ref used,x-w*.5f,y,corner,90);PutSelectionEdge(ref used,x+w*.5f,y,corner,90);
            PutSelectionEdge(ref used,x-w*.5f,y+h-corner,corner,90);PutSelectionEdge(ref used,x+w*.5f,y+h-corner,corner,90);
            while(SelectedActorOverlay.Count>used)SelectedActorOverlay.RemoveAt(SelectedActorOverlay.Count-1);
        }
        private void PutSelectionEdge(ref int index,float x,float y,float length,float rotation)
        {
            if(index==SelectedActorOverlay.Count)SelectedActorOverlay.Add(new GameDirectorRouteOverlayVM());
            SelectedActorOverlay[index++].Update(x,y,length,2,rotation,"");
        }
    }
}
