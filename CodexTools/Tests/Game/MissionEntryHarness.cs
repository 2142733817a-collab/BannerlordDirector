// Synthetic public peers for exercising the production event listener without
// constructing a native Mission, window, or engine state.
using System;
using System.Collections.Generic;
using BannerlordAnimationRender;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu;
using TaleWorlds.ScreenSystem;

namespace TaleWorlds.Core { public enum MissionMode { Normal, CutScene } }
namespace TaleWorlds.Localization { public class TextObject { public TextObject(string text) { } } }
namespace TaleWorlds.InputSystem
{
    public enum InputKey { F10, F11, LeftAlt, RightAlt, LeftControl, RightControl, LeftShift, RightShift }
    public interface IInputContext { bool IsKeyPressed(InputKey key); bool IsKeyDown(InputKey key); }
    public sealed class Keys : IInputContext
    {
        public InputKey Key = InputKey.F10;
        public InputKey? Modifier;
        public bool IsKeyPressed(InputKey key) { return Key == key; }
        public bool IsKeyDown(InputKey key) { return Modifier == key; }
    }
}
namespace TaleWorlds.Library
{
    public enum ListChangedType { Reset, ItemAdded }
    public sealed class ListChangedEventArgs : EventArgs { public ListChangedType ListChangedType; }
    public class MBBindingList<T> : System.Collections.ObjectModel.Collection<T>
    {
        public event EventHandler<ListChangedEventArgs> ListChanged;
        public bool Observed { get { return ListChanged != null; } }
        protected override void ClearItems() { base.ClearItems(); ListChanged?.Invoke(this, new ListChangedEventArgs()); }
        protected override void InsertItem(int index, T value)
        {
            base.InsertItem(index, value);
            ListChanged?.Invoke(this, new ListChangedEventArgs { ListChangedType = ListChangedType.ItemAdded });
        }
    }
}
namespace TaleWorlds.ScreenSystem
{
    public class ScreenLayer
    {
        public string Name;
        public bool IsFocusLayer, IsFinalized;
        public bool IsActive = true;
        public bool IsFocusedOnInput() { return IsFocusLayer; }
    }
    public static class ScreenManager { public static MissionScreen TopScreen; public static ScreenLayer FocusedLayer; }
}
namespace TaleWorlds.Engine.GauntletUI
{
    public class GauntletLayer : ScreenLayer
    {
        public object DataSource;
        public GauntletLayer GetMovieIdentifier(string name) { return name == "EscapeMenu" ? this : null; }
    }
}
namespace TaleWorlds.MountAndBlade
{
    public static class GameNetwork { public static bool IsMultiplayer; }
    public class Mission
    {
        public static Mission Current;
        public bool MissionEnded;
        public MissionMode Mode;
        public readonly List<object> Behaviors = new List<object>();
        public T GetMissionBehavior<T>() where T : class { return Behaviors.Find(b => b is T) as T; }
        public void AddMissionBehavior(object value) { Behaviors.Add(value); }
    }
}
namespace TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer
{
    public class MissionGauntletSingleplayerEscapeMenu { public MissionScreen MissionScreen; public bool IsActive; }
}
namespace TaleWorlds.MountAndBlade.View.Screens
{
    public class MissionScreen
    {
        public Mission Mission;
        public bool IsFocusLost, IsConversationActive, IsPhotoModeEnabled, IsDeploymentActive;
        public readonly ScreenLayer SceneLayer = new ScreenLayer();
        public event Action<ScreenLayer> OnAddLayer, OnRemoveLayer;
        public void Add(ScreenLayer layer) { OnAddLayer?.Invoke(layer); }
        public void Remove(ScreenLayer layer) { OnRemoveLayer?.Invoke(layer); }
        public int Registered;
        public void RegisterView(GameDirectorMissionView view) { Registered++; }
    }
}
namespace TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu
{
    public class EscapeMenuVM { public readonly MBBindingList<EscapeMenuItemVM> MenuItems = new MBBindingList<EscapeMenuItemVM>(); }
    public class EscapeMenuItemVM
    {
        private readonly Action<object> _execute;
        public EscapeMenuItemVM(TextObject item = null, Action<object> execute = null, object id = null, Func<Tuple<bool, TextObject>> disabled = null, bool positive = false) { _execute = execute; }
        public void RefreshValues() { }
        public void ExecuteAction() { _execute(null); }
    }
}
namespace BannerlordAnimationRender
{
    public static class GameDirectorDefaults
    {
        private static readonly GameDirectorDefaultValues Values = new GameDirectorDefaultValues();
        public static GameDirectorDefaultValues Read() { return Values; }
    }
    public static class GameDirectorEntry { public static Mission Opened; public static void OpenInExistingMission(Mission m) { Opened = m; } }
    public static class SubModule { public static void Log(string message) { throw new Exception(message); } }
    public class GameDirectorMissionView
    {
        public GameDirectorMissionView(bool open) { if (open) throw new Exception("existing mission opened eagerly"); }
    }
}

