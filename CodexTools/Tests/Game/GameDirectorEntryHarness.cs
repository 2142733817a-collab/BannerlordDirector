using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Xml;
using BannerlordAnimationRender;

// All TaleWorlds-shaped types below are synthetic. No game DLL is loaded/executed.
namespace TaleWorlds.Localization { public sealed class TextObject { public string Text; public TextObject(string value) { Text=value; } } }
namespace TaleWorlds.Library
{
    public class MBBindingList<T> : List<T> { }
    public class InformationMessage { public string Text; public InformationMessage(string text) { Text=text; } }
    public static class InformationManager { public static readonly List<string> Messages=new List<string>(); public static void DisplayMessage(InformationMessage message) { Messages.Add(message.Text); } }
}
namespace TaleWorlds.ObjectSystem
{
    public class MBObjectBase { public bool IsReady=true; }
    public sealed class MBObjectManager
    {
        public readonly Dictionary<string,MBObjectBase> Objects=new Dictionary<string,MBObjectBase>();
        public readonly List<string> LoadedGroups=new List<string>();
        public static int MergeCalls;
        public static readonly List<string> MergeScopes=new List<string>();
        public static Action<string> LoadHook;
        public static readonly Dictionary<string,XmlDocument> Documents=new Dictionary<string,XmlDocument>();
        public T GetObject<T>(string id) where T:MBObjectBase { MBObjectBase found; return Objects.TryGetValue(typeof(T).Name+":"+id,out found)?found as T:null; }
        public static XmlDocument GetMergedXmlForManaged(string id,bool skipValidation,bool ignoreGameTypeInclusionCheck,string gameType)
        {
            if(skipValidation || ignoreGameTypeInclusionCheck || (gameType!="Campaign" && gameType!="CampaignStoryMode")) throw new Exception("Wrong merged resource policy: Multiplayer-only records must stay excluded");
            ++MergeCalls; MergeScopes.Add(gameType+":"+id);
            XmlDocument scoped;return Documents.TryGetValue(gameType+":"+id,out scoped)?scoped:Documents[id];
        }
        public void LoadXml(XmlDocument doc,bool isDevelopment)
        {
            if(isDevelopment) throw new Exception("Development override enabled");
            LoadedGroups.Add(doc.DocumentElement.Name+":"+doc.DocumentElement.ChildNodes.Count);
            string type = doc.DocumentElement.Name=="Items" ? "ItemObject" : doc.DocumentElement.Name=="SPCultures" ? "BasicCultureObject" : doc.DocumentElement.Name=="EquipmentRosters" ? "MBEquipmentRoster" : "BasicCharacterObject";
            foreach(XmlNode node in doc.DocumentElement.ChildNodes)
            {
                if(node.Attributes["id"].Value=="mp_hatchet_axe") throw new NullReferenceException("Missing MP crafting piece reproduces the native weapon design failure");
                MBObjectBase record = type=="ItemObject" ? (MBObjectBase)new TaleWorlds.Core.ItemObject() : type=="BasicCultureObject" ? new TaleWorlds.Core.BasicCultureObject() : type=="MBEquipmentRoster" ? new TaleWorlds.Core.MBEquipmentRoster() : (MBObjectBase)new TaleWorlds.Core.BasicCharacterObject();
                Objects[type+":"+node.Attributes["id"].Value]=record;
            }
            if(LoadHook!=null) LoadHook(doc.DocumentElement.Name);
        }
    }
}
namespace TaleWorlds.Core
{
    public class GameType { }
    public class ItemObject:TaleWorlds.ObjectSystem.MBObjectBase { }
    public class CraftingTemplate:TaleWorlds.ObjectSystem.MBObjectBase { }
    public class CraftingPiece:TaleWorlds.ObjectSystem.MBObjectBase { }
    public class BasicCultureObject:TaleWorlds.ObjectSystem.MBObjectBase { }
    public class MBEquipmentRoster:TaleWorlds.ObjectSystem.MBObjectBase { }
    public class BasicCharacterObject:TaleWorlds.ObjectSystem.MBObjectBase { }
    public class GameState { }
    public class GameStateManager { public readonly List<GameState> GameStates=new List<GameState>(); }
    public class Game
    {
        public static Game Current;
        public static int Destroys;
        public GameType GameType;
        public TaleWorlds.ObjectSystem.MBObjectManager ObjectManager=new TaleWorlds.ObjectSystem.MBObjectManager();
        public GameStateManager GameStateManager=new GameStateManager();
        public void Destroy() { ++Destroys;if(ReferenceEquals(Current,this)) Current=null; }
    }
}
namespace TaleWorlds.Engine
{
    public static class Utilities
    {
        public static readonly Dictionary<string,string[]> Scenes=new Dictionary<string,string[]>();
        public static string[] ActiveModules=new string[0];
        public static int PathCalls;
        public static string[] GetModulesNames() { return ActiveModules; }
        public static string[] GetSingleModuleScenesOfModule(string module) { return Scenes[module]; }
        public static bool PathExists=true;
        public static readonly string SceneRoot=Path.Combine(Path.GetTempPath(),"BAR-entry-"+Guid.NewGuid().ToString("N"));
        public static string FileFor(string scene) { return Path.Combine(SceneRoot,scene+".xscene"); }
        public static bool TryGetFullFilePathOfScene(string scene,out string path) { ++PathCalls;path=FileFor(scene);return PathExists; }
    }
}
namespace TaleWorlds.MountAndBlade
{
    public static class GameNetwork { public static bool IsMultiplayer; }
    public class MissionBehavior { public Mission Mission; }
    public class MissionLogic:MissionBehavior { }
    public class BasicLeaveMissionLogic:MissionLogic { }
    public class Mission
    {
        public static Mission Current;
        public bool MissionEnded;
        public readonly List<MissionBehavior> Behaviors=new List<MissionBehavior>();
        public T GetMissionBehavior<T>() where T:MissionBehavior { return Behaviors.OfType<T>().FirstOrDefault(); }
        public void AddMissionBehavior(MissionBehavior behavior) { behavior.Mission=this;Behaviors.Add(behavior); }
    }
    public sealed class InitialStateOption
    {
        public string Id; public Action Action; public Func<ValueTuple<bool,TaleWorlds.Localization.TextObject>> Disabled;
        public InitialStateOption(string id,TaleWorlds.Localization.TextObject name,int order,Action action,Func<ValueTuple<bool,TaleWorlds.Localization.TextObject>> disabled)
        { Id=id;Action=action;Disabled=disabled; }
    }
    public sealed class Module
    {
        public static Module CurrentModule=new Module();
        public readonly List<InitialStateOption> Options=new List<InitialStateOption>();
        public IEnumerable<InitialStateOption> GetInitialStateOptions() { return Options; }
        public void AddInitialStateOption(InitialStateOption option) { Options.Add(option); }
    }
    public class MBGameManager
    {
        public static MBGameManager Current;
        public bool IsLoaded { get; protected set; }
        public static int Starts,Ends;
        public static void StartNewGame(MBGameManager manager) { ++Starts;Current=manager; }
        public static void EndGame() { ++Ends; }
        public virtual void OnLoadFinished() { IsLoaded=true; }
    }
    public sealed class MissionInitializerRecord
    {
        public string SceneName,SceneLevels;
        public bool PlayingInCampaignMode,EnableSceneRecording;
        public MissionInitializerRecord(string scene) { SceneName=scene; }
    }
    public static class MissionState
    {
        public static int Opens;
        public static bool FailBeforeStatePush;
        public static bool Defaults,Cleanup;
        public static MissionInitializerRecord Record;
        public static Mission OpenNew(string name,MissionInitializerRecord record,Func<Mission,IEnumerable<MissionBehavior>> factory,bool defaults,bool cleanup)
        {
            if(TaleWorlds.Core.Game.Current==null || MBGameManager.Current==null || !MBGameManager.Current.IsLoaded) throw new Exception("Mission opened before game load");
            ++Opens; Record=record;Defaults=defaults;Cleanup=cleanup;
            var mission=new Mission();Mission.Current=mission;
            if(FailBeforeStatePush) throw new InvalidOperationException("Synthetic OpenNew failure before state push");
            foreach(var behavior in factory(mission)) mission.AddMissionBehavior(behavior);
            return mission;
        }
    }
}
namespace TaleWorlds.MountAndBlade.CustomBattle
{
    public class CustomGame:TaleWorlds.Core.GameType { }
    public class CustomGameManager:TaleWorlds.MountAndBlade.MBGameManager { }
}
namespace TaleWorlds.MountAndBlade.Source.Missions { public sealed class MissionOptionsComponent:TaleWorlds.MountAndBlade.MissionLogic { } }
namespace TaleWorlds.MountAndBlade.View.MissionViews
{
    public class MissionView:TaleWorlds.MountAndBlade.MissionBehavior
    { public virtual void OnMissionScreenTick(float dt) { } public virtual void OnMissionScreenFinalize() { } }
}
namespace TaleWorlds.MountAndBlade.View
{
    public static class ViewCreator
    {
        public static TaleWorlds.MountAndBlade.MissionBehavior CreateOptionsUIHandler() { return new MissionViews.MissionView(); }
        public static TaleWorlds.MountAndBlade.MissionBehavior CreateMissionSingleplayerEscapeMenu(bool ironman) { return new TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer.MissionGauntletSingleplayerEscapeMenu(); }
        public static TaleWorlds.MountAndBlade.MissionBehavior CreateMissionLeaveView() { return new MissionViews.MissionView(); }
        public static TaleWorlds.MountAndBlade.MissionBehavior CreateMissionSpectatorControlView(TaleWorlds.MountAndBlade.Mission mission) { return new MissionViews.MissionView(); }
    }
}
namespace TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu
{
    public sealed class EscapeMenuVM { public TaleWorlds.Library.MBBindingList<EscapeMenuItemVM> MenuItems=new TaleWorlds.Library.MBBindingList<EscapeMenuItemVM>(); }
    public sealed class EscapeMenuItemVM
    {
        public Action<object> Action;
        public object Id;
        public EscapeMenuItemVM(TaleWorlds.Localization.TextObject text,Action<object> action,object id,Func<Tuple<bool,TaleWorlds.Localization.TextObject>> disabled,bool positive=false)
        { Action=action;Id=id; }
        public void ExecuteAction() { Action(Id); }
    }
}
namespace TaleWorlds.MountAndBlade.GauntletUI.Mission
{
    public class MissionGauntletEscapeMenuBase:TaleWorlds.MountAndBlade.View.MissionViews.MissionView
    {
        protected TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu.EscapeMenuVM DataSource;
        public bool IsActive;
        public TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu.EscapeMenuVM Source { get { return DataSource; } set { DataSource=value; } }
        public int CloseCalls;
        public virtual bool OnEscape() { ++CloseCalls;IsActive=!IsActive;return true; }
    }
}
namespace TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer { public class MissionGauntletSingleplayerEscapeMenu:TaleWorlds.MountAndBlade.GauntletUI.Mission.MissionGauntletEscapeMenuBase { } }
namespace BannerlordAnimationRender
{
    internal static class SubModule { internal static bool IsClientHost=true; internal static readonly List<string> Logs=new List<string>(); internal static void Log(string value) { Logs.Add(value); } }
    public static class GameDirectorScreen { public static int Shows; public static void ShowScenePicker() { ++Shows; } }
    public sealed class GameDirectorMissionLogic:TaleWorlds.MountAndBlade.MissionLogic { }
    public sealed class GameDirectorScenarioLogic:TaleWorlds.MountAndBlade.MissionLogic { public bool IsStandalone=true; }
    public static class GameDirectorScenarioCatalog
    {
        public static GameDirectorScenarioDescriptor Classify(string scene)
        {
            if (scene=="scene_c") return new GameDirectorScenarioDescriptor { SceneName=scene,Kind="town",
                SupportsSiege=true,SupportsWallLevels=true,WallSceneNames=new[]{"scene_a","scene_b","variant_bad"} };
            return new GameDirectorScenarioDescriptor { SceneName=scene,Kind="scene" };
        }
    }
    // Peer stubs isolate entry ownership and focus tests. Actual native scene
    // initialization and scenario behavior are covered by their own API suite.
    public static class GameDirectorScenarioAdapter
    {
        public static TaleWorlds.MountAndBlade.MissionInitializerRecord CreateInitializer(GameDirectorScenarioOptions options)
        {
            return new TaleWorlds.MountAndBlade.MissionInitializerRecord(options.Copy().SceneName)
            { PlayingInCampaignMode=false,EnableSceneRecording=false,SceneLevels="" };
        }
        public static IEnumerable<TaleWorlds.MountAndBlade.MissionBehavior> CreateBehaviors(TaleWorlds.MountAndBlade.Mission mission,GameDirectorScenarioOptions options)
        { return new TaleWorlds.MountAndBlade.MissionBehavior[] { new GameDirectorScenarioLogic() }; }
    }
    public sealed class GameDirectorMissionView:TaleWorlds.MountAndBlade.View.MissionViews.MissionView
    {
        public static TaleWorlds.MountAndBlade.Mission SeenMission;
        public static int Shows;
        public static void ShowFor(TaleWorlds.MountAndBlade.Mission mission)
        {
            var escape=mission.GetMissionBehavior<TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer.MissionGauntletSingleplayerEscapeMenu>();
            if(escape!=null && escape.IsActive) throw new Exception("Escape input still owns focus");
            SeenMission=mission;++Shows;
        }
    }
}

