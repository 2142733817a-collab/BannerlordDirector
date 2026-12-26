using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorUiVM
    {
        private bool _gizmoDragging;
        private int _gizmoItemsUsed;
        [DataSourceProperty] public MBBindingList<GameDirectorGizmoItemVM> GizmoOverlay { get; private set; } = new MBBindingList<GameDirectorGizmoItemVM>();
        [DataSourceProperty] public bool GizmoDragging { get { return _gizmoDragging; } }
        internal void SetGizmoDragging(bool value)
        {
            if (_gizmoDragging == value) return;
            _gizmoDragging = value;
            OnPropertyChanged("GizmoDragging");
            OnPropertyChanged("WorkspaceEnabled");
            OnPropertyChanged("SceneHint");
        }
        internal void ClearGizmoOverlay() { if (GizmoOverlay.Count != 0) GizmoOverlay.Clear(); _gizmoItemsUsed=0; }
        internal void BeginGizmoOverlayFrame() { _gizmoItemsUsed=0; }
        internal void PutGizmoOverlayItem(float x,float y,float w,float h,float rotation,string color,string label="")
        {
            if(_gizmoItemsUsed==GizmoOverlay.Count)GizmoOverlay.Add(new GameDirectorGizmoItemVM(x,y,w,h,rotation,color,label));
            else GizmoOverlay[_gizmoItemsUsed].Update(x,y,w,h,rotation,color,label);
            _gizmoItemsUsed++;
        }
        internal void EndGizmoOverlayFrame()
        { while(GizmoOverlay.Count>_gizmoItemsUsed)GizmoOverlay.RemoveAt(GizmoOverlay.Count-1); }
    }

    // Screen-space primitives use native Gauntlet sprites and font brushes.
    // The controller clips their geometry to the existing scene viewport.
    public sealed class GameDirectorGizmoItemVM : ViewModel
    {
        [DataSourceProperty] public float X { get; private set; }
        [DataSourceProperty] public float Y { get; private set; }
        [DataSourceProperty] public float Width { get; private set; }
        [DataSourceProperty] public float Height { get; private set; }
        [DataSourceProperty] public float Rotation { get; private set; }
        [DataSourceProperty] public string Color { get; private set; }
        [DataSourceProperty] public string Label { get; private set; }
        [DataSourceProperty] public bool IsLabel { get { return Label.Length > 0; } }
        [DataSourceProperty] public bool IsLine { get { return !IsLabel; } }
        public GameDirectorGizmoItemVM(float x, float y, float w, float h, float rotation, string color, string label = "")
        { X=x; Y=y; Width=w; Height=h; Rotation=rotation; Color=color; Label=label??""; }
        internal void Update(float x,float y,float w,float h,float rotation,string color,string label="")
        {
            if(X!=x){X=x;OnPropertyChanged("X");}
            if(Y!=y){Y=y;OnPropertyChanged("Y");}
            if(Width!=w){Width=w;OnPropertyChanged("Width");}
            if(Height!=h){Height=h;OnPropertyChanged("Height");}
            if(Rotation!=rotation){Rotation=rotation;OnPropertyChanged("Rotation");}
            if(Color!=color){Color=color;OnPropertyChanged("Color");}
            label=label??"";
            if(Label!=label){Label=label;OnPropertyChanged("Label");OnPropertyChanged("IsLabel");OnPropertyChanged("IsLine");}
        }
    }
}