internal static class MissionEntryHarness
{
    private static int _checks;
    private static void Check(bool pass, string label) { if (!pass) throw new Exception(label); _checks++; }
    private static int Main()
    {
        var mission = Mission.Current = new Mission();
        var screen = ScreenManager.TopScreen = new MissionScreen { Mission = mission };
        GameDirectorMissionEntry.AttachToExistingMission(mission);
        Check(screen.Registered == 0, "mission without a singleplayer menu is untouched");
        var escape = new MissionGauntletSingleplayerEscapeMenu { MissionScreen = screen };
        mission.AddMissionBehavior(escape);
        GameNetwork.IsMultiplayer = true;
        GameDirectorMissionEntry.AttachToExistingMission(mission);
        Check(screen.Registered == 0, "multiplayer excluded");
        GameNetwork.IsMultiplayer = false;
        GameDirectorMissionEntry.AttachToExistingMission(mission);
        GameDirectorMissionEntry.AttachToExistingMission(mission);
        Check(screen.Registered == 1 && mission.Behaviors.Count == 2, "one passive registered view");
        var entry = new GameDirectorMissionEntry();
        entry.Bind(screen); entry.Bind(screen);
        var vm = new EscapeMenuVM();
        var original = new EscapeMenuItemVM();
        vm.MenuItems.Add(original); vm.MenuItems.Add(new EscapeMenuItemVM());
        var layer = new GauntletLayer { Name = "MissionEscapeMenu", DataSource = vm };
        var keys = new Keys();
        screen.Add(layer);
        Check(vm.MenuItems.Count == 2 && !vm.MenuItems.Observed, "inactive menu ignored");
        escape.IsActive = true;
        screen.Add(layer); screen.Add(layer);
        Check(vm.MenuItems.Count == 3 && vm.MenuItems[0] == original && vm.MenuItems.Observed, "original return item and unique entry");
        Check(!entry.IsOpenKeyPressed(keys), "open Esc menu blocks F10");
        vm.MenuItems[1].ExecuteAction();
        Check(GameDirectorEntry.Opened == mission, "same mission callback");
        vm.MenuItems.Clear(); vm.MenuItems.Add(original);
        Check(vm.MenuItems.Count == 1, "no reentrant insert during native refresh");
        entry.IsOpenKeyPressed(keys);
        Check(vm.MenuItems.Count == 2 && vm.MenuItems[0] == original, "recover on native item reset");
        screen.Remove(layer); vm.MenuItems.Clear();
        Check(!vm.MenuItems.Observed, "detach from old binding list");
        GameDirectorDefaults.Read().EnableMissionEntry = false;
        screen.Add(layer);
        Check(vm.MenuItems.Count == 0 && !vm.MenuItems.Observed, "disabled Esc entry respected");
        escape.IsActive = false;
        Check(entry.IsOpenKeyPressed(keys), "independent F10 access");
        foreach (InputKey modifier in new[]{InputKey.LeftControl,InputKey.RightControl,InputKey.LeftAlt,InputKey.RightAlt,InputKey.LeftShift,InputKey.RightShift})
        { keys.Modifier = modifier; Check(!entry.IsOpenKeyPressed(keys), "modified F10 ignored"); }
        keys.Modifier = null;
        GameDirectorDefaults.Read().OpenKey = "F11";
        Check(!entry.IsOpenKeyPressed(keys), "old key disabled");
        keys.Key = InputKey.F11;
        Check(entry.IsOpenKeyPressed(keys), "new key without restart");
        ScreenManager.FocusedLayer = new ScreenLayer { IsFocusLayer = true };
        Check(!entry.IsOpenKeyPressed(keys), "foreign focus");
        ScreenManager.FocusedLayer = screen.SceneLayer;
        screen.IsConversationActive = true;
        Check(!entry.IsOpenKeyPressed(keys), "conversation");
        screen.IsConversationActive = false;
        mission.Mode = MissionMode.CutScene;
        Check(!entry.IsOpenKeyPressed(keys), "cutscene");
        mission.Mode = MissionMode.Normal;
        mission.MissionEnded = true;
        Check(!entry.IsOpenKeyPressed(keys), "ended mission");
        mission.MissionEnded = false;
        GameDirectorDefaults.Read().EnableMissionEntry = true;
        escape.IsActive = true;
        entry.Unbind(); entry.Unbind(); screen.Add(layer);
        Check(!vm.MenuItems.Observed && vm.MenuItems.Count == 0 && !entry.IsOpenKeyPressed(keys), "complete teardown");
        Console.WriteLine("Native menu and input lifecycle: " + _checks + " synthetic checks passed.");
        return 0;
    }
}
