using System;
using System.Collections.Generic;
using System.Linq;
using BannerlordAnimationRender;
using TaleWorlds.Core.ViewModelCollection;

internal static class GameUiCharacterContracts
{
    private sealed class Session : IGameDirectorUiSession, IGameDirectorCharacterEditor
    {
        internal string LastKind, LastSearch;
        internal Action<GameDirectorCharacterAppearance> Finished;
        internal GameDirectorCharacterAppearance LastAppearance;
        internal string[] LastEquipment;
        internal readonly List<GameDirectorCommand> Commands = new List<GameDirectorCommand>();
        internal GameDirectorState State = new GameDirectorState { CatalogState = "ready", Actors = new GameDirectorActorInfo[0] };
        public GameDirectorState ReadState() { return State; }
        public GameDirectorResourcePage ReadResources(string kind, int offset, int limit, string search, int actorId)
        { LastKind = kind; LastSearch = search; return new GameDirectorResourcePage { State = "ready", Total = 2, Items = new[] { new DirectorResourceInfo { Kind = kind, Id = kind + "_0", Name = "模板甲" }, new DirectorResourceInfo { Kind = kind, Id = kind + "_1", Name = "模板乙" } } }; }
        public string Enqueue(GameDirectorCommand command) { Commands.Add(command.Copy()); return "queued"; }
        public CharacterViewModel CreateCharacterPreview(string id, string[] equipment, GameDirectorCharacterAppearance appearance, out GameDirectorCharacterAppearance resolved)
        {
            LastEquipment = (string[])equipment.Clone();
            resolved = appearance == null ? new GameDirectorCharacterAppearance { Keys = new ulong[8], Age = 35, Race = 0, Weight = .5f, Build = .6f } : appearance.Copy();
            LastAppearance = resolved.Copy(); return new CharacterViewModel { CharStringId = id, IsTableauEnabled = true };
        }
        public void EditCharacterFace(string id, string[] equipment, GameDirectorCharacterAppearance appearance, Action<GameDirectorCharacterAppearance> completed) { LastAppearance = appearance.Copy(); Finished = completed; }
    }
    internal static void Verify(Action<bool, string> check)
    {
        var session = new Session(); var vm = new GameDirectorUiVM(session, null); vm.ConfigureCharacterEditor(session);
        vm.ExecuteOpenCharacterComposer();
        check(vm.CharacterPreviewPlaceholder, "composer preserves a placeholder before native preview is ready");
        check(vm.CharacterComposerVisible && !vm.CharacterPreviewReady, "composer starts without an invented character");
        check(session.Commands.Count == 1 && session.Commands[0].Op == "cancel_tool", "opening composer only cancels the previous scene tool");
        int beforePlacement = session.Commands.Count; vm.ExecuteCharacterPlace(); check(session.Commands.Count == beforePlacement, "composer refuses placement without a ready draft");
        vm.ExecuteCharacterChooseTemplate(); vm.Choices[0].ExecuteSelect();
        check(!vm.CharacterPreviewPlaceholder, "template preview replaces its placeholder");
        check(vm.CharacterPreviewReady && vm.CharacterPreview.CharStringId == "character_0", "selecting a template builds native-preview model");
        check(vm.CharacterEquipmentControls.Count == 9 && session.LastEquipment.All(string.IsNullOrEmpty), "composer begins with nine template equipment slots");
        vm.ExecuteCharacterAppearanceStep(); vm.CharacterAgeText = "56";
        check(vm.CharacterAppearanceStep && session.LastAppearance.Age == 56, "age changes rebuild preview draft");
        vm.CharacterAgeText = "NaN"; beforePlacement = session.Commands.Count; vm.ExecuteCharacterPlace(); check(session.Commands.Count == beforePlacement, "invalid typed age blocks actor placement");
        vm.CharacterAgeText = "56"; vm.ExecuteCharacterEditFace();
        check(session.Finished != null && !vm.CharacterPreview.IsTableauEnabled, "face editor receives isolated draft while preview is disabled");
        var changed = session.LastAppearance.Copy(); changed.Keys[3] = 900; changed.IsFemale = true; session.Finished(changed);
        check(vm.CharacterPreview.IsTableauEnabled && session.LastAppearance.Keys[3] == 900 && session.LastAppearance.IsFemale, "accepted face updates only draft and restores preview");
        vm.ExecuteCharacterEditFace(); session.Finished(null);
        check(vm.CharacterPreview.IsTableauEnabled && session.LastAppearance.Keys[3] == 900, "cancel preserves prior face and restores preview");
        vm.ExecuteCharacterEquipmentStep(); vm.CharacterEquipmentControls[0].ExecuteSelect(); vm.Choices[2].ExecuteSelect();
        check(vm.CharacterEquipmentStep && session.LastEquipment[0] == "head_0", "equipment chooser previews the selected exact item ID");
        vm.ExecuteCharacterPlace(); var spawned = session.Commands.Last();
        check(spawned.Op == "spawn_actor" && spawned.Position == null && spawned.CharacterId == "character_0" && spawned.EquipmentIds[0] == "head_0", "composer sends one ground-placement command with selected template and equipment");
        check(spawned.CharacterAppearance.Keys[3] == 900 && spawned.CharacterAppearance.Age == 56 && spawned.CharacterAppearance.IsFemale, "spawn command includes accepted face and age");
        check(!vm.CharacterComposerVisible && !vm.CharacterPreview.IsTableauEnabled, "placing closes composer and disables hidden preview");
        vm.ExecuteOpenCharacterComposer(); vm.ExecuteCharacterChooseTemplate(); vm.Choices[1].ExecuteSelect();
        check(session.LastAppearance.Keys[3] == 0 && session.LastAppearance.Age == 35, "changing character template resets only its face draft");
        vm.ExecuteCharacterSoldiers(); check(session.LastKind == "character" && session.LastSearch == "士兵", "soldier button filters native character catalog");
        vm.ExecuteCharacterLords(); check(session.LastSearch == "领主", "lord button filters native character catalog");
        vm.ExecuteCharacterKings(); check(session.LastSearch == "国王", "king button filters native character catalog");
        vm.ExecuteClosePicker(); vm.ExecuteCharacterEditFace(); Action<GameDirectorCharacterAppearance> late = session.Finished; vm.OnFinalize(); late(changed);
        check(!vm.CharacterPreviewReady && vm.CharacterPreview == null, "late native face callback cannot revive a finalized UI");
    }
}
