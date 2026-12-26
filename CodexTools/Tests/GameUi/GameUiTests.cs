using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using BannerlordAnimationRender;
using TaleWorlds.InputSystem;

internal static class GameUiTests
{
    private static int _checks;
    private static string _gameRoot;
    private static void Check(bool value, string label) { _checks++; if (!value) throw new Exception("Check failed: " + label); }
    private sealed class Session : IGameDirectorUiSession
    {
        internal GameDirectorState State = new GameDirectorState { CatalogState = "ready", Status = "ready", SelectedActorId = 1,
            Actors = new[] {new GameDirectorActorInfo {Id=1,Name="人物甲"},new GameDirectorActorInfo {Id=2,Name="人物乙"}} };
        internal readonly List<GameDirectorCommand> Commands = new List<GameDirectorCommand>();
        internal readonly Dictionary<string, DirectorResourceInfo[]> Resources = new Dictionary<string, DirectorResourceInfo[]>();
        internal string ResourceState = "ready";
        internal int LastOffset, LastLimit, LastActor; internal string LastKind, LastSearch;
        internal Session()
        {
            foreach (string kind in new[] {"character","head","body","leg","gloves","cape","weapon","action","path","sound"})
                Resources[kind] = Enumerable.Range(0, 300).Select(i => new DirectorResourceInfo {Kind=kind,Id=kind+"_hidden_"+i,Name=i<2 ? "同名资源" : kind+"名称"+i}).ToArray();
        }
        public GameDirectorState ReadState() { return State; }
        public GameDirectorResourcePage ReadResources(string kind, int offset, int limit, string search, int actorId)
        {
            LastKind=kind; LastOffset=offset; LastLimit=limit; LastSearch=search; LastActor=actorId;
            var matches = Resources[kind].Where(r => string.IsNullOrEmpty(search) || r.Name.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            return new GameDirectorResourcePage {State=ResourceState,Message="目录尚未准备好",Revision="r1",Offset=offset,Total=matches.Length,Items=ResourceState=="ready" ? matches.Skip(offset).Take(limit).ToArray() : new DirectorResourceInfo[0]};
        }
        public string Enqueue(GameDirectorCommand command) { Commands.Add(command.Copy()); return "queued " + command.Op; }
        internal GameDirectorCommand Last { get { return Commands.Last(); } }
    }
    private static void Open(GameDirectorUiVM vm,string prefix) { vm.Controls.First(c=>c.Name.StartsWith(prefix,StringComparison.Ordinal)).ExecuteSelect(); }
    private static void SelectResource(GameDirectorUiVM vm,string prefix,int index) { Open(vm,prefix); vm.Choices[index].ExecuteSelect(); }
    private static void UiData()
    {
        var session = new Session(); int closes=0; var vm = new GameDirectorUiVM(session,()=>closes++);
        vm.ExecuteSpawn(); Check(session.Commands.Count==0 && vm.Status.Contains("请选择") == false && vm.Status.Contains("请先"),"spawn requires a resource choice");
        Open(vm,"人物："); Check(vm.PickerVisible && vm.Choices.Count==128 && session.LastLimit==128,"first resource page is bounded");
        Check(vm.Choices[0].Name==vm.Choices[1].Name && vm.Choices[0].Detail=="character_hidden_0" && vm.Choices[1].Detail=="character_hidden_1", "duplicate resource titles expose distinct IDs in a separate detail line");
        vm.ExecuteNextPage(); Check(session.LastOffset==128 && vm.Choices.Count==128,"next page is exact");
        vm.ExecuteNextPage(); Check(session.LastOffset==256 && vm.Choices.Count==44,"last page size");
        vm.ExecuteNextPage(); Check(session.LastOffset==256,"no page beyond total");
        vm.ExecutePreviousPage(); Check(session.LastOffset==128,"previous page");
        vm.FilterText="名称299"; Check(session.LastOffset==0 && vm.Choices.Count==1 && session.LastSearch=="名称299","contains filter restarts pagination");
        vm.Choices[0].ExecuteSelect(); vm.ExecuteSpawn(); Check(session.Last.CharacterId=="character_hidden_299" && session.Last.Position==null,"selected hidden character id enters placement mode");
        Check(session.Last.EquipmentIds.Length==9 && session.Last.EquipmentIds.All(id=>id==""),"nine original equipment slots by default");
        SelectResource(vm,"人物：",1); vm.ExecuteSpawn(); Check(session.Last.CharacterId=="character_hidden_1","duplicate display labels retain exact ids");
        string[] prefixes={"头部：","身体：","腿部：","手部：","披肩：","武器 1：","武器 2：","武器 3：","武器 4："};
        string[] kinds={"head","body","leg","gloves","cape","weapon","weapon","weapon","weapon"};
        for(int i=0;i<9;i++) { SelectResource(vm,prefixes[i],3); Check(session.LastKind==kinds[i],"equipment kind " + i); }
        vm.ExecuteSpawn(); for(int i=0;i<9;i++) Check(session.Last.EquipmentIds[i]==kinds[i]+"_hidden_1","equipment hidden slot " + i);
        SelectResource(vm,"头部：",1); vm.ExecuteSpawn(); Check(session.Last.EquipmentIds[0]=="__none__","empty equipment sentinel remains explicit");
        SelectResource(vm,"头部：",0); vm.ExecuteSpawn(); Check(session.Last.EquipmentIds[0]=="","original equipment sentinel maps empty");
        int before=session.Commands.Count; vm.ExecutePlayAction(); Check(session.Commands.Count==before,"keep pose never masquerades as play action");
        SelectResource(vm,"动作：",2); Check(session.LastActor==1 && session.LastKind=="action","actor skeleton filter supplied");
        vm.ExecutePlayAction(); Check(session.Last.ActionId=="action_hidden_1" && session.Last.ActorId==1,"hidden action id executes");
        SelectResource(vm,"控制人物：",1); Check(session.Last.Op=="select_actor" && session.Last.ActorId==2,"actor dropdown requests correct owned id");
        before=session.Commands.Count; vm.ExecutePlayAction(); Check(session.Commands.Count==before,"changing actor immediately clears old action");
        vm.Tick(.5f); Check(vm.Controls.Any(c=>c.Name.Contains("人物乙")),"repeated unchanged scene selection preserves manual actor");
        SelectResource(vm,"动作：",1); vm.ExecutePlayAction(); Check(session.Last.ActorId==2 && session.LastActor==2,"action filter follows manual actor");
        session.State.SelectedActorId=2; vm.Tick(.5f); session.State.SelectedActorId=1; vm.Tick(.5f);
        before=session.Commands.Count; vm.ExecutePlayAction(); Check(session.Commands.Count==before,"viewport changed actor clears action");
        session.ResourceState="loading"; Open(vm,"音频事件："); Check(vm.Choices.Count==0 && vm.Status=="目录尚未准备好","loading catalog exposes status");
        session.ResourceState="ready"; vm.Tick(.5f); Check(vm.Choices.Count==128,"loading picker refreshes from published resource data"); vm.ExecuteClosePicker();
        string[] cameraNames={"自由镜头","固定镜头","第三人称跟随","第一人称跟随","镜头路线"}; string[] cameraIds={"free","fixed","third","first","path"};
        for(int i=0;i<5;i++) { SelectResource(vm,"镜头：",i); vm.ExecuteApplyCamera(); Check(session.Last.CameraMode==cameraIds[i] && session.Last.Points==null,"camera mode " + cameraNames[i]); }
        SelectResource(vm,"音频事件：",1); vm.ExecutePlaySound(); Check(session.Last.SoundId=="sound_hidden_1","sound hidden event id");
        vm.ExecuteStopSound(); Check(session.Last.Op=="stop_sounds","sound stop callback");
        vm.ExecutePause(); Check(session.Last.TimeScale==0 && session.Last.Op=="set_time_scale","pause is explicit own request");
        vm.ExecuteResume(); Check(session.Commands[session.Commands.Count-2].Op=="resume_director" && session.Last.TimeScale==1,"resume re-enables clock and speed");
        vm.ExecuteClose(); Check(closes==1,"close delegated to owning view only");
    }
    private static void RoutesAndDrafts()
    {
        var session=new Session(); var vm=new GameDirectorUiVM(session,null);
        vm.ExecutePlayRoute(); Check(session.Commands.Count==0,"empty timing plan refused locally");
        SelectResource(vm,"动作：",2); SelectResource(vm,"原版路线：",1);
        vm.ExecuteAddWalkingStep(); vm.ExecutePercentLess(); vm.ExecuteDurationMore();
        vm.ExecuteAddStationaryStep(); vm.ExecuteToggleStepLoop(); vm.ExecuteStepUp(); vm.ExecutePlayRoute();
        Check(session.Last.PathName=="path_hidden_1" && session.Last.Points==null,"original path uses hidden name without artificial points");
        Check(session.Last.Steps[0].EndPercent==-1 && session.Last.Steps[1].EndPercent==95,"stationary marker and step ordering");
        Check(!session.Last.Steps[0].Loop && session.Last.Steps[1].Loop,"per-step looping choices");
        Check(session.Last.Steps[1].Duration==3.5f && session.Last.Steps[0].Duration==3,"step duration defaults and edits");
        Check(session.Last.Steps.All(s=>s.Animation=="action_hidden_1"),"timed actions carry hidden ids");
        vm.ExecuteStepDown(); vm.ExecuteDeleteStep(); Check(vm.Steps.Count==1,"move and delete preserve selected step");
        vm.ExecuteDrawRoute(); float[] point={1,2,3}; vm.AddGroundPoint(point); point[0]=900; vm.AddGroundPoint(new float[]{4,5,6}); vm.AddGroundPoint(new float[]{float.NaN,1,2});
        vm.FinishDrawing(); SelectResource(vm,"路线移动：",1); vm.ExecutePlayRoute();
        Check(session.Last.PathName=="" && session.Last.Points.Length==2 && session.Last.Points[0][0]==1,"ground points cloned; draw clears original path");
        Check(session.Last.RouteMode=="exact","exact route mode enum");
        SelectResource(vm,"镜头：",4);
        vm.PlanName="draft_scene"; vm.ExecuteSave(); Check(session.Last.Op=="save_plan" && session.Last.Points.Length==2 && session.Last.Steps.Length==1,"save includes unplayed draft");
        Check(session.Last.CameraMode=="path","save includes unapplied camera choice");
        var saved=session.Last; vm.ExecuteReset(); Check(vm.Steps.Count==0 && !vm.DrawingRoute,"reset clears UI session plan");
        vm.ExecuteLoad(); Check(session.Last.Op=="load_plan" && session.Last.PlanName=="draft_scene","load whitelist name goes to runtime");
        session.State.DraftPlanRevision="loaded1"; session.State.DraftPathName="path_hidden_9"; session.State.DraftPoints=saved.Points; session.State.DraftSteps=saved.Steps; session.State.DraftRouteMode="nav"; session.State.CameraMode="fixed"; session.State.DraftCameraMode="path";
        vm.Tick(.5f); Check(vm.Steps.Count==1 && vm.Controls.Any(c=>c.Name.Contains("path_hidden_9")),"load revision restores visible draft selectors");
        Check(vm.Controls.Any(c=>c.Name=="镜头：镜头路线 ▼"),"load restores draft camera independent from applied camera");
        session.State.DraftPoints[0][0]=1234; session.State.DraftSteps[0].Duration=99; vm.ExecutePlayRoute(); Check(session.Last.Points[0][0]==1 && session.Last.Steps[0].Duration==3.5f,"loaded draft copied away from snapshot");
        vm.ExecuteAddStationaryStep(); vm.Tick(.5f); Check(vm.Steps.Count==2,"same draft revision never clobbers new local edits");
        vm.ExecuteReset(); for(int i=0;i<70;i++) vm.ExecuteAddStationaryStep(); Check(vm.Steps.Count==64,"route plan bounds 64 steps");
        vm.ExecuteDrawRoute(); for(int i=0;i<70;i++) vm.AddGroundPoint(new float[]{i,0,0}); vm.FinishDrawing(); vm.ExecuteSave(); Check(session.Last.Points.Length==64,"ground route bounds 64 points matching admission contract");
        vm.ExecuteReset(); vm.ExecuteSave(); Check(session.Last.Steps==null && session.Last.Points==null,"empty draft sends optional null arrays, never invalid empty route");
        vm.ExecuteDrawRoute(); vm.AddGroundPoint(new float[]{100,100,10}); vm.ExecuteFinishRoute();
        Check(vm.DrawingRoute && vm.RoutePointCount==1,"one-point finish keeps drawing active and explains required second point");
        vm.AddGroundPoint(new float[]{300,100,10}); vm.AddGroundPoint(new float[]{300,300,10}); vm.AddGroundPoint(new float[]{500,300,10});
        Check(vm.DrawingRoute && vm.RoutePointCount==4,"drawing stays active beyond two points");
        vm.AddGroundPoint(new float[]{500,300,10}); Check(vm.RoutePointCount==4,"duplicate click does not introduce zero-length segment");
        vm.ExecuteUndoRoutePoint(); Check(vm.RoutePointCount==3 && vm.DrawingRoute,"undo removes exactly last point without ending drawing");
        vm.ExecuteFinishRoute(); Check(!vm.DrawingRoute && vm.RoutePointCount==3,"explicit finish preserves completed polyline");
        typeof(GameDirectorUiVM).GetProperty("OutputVisible").SetValue(vm,true,null);
        vm.RefreshRouteOverlay(p=>(float[])p.Clone(),800,600,1);
        Check(vm.RouteOverlay.Count==0,"output modal hides projected route until returning to scene workspace");
        typeof(GameDirectorUiVM).GetProperty("OutputVisible").SetValue(vm,false,null);
        vm.RefreshRouteOverlay(p=>(float[])p.Clone(),800,600,1);
        Check(vm.RouteOverlay.Count==5 && vm.RouteOverlay.Count(p=>p.IsLine)==2 && vm.RouteOverlay.Count(p=>p.IsPoint)==3,"completed route renders connecting lines plus numbered points");
        Check(vm.RouteOverlay.Where(p=>p.IsPoint).Select(p=>p.Label).SequenceEqual(new[]{"1","2","3"}),"point labels preserve drawing order");
        Check(Math.Abs(vm.RouteOverlay[0].Width-200)<.01f && Math.Abs(vm.RouteOverlay[1].Rotation-90)<.01f,"projected line dimensions and native degree rotation follow path");
        var firstOverlay=vm.RouteOverlay[0]; vm.RefreshRouteOverlay(p=>(float[])p.Clone(),800,600,.5f);
        Check(ReferenceEquals(firstOverlay,vm.RouteOverlay[0]) && vm.RouteOverlay[0].Width==100 && vm.RouteOverlay[0].X==50,"UI scale transformed without rebuilding all route widgets");
        Check(vm.RouteOverlay.Where(p=>p.IsPoint).All(p=>p.Width==24 && p.Height==24),"numbered marker boxes use same UI units as native font at high DPI");
        vm.RefreshRouteOverlay(p=>new[]{p[0]-250,p[1],p[2]},400,400,1);
        Check(vm.RouteOverlay.Any(p=>p.IsLine) && vm.RouteOverlay.All(p=>p.X>=0 && p.Y>=0),"segments crossing viewport edge are clipped inside viewport");
        vm.RefreshRouteOverlay(p=>new[]{p[0],p[1],-1f},800,600,1); Check(vm.RouteOverlay.Count==0,"behind-camera route does not draw mirrored lines");
        vm.RefreshRouteOverlay(p=>(float[])p.Clone(),float.NaN,600,1); Check(vm.RouteOverlay.Count==0,"invalid viewport clears projected overlay");
        vm.ExecuteContinueRoute(); vm.AddGroundPoint(new float[]{500,300,10});
        Check(vm.DrawingRoute && vm.RoutePointCount==4,"continue appends to completed polyline instead of clearing it");
        vm.ExecuteCancelRoute(); vm.ExecuteSave();
        Check(!vm.DrawingRoute && vm.RoutePointCount==3 && session.Last.Points[2][0]==300,"cancel append restores prior completed route");
        vm.ExecuteDrawRoute(); vm.AddGroundPoint(new float[]{50,50,10}); vm.ExecuteCancelRoute();
        Check(vm.RoutePointCount==3,"cancel replacement restores previous route");
        SelectResource(vm,"原版路线：",1); vm.ExecuteDrawRoute(); vm.ExecuteCancelRoute(); vm.ExecuteSave();
        Check(session.Last.PathName=="path_hidden_1","cancel drawing restores selected native path identity");
        vm.ExecuteReset(); Check(vm.RoutePointCount==0 && vm.RouteOverlay.Count==0,"reset clears route geometry and HUD");
    }
    private static void PickerAndInput()
    {
        string entered=null; int close=0; var vm=new GameDirectorScenePickerVM(Enumerable.Range(0,300).Select(i=>"map_"+i).ToArray(),s=>entered=s,()=>close++);
        vm.ExecuteEnter(); Check(entered==null && vm.Status.Contains("请先"),"scene enter requires a selected row");
        string output = Path.Combine(Path.GetTempPath(), "BAR-ui-tests-" + Guid.NewGuid().ToString("N"));
        vm.OutputDirectory = output; vm.ExecuteConfirmOutput(); Check(!vm.OutputVisible && GameDirectorProjectStorage.OutputConfirmed,"verified writable output precedes scene selection"); Directory.Delete(output);
        Check(vm.Scenes.Count==48,"scene first page bounded"); vm.ExecuteNextPage(); Check(vm.Scenes[0].Detail=="map_48" && vm.Scenes[0].Name.StartsWith("其他场景") && !vm.Scenes[0].Name.Contains("map_48"),"scene next page separates technical identity from Chinese title");
        vm.Scenes[0].ExecuteSelect(); Check(vm.Scenes[0].IsSelected && vm.Scenes.Count(s=>s.IsSelected)==1,"selected scene highlights exactly one row");
        vm.Scenes[1].ExecuteSelect(); Check(!vm.Scenes[0].IsSelected && vm.Scenes[1].IsSelected,"scene selection moves highlight without relying on duplicate display titles");
        vm.FilterText="MAP_299"; Check(vm.Scenes.Count==1 && vm.Scenes[0].Detail=="map_299" && !vm.Scenes[0].IsSelected,"scene case-insensitive technical filter does not misidentify the current selection");
        vm.Scenes[0].ExecuteSelect(); vm.FilterText=""; vm.FilterText="MAP_299"; Check(vm.Scenes[0].IsSelected,"selected technical ID restores highlight when filtered rows are rebuilt");
        vm.FilterText="missing_text"; vm.ExecuteEnter(); Check(entered=="map_299","typing filter never becomes scene identifier"); vm.ExecuteClose(); Check(close==1,"scene own close callback");
        Check(GameDirectorUiInputPolicy.AllowsGroundInput(0.1f,.5f,false,false),"native hit testing owns sidebar placement exclusion");
        Check(GameDirectorUiInputPolicy.AllowsGroundInput(.35f,.5f,false,false),"old sidebar percentage does not exclude exposed scene");
        Check(GameDirectorUiInputPolicy.AllowsGroundInput(.8f,.5f,false,false),"scene viewport permits placement");
        Check(!GameDirectorUiInputPolicy.AllowsGroundInput(.8f,.5f,true,false),"dropdown overlay blocks placement");
        Check(!GameDirectorUiInputPolicy.AllowsGroundInput(.8f,.5f,false,true),"typing blocks placement");
        Check(!GameDirectorUiInputPolicy.AllowsGroundInput(float.NaN,.5f,false,false) && !GameDirectorUiInputPolicy.AllowsGroundInput(.8f,float.PositiveInfinity,false,false),"invalid input rejected");
        string confirmed = GameDirectorProjectStorage.VideoDirectory; vm.OutputDirectory = @"\\server\share"; vm.ExecuteConfirmOutput(); Check(GameDirectorProjectStorage.VideoDirectory == confirmed && vm.Status.StartsWith("视频目录无法使用"), "network output rejected before creating directory or changing confirmation");
        vm.OutputDirectory = Path.GetPathRoot(Path.GetTempPath()); vm.ExecuteConfirmOutput(); Check(GameDirectorProjectStorage.VideoDirectory == confirmed, "drive root does not become recording destination");
    }
    private static IEnumerable<XElement> BrushChain(string name, IDictionary<string, XElement> brushes)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (!string.IsNullOrEmpty(name))
        {
            XElement brush;
            Check(seen.Add(name) && brushes.TryGetValue(name, out brush), "native brush inheritance resolves " + name);
            brush = brushes[name];
            yield return brush;
            name = (string)brush.Attribute("BaseBrush");
        }
    }
    private static HashSet<string> RequestedSpriteCategories(string code)
    {
        return new HashSet<string>(System.Text.RegularExpressions.Regex.Matches(code,
            "\\b(?:LoadSpriteCategory|LoadRequiredCategory)\\s*\\(\\s*\"([^\"]+)\"")
            .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value), StringComparer.Ordinal);
    }
    private static void NativeMaterialContracts(XDocument doc, string native, string sourceRoot)
    {
        var brushes = Directory.EnumerateFiles(Path.Combine(native, "Brushes"), "*.xml", SearchOption.AllDirectories)
            .SelectMany(f => XDocument.Load(f).Descendants("Brush"))
            .GroupBy(b => (string)b.Attribute("Name"), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var spriteDoc = XDocument.Load(Path.Combine(native, "NativeSpriteData.xml"));
        var categories = new HashSet<string>(spriteDoc.Descendants("SpriteCategory")
            .Select(n => (string)n.Element("Name")), StringComparer.Ordinal);
        var requestedByOwner = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string owner in new[] { "GameDirectorMissionView.cs", "GameDirectorScreen.cs" })
        {
            var requested = RequestedSpriteCategories(File.ReadAllText(Path.Combine(sourceRoot, "Source", "Managed", owner)));
            Check(requested.Count > 0, "UI owner explicitly declares required native sprite categories: " + owner);
            // Validate requests themselves, not just categories reached by used sprites:
            // v0.8.7 requested nonexistent ui_std before LoadMovie and the native loader
            // dereferenced its missing category even though all used sprites were ui_group1.
            foreach (string category in requested)
                Check(categories.Contains(category), "every requested native sprite category exists: " + owner + "/" + category);
            requestedByOwner.Add(owner, requested);
        }
        var invalidRequests = RequestedSpriteCategories("UIResourceManager.LoadSpriteCategory(\"ui_group1\"); GameDirectorUiResources.LoadRequiredCategory(\"ui_std\");");
        Check(invalidRequests.SetEquals(new[] { "ui_group1", "ui_std" }) &&
            invalidRequests.Where(category => !categories.Contains(category)).SequenceEqual(new[] { "ui_std" }),
            "unused invalid category request is rejected independently of prefab sprite references");
        var sprites = spriteDoc.Descendants().Where(n => n.Name == "GenericSprite" || n.Name == "NineRegionSprite")
            .ToDictionary(n => (string)n.Element("Name"), StringComparer.Ordinal);
        var parts = spriteDoc.Descendants("SpritePart").ToDictionary(n => (string)n.Element("Name"), StringComparer.Ordinal);
        var usedSprites = new HashSet<string>(doc.Descendants().Attributes("Sprite").Select(a => a.Value), StringComparer.Ordinal);
        var fonts = new HashSet<string>(doc.Descendants().Attributes("Brush.Font").Select(a => a.Value), StringComparer.Ordinal);
        foreach (string brushName in doc.Descendants().Attributes("Brush").Select(a => a.Value).Distinct(StringComparer.Ordinal))
            foreach (XElement brush in BrushChain(brushName, brushes))
            {
                foreach (XAttribute sprite in brush.DescendantsAndSelf().Attributes().Where(a => a.Name == "Sprite" || a.Name == "OverlaySprite")) usedSprites.Add(sprite.Value);
                foreach (XAttribute font in brush.DescendantsAndSelf().Attributes("Font")) fonts.Add(font.Value);
            }
        foreach (string brushName in doc.Descendants("ButtonWidget").Attributes("Brush").Select(a => a.Value).Distinct(StringComparer.Ordinal))
        {
            Check(new[] { "Popup.Cancel.Button.NineGrid", "Popup.Done.Button.NineGrid", "OrderOfBattle.Hero.Card", "FaceGen.Generic.Button", "Popup.SelectionElement.Tuple" }.Contains(brushName), "bounded original native button brush " + brushName);
            foreach (XElement brush in BrushChain(brushName, brushes))
            {
                Check(brush.DescendantsAndSelf().Attributes().Where(a => a.Name.LocalName.StartsWith("Extend", StringComparison.Ordinal))
                    .All(a => float.Parse(a.Value, CultureInfo.InvariantCulture) == 0), "button layers and inherited states never extend beyond their logical cell " + (string)brush.Attribute("Name"));
                if (brushName == "FaceGen.Generic.Button" || brushName == "OrderOfBattle.Hero.Card" || brushName == "Popup.SelectionElement.Tuple")
                    Check(new[] { "Default", "Hovered", "Pressed", "Disabled", "Selected" }.All(state => brush.Descendants("Style").Any(n => (string)n.Attribute("Name") == state)),
                        "original button defines hover, press, selected and disabled states");
            }
        }
        foreach (string spriteName in usedSprites)
        {
            XElement sprite, part;
            Check(sprites.TryGetValue(spriteName, out sprite), "used original material resolves to a sprite " + spriteName);
            Check(parts.TryGetValue((string)sprite.Element("SpritePartName"), out part), "used original material resolves to an atlas part " + spriteName);
            string category = (string)part.Element("CategoryName");
            foreach (string owner in doc.Descendants().Any(e => (string)e.Attribute("Id") == "DirectorWorkspace")
                ? new[] { "GameDirectorMissionView.cs" } : new[] { "GameDirectorScreen.cs" })
            {
                Check(requestedByOwner[owner].Contains(category), "used original material category is explicitly loaded by " + owner + ": " + category + "/" + spriteName);
            }
        }
        XElement frame = sprites["frame_9"];
        Check(new[] { "LeftWidth", "RightWidth", "TopHeight", "BottomHeight" }.All(n => (int)frame.Element(n) == 27), "current original popup frame preserves 27-pixel border geometry");
        foreach (string font in fonts)
            Check(File.Exists(Path.Combine(_gameRoot, "GUI", "GauntletUI", "Fonts", font, font + ".fnt")), "original brush font metrics exist " + font);
        var chineseFont = XDocument.Load(Path.Combine(_gameRoot, "GUI", "GauntletUI", "Fonts", "simkai", "simkai.fnt"));
        var chineseGlyphs = new HashSet<int>(chineseFont.Descendants("char").Select(c => (int)c.Attribute("id")));
        Check("导演场景时间人物镜头录像目录".All(c => chineseGlyphs.Contains(c)), "original Chinese font contains representative director control glyphs");
        float fontSize = (float)chineseFont.Root.Element("info").Attribute("size");
        float lineHeight = (float)chineseFont.Root.Element("common").Attribute("lineHeight");
        foreach (XElement text in doc.Descendants("ScrollingTextWidget"))
        {
            float requested = (float)text.Attribute("Brush.FontSize");
            float available = (string)text.Attribute("HeightSizePolicy") == "Fixed" ? (float)text.Attribute("SuggestedHeight")
                : (float)text.Parent.Parent.Attribute("SuggestedHeight") - ((float?)text.Attribute("MarginTop") ?? 0) - ((float?)text.Attribute("MarginBottom") ?? 0);
            Check(available >= lineHeight * requested / fontSize, "single-line label has vertical room for original Chinese font metrics " + (string)text.Attribute("Text"));
        }
    }
    private static void XmlContracts(string sourceRoot)
    {
        string native=Path.Combine(_gameRoot,"Modules","Native","GUI");
        string gizmoController = File.ReadAllText(Path.Combine(sourceRoot, "Source", "Managed", "GameDirectorMissionView.Gizmo.cs"));
        MethodInfo colorConverter = Assembly.LoadFrom(Path.Combine(_gameRoot, "bin", "Win64_Shipping_Client", "TaleWorlds.GauntletUI.PrefabSystem.dll"))
            .GetType("TaleWorlds.GauntletUI.PrefabSystem.WidgetExtensions").GetMethod("ConvertObject", BindingFlags.NonPublic | BindingFlags.Static);
        var colorConstants = System.Text.RegularExpressions.Regex.Matches(gizmoController, "\"(#[0-9A-Fa-f]{8}|[0-9A-Fa-f]{8})\"").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().ToArray();
        Check(colorConstants.Length >= 4, "gizmo controller declares three axis colors and a hover color");
        foreach (string declaredColor in colorConstants)
        {
            Check(declaredColor.Length == 9 && declaredColor[0] == '#', "gizmo production color uses native #RRGGBBAA format: " + declaredColor);
            Check(colorConverter.Invoke(null, new object[] { null, declaredColor, typeof(TaleWorlds.Library.Color) }) is TaleWorlds.Library.Color,
                "installed native converter accepts production gizmo color " + declaredColor);
        }
        var brushNames=new HashSet<string>(Directory.EnumerateFiles(Path.Combine(native,"Brushes"),"*.xml",SearchOption.AllDirectories).SelectMany(f=>XDocument.Load(f).Descendants("Brush")).Select(b=>(string)b.Attribute("Name")),StringComparer.Ordinal);
        var spriteNames=new HashSet<string>(XDocument.Load(Path.Combine(native,"NativeSpriteData.xml")).Descendants("Name").Select(n=>n.Value),StringComparer.Ordinal);
        // Common engine sprites may live in shared GUI; Native prefabs already
        // reference them and they are validated against the shared SpriteData.
        string shared=Path.Combine(_gameRoot,"GUI","SpriteData.xml");
        if(File.Exists(shared)) foreach(var n in XDocument.Load(shared).Descendants("Name")) spriteNames.Add(n.Value);
        var widgets=Assembly.LoadFrom(Path.Combine(_gameRoot,"bin","Win64_Shipping_Client","TaleWorlds.GauntletUI.dll"));
        var nativeWidgets=Assembly.LoadFrom(Path.Combine(_gameRoot,"bin","Win64_Shipping_Client","TaleWorlds.MountAndBlade.GauntletUI.Widgets.dll"));
        var extraWidgets=Assembly.LoadFrom(Path.Combine(_gameRoot,"bin","Win64_Shipping_Client","TaleWorlds.GauntletUI.ExtraWidgets.dll"));
        foreach(string file in new[]{"BARGameDirector.xml","BARScenePicker.xml"})
        {
            var doc=XDocument.Load(Path.Combine(sourceRoot,"Source","GUI","Prefabs",file));
            NativeMaterialContracts(doc, native, sourceRoot);
            foreach(var node in doc.Descendants())
            {
                Type context = file == "BARScenePicker.xml" ? typeof(GameDirectorScenePickerVM) : typeof(GameDirectorUiVM);
                var template = node.Ancestors("ItemTemplate").FirstOrDefault();
                if(template != null) {
                    string source = (string)template.Parent.Attribute("DataSource");
                    var list = context.GetProperty(source.Trim('{', '}'));
                    Check(list != null && list.PropertyType.IsGenericType, "item template binds a typed list " + source);
                    context = list.PropertyType.GetGenericArguments().Single();
                }
                Type datasourceOwner = context;
                if ((string)node.Attribute("DataSource") == "{CharacterPreview}") context = typeof(TaleWorlds.Core.ViewModelCollection.CharacterViewModel);
                if (node.Name == "HintWidget")
                {
                    string property = ((string)node.Attribute("DataSource") ?? "").Trim('{','}');
                    PropertyInfo hint = datasourceOwner.GetProperty(property);
                    Check(hint != null && hint.PropertyType == typeof(TaleWorlds.Core.ViewModelCollection.Information.HintViewModel), "toolbar native hint view model " + property);
                    context = typeof(TaleWorlds.Core.ViewModelCollection.Information.HintViewModel);
                }
                foreach(var binding in node.Attributes().Where(a => a.Value.StartsWith("@",StringComparison.Ordinal)))
                    Check(context.GetProperty(binding.Value.Substring(1),BindingFlags.Instance|BindingFlags.Public)!=null,"actual VM binding " + context.Name + "." + binding.Value);
                foreach (var command in node.Attributes().Where(a => a.Name.LocalName.StartsWith("Command.", StringComparison.Ordinal)))
                    Check(context.GetMethod(command.Value,BindingFlags.Instance|BindingFlags.Public)!=null,"actual VM callback " + context.Name + "." + command.Value);
                var data = node.Attribute("DataSource");
                if(data != null && data.Value != "{CharacterPreview}" && data.Value.StartsWith("{",StringComparison.Ordinal)) Check(datasourceOwner.GetProperty(data.Value.Trim('{','}'),BindingFlags.Instance|BindingFlags.Public)!=null,"actual list datasource " + data.Value);
                string tag=node.Name.LocalName; if(new[]{"Prefab","Window","Children","ItemTemplate"}.Contains(tag)) continue;
                var type=widgets.GetType("TaleWorlds.GauntletUI.BaseTypes."+tag,false) ?? extraWidgets.GetType("TaleWorlds.GauntletUI.ExtraWidgets."+tag,false) ?? nativeWidgets.GetType("TaleWorlds.MountAndBlade.GauntletUI.Widgets."+tag,false); Check(type!=null,"current native widget type "+tag);
                foreach(var attr in node.Attributes())
                {
                    string name=attr.Name.LocalName; if(name=="DataSource" || name.StartsWith("Command.") || name=="StackLayout.LayoutMethod") continue;
                    if(name.StartsWith("Brush.")) continue;
                    Check(type.GetProperty(name,BindingFlags.Instance|BindingFlags.Public)!=null,"native widget property "+tag+"."+name);
                    if(name=="Brush") Check(brushNames.Contains(attr.Value),"native brush "+attr.Value);
                    if(name=="Sprite") Check(spriteNames.Contains(attr.Value),"native sprite "+attr.Value);
                }
            }
            Check(doc.Descendants("ScrollablePanel").Any(),"scrollable body "+file);
            foreach(var scroll in doc.Descendants("ScrollablePanel"))
            {
                Check(scroll.Descendants().Any(n=>(string)n.Attribute("Id")=="ClipRect"),"clip panel exists");
                Check(scroll.Descendants().Any(n=>(string)n.Attribute("Id")=="InnerPanel"),"inner scroll panel exists");
            }
        }
        string missionView=File.ReadAllText(Path.Combine(sourceRoot,"Source","Managed","GameDirectorMissionView.cs"));
        Check(!missionView.Contains("EndMission(") && !missionView.Contains("PopScreen("),"attached view never ends or pops mission");
        Check(missionView.Contains("_runtime.SuspendDirector(MissionScreen)") && missionView.Contains("MissionScreen.RemoveLayer(layer)"),"close restores owned runtime and removes only own layer");
        Check(missionView.Contains("bool overUi = IsMouseOverDirectorUi(mouse)") && missionView.Contains("!overUi") && missionView.Contains("GameDirectorUiInputPolicy.BlocksSceneInput(_movie.Movie.RootWidget"),"scaled movie widget tree with ancestor clipping blocks only visible controls");
        Check(!missionView.Contains("BlocksSceneInput(_layer.UIContext.EventManager.Root"),"full-screen engine event host is excluded from scene hit testing");
        Check(!missionView.Contains("_runtime.Tick("),"view never advances mission logic");
        var sceneGate = System.Text.RegularExpressions.Regex.Matches(missionView, @"if\s*\(([^)]*scenePointerHandled[^)]*)\)\s*\{")
            .Cast<System.Text.RegularExpressions.Match>().Single(m => m.Groups[1].Value.Contains("inputFree") && m.Groups[1].Value.Contains("leftPressed"));
        string[] sceneGuards = System.Text.RegularExpressions.Regex.Split(sceneGate.Groups[1].Value.Trim(), @"\s*&&\s*");
        int uiTickAt = missionView.IndexOf("_vm.Tick(dt);", StringComparison.Ordinal);
        int consumeAt = missionView.IndexOf("bool scenePointerHandled = _vm.ConsumeScenePointerHandled();", StringComparison.Ordinal);
        int gizmoAt = missionView.IndexOf("bool gizmoConsumed = HandleGizmoInput(", StringComparison.Ordinal);
        int groundClickAt = missionView.IndexOf("_runtime.TryGroundClick(MissionScreen, mouse)", StringComparison.Ordinal);
        Check(uiTickAt >= 0 && consumeAt > uiTickAt && gizmoAt > consumeAt && sceneGate.Index > gizmoAt && groundClickAt > sceneGate.Index
            && new[] { "leftPressed", "inputFree", "insideScene", "!rightDown", "!middleDown", "!alt", "!scenePointerHandled", "!gizmoConsumed", "!GizmoInputCaptured" }.All(sceneGuards.Contains)
            && missionView.Contains("bool inputFree = !viewportBlocked && !editingText && !overUi")
            && missionView.Contains("bool viewportBlocked = modal || _vm.EditorMenuVisible || dismissedMenu || _runtime.IsStudioCameraPreviewActive"),
            "scene LMB handles current UI transition and gizmo capture first, then gates placement and picking on every blocker");
        Check(missionView.Contains("(film || IsInsideSceneViewport(mouse))") && missionView.Contains("_cameraDragging = !GizmoInputCaptured &&")
            && sceneGuards.Contains("!film") && missionView.Contains("HandleGizmoInput(mouse, insideScene, overUi, viewportBlocked || film, editingText")
            && missionView.Contains("if (!film && !viewportBlocked && !editingText"),
            "native scene viewport bounds own new captures and active gizmo capture excludes free-camera movement");
        Check(missionView.Contains("bool rightPressed = RawInput.IsKeyPressed(InputKey.RightMouseButton)")
            && missionView.Contains("CaptureCamera(_cameraDragging, rightDown, rightPressed, viewportBlocked, editingText, insideScene, overUi)"),
            "camera gesture begins on a fresh RMB press and honors menu and preview ownership");
        Check(missionView.Contains("widget.GlobalPosition") && missionView.Contains("origin.X + widget.Size.X")
            && gizmoController.Contains("ReadUiHitState(widget)") && !gizmoController.Contains("widget.Bottom"),
            "nested hit testing and the gizmo viewport share absolute native coordinates");
        Check(missionView.Contains("if (_runtime.TryGroundClick(MissionScreen, mouse)) _vm.RefreshSelection()"),
            "world picks synchronize the selected actor before a following hotkey");
        string screen=File.ReadAllText(Path.Combine(sourceRoot,"Source","Managed","GameDirectorScreen.cs"));
        Check(!screen.Contains("ScreenManager.PushScreen(") && !screen.Contains("ScreenManager.PopScreen(") && screen.Contains("_host.AddLayer(_layer)") && screen.Contains("_host.RemoveLayer(layer)"),"scene picker owns only a modal layer and preserves original main-menu screen");
        Check(screen.Contains("GameDirectorEntry.StartStandaloneScene(_vm.SelectedOptions, Close)") && screen.Contains("_vm.Status = problem") && screen.Contains("ScreenManager.TopScreen != _host"),"scene enter keeps picker until validation passes and reports failures on its active host");
    }
    private static void StudioFlows()
    {
        var session = new Session();
        session.State.IsStandaloneScenario = true; session.State.ScenarioPayload = GameDirectorProjectStorage.Serialize(new GameDirectorScenarioOptions { SceneName = "battle_terrain_test", Kind = "battle" });
        var vm = new GameDirectorUiVM(session, null);
        Check(vm.IsBattleScene && vm.Controls.Any(c => c.Name.StartsWith("进攻方兵种：")), "battle resources appear after native scenario publication");
        vm.ExecuteAddCamera(); Check(session.Last.Op == "studio_camera_add", "camera editor serializes runtime payload type");
        var camera = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        Check(camera.Position == null && camera.Target == null && camera.Width == 1280 && camera.Height == 720 && camera.Trigger == "on_start", "new camera captures current view with bounded default recording");
        int before = session.Commands.Count; vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value = "NaN"; vm.ExecuteAddCamera(); Check(session.Commands.Count == before, "invalid numeric camera input does not enqueue");
        vm.CameraFields.First(f => f.Label.StartsWith("帧率")).Value = "30";
        vm.StudioControls.First(c => c.Name.StartsWith("录像镜头：")).ExecuteSelect(); vm.ExecuteBindCameraActor(); vm.ExecuteAddCamera(); camera = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        Check(camera.Mode == "third" && camera.ActorId == 1, "third-person recording binds selected existing actor");
        SelectResource(vm, "进攻方兵种：", 1); vm.ExecuteAddAttacker(); SelectResource(vm, "防守方兵种：", 0); vm.ExecuteAddDefender();
        vm.BattleFields.First(f => f.Label.StartsWith("进攻方位置")).Value = "1,2,3"; vm.BattleFields.First(f => f.Label.StartsWith("防守方位置")).Value = "8,9,3";
        vm.ExecuteConfigureBattle(); var battle = GameDirectorProjectStorage.Deserialize<GameDirectorScenarioOptions>(session.Last.StudioPayload);
        Check(battle.Attacker.Troops[0].CharacterId == "character_hidden_1" && battle.Defender.Troops[0].CharacterId == "character_hidden_0", "troop dropdown keeps exact internal identities");
        Check(battle.Attacker.Troops[0].Count == 20 && battle.Defender.Position[0] == 8, "count and unrestricted position travel through DTO");
        vm.ExecuteDeployDefender(); Check(session.Last.Op == "studio_placement" && session.Last.CameraMode == "defend", "ground deployment stages one side without spawning immediately");
        battle.Defender.Position = new float[] { 18, 19, 3 }; session.State.ScenarioPayload = GameDirectorProjectStorage.Serialize(battle); vm.Tick(.5f);
        Check(vm.BattleFields.First(f => f.Label.StartsWith("防守方位置")).Value == "18,19,3", "clicked deployment coordinates publish back into editor");
        vm.BattleFields.First(f => f.Label.StartsWith("防守方位置")).Value = "25,25,3"; vm.Tick(.5f);
        Check(vm.BattleFields.First(f => f.Label.StartsWith("防守方位置")).Value == "25,25,3", "unchanged published position cannot clobber local draft");
        vm.ExecuteDrawRoute(); vm.AddGroundPoint(new float[] {1,2,3}); vm.AddGroundPoint(new float[] {4,5,3}); vm.FinishDrawing(); vm.ExecuteAddWalkingStep(); vm.ExecuteArmRoute();
        Check(session.Last.Op == "studio_route_prepare" && session.Last.ActorId == 1 && GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload).Trigger == "proximity", "route trigger and route snapshot validate atomically in one command");
        before = session.Commands.Count; vm.ExecuteArmAll(); vm.ExecuteRecordManual();
        Check(session.Commands.Count == before && vm.NoStudioCameras && !vm.HasSelectedCamera, "empty recording target cannot dispatch an ID zero command");
        session.State.CameraPayload = GameDirectorProjectStorage.Serialize(new[] {
            new GameDirectorCameraDefinition { Id = 7, Name = "镜头甲", ActorId = 1 },
            new GameDirectorCameraDefinition { Id = 9, Name = "镜头乙", ActorId = 2 } });
        vm.Tick(.5f); vm.ExecuteObjectsTab(); before = session.Commands.Count; vm.StudioCameras[0].ExecuteSelect();
        Check(vm.CameraPage && vm.EditorInspectorTab && vm.EditorObjectsTab && vm.LeftDockVisible && session.Commands.Count == before,
            "camera selected from object outliner opens camera inspector and preserves the visible outliner without mission mutation");
        vm.ExecuteArmAll(); Check(session.Last.Op == "studio_arm_all" && session.Last.CameraId == 7, "plan starts only the selected camera");
        vm.ExecuteStopAll(); Check(session.Last.Op == "studio_stop_all", "recording can be stopped");
        vm.ExecuteRemoveCamera(); Check(session.Last.CameraId == 7 && session.Last.Op == "studio_camera_remove", "camera selection routes exact ID");
        vm.ExecuteRecordingPage(); before = session.Commands.Count; vm.StudioCameras[1].ExecuteSelect();
        Check(vm.RecordingPage && !vm.CameraPage && vm.EditorInspectorTab && session.Commands.Count == before,
            "camera selected in recording inspector preserves recording context");
        vm.ExecuteRemoveCamera(); Check(session.Last.CameraId == 9 && session.Last.Op == "studio_camera_remove", "recording camera switch preserves second exact camera identity");
        session.State.RecordingActive = true; vm.Tick(.5f); vm.ExecuteChangeOutput(); before = session.Commands.Count; string oldRoot = GameDirectorProjectStorage.VideoDirectory; vm.ExecuteConfirmOutput();
        Check(session.Commands.Count == before && GameDirectorProjectStorage.VideoDirectory == oldRoot && vm.OutputVisible, "active recording blocks output-directory mutation");
        var scenePicker = new GameDirectorScenePickerVM(new[] {"battle_terrain_a", "town_center_a"}, null, null);
        Check(scenePicker.Scenes.Count == 1 && scenePicker.Scenes[0].Detail=="town_center_a" && scenePicker.Scenes[0].Name.Contains("城镇"), "nonbattle chooser displays Chinese town category with a separate technical ID");
        scenePicker.FilterText = "城镇"; Check(scenePicker.Scenes.Count == 1, "scene picker supports Chinese category search");
        scenePicker.FilterText = ""; scenePicker.ExecuteBattleScenes(); Check(scenePicker.Scenes.Count == 1 && scenePicker.Scenes[0].Detail=="battle_terrain_a" && scenePicker.Scenes[0].Name.StartsWith("野外战场"), "battle chooser isolates Chinese battlefield catalog");
        scenePicker.FilterText = "野外战场"; Check(scenePicker.Scenes.Count == 1, "battle picker supports Chinese search");
        var campaign = new Session(); campaign.State.ScenarioPayload = GameDirectorProjectStorage.Serialize(new GameDirectorScenarioOptions {SceneName="town_center_a",Kind="town",AmbientNpcs=false,AmbientNpcCount=0}); var campaignVm=new GameDirectorUiVM(campaign,null);
        Check(!campaignVm.IsStandaloneScenario && !campaignVm.StudioControls.Any(c=>c.Name.StartsWith("城镇攻城：")) && !campaignVm.SceneFields.Any(f=>f.Label.StartsWith("独立城镇")), "campaign entry does not offer standalone geometry or NPC generation controls");
        campaignVm.StudioControls.First().ExecuteSelect(); Check(campaignVm.StudioControls.First().Name.Contains("随原游戏"), "unknown campaign season is not presented as a confirmed summer or editable value");
    }
    private static void WorkspaceFlows()
    {
        var blank = new Session(); blank.State.Actors = new GameDirectorActorInfo[0]; blank.State.SelectedActorId = 0;
        var empty = new GameDirectorUiVM(blank, null);
        Check(!empty.EditorOutlinerVisible && empty.ShowResourceShortcut && !empty.HasOutlinerItems &&
            !empty.CanAddAnotherActor && !empty.HasSceneActor && !empty.HasManualCameras,
            "empty editor lets the viewport grow and still exposes the resource library");
        empty.ExecuteResourcesTab();
        Check(empty.EditorResourcesTab && empty.EditorOutlinerVisible && !empty.ShowResourceShortcut, "library opens even without scene items");
        empty.ExecuteObjectsTab();
        blank.State.Actors = new[] {new GameDirectorActorInfo {Id = 8, Name = "甲"}};
        empty.Tick(.5f);
        Check(empty.HasOutlinerItems && empty.EditorOutlinerVisible && empty.HasScenePeople && !empty.HasManualCameras &&
            empty.CanAddAnotherActor, "first actor restores only the populated list");
        empty.ExecuteRoutePage(); empty.ExecuteWorkflowNext(); empty.Choices.Single().ExecuteSelect();
        blank.State.SelectedActorId = 8; empty.Tick(.5f);
        Check(empty.RoutePage && !empty.CanDrawActorPath && empty.StandardWorkflowAction && !empty.FinishRouteIsNext,
            "route selection stays in context and the start action has no duplicate");
        empty.ExecuteWorkflowNext();
        empty.AddGroundPoint(new[] { 0f, 0f, 1f }); empty.AddGroundPoint(new[] { 3f, 4f, 1f });
        Check(empty.FinishRouteIsNext && !empty.StandardWorkflowAction && !empty.CanDrawActorPath,
            "only one route completion action is visible");
        empty.ExecuteWorkflowNext();
        Check(empty.CanContinueActorPath && !empty.CanAppendWalk && empty.HasWorkflowAction, "first walking step appears once as next action");
        empty.ExecuteWorkflowNext();
        Check(empty.CanPlayRoute && empty.CanAppendWalk && !empty.RouteDetailsOpen && !empty.RoutePlanOpen, "after adding a step the route may play without exposing advanced plans");
        empty.ExecuteToggleRouteDetails(); empty.ExecuteToggleRoutePlan(); empty.ExecuteCameraPage(); empty.ExecuteRoutePage();
        Check(empty.RouteDetailsOpen && empty.RoutePlanOpen && empty.Steps.Count == 1, "returning to route tools keeps advanced settings and clip draft");
        var session = new Session(); session.State.SelectedActorId = 0; var vm = new GameDirectorUiVM(session, null);
        Func<int> selected = () => new[] { vm.ScenePage, vm.CharacterPage, vm.BattlePage, vm.CameraPage, vm.RoutePage, vm.RecordingPage }.Count(x => x);
        Func<int> tabs = () => new[] { vm.EditorObjectsTab, vm.EditorResourcesTab }.Count(x => x);
        Func<int> menus = () => new[] { vm.FileMenuVisible, vm.WindowMenuVisible }.Count(x => x);
        Check(selected() == 1 && vm.CharacterPage && vm.EditorObjectsTab && tabs() == 1 && vm.EditorInspectorTab && vm.EditorSidebarVisible,
            "editor opens object outliner alongside the character inspector ready for actor placement");
        Check(vm.LeftDockVisible && !vm.BottomDockVisible && vm.RightDockVisible, "editor shows independent left outliner and right properties beside the scene");
        vm.ExecuteAddStationaryStep(); int commands = session.Commands.Count;
        Action[] categories = { vm.ExecuteCharacterPage, vm.ExecuteBattlePage, vm.ExecuteCameraPage, vm.ExecuteRoutePage, vm.ExecuteRecordingPage, vm.ExecuteScenePage };
        for (int i = 0; i < categories.Length; i++)
        {
            vm.ExecuteToggleSidebar(); categories[i]();
            Check(selected() == 1 && vm.EditorInspectorTab && tabs() == 1 && vm.EditorSidebarVisible && vm.LeftDockVisible && vm.EditorObjectsTab, "category opens inspector without replacing object outliner " + i);
            categories[i](); Check(selected() == 1 && vm.EditorSidebarVisible, "reselecting category never hides its inspector " + i);
            Check(vm.Steps.Count == 1 && session.Commands.Count == commands, "inspector navigation preserves draft and never mutates mission");
        }
        vm.ExecuteResourcesTab(); Check(vm.EditorResourcesTab && tabs() == 1 && vm.EditorInspectorTab && vm.ScenePage && vm.RightDockVisible, "resource shelf replaces only the left outliner content");
        vm.ExecuteObjectsTab(); Check(vm.EditorObjectsTab && tabs() == 1 && vm.EditorInspectorTab && vm.ScenePage, "object tab restores the left list without losing properties");
        vm.ExecuteInspectorTab(); Check(vm.EditorInspectorTab && vm.ScenePage && tabs() == 1 && vm.EditorObjectsTab, "opening properties preserves the object list and previous category");
        vm.ExecuteToggleOutliner(); Check(!vm.LeftDockVisible && vm.RightDockVisible && vm.ScenePage, "hiding object list preserves the current inspector");
        vm.ExecuteCharacterPage(); Check(!vm.LeftDockVisible && vm.RightDockVisible && vm.CharacterPage, "inspector navigation does not reopen a deliberately hidden object list");
        vm.ExecuteResourcesTab(); Check(vm.LeftDockVisible && vm.EditorResourcesTab && vm.CharacterPage && vm.RightDockVisible, "opening resources restores only the left column and keeps selected properties");
        vm.ExecuteToggleSidebar(); vm.ExecuteObjectsTab();
        Check(vm.LeftDockVisible && vm.EditorObjectsTab && !vm.RightDockVisible, "switching left content does not reopen deliberately hidden properties");
        vm.ExecuteInspectorTab(); Check(vm.RightDockVisible && vm.CharacterPage && vm.EditorObjectsTab, "reopening properties restores its category beside the object list");
        Action[] menuActions = { vm.ExecuteFileMenu, vm.ExecuteWindowMenu };
        foreach (Action menu in menuActions)
        {
            menu(); Check(menus() == 1 && vm.EditorMenuVisible, "only requested top dropdown opens");
            menu(); Check(menus() == 0 && !vm.EditorMenuVisible, "reselecting top menu closes dropdown");
        }
        foreach (Action menu in menuActions) { menu(); Check(menus() == 1, "switching dropdown replaces prior menu"); }
        vm.ExecuteCharacterPage(); Check(menus() == 0, "selecting inspector action dismisses dropdown");
        vm.ExecuteFileMenu(); vm.ExecuteToggleSidebar();
        Check(!vm.EditorSidebarVisible && !vm.RightDockVisible && vm.LeftDockVisible && menus() == 0, "hiding properties releases right layout while preserving the left outliner");
        vm.ExecuteWindowMenu(); vm.ExecuteRestoreWindows();
        Check(vm.EditorSidebarVisible && vm.EditorObjectsTab && vm.LeftDockVisible && selected() == 1 && vm.CharacterPage && menus() == 0,
            "restoring layout preserves the active task and its draft");
        Check(vm.SceneActors.Count == session.State.Actors.Length, "scene actor outliner publishes all current actors");
        session.State.SelectedActorId = 1; session.State.SelectedActorRevision++;
        vm.Tick(.5f); vm.ExecuteRoutePage(); vm.ExecuteToggleSidebar();
        session.State.SelectedActorRevision++; vm.Tick(.5f);
        Check(vm.CharacterPage && vm.EditorInspectorTab && vm.EditorSidebarVisible && vm.SelectedSceneActorSummary.Contains("人物甲"), "reselecting the same actor reopens inspector and shows its identity");
        vm.ExecuteRoutePage(); session.State.SelectedActorRevision++; vm.Tick(.5f);
        Check(vm.RoutePage && vm.HasSceneActor, "picking the subject keeps the active route in view");
        vm.ExecuteToggleRoutePlan(); vm.ExecuteCharacterPage(); vm.ExecuteTogglePreciseTransform();
        vm.ExecuteRestoreWindows(); vm.ExecuteRoutePage();
        Check(vm.RoutePlanOpen && vm.PreciseTransformOpen && vm.Steps.Count == 1, "navigation preserves expanded settings and route edits");
        session.State.TimeScale = 0; vm.Tick(.5f);
        Check(vm.ScenePaused && !vm.ScenePlaying, "paused scene offers resume");
        session.State.TimeScale = 1; vm.Tick(.5f);
        Check(!vm.ScenePaused && vm.ScenePlaying, "playing scene offers pause");
        vm.ExecuteCameraPage(); vm.Tick(.5f);
        Check(vm.CameraPage, "unchanged actor selection does not steal focus from the camera inspector");
        Check(vm.ActorControls.Count == 2 && vm.RouteControls.Count == 4 && vm.CameraControls.Count == 1 && vm.AudioControls.Count == 1,
            "resource selectors belong to appropriate inspectors");
        Check(vm.ShotFields.Count == 4 && vm.CameraPathFields.Count == 1 && vm.RecordingFields.Count == 3 && vm.ShotFields.Intersect(vm.RecordingFields).Count() == 0,
            "camera transform and recording settings are separated");
        vm.ExecuteOpenCharacterComposer(); Check(vm.CharacterComposerVisible && vm.WorkspaceVisible && !vm.WorkspaceEnabled && vm.CharacterTemplateStep, "character setup preserves the workspace behind a blocking template dialog");
        vm.ExecuteCharacterAppearanceStep(); Check(vm.CharacterAppearanceStep && !vm.CharacterTemplateStep && !vm.CharacterEquipmentStep, "dedicated appearance stage");
        vm.ExecuteCharacterEquipmentStep(); Check(vm.CharacterEquipmentStep && vm.CharacterEquipmentControls.Count == 9, "dedicated equipment stage has nine explicit slots");
        vm.ExecuteCharacterChooseTemplate(); Check(vm.PickerVisible && vm.WorkspaceVisible && !vm.WorkspaceEnabled, "resource modal blocks the retained workspace");
        vm.ExecuteClosePicker(); Check(vm.CharacterComposerVisible && !vm.WorkspaceEnabled, "closing nested template picker keeps the workspace blocked by character setup");
        vm.ExecuteCloseCharacterComposer(); Check(!vm.CharacterComposerVisible && vm.WorkspaceEnabled && vm.Steps.Count == 1, "closing composer restores interaction and preserves route draft");
        vm.ExecuteChangeOutput(); Check(vm.OutputVisible && vm.WorkspaceVisible && !vm.WorkspaceEnabled, "output modal blocks the retained workspace");
        string entered = null;
        var filmPicker = new GameDirectorScenePickerVM(new[] { "sturgia_castle_siege_001", "village_a" }, name => entered=name, null);
        filmPicker.FilterText = "unrelated"; filmPicker.ExecuteSeaRaid();
        Check(filmPicker.HasFilmPreset && filmPicker.SeaRaidSelected && filmPicker.CastleFilter &&
            filmPicker.SelectedOptions.WallLevel == 1 && filmPicker.SelectedOptions.IsSiege && filmPicker.Scenes.Single().IsSelected &&
            filmPicker.PresetSummary.Contains("破损") && filmPicker.PresetSummary.Contains("30 秒"), "built-in film selects the actual first-level castle, breach and duration: " + filmPicker.Status);
        filmPicker.Scenes.Single().ExecuteSelect();
        Check(filmPicker.HasFilmPreset && filmPicker.SelectedOptions.WallLevel == 1, "clicking the already selected castle keeps the take");
        filmPicker.ExecuteEnter();
        Check(entered == "sturgia_castle_siege_001", "film enters only its own active scene after confirmation");
        var filmSession = new Session();
        filmSession.State.IsStandaloneScenario = true;
        filmSession.State.ScenarioPayload = GameDirectorProjectStorage.Serialize(filmPicker.SelectedOptions);
        filmSession.State.FilmProgress = "准备中";
        var filmVm = new GameDirectorUiVM(filmSession,null);
        Check(filmVm.HasFilmPreset && filmVm.RecordingPage && !filmVm.CanRecordFilm && filmVm.FilmDescription.Contains("破损"),
            "film opens recording page with entry disabled during staging");
        Check(filmVm.FilmWorkspaceVisible && !filmVm.EditorWorkspaceVisible && !filmVm.EditorOutlinerVisible &&
            !filmVm.EditorSidebarVisible && !filmVm.FilmNeedsReset && !filmVm.HasFilmNote,
            "preset staging uses a dedicated workspace with no manual editor or inactive action button");
        Check(filmVm.FilmShots.Select(a => a.TimeRange).SequenceEqual(new[] { "0–7 秒", "7–15 秒", "15–30 秒" }) &&
            filmVm.FilmShots[0].ShotName.Contains("远景") && filmVm.FilmShots[1].ShotName.Contains("跟拍") &&
            filmVm.FilmShots[2].ShotName.Contains("交战") && filmVm.FilmSchedule.Contains("8 秒") &&
            filmVm.FilmDescription.Contains("海寇 16 人") && filmVm.FilmDescription.Contains("斯特吉亚守军 16 人"),
            "storyboard uses actual shot timings, cast and charge cue from the selected preset");
        filmVm.ExecuteRecordFilm();
        Check(!filmSession.Commands.Any(c => c.Op=="studio_record_film"), "early request cannot start capture");
        filmSession.State.FilmReady=true;filmSession.State.FilmProgress="可以录制";filmVm.Tick(.5f);filmVm.ExecuteRecordFilm();
        Check(filmVm.CanRecordFilm && filmVm.RecordFilmCaption=="录制 30 秒" && filmSession.Commands.Last().Op=="studio_record_film",
            "one action submits the complete take when ready");
        filmSession.State.RecordingActive=true;filmVm.Tick(.5f);
        int sent=filmSession.Commands.Count;filmVm.ExecuteRecordFilm();filmVm.ExecuteStageFilm();
        Check(filmSession.Commands.Count==sent, "cannot reset the formation or start another film while capturing");
        filmVm.ExecuteFreeEditor(); filmVm.ExecuteManualRecording();
        Check(filmVm.FilmWorkspaceVisible && !filmVm.FilmCanEdit && !filmVm.FilmNeedsReset && !filmVm.CanRecordFilm,
            "recording isolates the preset from manual changes");
        filmSession.State.RecordingActive = false; filmSession.State.FilmReady = false;
        filmSession.State.FilmPhase = "encoding"; filmVm.Tick(.5f);
        Check(!filmVm.FilmCanEdit && !filmVm.FilmNeedsReset && !filmVm.CanRecordFilm, "encoding has no conflicting reset or click-to-record");
        filmSession.State.FilmPhase = "complete";
        filmSession.State.FilmProgress = "有声 MP4 已保存。 BAR_123456 实采 23.6 帧/秒 补帧 191";
        filmSession.State.FilmResultNote = "本次未检测到双方接触，请重新布阵后再拍。";
        filmVm.Tick(.5f);
        Check(!filmVm.CanRecordFilm && filmVm.FilmNeedsReset && filmVm.FilmHeadline.Contains("有声") &&
            filmVm.HasFilmNote && filmVm.FilmNote == filmSession.State.FilmResultNote &&
            !(filmVm.FilmProgress + filmVm.FilmHeadline + filmVm.FilmNote).Contains("BAR_") &&
            !(filmVm.FilmProgress + filmVm.FilmHeadline + filmVm.FilmNote).Contains("补帧"),
            "film result names the outcome and next action without diagnostics or random file IDs");
        filmVm.ExecuteRecordFilm(); Check(filmSession.Commands.Count == sent, "completed film must be reset first");
        filmVm.ExecuteStageFilm(); Check(filmSession.Last.Op == "studio_stage_film", "completed take offers exactly the restage command");
        filmSession.State.FilmPhase = "ready"; filmSession.State.FilmReady = true; filmSession.State.FilmResultNote = "";
        filmVm.Tick(.5f);
        Check(filmVm.CanRecordFilm && !filmVm.FilmNeedsReset && !filmVm.HasFilmNote, "restaging clears the old take and enables recording");
        filmVm.ExecuteManualRecording();
        Check(!filmVm.FilmWorkspaceVisible && filmVm.EditorWorkspaceVisible && filmVm.CameraPage &&
            filmVm.EditorSidebarVisible, "manual recording without hand-built cameras leads to the camera tool");
        filmVm.ExecuteToggleCameraDetails(); filmVm.ShotFields[0].Value = "手动机位草稿";
        filmVm.ExecutePresetWorkspace(); Check(filmVm.FilmWorkspaceVisible && filmVm.FilmShots.Count == 3, "return to preset does not duplicate storyboard rows");
        filmVm.ExecuteFreeEditor(); Check(filmVm.CameraPage && filmVm.CameraDetailsOpen && filmVm.ShotFields[0].Value == "手动机位草稿",
            "switching workspaces restores the last manual tool, disclosure and draft");
        filmVm.ExecutePresetWorkspace(); filmSession.State.FilmPhase = "error"; filmSession.State.FilmProgress = "短片录制失败。音频中断";
        filmVm.Tick(.5f);
        Check(filmVm.CanRecordFilm && !filmVm.FilmNeedsReset && filmVm.FilmNote == "音频中断",
            "a recoverable error offers direct retry with the original reason");
        filmPicker.SelectPreset(GameDirectorFilmPreset.SeaRaid(),false);
        Check(filmPicker.HasFilmPreset && !filmPicker.SeaRaidSelected,"an imported take remains distinct from the embedded shortcut");
        filmPicker.ExecuteClearFilmPreset();
        Check(!filmPicker.HasFilmPreset && !filmPicker.SelectedOptions.IsSiege && filmPicker.SelectedOptions.WallLevel==0,
            "clearing the preset leaves ordinary scene settings intact");
        filmPicker.ExecuteSeaRaid();filmPicker.ExecuteVillageScenes();
        Check(!filmPicker.HasFilmPreset && filmPicker.Scenes.Count==1,"switching category clears the preset and its wall state");
        var scenes = new GameDirectorScenePickerVM(new[] { "battle_terrain_a", "town_center_a", "castle_a", "village_a", "test_scene" }, null, null);
        scenes.ExecuteOtherScenes();scenes.Scenes[0].ExecuteSelect();scenes.ExecuteSeaRaid();
        Check(!scenes.HasFilmPreset && scenes.SelectedOptions.SceneName=="test_scene" && scenes.Status.Contains("sturgia_castle_siege_001"),
            "a missing active scene reports its ID and preserves the old selection");
        Check(!scenes.OutputVisible && scenes.BrowserVisible, "confirmed destination is reused when reopening scene picker");
        scenes.ExecuteTownScenes(); Check(scenes.TownFilter && scenes.Scenes.Count == 1 && scenes.Scenes[0].Detail == "town_center_a", "town category dispatch");
        scenes.ExecuteCastleScenes(); Check(scenes.CastleFilter && scenes.Scenes.Count == 1 && scenes.Scenes[0].Detail == "castle_a", "castle category dispatch");
        scenes.Scenes[0].ExecuteSelect();
        Check(scenes.SelectedSceneHasWalls && scenes.SelectedSceneDetail == "castle_a", "selected castle exposes its own wall settings");
        scenes.ExecuteWallLevel(); scenes.ExecuteToggleSiege();
        Check(scenes.SelectedOptions.WallLevel == 1 && scenes.SelectedOptions.IsSiege && scenes.WallLevelText.Contains("1 级"), "castle wall and siege controls flow to the selected mission options");
        scenes.ExecuteVillageScenes(); Check(scenes.VillageFilter && scenes.Scenes.Count == 1 && scenes.Scenes[0].Detail == "village_a", "village category dispatch");
        scenes.Scenes[0].ExecuteSelect(); scenes.ExecuteWallLevel();
        Check(!scenes.SelectedSceneHasWalls && scenes.SelectedOptions.WallLevel == 0 && !scenes.SelectedOptions.IsSiege, "switching to a village cannot inherit invalid castle options");
        scenes.ExecuteOtherScenes(); Check(scenes.OtherFilter && scenes.Scenes.Count == 1 && scenes.Scenes[0].Detail == "test_scene", "other category excludes settlement and battlefield types");
    }
    private static void EditorCommandFlows()
    {
        var session = new Session(); int closes = 0; var vm = new GameDirectorUiVM(session, () => closes++);
        Action<Action> fromMenu = action => { vm.ExecuteFileMenu(); Check(vm.EditorMenuVisible, "toolbar action fixture opens menu"); action(); Check(!vm.EditorMenuVisible, "toolbar proxy dismisses dropdown before dispatch"); };
        vm.PlanName = "editor_project";
        fromMenu(vm.ExecuteEditorSave); Check(session.Last.Op == "save_plan" && session.Last.PlanName == "editor_project", "editor save preserves project payload");
        fromMenu(vm.ExecuteEditorLoad); Check(session.Last.Op == "load_plan" && session.Last.PlanName == "editor_project", "editor load preserves project payload");
        fromMenu(vm.ExecuteEditorPause); Check(session.Last.Op == "set_time_scale" && session.Last.TimeScale == 0, "editor pause uses owned mission clock");
        fromMenu(vm.ExecuteEditorResume); Check(session.Commands[session.Commands.Count - 2].Op == "resume_director" && session.Last.Op == "set_time_scale" && session.Last.TimeScale == 1, "editor resume preserves director recovery then clock command");
        fromMenu(vm.ExecuteEditorBrowseActions); Check(vm.CharacterPage && vm.EditorInspectorTab && vm.PickerVisible && session.LastKind == "action", "editor action library opens character inspector and original resource picker");
        vm.ExecuteClosePicker(); fromMenu(vm.ExecuteEditorBrowsePaths); Check(vm.RoutePage && vm.EditorInspectorTab && vm.PickerVisible && session.LastKind == "path", "editor path library opens route inspector and original resource picker");
        vm.ExecuteClosePicker(); int before = session.Commands.Count;
        fromMenu(vm.ExecuteEditorNewActor); Check(vm.CharacterComposerVisible && vm.WorkspaceVisible && !vm.WorkspaceEnabled
            && session.Commands.Skip(before).All(c => c.Op == "cancel_tool"), "editor new actor cancels pending tools and opens a blocking composer without spawning");
        vm.ExecuteCloseCharacterComposer(); fromMenu(vm.ExecuteEditorCopyActor);
        Check(vm.CharacterComposerVisible && session.Commands.Skip(before).All(c => c.Op == "cancel_tool") && session.State.SelectedActorId == 1, "editor copy only cancels pending tools and preserves selected original actor");
        vm.ExecuteCloseCharacterComposer(); fromMenu(vm.ExecuteEditorOutput); Check(vm.OutputVisible && vm.WorkspaceVisible && !vm.WorkspaceEnabled, "editor output invokes original destination modal above the retained workspace");
        fromMenu(vm.ExecuteEditorReturn); Check(closes == 1, "editor return delegates to owning view without mission transition");
        foreach (PropertyInfo property in typeof(GameDirectorUiVM).GetProperties().Where(p => p.Name.StartsWith("Editor", StringComparison.Ordinal) && p.Name.EndsWith("Hint", StringComparison.Ordinal)))
            Check(property.GetValue(vm, null) != null && property.PropertyType == typeof(TaleWorlds.Core.ViewModelCollection.Information.HintViewModel), "original native tooltip is initialized " + property.Name);
    }
    private static void GizmoCaptureUiFlows()
    {
        var session = new Session(); var vm = new GameDirectorUiVM(session, null);
        vm.ExecuteCancelOutput(); vm.ExecuteResourcesTab(); vm.ExecuteRoutePage();
        int before = session.Commands.Count;
        Check(vm.WorkspaceEnabled && !vm.WorkspaceModalVisible, "gizmo fixture starts with an interactive workspace and no dimmer");
        vm.SetGizmoDragging(true);
        Check(vm.GizmoDragging && vm.WorkspaceVisible && !vm.WorkspaceEnabled && !vm.WorkspaceModalVisible,
            "axis capture disables panel interaction without hiding or dimming the workspace");
        Check(vm.EditorResourcesTab && vm.RoutePage && vm.LeftDockVisible && vm.RightDockVisible,
            "axis capture preserves both visible columns and their selected content");
        vm.SetGizmoDragging(true); vm.SetGizmoDragging(false);
        Check(!vm.GizmoDragging && vm.WorkspaceEnabled && !vm.WorkspaceModalVisible && session.Commands.Count == before,
            "ending axis capture restores interaction without issuing scene commands");
        vm.SetGizmoDragging(true); vm.ExecuteChangeOutput();
        Check(!vm.WorkspaceEnabled && vm.WorkspaceModalVisible, "a real dialog remains the only reason to dim the captured workspace");
        vm.SetGizmoDragging(false);
        Check(!vm.WorkspaceEnabled && vm.OutputVisible && vm.WorkspaceModalVisible,
            "ending capture cannot reenable controls underneath a newly opened modal");
        vm.ExecuteCancelOutput();
        Check(vm.WorkspaceEnabled && !vm.WorkspaceModalVisible && vm.EditorResourcesTab && vm.RoutePage,
            "closing the final blocker restores the previous workspace selection");
        session.State.Actors[0].Owned = true; session.State.Actors[0].ActionId = "";
        session.State.Actors[0].RouteRunning = false; session.State.EditingPlaybackBlocked = false; vm.Tick(.5f);
        Check(vm.CanTransformSelectedActor, "stopped authored actor permits transform tools");
        session.State.Actors[0].ActionId = "act_test"; vm.Tick(.5f);
        Check(!vm.CanTransformSelectedActor, "playing actor animation cannot expose transform tools");
        session.State.Actors[0].ActionId = ""; session.State.Actors[0].RouteRunning = true; vm.Tick(.5f);
        Check(!vm.CanTransformSelectedActor, "running actor route cannot expose transform tools");
        session.State.Actors[0].RouteRunning = false; session.State.EditingPlaybackBlocked = true; vm.Tick(.5f);
        Check(!vm.CanTransformSelectedActor, "recording or battle playback block prevents transform tools");
        session.State.EditingPlaybackBlocked = false; vm.Tick(.5f);
        Check(vm.CanTransformSelectedActor, "stopping all playback blockers restores authored transform tools");
        Assembly prefab = Assembly.LoadFrom(Path.Combine(_gameRoot, "bin", "Win64_Shipping_Client", "TaleWorlds.GauntletUI.PrefabSystem.dll"));
        MethodInfo converter = prefab.GetType("TaleWorlds.GauntletUI.PrefabSystem.WidgetExtensions").GetMethod("ConvertObject", BindingFlags.Static | BindingFlags.NonPublic);
        object color = converter.Invoke(null, new object[] { null, "#FF0000FF", typeof(TaleWorlds.Library.Color) });
        Check(color is TaleWorlds.Library.Color && color.Equals(new TaleWorlds.Library.Color(1, 0, 0, 1)),
            "installed native binding converter accepts RGBA strings for gizmo Widget.Color without a renderer");
        vm.BeginGizmoOverlayFrame();
        vm.PutGizmoOverlayItem(10, 20, 90, 3, 0, "#FF0000FF");
        vm.PutGizmoOverlayItem(100, 20, 24, 24, 0, "#FF0000FF", "X"); vm.EndGizmoOverlayFrame();
        var first = vm.GizmoOverlay[0]; var second = vm.GizmoOverlay[1];
        var itemChanges = new HashSet<string>(StringComparer.Ordinal); int collectionRebuilds = 0;
        first.PropertyChanged += (sender, e) => itemChanges.Add(e.PropertyName);
        vm.GizmoOverlay.ListChanged += (sender, e) => {
            if (e.ListChangedType == TaleWorlds.Library.ListChangedType.Reset || e.ListChangedType == TaleWorlds.Library.ListChangedType.ItemAdded
                || e.ListChangedType == TaleWorlds.Library.ListChangedType.ItemDeleted) collectionRebuilds++;
        };
        vm.BeginGizmoOverlayFrame();
        vm.PutGizmoOverlayItem(15, 25, 24, 24, 0, "#00FF00FF", "Y");
        vm.PutGizmoOverlayItem(110, 25, 80, 3, 90, "#00FF00FF"); vm.EndGizmoOverlayFrame();
        Check(ReferenceEquals(first, vm.GizmoOverlay[0]) && ReferenceEquals(second, vm.GizmoOverlay[1]) && collectionRebuilds == 0,
            "steady drag updates reuse active gizmo view models without rebuilding the collection");
        Check(first.X == 15 && first.IsLabel && second.IsLine && new[] { "X", "Y", "Width", "Height", "Color", "Label", "IsLabel", "IsLine" }.All(itemChanges.Contains),
            "reused line-to-label primitive publishes changed geometry, color and both visibility flags");
        vm.BeginGizmoOverlayFrame(); vm.PutGizmoOverlayItem(15, 25, 24, 24, 0, "#00FF00FF", "Y"); vm.EndGizmoOverlayFrame();
        Check(vm.GizmoOverlay.Count == 1 && ReferenceEquals(first, vm.GizmoOverlay[0]) && collectionRebuilds == 1,
            "shorter gizmo frame removes only unused tail primitives and retains live ones");
    }
    private static void ScenePointerTransitionFlows()
    {
        var session = new Session(); session.State.SelectedActorId = 0;
        var vm = new GameDirectorUiVM(session, null); vm.ConsumeScenePointerHandled();
        Check(!vm.ConsumeScenePointerHandled(), "scene pointer transition starts consumed and clear");
        int before = session.Commands.Count;
        Action<Action, string> changed = (action, name) => {
            action(); Check(vm.ConsumeScenePointerHandled(), name + " blocks same-frame scene click once");
            Check(!vm.ConsumeScenePointerHandled(), name + " does not block a later camera/scene gesture");
            Check(session.Commands.Count == before, name + " changes only UI state without mission commands");
        };
        changed(vm.ExecuteFileMenu, "opening menu");
        changed(vm.ExecuteWindowMenu, "switching menu");
        changed(vm.ExecuteCloseEditorMenu, "closing menu");
        vm.ExecuteCloseEditorMenu(); Check(!vm.ConsumeScenePointerHandled(), "closing an already closed menu does not suppress another click");
        changed(vm.ExecuteToggleSidebar, "hiding sidebar");
        changed(vm.ExecuteToggleSidebar, "showing sidebar");
        changed(vm.ExecuteResourcesTab, "switching editor tab");
        changed(vm.ExecuteCharacterPage, "switching inspector");
        changed(vm.ExecuteRestoreWindows, "restoring editor layout");
        changed(() => Open(vm, "人物："), "opening resource picker");
        changed(vm.ExecuteClosePicker, "closing resource picker");
        vm.ExecuteClosePicker(); Check(!vm.ConsumeScenePointerHandled(), "unchanged picker visibility never consumes next scene click");
        vm.ExecuteOpenCharacterComposer();
        Check(vm.ConsumeScenePointerHandled() && !vm.ConsumeScenePointerHandled(), "opening character composer consumes one scene click");
        Check(session.Commands.Count == before + 1 && session.Last.Op == "cancel_tool", "opening character composer only cancels pending placement before showing the modal");
        before = session.Commands.Count;
        changed(vm.ExecuteCloseCharacterComposer, "closing character composer");
        vm.ExecuteCloseCharacterComposer(); Check(!vm.ConsumeScenePointerHandled(), "unchanged composer visibility never consumes next scene click");
        changed(vm.ExecuteChangeOutput, "opening output modal");
        vm.ExecuteChangeOutput(); Check(!vm.ConsumeScenePointerHandled(), "unchanged output visibility never consumes next scene click");
        string directory = Path.Combine(Path.GetTempPath(), "BAR-pointer-output-" + Guid.NewGuid().ToString("N"));
        try
        {
            vm.OutputDirectory = directory; vm.ExecuteConfirmOutput();
            Check(!vm.OutputVisible && session.Commands.Count == before + 1 && session.Last.Op == "studio_output",
                "confirming writable output closes modal and forwards exactly its original output command");
            Check(vm.ConsumeScenePointerHandled() && !vm.ConsumeScenePointerHandled(), "closing output modal consumes one scene click only");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory); }
    }
    private static Assembly Resolve(object sender,ResolveEventArgs e)
    {
        string name=new AssemblyName(e.Name).Name+".dll";
        foreach(string folder in new[]{Path.Combine(_gameRoot,"bin","Win64_Shipping_Client"),Path.Combine(_gameRoot,"Modules","Native","bin","Win64_Shipping_Client")})
        { string file=Path.Combine(folder,name); if(File.Exists(file)) return Assembly.LoadFrom(file); }
        return null;
    }
    private static void OutputPersistence(string root)
    {
        string preferences = Path.Combine(root, "preferences.json"), destination = Path.Combine(root, "video");
        GameDirectorProjectStorage.PreferenceStore = new GameDirectorOutputPreferenceStore(preferences);
        Check(!GameDirectorProjectStorage.OutputConfirmed, "missing preference requires first confirmation");
        var first = new GameDirectorScenePickerVM(new string[0], null, null);
        Check(first.OutputVisible && !first.BrowserVisible, "fresh configuration prompts once");
        first.OutputDirectory = destination; first.ExecuteConfirmOutput();
        Check(File.Exists(preferences) && GameDirectorProjectStorage.OutputConfirmed, "confirmed path is persisted to a preferences file");
        GameDirectorProjectStorage.PreferenceStore = new GameDirectorOutputPreferenceStore(preferences);
        Check(GameDirectorProjectStorage.OutputConfirmed && GameDirectorProjectStorage.VideoDirectory == destination, "new storage instance restores and validates destination from disk");
        Check(!new GameDirectorScenePickerVM(new string[0], null, null).OutputVisible, "next scene picker skips already confirmed destination");
        Check(!Directory.EnumerateFiles(root, "*.tmp").Any(), "atomic preference save leaves no temporary files");
        Directory.Delete(destination);
        GameDirectorProjectStorage.PreferenceStore = new GameDirectorOutputPreferenceStore(preferences);
        Check(!GameDirectorProjectStorage.OutputConfirmed && !Directory.Exists(destination), "missing saved destination prompts again without recreating it");
        File.WriteAllText(preferences, "broken json");
        GameDirectorProjectStorage.PreferenceStore = new GameDirectorOutputPreferenceStore(preferences);
        Check(!GameDirectorProjectStorage.OutputConfirmed, "corrupt preference falls back to destination chooser");
        File.WriteAllText(preferences, GameDirectorProjectStorage.Serialize(new GameDirectorOutputPreference { Directory = @"\\server\share" }));
        GameDirectorProjectStorage.PreferenceStore = new GameDirectorOutputPreferenceStore(preferences);
        Check(!GameDirectorProjectStorage.OutputConfirmed, "saved network path cannot bypass destination validation");
        GameDirectorProjectStorage.PreferenceStore = new GameDirectorOutputPreferenceStore(Path.Combine(root, "ui-preferences.json"));
    }
    private static void EditorShortcutsAndSettings(string root)
    {
        var session = new Session();
        session.State.Actors[0].Owned = session.State.Actors[1].Owned = true;
        session.State.Actors[0].Position = new[] { 1f, 2f, 3f };
        session.State.Actors[1].Position = new[] { 7f, 2f, 1f };
        var vm = new GameDirectorUiVM(session, null);
        Func<InputKey, bool, bool, bool> press = (key, ctrl, alt) => vm.HandleEditorShortcut(k => k == key, ctrl, alt);
        Check(press(InputKey.T,false,false) && session.Last.Op=="begin_move_actor", "T begins translate");
        Check(press(InputKey.R,false,false) && session.Last.Op=="begin_rotate_actor", "R begins rotate");
        Check(press(InputKey.W,false,false) && session.Last.Op=="begin_move_actor" && press(InputKey.E,false,false) && session.Last.Op=="begin_rotate_actor", "legacy W and E compatible");
        Check(press(InputKey.V,false,false) && session.Last.Op=="cancel_tool", "V returns to selection");
        Check(!vm.HandleEditorShortcut(k => k == InputKey.T, false, false, true) &&
            vm.HandleEditorShortcut(k => k == InputKey.V, false, false, true) && session.Last.Op == "cancel_tool",
            "placement blocks transform tools while V returns to selection");
        int before = session.Commands.Count;
        Check(vm.LocalAxes && press(InputKey.W,false,true) && !vm.LocalAxes && press(InputKey.L,false,true) && vm.LocalAxes &&
            session.Commands.Count==before, "local/world commands never start actor transforms");
        Check(vm.HelpersVisible && press(InputKey.H,false,false) && !vm.HelpersVisible, "H toggles helper visibility");
        Check(!press(InputKey.F,true,true) && !press(InputKey.W,true,false), "modifier conflicts do not leak to actor tools");
        var priorRows = vm.SceneActors.ToArray();
        session.State.SelectedActorId=2; session.State.SelectedActorRevision++;
        vm.RefreshSelection();
        Check(priorRows.SequenceEqual(vm.SceneActors) && !priorRows[0].IsSelected && priorRows[1].IsSelected,
            "world selection updates existing outliner rows without rebuilding the scrolling list");
        priorRows[0].ExecuteSelect();
        Check(priorRows.SequenceEqual(vm.SceneActors) && priorRows[0].IsSelected && !priorRows[1].IsSelected &&
            vm.ActorPositionX == "1", "outliner selection is immediate and preserves row instances");
        priorRows[1].ExecuteSelect();
        Check(press(InputKey.F,false,false) && session.Last.Op=="focus_actor" && session.Last.ActorId==2 && vm.ActorPositionX=="7",
            "rapid pick and focus use new actor before timed poll");
        Check(press(InputKey.Z,true,false) && session.Last.Op=="undo_edit" && press(InputKey.Y,true,false) && session.Last.Op=="redo_edit",
            "transform undo redo shortcuts");
        Check(press(InputKey.D6,false,true) && vm.ScenePage, "Alt+6 opens scene properties");
        Check(press(InputKey.D2,false,true) && session.Last.Op=="save_plan", "Alt+2 saves current project");
        before = session.Commands.Count;
        Check(press(InputKey.D3,false,true) && vm.FileMenuVisible && !press(InputKey.T,false,false) && session.Commands.Count==before,
            "Alt+3 opens project menu without replacing the draft");
        vm.ExecuteCloseEditorMenu(); vm.ExecuteChangeOutput();
        Check(!press(InputKey.R,false,false) && session.Commands.Count==before, "modal excludes editor keyboard tools");
        vm.ExecuteCloseOutput(); vm.SetGizmoDragging(true);
        Check(!press(InputKey.S,true,false) && session.Commands.Count==before, "drag capture blocks keyboard save");
        vm.SetGizmoDragging(false); vm.ExecuteRoutePage();
        Check(press(InputKey.Space,false,false) && vm.DrawingRoute && vm.HelpersVisible && !press(InputKey.R,false,false),
            "Space enters route drawing and reveals its helpers");
        vm.AddGroundPoint(new[]{1f,2f,0f}); vm.AddGroundPoint(new[]{3f,4f,0f}); vm.ExecuteFinishRoute();
        Check(press(InputKey.Space,false,false) && vm.DrawingRoute && vm.RoutePointCount==2, "Space resumes the previous draft without clearing it");
        vm.AddGroundPoint(new[]{6f,7f,0f});
        Check(press(InputKey.V,false,false) && !vm.DrawingRoute && vm.RoutePointCount==2 && session.Last.Op=="cancel_tool",
            "V cancels only the current drawing transaction and restores the saved draft");
        vm.ExecuteAddWalkingStep();
        vm.ExecuteWindowMenu(); vm.ExecutePreferences();
        Check(vm.PreferencesPage && vm.RightDockVisible && !vm.EditorMenuVisible && vm.PreferenceFields.Count==7 && vm.PreferenceSwitches.Count==2,
            "integrated preferences use one bounded inspector");
        string path=Path.Combine(root,"director.json");
        vm.PreferenceFields[0].Value="NaN"; vm.ExecuteSavePreferences();
        Check(!File.Exists(path) && GameDirectorDefaults.Read().FreeCameraSpeed==4, "invalid draft cannot replace local defaults");
        vm.PreferenceFields[0].Value="8.5"; vm.PreferenceFields[6].Value="F9"; vm.ExecuteSavePreferences();
        Check(!File.Exists(path) && vm.Status.Contains("F9"), "recording stop key reserved");
        vm.PreferenceFields[6].Value=" f11 "; vm.PreferenceFields[2].Value="71.5"; vm.ExecuteSavePreferences();
        Check(!File.Exists(path), "fractional default FOV rejected");
        vm.PreferenceFields[2].Value="71"; vm.PreferenceFields[3].Value="4.5"; vm.PreferenceFields[4].Value="7"; vm.PreferenceFields[5].Value="2.25";
        vm.PreferenceSwitches[0].ExecuteSelect(); vm.PreferenceSwitches[1].ExecuteSelect();
        vm.ExecuteSavePreferences();
        Check(File.Exists(path) && vm.PreferenceFields[6].Value=="F11" && vm.Status.Contains("已保存"), "save normalizes local key and persists");
        GameDirectorDefaults.Store = new GameDirectorPreferenceFile(path);
        var saved=GameDirectorDefaults.Read();
        Check(!saved.EnableMissionEntry && !saved.DiagnosticLogging && saved.FreeCameraSpeed==8.5f && saved.OpenKey=="F11" &&
            saved.DefaultFieldOfView==71 && saved.DefaultRouteStepSeconds==7 && saved.DefaultWalkSpeed==2.25f, "settings survive a fresh read");
        vm.ExecuteAddWalkingStep(); vm.ExecutePlayRoute();
        Check(session.Last.Steps[0].Duration==3 && session.Last.Steps[1].Duration==7 && session.Last.Speed==2.25f,
            "new settings preserve existing steps and supply navigation defaults");
        Check(vm.CameraFields.First(f=>f.Label.StartsWith("视野")).Value=="71", "untouched camera inherits configured FOV");
        Check(vm.CameraDistanceField.Count == 1 && vm.CameraDistanceField[0].Value == "4.5" && !vm.CameraUsesDistance,
            "follow distance preference updates a blank camera without adding unrelated fields to fixed mode");
        vm.ExecuteCameraPage(); vm.ShotControls[0].ExecuteSelect(); vm.ExecuteBindCameraActor();
        Check(vm.CameraUsesDistance && vm.CameraUsesActor, "follow distance appears only for third person");
        int shotCount = session.Commands.Count;
        vm.CameraDistanceField[0].Value = "0"; vm.ExecuteAddCamera();
        Check(session.Commands.Count == shotCount, "invalid distance rejected before dispatch");
        vm.CameraDistanceField[0].Value = "6.25"; vm.ExecuteAddCamera();
        var followDraft = GameDirectorProjectStorage.Deserialize<GameDirectorCameraDefinition>(session.Last.StudioPayload);
        Check(followDraft.Mode == "third" && followDraft.ActorId == 2 && followDraft.FollowDistance == 6.25f, "new camera sends its own follow distance");
        vm.ShotControls[0].ExecuteSelect();
        Check(!vm.CameraUsesDistance && vm.CameraUsesActor, "first person has no distance control");
        vm.CameraFields.First(f=>f.Label.StartsWith("视野")).Value="86";
        vm.ExecuteResetPreferences();
        Check(GameDirectorDefaults.Read().OpenKey=="F11" && vm.PreferenceFields[6].Value=="F10", "reset is a draft until saved");
        vm.ExecuteSavePreferences();
        Check(GameDirectorDefaults.Read().OpenKey=="F10" && vm.CameraFields.First(f=>f.Label.StartsWith("视野")).Value=="86",
            "second atomic write preserves an edited shot");
        Check(vm.CameraDistanceField[0].Value == "6.25", "preference reset preserves edited follow distance");
        File.WriteAllText(path,"{broken"); GameDirectorDefaults.Store = new GameDirectorPreferenceFile(path);
        Check(GameDirectorDefaults.Read().FreeCameraSpeed==4 && GameDirectorDefaults.Read().EnableMissionEntry, "damaged settings fall back safely");
        GameDirectorDefaults.Store = new GameDirectorPreferenceFile(Path.Combine(root,"final.json"));
    }

    public static int Main(string[] args)
    {
        string preferencesRoot = Path.Combine(Path.GetTempPath(), "BAR-preferences-tests-" + Guid.NewGuid().ToString("N"));
        try { _gameRoot=args[1]; AppDomain.CurrentDomain.AssemblyResolve+=Resolve; Directory.CreateDirectory(preferencesRoot); GameDirectorDefaults.Store = new GameDirectorPreferenceFile(Path.Combine(preferencesRoot, "director.json")); OutputPersistence(preferencesRoot); UiData(); RoutesAndDrafts(); PickerAndInput(); StudioFlows(); WorkspaceFlows(); EditorCommandFlows(); GizmoCaptureUiFlows(); ScenePointerTransitionFlows(); GameUiCharacterContracts.Verify(Check); GameUiCameraHelperContracts.Verify(Check); GameUiCameraDraftContracts.Verify(Check); GameUiEditingContracts.Verify(Check); GameUiWorkflowContracts.Verify(Check); EditorShortcutsAndSettings(preferencesRoot); XmlContracts(args[0]); GameUiLayoutContracts.Verify(args[0],Check,_gameRoot);
            Console.WriteLine("Game UI offline checks passed: "+_checks); Console.WriteLine("No game/mission/native UI was launched. Visual/gameplay acceptance remains unverified."); return 0; }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { if (Directory.Exists(preferencesRoot)) Directory.Delete(preferencesRoot, true); }
    }
}
