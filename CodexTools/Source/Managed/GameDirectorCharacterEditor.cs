using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.GauntletUI.BodyGenerator;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.ScreenSystem;

namespace BannerlordAnimationRender
{
    internal static class GameDirectorCharacterBody
    {
        internal static GameDirectorCharacterAppearance Capture(BodyProperties value, int race, bool female)
        {
            return new GameDirectorCharacterAppearance { Keys = new[] { value.KeyPart1, value.KeyPart2, value.KeyPart3, value.KeyPart4, value.KeyPart5, value.KeyPart6, value.KeyPart7, value.KeyPart8 },
                Age = Math.Max(18, Math.Min(100, value.Age)), Weight = value.Weight, Build = value.Build, Race = race, IsFemale = female }.Copy();
        }
        internal static BodyProperties Restore(GameDirectorCharacterAppearance value)
        {
            value = value.Copy();
            if (value.Race >= TaleWorlds.Core.FaceGen.GetRaceCount()) throw new ArgumentException("当前游戏未加载该人物种族。");
            ulong[] k = value.Keys;
            return new BodyProperties(new DynamicBodyProperties(value.Age, value.Weight, value.Build), new StaticBodyProperties(k[0], k[1], k[2], k[3], k[4], k[5], k[6], k[7]));
        }
    }

    // Never registered with MBObjectManager. BodyGenerator.SaveCurrentCharacter can
    // only write this private draft, not the original character or a campaign Hero.
    internal sealed class GameDirectorCharacterDraft : BasicCharacterObject
    {
        private BodyProperties _body;
        private readonly Equipment _equipment;
        private readonly TextObject _name;
        internal GameDirectorCharacterDraft(BasicCharacterObject source, Equipment equipment, GameDirectorCharacterAppearance appearance)
        {
            _name = source.Name; _equipment = equipment.Clone(); Culture = source.Culture; Level = source.Level;
            Race = appearance.Race; IsFemale = appearance.IsFemale; _body = GameDirectorCharacterBody.Restore(appearance); Age = _body.Age;
        }
        public override TextObject Name { get { return _name; } }
        public override Equipment Equipment { get { return _equipment; } }
        public override Equipment FirstBattleEquipment { get { return _equipment; } }
        public override IEnumerable<Equipment> BattleEquipments { get { yield return _equipment; } }
        public override BodyProperties GetBodyProperties(Equipment equipment, int seed = -1) { return _body; }
        public override BodyProperties GetBodyPropertiesMin(bool returnBaseValue = false) { return _body; }
        public override BodyProperties GetBodyPropertiesMax(bool returnBaseValue = false) { return _body; }
        public override bool IsPlayerCharacter { get { return false; } }
        public override void UpdatePlayerCharacterBodyProperties(BodyProperties properties, int race, bool isFemale) { _body = properties; Race = race; IsFemale = isFemale; Age = properties.Age; }
    }

    // Base BodyGeneratorView.Done also edits Mission.Current.MainAgent. Reimplement
    // the interface so BOTH the native button and native keyboard handler dispatch
    // here. No prefix, global game state swap or player restoration is necessary.
    internal sealed class GameDirectorCharacterBodyView : BodyGeneratorView, IFaceGeneratorHandler
    {
        private readonly Action<bool> _requestExit;
        internal GameDirectorCharacterBodyView(GameDirectorCharacterDraft draft, Equipment equipment, Action<bool> requestExit)
            : base(() => requestExit(true), new TextObject("保存人物外观"), () => requestExit(false), new TextObject("取消"),
                draft, false, null, equipment.Clone(), () => 0, () => 1, () => 0)
        { _requestExit = requestExit; }
        void IFaceGeneratorHandler.Done() { _requestExit(true); }
        void IFaceGeneratorHandler.Cancel() { _requestExit(false); }
    }

    internal sealed class GameDirectorCharacterScreen : ScreenBase
    {
        private readonly GameDirectorCharacterDraft _draft;
        private readonly Equipment _equipment;
        private readonly Func<bool> _sessionAlive;
        private readonly Action<GameDirectorCharacterAppearance> _completed;
        private GameDirectorCharacterBodyView _view;
        private GameStateManager _gameStateManager;
        private bool _exitRequested, _accepted, _finalized, _sceneLayerAdded, _uiLayerAdded;
        internal GameDirectorCharacterScreen(GameDirectorCharacterDraft draft, Equipment equipment, Func<bool> sessionAlive, Action<GameDirectorCharacterAppearance> completed)
        { _draft = draft; _equipment = equipment.Clone(); _sessionAlive = sessionAlive; _completed = completed; }
        protected override void OnInitialize()
        {
            base.OnInitialize();
            _gameStateManager = Game.Current.GameStateManager;
            _gameStateManager.RegisterActiveStateDisableRequest(this);
            try
            {
                _view = new GameDirectorCharacterBodyView(_draft, _equipment, accepted => { _accepted = accepted; _exitRequested = true; });
                AddLayer(_view.SceneLayer); _sceneLayerAdded = true;
                AddLayer(_view.GauntletLayer); _uiLayerAdded = true; ScreenManager.TrySetFocus(_view.GauntletLayer);
            }
            catch
            {
                try { FinalizeView(); }
                finally { _gameStateManager.UnregisterActiveStateDisableRequest(this); _gameStateManager = null; }
                throw;
            }
        }
        protected override void OnFrameTick(float dt)
        {
            base.OnFrameTick(dt);
            if (!ReferenceEquals(ScreenManager.TopScreen, this)) return;
            if (!_sessionAlive()) { _accepted = false; _exitRequested = true; }
            if (!_exitRequested) _view.OnTick(dt);
            if (!_exitRequested || !ReferenceEquals(ScreenManager.TopScreen, this)) return;
            GameDirectorCharacterAppearance result = _accepted && _sessionAlive()
                ? GameDirectorCharacterBody.Capture(_view.BodyGen.CurrentBodyProperties, _view.BodyGen.Race, _view.BodyGen.IsFemale) : null;
            // Pop only after the native tick unwinds; its hotkey code still accesses
            // the face view immediately after calling the interface callback.
            ScreenManager.PopScreen();
            if (_sessionAlive()) _completed(result);
        }
        protected override void OnFinalize()
        {
            if (_finalized) return; _finalized = true;
            try { FinalizeView(); }
            finally { if (_gameStateManager != null) _gameStateManager.UnregisterActiveStateDisableRequest(this); _gameStateManager = null; base.OnFinalize(); }
        }
        private void FinalizeView()
        {
            var view = _view; _view = null; if (view == null) return;
            // ScreenBase.RemoveLayer synchronously finalizes SceneLayer. Native
            // face visuals/controllers must be released BEFORE that clears SceneView.
            try { view.OnFinalize(); }
            finally
            {
                try
                {
                    if (_uiLayerAdded) { _uiLayerAdded = false; ScreenManager.TryLoseFocus(view.GauntletLayer); RemoveLayer(view.GauntletLayer); }
                }
                finally { if (_sceneLayerAdded) { _sceneLayerAdded = false; RemoveLayer(view.SceneLayer); } }
            }
        }
    }