public static class EntryHarness
{
    private static int _checks;
    private static void Check(bool value,string name) { if(!value) throw new Exception(name);++_checks;Console.WriteLine("PASS: "+name); }
    private static XmlDocument Document(string text) { var doc=new XmlDocument { XmlResolver=null };doc.LoadXml(text);return doc; }
    public static int Main()
    {
        string root=TaleWorlds.Engine.Utilities.SceneRoot;
        Directory.CreateDirectory(root);
        try
        {
            foreach (string scene in new[] {"scene_a","scene_b","scene_c"})
                File.WriteAllText(TaleWorlds.Engine.Utilities.FileFor(scene),"<scene><child name='城镇'/></scene>");
            Run();
            Console.WriteLine("Game entry checks="+_checks+" PASS; synthetic APIs only");
            return 0;
        }
        catch(Exception error) { Console.WriteLine("FAIL: "+error);return 1; }
        finally
        {
            foreach (string scene in new[] {"scene_a","scene_b","scene_c","variant_bad"})
                File.Delete(TaleWorlds.Engine.Utilities.FileFor(scene));
            Directory.Delete(root);
        }
    }
    private static void Run()
    {
        Check(GameDirectorEntryPolicy.CanStartStandalone(true,false,false,false,false),"standalone requires clean client menu");
        for(int flags=0;flags<32;++flags)
            Check(GameDirectorEntryPolicy.CanStartStandalone((flags&1)!=0,(flags&2)!=0,(flags&4)!=0,(flags&8)!=0,(flags&16)!=0)==(flags==1),
                "all client/multiplayer/game/mission/loading state combinations preserve standalone boundary");
        foreach(string id in new[]{"battle_terrain_a","town_A1","场景01"}) Check(GameDirectorEntryPolicy.IsSceneIdentifier(id),"catalog scene ID accepted");
        foreach(string id in new[]{null,""," ","../evil","..","a/b","a\\b","C:scene","x\n","scene*"," scene","scene ",new string('x',257)})
            Check(!GameDirectorEntryPolicy.IsSceneIdentifier(id),"path/control/empty/oversize scene ID rejected");

        TaleWorlds.Engine.Utilities.ActiveModules=new[]{"Native","ActiveMod"};
        TaleWorlds.Engine.Utilities.Scenes["Native"]=new[]{"scene_a","scene_b","", "../evil"};
        TaleWorlds.Engine.Utilities.Scenes["ActiveMod"]=new[]{"scene_a","scene_c","scene_c"};
        TaleWorlds.Engine.Utilities.Scenes["InactiveMod"]=new[]{"not_loaded"};
        Check(GameDirectorEntry.GetScenes().Length==4,"catalog keeps distinct loaded module/scene pairs without duplicate records");
        Check(GameDirectorEntry.GetSceneNames().SequenceEqual(new[]{"scene_a","scene_b","scene_c"}),"UI names deduplicate/sort and exclude inactive modules");
        GameDirectorEntry.InitializeMainMenu();GameDirectorEntry.InitializeMainMenu();
        Check(TaleWorlds.MountAndBlade.Module.CurrentModule.Options.Count==1,"main menu registration idempotent");
        TaleWorlds.MountAndBlade.Module.CurrentModule.Options[0].Action();
        Check(GameDirectorScreen.Shows==1 && TaleWorlds.MountAndBlade.MissionState.Opens==0,"main menu opens picker before any game/mission creation");

        var campaignGame=new TaleWorlds.Core.Game();TaleWorlds.Core.Game.Current=campaignGame;
        GameDirectorEntry.StartStandaloneScene("scene_a");
        Check(TaleWorlds.MountAndBlade.MBGameManager.Starts==0 && ReferenceEquals(TaleWorlds.Core.Game.Current,campaignGame),"existing game preserved when standalone start attempted");
        TaleWorlds.Core.Game.Current=null;
        GameDirectorEntry.StartStandaloneScene("not_loaded");
        Check(TaleWorlds.MountAndBlade.MBGameManager.Starts==0,"unknown/unloaded scene cannot start a game");
        TaleWorlds.Engine.Utilities.PathExists=false;GameDirectorEntry.StartStandaloneScene("scene_a");
        Check(TaleWorlds.MountAndBlade.MBGameManager.Starts==0,"missing native scene lookup rejects game creation");
        TaleWorlds.Engine.Utilities.PathExists=true;
        var town=new GameDirectorScenarioOptions { SceneName="scene_c", Kind="town", WallLevel=3 };
        string variant=TaleWorlds.Engine.Utilities.FileFor("variant_bad");
        int closes=0;
        Action close=()=>{ ++closes; Check(TaleWorlds.MountAndBlade.MBGameManager.Starts==0,"close picker after validation and before starting the loader"); };
        string rejection=GameDirectorEntry.StartStandaloneScene(town,close);
        Check(rejection!=null && rejection.Contains("variant_bad") && closes==0,"missing variant keeps picker and reports the resolved file");
        foreach (string invalid in new[]{"","<scene><child/>","<not_scene/>","<!DOCTYPE scene><scene/>","<scene/>junk"})
        {
            File.WriteAllText(variant,invalid);
            rejection=GameDirectorEntry.StartStandaloneScene(town,close);
            Check(rejection!=null && rejection.Contains("variant_bad") && closes==0,"malformed, unsafe or incomplete scene rejected before changing UI");
        }
        File.WriteAllText(variant,"<scene/>");
        using (var locked=File.Open(variant,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Check(GameDirectorEntry.StartStandaloneScene(town,close)!=null && closes==0,"unreadable scene leaves picker usable");
        var verified=GameDirectorSceneFile.Inspect("variant_bad",variant);
        Check(ReferenceEquals(verified,GameDirectorSceneFile.Inspect("variant_bad",variant,verified)),"second check reuses only a verified unchanged file for this launch");
        // Bad data after a valid root and many successful reads must not reach native scene initialization.
        byte[] bad=System.Text.Encoding.UTF8.GetBytes("<scene>"+new string(' ',2096640-7-41801-2)+new string('\n',41801)+"  ")
            .Concat(Enumerable.Repeat((byte)255,247)).Concat(System.Text.Encoding.UTF8.GetBytes("</scene>")).ToArray();
        File.WriteAllBytes(variant,bad);
        bool invalidated=false;
        try { GameDirectorSceneFile.Inspect("variant_bad",variant,verified); }
        catch(InvalidOperationException problem) { invalidated=problem.InnerException is XmlException; }
        Check(invalidated,"modified file invalidates the earlier check even with an intact header");
        rejection=GameDirectorEntry.StartStandaloneScene(town,close);
        Check(rejection!=null && rejection.Contains("variant_bad") && rejection.Contains("41802") && closes==0 &&
            TaleWorlds.MountAndBlade.MBGameManager.Starts==0,"corrupt UTF-8 at byte 2096640 blocks actual wall level file and keeps picker open");
        var defaultWall=town.Copy();defaultWall.WallLevel=0;
        Check(GameDirectorEntry.StartStandaloneScene(defaultWall,close)!=null && closes==0,"implicit wall level also checks the actual third variant");
        File.WriteAllText(variant,"<scene><entity name='已恢复'/></scene>");
        Check(GameDirectorSceneFile.Inspect("variant_bad",variant).SceneName=="variant_bad","repair succeeds without a cached rejection");
        File.WriteAllBytes(variant,bad);
        Check(GameDirectorEntry.StartStandaloneScene(new GameDirectorScenarioOptions { SceneName="scene_a" },close)==null && closes==1,
            "switching to a valid scene after repeated failures only closes the picker once");
        Check(TaleWorlds.MountAndBlade.MBGameManager.Starts==1 && TaleWorlds.MountAndBlade.MissionState.Opens==0,"official game loader starts before MissionState.OpenNew");
        GameDirectorEntry.StartStandaloneScene("scene_b");
        Check(TaleWorlds.MountAndBlade.MBGameManager.Starts==1,"pending standalone start cannot overlap another loader");
        foreach(string group in new[]{"Items","SPCultures","EquipmentRosters","NPCCharacters"})
            TaleWorlds.ObjectSystem.MBObjectManager.Documents[group]=Document("<"+group+"><record id='one'/></"+group+">");
        var standalone=new TaleWorlds.Core.Game { GameType=new TaleWorlds.MountAndBlade.CustomBattle.CustomGame() };
        TaleWorlds.Core.Game.Current=standalone;
        TaleWorlds.MountAndBlade.MBGameManager.Current.OnLoadFinished();
        Check(TaleWorlds.MountAndBlade.MissionState.Opens==1 && TaleWorlds.MountAndBlade.MBGameManager.Current.IsLoaded,"mission opens only after owned full CustomGame load completes");
        Check(standalone.ObjectManager.LoadedGroups.SequenceEqual(new[]{"Items:1","SPCultures:1","EquipmentRosters:1","NPCCharacters:1"}),"standalone templates use dependency order and explicit active-module merged XML");
        Check(TaleWorlds.ObjectSystem.MBObjectManager.MergeScopes.SequenceEqual(new[]{"Campaign:Items","CampaignStoryMode:Items","Campaign:SPCultures","CampaignStoryMode:SPCultures","Campaign:EquipmentRosters","CampaignStoryMode:EquipmentRosters","Campaign:NPCCharacters","CampaignStoryMode:NPCCharacters"}),"singleplayer inclusion remains enabled and both item scopes precede equipment and NPC scopes");
        Check(!standalone.ObjectManager.Objects.ContainsKey("ItemObject:mp_hatchet_axe"),"multiplayer-only weapon records never enter a standalone director registry");
        Check(!TaleWorlds.MountAndBlade.MissionState.Record.PlayingInCampaignMode && !TaleWorlds.MountAndBlade.MissionState.Record.EnableSceneRecording &&
              TaleWorlds.MountAndBlade.MissionState.Defaults && TaleWorlds.MountAndBlade.MissionState.Cleanup,"standalone has default mission plumbing without campaign recording");
        TaleWorlds.MountAndBlade.MBGameManager.Current.OnLoadFinished();
        Check(TaleWorlds.MountAndBlade.MissionState.Opens==1,"loading completion cannot open a second mission");

        var priorMission=TaleWorlds.MountAndBlade.Mission.Current;
        bool restartRejected=false;
        try { GameDirectorEntry.QueueStandaloneRestart(priorMission,town); }
        catch (InvalidOperationException problem) { restartRejected=problem.Message.Contains("variant_bad"); }
        GameDirectorEntry.ProcessPendingRestart();
        Check(restartRejected && TaleWorlds.MountAndBlade.MBGameManager.Ends==0 &&
            ReferenceEquals(priorMission,TaleWorlds.MountAndBlade.Mission.Current) && ReferenceEquals(standalone,TaleWorlds.Core.Game.Current),
            "a broken wall level never schedules teardown of the live standalone mission");
        int count;
        var merged=Document("<NPCCharacters><NPCCharacter id='existing'/><NPCCharacter id='lord'><face key='x'/></NPCCharacter><!--comment--></NPCCharacters>");
        var filtered=GameDirectorEntryResources.SelectMissing(merged,id=>id=="existing",out count);
        Check(count==1 && filtered.DocumentElement.FirstChild.Attributes["id"].Value=="lord","only missing ready-template IDs loaded; no existing campaign/template overwrite");
        Check(merged.DocumentElement.ChildNodes.Count==3 && filtered.DocumentElement.FirstChild.FirstChild.Name=="face","resource filter preserves merged source and complete nested appearance");
        filtered.DocumentElement.FirstChild.FirstChild.Attributes["key"].Value="mutated";
        Check(merged.DocumentElement.ChildNodes[1].FirstChild.Attributes["key"].Value=="x","filtered record is a deep clone of source appearance");
        bool duplicateRejected=false;try { GameDirectorEntryResources.SelectMissing(Document("<NPCCharacters><NPCCharacter id='a'/><NPCCharacter id='a'/></NPCCharacters>"),id=>false,out count); } catch(InvalidOperationException) { duplicateRejected=true; }
        Check(duplicateRejected,"ambiguous duplicate after official merge fails closed");
        bool missingIdRejected=false;try { GameDirectorEntryResources.SelectMissing(Document("<NPCCharacters><NPCCharacter/></NPCCharacters>"),id=>false,out count); } catch(InvalidOperationException) { missingIdRejected=true; }
        Check(missingIdRejected,"merged record without ID fails closed");
        bool nullRootRejected=false;try { GameDirectorEntryResources.SelectMissing(new XmlDocument(),id=>false,out count); } catch(ArgumentException) { nullRootRejected=true; }
        Check(nullRootRejected,"absent merged root rejected");
        bool nullLookupRejected=false;try { GameDirectorEntryResources.SelectMissing(merged,null,out count); } catch(ArgumentException) { nullLookupRejected=true; }
        Check(nullLookupRejected,"absent existing-ID lookup rejected");
        var crafted=Document("<Items><CraftedItem id='mp_hatchet_axe' crafting_template='OneHandedAxe'><Pieces><Piece id='mp_hatchet_axe_head'/><Piece id='mp_hatchet_axe_handle'/></Pieces></CraftedItem></Items>");
        GameDirectorEntryResources.ValidateCraftedItems(crafted,id=>id=="OneHandedAxe",id=>id.StartsWith("mp_hatchet_axe_"));
        Check(crafted.DocumentElement.FirstChild.Attributes["id"].Value=="mp_hatchet_axe","dependency validation preserves complete weapon XML");
        bool missingTemplateRejected=false;try { GameDirectorEntryResources.ValidateCraftedItems(crafted,id=>false,id=>true); } catch(InvalidOperationException error) { missingTemplateRejected=error.Message.Contains("mp_hatchet_axe") && error.Message.Contains("OneHandedAxe"); }
        Check(missingTemplateRejected,"missing crafting template rejected with precise item and dependency IDs");
        bool missingPieceRejected=false;try { GameDirectorEntryResources.ValidateCraftedItems(crafted,id=>true,id=>id=="mp_hatchet_axe_handle"); } catch(InvalidOperationException error) { missingPieceRejected=error.Message.Contains("mp_hatchet_axe") && error.Message.Contains("mp_hatchet_axe_head"); }
        Check(missingPieceRejected,"missing multiplayer crafting piece rejected before weapon deserialization");
        TaleWorlds.MountAndBlade.Mission.Current=null;
        standalone.ObjectManager.LoadedGroups.Clear();
        standalone.ObjectManager.Objects["ItemObject:one"]=new TaleWorlds.Core.ItemObject { IsReady=true };
        standalone.ObjectManager.Objects["BasicCultureObject:one"]=new TaleWorlds.Core.BasicCultureObject { IsReady=false };
        GameDirectorEntryResources.LoadMissingStandaloneTemplates(standalone,TaleWorlds.MountAndBlade.MBGameManager.Current);
        Check(!standalone.ObjectManager.LoadedGroups.Any(group=>group.StartsWith("Items:")) && standalone.ObjectManager.LoadedGroups.Contains("SPCultures:1"),
            "ready IDs preserved while not-ready presumed dependencies still receive real XML");
        TaleWorlds.ObjectSystem.MBObjectManager.Documents["CampaignStoryMode:Items"]=Document("<Items><record id='story_item'/></Items>");
        TaleWorlds.ObjectSystem.MBObjectManager.Documents["CampaignStoryMode:NPCCharacters"]=Document("<NPCCharacters><record id='story_lord'/></NPCCharacters>");
        standalone.ObjectManager.LoadedGroups.Clear();
        GameDirectorEntryResources.LoadMissingStandaloneTemplates(standalone,TaleWorlds.MountAndBlade.MBGameManager.Current);
        Check(standalone.ObjectManager.Objects.ContainsKey("ItemObject:story_item") && standalone.ObjectManager.Objects.ContainsKey("BasicCharacterObject:story_lord"),"story-only equipment and character templates are supplemented without multiplayer XML");
        Check(standalone.ObjectManager.LoadedGroups.SequenceEqual(new[]{"Items:1","NPCCharacters:1"}),"ready shared templates are retained while story items precede story characters");
        TaleWorlds.ObjectSystem.MBObjectManager.Documents.Remove("CampaignStoryMode:Items");
        TaleWorlds.ObjectSystem.MBObjectManager.Documents.Remove("CampaignStoryMode:NPCCharacters");
        var savedGame=TaleWorlds.Core.Game.Current;
        TaleWorlds.Core.Game.Current=campaignGame;
        bool foreignRejected=false;try { GameDirectorEntryResources.LoadMissingStandaloneTemplates(campaignGame,TaleWorlds.MountAndBlade.MBGameManager.Current); } catch(InvalidOperationException) { foreignRejected=true; }
        Check(foreignRejected && campaignGame.ObjectManager.LoadedGroups.Count==0,"campaign/non-CustomGame never receives template reloads");
        TaleWorlds.Core.Game.Current=savedGame;

        var mission=new TaleWorlds.MountAndBlade.Mission();TaleWorlds.MountAndBlade.Mission.Current=mission;
        var escape=new TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer.MissionGauntletSingleplayerEscapeMenu { IsActive=true,Source=new TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu.EscapeMenuVM() };
        var original=new TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu.EscapeMenuItemVM(new TaleWorlds.Localization.TextObject("continue"),ignored=>{},null,()=>Tuple.Create(false,(TaleWorlds.Localization.TextObject)null));
        escape.Source.MenuItems.Add(original);mission.AddMissionBehavior(escape);
        int beforeMerges=TaleWorlds.ObjectSystem.MBObjectManager.MergeCalls;
        GameDirectorEntry.OpenInExistingMission(mission);
        Check(escape.CloseCalls==1 && !escape.IsActive && ReferenceEquals(GameDirectorMissionView.SeenMission,mission),"click first closes escape focus then opens same Mission panel");
        Check(mission.Behaviors.Count==1 && escape.Source.MenuItems.Count==1 && ReferenceEquals(escape.Source.MenuItems[0],original),"existing-mission entry does not inject polling views or replace native menu options");
        Check(TaleWorlds.MountAndBlade.MBGameManager.Starts==1 && TaleWorlds.MountAndBlade.MBGameManager.Ends==0 && TaleWorlds.ObjectSystem.MBObjectManager.MergeCalls==beforeMerges,
              "existing Mission action never starts/ends game or reloads campaign XML");
        TaleWorlds.MountAndBlade.GameNetwork.IsMultiplayer=true;GameDirectorEntry.OpenInExistingMission(mission);
        Check(GameDirectorMissionView.Shows==1,"multiplayer click cannot open the director panel");
        TaleWorlds.MountAndBlade.GameNetwork.IsMultiplayer=false;mission.MissionEnded=true;GameDirectorEntry.OpenInExistingMission(mission);
        Check(GameDirectorMissionView.Shows==1,"ended Mission rejects stale menu callbacks");
        mission.MissionEnded=false;TaleWorlds.MountAndBlade.Mission.Current=new TaleWorlds.MountAndBlade.Mission();GameDirectorEntry.OpenInExistingMission(mission);
        Check(GameDirectorMissionView.Shows==1,"changed Mission rejects foreign scene callbacks");
        GameDirectorEntry.OpenInExistingMission(null);
        Check(GameDirectorMissionView.Shows==1 && TaleWorlds.MountAndBlade.MBGameManager.Ends==0,"invalid panel callback never tears down existing save or mission");

        // Only independent game failure recovery may end its own empty game;
        // never touch another game or pop a partially opened, unpushed Mission.
        TaleWorlds.MountAndBlade.Mission.Current=null;TaleWorlds.Core.Game.Current=null;
        GameDirectorEntry.StartStandaloneScene("scene_a");
        var failedOwnedGame=new TaleWorlds.Core.Game { GameType=new TaleWorlds.MountAndBlade.CustomBattle.CustomGame() };
        TaleWorlds.Core.Game.Current=failedOwnedGame;
        var goodNpc=TaleWorlds.ObjectSystem.MBObjectManager.Documents["NPCCharacters"];
        TaleWorlds.ObjectSystem.MBObjectManager.Documents["NPCCharacters"]=Document("<wrong_root/>");
        TaleWorlds.MountAndBlade.MBGameManager.Current.OnLoadFinished();
        Check(TaleWorlds.MountAndBlade.MBGameManager.Ends==0 && TaleWorlds.Core.Game.Destroys==1 && TaleWorlds.MountAndBlade.MissionState.Opens==1 && TaleWorlds.Core.Game.Current==null,
            "owned template failure with empty game stack calls public Destroy and clears its independent game");
        TaleWorlds.ObjectSystem.MBObjectManager.Documents["NPCCharacters"]=goodNpc;
        GameDirectorEntry.StartStandaloneScene("scene_a");
        var failedStackGame=new TaleWorlds.Core.Game { GameType=new TaleWorlds.MountAndBlade.CustomBattle.CustomGame() };
        failedStackGame.GameStateManager.GameStates.Add(new TaleWorlds.Core.GameState());
        TaleWorlds.Core.Game.Current=failedStackGame;
        TaleWorlds.ObjectSystem.MBObjectManager.Documents["NPCCharacters"]=Document("<wrong_root/>");
        TaleWorlds.MountAndBlade.MBGameManager.Current.OnLoadFinished();
        Check(TaleWorlds.MountAndBlade.MBGameManager.Ends==1 && TaleWorlds.Core.Game.Destroys==1 && ReferenceEquals(TaleWorlds.Core.Game.Current,failedStackGame),
            "nonempty owned state stack uses official EndGame instead of direct Destroy");
        TaleWorlds.ObjectSystem.MBObjectManager.Documents["NPCCharacters"]=goodNpc;
        TaleWorlds.Core.Game.Current=null;GameDirectorEntry.StartStandaloneScene("scene_a");
        var changedGame=new TaleWorlds.Core.Game { GameType=new TaleWorlds.MountAndBlade.CustomBattle.CustomGame() };
        TaleWorlds.Core.Game.Current=changedGame;
        TaleWorlds.ObjectSystem.MBObjectManager.LoadHook=group=>TaleWorlds.Core.Game.Current=campaignGame;
        TaleWorlds.MountAndBlade.MBGameManager.Current.OnLoadFinished();
        TaleWorlds.ObjectSystem.MBObjectManager.LoadHook=null;
        Check(TaleWorlds.MountAndBlade.MBGameManager.Ends==1 && TaleWorlds.Core.Game.Destroys==1 && ReferenceEquals(TaleWorlds.Core.Game.Current,campaignGame) && changedGame.ObjectManager.LoadedGroups.Count==1,
            "resource callback ownership change stops subsequent groups and never ends foreign game");
        TaleWorlds.Core.Game.Current=null;GameDirectorEntry.StartStandaloneScene("scene_a");
        var lostOwnerGame=new TaleWorlds.Core.Game { GameType=new TaleWorlds.MountAndBlade.CustomBattle.CustomGame() };
        TaleWorlds.Core.Game.Current=lostOwnerGame;
        TaleWorlds.ObjectSystem.MBObjectManager.LoadHook=group=>TaleWorlds.MountAndBlade.MBGameManager.Current=new TaleWorlds.MountAndBlade.CustomBattle.CustomGameManager();
        TaleWorlds.MountAndBlade.MBGameManager.Current.OnLoadFinished();
        TaleWorlds.ObjectSystem.MBObjectManager.LoadHook=null;
        Check(TaleWorlds.MountAndBlade.MBGameManager.Ends==1 && TaleWorlds.Core.Game.Destroys==1 && ReferenceEquals(TaleWorlds.Core.Game.Current,lostOwnerGame) && lostOwnerGame.ObjectManager.LoadedGroups.Count==1,
            "changed game manager revokes empty-stack cleanup even while Game identity remains unchanged");
        TaleWorlds.Core.Game.Current=null;GameDirectorEntry.StartStandaloneScene("scene_a");
        TaleWorlds.Core.Game.Current=new TaleWorlds.Core.Game { GameType=new TaleWorlds.MountAndBlade.CustomBattle.CustomGame() };
        TaleWorlds.MountAndBlade.MissionState.FailBeforeStatePush=true;
        TaleWorlds.MountAndBlade.MBGameManager.Current.OnLoadFinished();
        Check(TaleWorlds.MountAndBlade.MBGameManager.Ends==1 && TaleWorlds.Core.Game.Destroys==1 && TaleWorlds.MountAndBlade.Mission.Current!=null,
            "OpenNew failure before state push never invokes unsafe EndGame stack popping or direct game destruction");
    }
}
