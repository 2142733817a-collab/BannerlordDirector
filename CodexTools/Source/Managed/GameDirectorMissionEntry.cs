using System;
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

namespace BannerlordAnimationRender
{
    // The native menu loads its movie before AddLayer. Its public binding list
    // can accept one more item without replacing the menu or intercepting code.
    internal sealed class GameDirectorMissionEntry
    {
        private MissionScreen _screen;
        private GauntletLayer _menuLayer;
        private MBBindingList<EscapeMenuItemVM> _items;
        private bool _refresh;
        private InputKey _openKey;
        private string _keyName;

        internal static void AttachToExistingMission(Mission mission)
        {
            if (mission == null || GameNetwork.IsMultiplayer || mission.GetMissionBehavior<GameDirectorMissionView>() != null) return;
            var escape = mission.GetMissionBehavior<MissionGauntletSingleplayerEscapeMenu>();
            var screen = escape == null ? null : escape.MissionScreen;
            if (screen == null || !ReferenceEquals(screen.Mission, mission)) return;
            // OnMissionBehaviorInitialize runs between OnMissionAfterStarting
            // (register views) and OnMissionLoadingFinished (initialize them).
            // Calling AddMissionView here would initialize this view twice.
            var view = new GameDirectorMissionView(false);
            mission.AddMissionBehavior(view);
            screen.RegisterView(view);
        }

        internal void Bind(MissionScreen screen)
        {
            Unbind();
            if (screen == null || GameNetwork.IsMultiplayer) return;
            _screen = screen;
            screen.OnAddLayer += OnLayerAdded;
            screen.OnRemoveLayer += OnLayerRemoved;
        }

        internal void Unbind()
        {
            if (_screen != null)
            {
                _screen.OnAddLayer -= OnLayerAdded;
                _screen.OnRemoveLayer -= OnLayerRemoved;
            }
            ReleaseMenu();
            _screen = null;
        }

        private void OnLayerAdded(ScreenLayer layer)
        {
            try
            {
                var gauntlet = layer as GauntletLayer;
                if (gauntlet == null || gauntlet.Name != "MissionEscapeMenu" || !IsCurrent() ||
                    !GameDirectorDefaults.Read().EnableMissionEntry) return;
                var escape = _screen.Mission.GetMissionBehavior<MissionGauntletSingleplayerEscapeMenu>();
                if (escape == null || !escape.IsActive) return;
                var menu = gauntlet.GetMovieIdentifier("EscapeMenu")?.DataSource as EscapeMenuVM;
                if (menu == null || menu.MenuItems == null) return;
                ReleaseMenu();
                _menuLayer = gauntlet;
                _items = menu.MenuItems;
                _items.ListChanged += OnItemsChanged;
                EnsureMenuItem();
            }
            catch (Exception error)
            {
                ReleaseMenu();
                SubModule.Log("Director menu unavailable: " + error);
            }
        }

        private void OnItemsChanged(object sender, ListChangedEventArgs args)
        {
            // HideBattleUI can reset the list while the movie is still open.
            // Wait until native RefreshItems has finished repopulating it.
            if (args.ListChangedType == ListChangedType.Reset) _refresh = true;
        }

        private void EnsureMenuItem()
        {
            _refresh = false;
            if (_items == null || !IsCurrent()) return;
            foreach (var item in _items) if (item is DirectorMenuItem) return;
            var entry = new DirectorMenuItem(_screen.Mission);
            entry.RefreshValues();
            _items.Insert(Math.Min(1, _items.Count), entry);
        }

        private void OnLayerRemoved(ScreenLayer layer)
        {
            if (ReferenceEquals(layer, _menuLayer)) ReleaseMenu();
        }

        private void ReleaseMenu()
        {
            if (_items != null) _items.ListChanged -= OnItemsChanged;
            _items = null;
            _menuLayer = null;
            _refresh = false;
        }

        private bool IsCurrent()
        {
            return _screen != null && !GameNetwork.IsMultiplayer && _screen.Mission != null &&
                !_screen.Mission.MissionEnded && ReferenceEquals(_screen.Mission, Mission.Current);
        }

        internal bool IsOpenKeyPressed(IInputContext input)
        {
            if (_refresh)
            {
                try { EnsureMenuItem(); }
                catch (Exception error) { ReleaseMenu(); SubModule.Log("Director menu refresh failed: " + error); }
            }
            if (input == null || _menuLayer != null || !IsCurrent() || _screen.IsFocusLost ||
                _screen.IsConversationActive || _screen.IsPhotoModeEnabled || _screen.IsDeploymentActive ||
                _screen.Mission.Mode == MissionMode.CutScene || ScreenManager.TopScreen != _screen) return false;
            var focus = ScreenManager.FocusedLayer;
            if (focus != null && focus.IsActive && !focus.IsFinalized && focus != _screen.SceneLayer && (focus.IsFocusLayer || focus.IsFocusedOnInput())) return false;
            string key = GameDirectorDefaults.Read().OpenKey;
            if (key != _keyName)
            {
                _keyName = key;
                if (!Enum.TryParse(key, out _openKey)) _openKey = InputKey.F10;
            }
            return input.IsKeyPressed(_openKey) &&
                !input.IsKeyDown(InputKey.LeftControl) && !input.IsKeyDown(InputKey.RightControl) &&
                !input.IsKeyDown(InputKey.LeftAlt) && !input.IsKeyDown(InputKey.RightAlt) &&
                !input.IsKeyDown(InputKey.LeftShift) && !input.IsKeyDown(InputKey.RightShift);
        }

        private sealed class DirectorMenuItem : EscapeMenuItemVM
        {
            internal DirectorMenuItem(Mission mission) : base(new TextObject("导演模式"),
                ignored => GameDirectorEntry.OpenInExistingMission(mission), mission,
                () => new Tuple<bool, TextObject>(!ReferenceEquals(Mission.Current, mission) || mission.MissionEnded || GameNetwork.IsMultiplayer,
                    new TextObject("当前单人场景已结束。")), false) { }
        }
    }
}