    public sealed partial class GameDirectorRuntime : IGameDirectorCharacterEditor
    {
        private static readonly int[] CharacterSlots = { 5, 6, 7, 8, 9, 0, 1, 2, 3 };
        private Equipment BuildCharacterEquipment(BasicCharacterObject character, string[] overrides)
        {
            Equipment equipment = (character.FirstBattleEquipment ?? character.Equipment ?? new Equipment()).Clone();
            if (overrides != null && overrides.Length != CharacterSlots.Length) throw new ArgumentException("装备需要九个槽位。");
            for (int i = 0; overrides != null && i < overrides.Length; i++)
            {
                string id = overrides[i]; if (string.IsNullOrEmpty(id)) continue;
                EquipmentIndex slot = (EquipmentIndex)CharacterSlots[i];
                if (id == "__none__") { equipment[slot] = EquipmentElement.Invalid; continue; }
                ItemObject item; if (!_items.TryGetValue(id, out item) || !Equipment.IsItemFitsToSlot(slot, item)) throw new ArgumentException("装备与人物槽位不匹配。");
                equipment[slot] = new EquipmentElement(item);
            }
            equipment[EquipmentIndex.Horse] = EquipmentElement.Invalid; equipment[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
            return equipment;
        }
        private BasicCharacterObject RequireCharacterTemplate(string id)
        {
            AssertThread(); if (!IsLive) throw new InvalidOperationException("当前场景已结束。");
            BasicCharacterObject character; if (!_characters.TryGetValue(id ?? "", out character)) throw new ArgumentException("请先选择已加载的人物模板。");
            return character;
        }
        public CharacterViewModel CreateCharacterPreview(string id, string[] overrides, GameDirectorCharacterAppearance appearance, out GameDirectorCharacterAppearance resolved)
        {
            BasicCharacterObject character = RequireCharacterTemplate(id);
            Equipment equipment = BuildCharacterEquipment(character, overrides);
            resolved = appearance == null ? GameDirectorCharacterBody.Capture(character.GetBodyProperties(equipment, 0), character.Race, character.IsFemale) : appearance.Copy();
            BodyProperties body = GameDirectorCharacterBody.Restore(resolved);
            var preview = new CharacterViewModel(CharacterViewModel.StanceTypes.None) { CharStringId = id, BodyProperties = body.ToString(),
                IsFemale = resolved.IsFemale, Race = resolved.Race, IsTableauEnabled = true, IsHidden = false,
                ArmorColor1 = character.Culture == null ? uint.MaxValue : character.Culture.Color,
                ArmorColor2 = character.Culture == null ? uint.MaxValue : character.Culture.Color2 };
            preview.SetEquipment(equipment); return preview;
        }
        public void EditCharacterFace(string id, string[] overrides, GameDirectorCharacterAppearance appearance, Action<GameDirectorCharacterAppearance> completed)
        {
            BasicCharacterObject character = RequireCharacterTemplate(id);
            if (appearance == null) throw new ArgumentException("人物预览尚未准备好。");
            // Stock singleplayer face view dereferences all ten templates in its
            // constructor. Fail before allocating native scenes when absent.
            for (int i = 0; i < 10; i++) if (Game.Current.ObjectManager.GetObject<BasicCharacterObject>("facgen_template_test_char_" + i) == null)
                throw new InvalidOperationException("原版捏脸模板未加载，请启用 SandBoxCore 并重新进入导演场景。");
            Equipment equipment = BuildCharacterEquipment(character, overrides);
            var draft = new GameDirectorCharacterDraft(character, equipment, appearance.Copy());
            var screen = new GameDirectorCharacterScreen(draft, equipment, () => IsLive, completed);
            try { ScreenManager.PushScreen(screen); }
            catch
            {
                // ScreenManager adds the screen before calling OnInitialize. If
                // initialization fails, remove only our own failed screen.
                if (ReferenceEquals(ScreenManager.TopScreen, screen)) ScreenManager.PopScreen();
                throw;
            }
        }
    }
}
