using System;
using System.Globalization;
using System.Linq;
using TaleWorlds.Core.ViewModelCollection;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    public interface IGameDirectorCharacterEditor
    {
        CharacterViewModel CreateCharacterPreview(string id, string[] equipment, GameDirectorCharacterAppearance appearance, out GameDirectorCharacterAppearance resolved);
        void EditCharacterFace(string id, string[] equipment, GameDirectorCharacterAppearance appearance, Action<GameDirectorCharacterAppearance> completed);
    }

    public sealed partial class GameDirectorUiVM
    {
        private IGameDirectorCharacterEditor _characterEditor;
        private GameDirectorCharacterAppearance _characterAppearance;
        private CharacterViewModel _characterPreview;
        private string _characterDraftId, _characterAgeText = "30", _characterComposerHint = "先选择一个原版人物模板，再捏脸、调整年龄并试穿装备。";
        private bool _characterComposerVisible, _characterPreviewReady, _characterUiFinalized;
        private int _characterStep;
        private static readonly string[] CharacterEquipmentKeys = { "head", "body", "leg", "gloves", "cape", "weapon0", "weapon1", "weapon2", "weapon3" };
        private static readonly string[] CharacterEquipmentLabels = { "头部", "身体", "腿部", "手套", "披风", "武器一", "武器二", "武器三", "武器四" };

        public void ConfigureCharacterEditor(IGameDirectorCharacterEditor editor) { _characterEditor = editor; }
        [DataSourceProperty] public MBBindingList<GameDirectorUiChoiceVM> CharacterEquipmentControls { get; private set; } = new MBBindingList<GameDirectorUiChoiceVM>();
        [DataSourceProperty] public CharacterViewModel CharacterPreview { get { return _characterPreview; } }
        [DataSourceProperty] public bool CharacterPreviewReady { get { return _characterPreviewReady; } }
        [DataSourceProperty] public bool CharacterComposerVisible { get { return _characterComposerVisible; } private set { if (_characterComposerVisible != value) MarkScenePointerHandled(); _characterComposerVisible = value; OnPropertyChangedWithValue(value, "CharacterComposerVisible"); OnPropertyChanged("WorkspaceVisible"); OnPropertyChanged("WorkspaceEnabled"); OnPropertyChanged("WorkspaceModalVisible"); } }
        [DataSourceProperty] public bool CharacterTemplateStep { get { return _characterStep == 0; } }
        [DataSourceProperty] public bool CharacterAppearanceStep { get { return _characterStep == 1; } }
        [DataSourceProperty] public bool CharacterEquipmentStep { get { return _characterStep == 2; } }
        [DataSourceProperty] public string CharacterComposerTitle { get { return "人物工坊 · 模板、外观与装备"; } }
        [DataSourceProperty] public string CharacterTemplateName { get { return Name("character", "尚未选择人物模板"); } }
        [DataSourceProperty] public string CharacterComposerHint { get { return _characterComposerHint; } }
        [DataSourceProperty] public string CharacterAgeText
        {
            get { return _characterAgeText; }
            set
            {
                _characterAgeText = (value ?? "").Substring(0, Math.Min(5, (value ?? "").Length)); OnPropertyChangedWithValue(_characterAgeText, "CharacterAgeText");
                float age; if (_characterAppearance != null && float.TryParse(_characterAgeText, NumberStyles.Float, CultureInfo.InvariantCulture, out age) && GameDirectorCommand.Finite(age) && age >= 18 && age <= 100)
                { _characterAppearance.Age = age; RefreshCharacterComposer(); }
            }
        }
        public void ExecuteOpenCharacterComposer() { PreparePlacementTool(); CharacterComposerVisible = true; SetCharacterStep(0); RefreshCharacterComposer(); }
        public void ExecuteCloseCharacterComposer() { CharacterComposerVisible = false; if (_characterPreview != null) _characterPreview.IsTableauEnabled = false; }
        public void ExecuteCharacterTemplateStep() { SetCharacterStep(0); }
        public void ExecuteCharacterAppearanceStep() { SetCharacterStep(1); }
        public void ExecuteCharacterEquipmentStep() { SetCharacterStep(2); }
        private void SetCharacterStep(int step) { _characterStep = step; OnPropertyChanged("CharacterTemplateStep"); OnPropertyChanged("CharacterAppearanceStep"); OnPropertyChanged("CharacterEquipmentStep"); }
        public void ExecuteCharacterChooseTemplate() { OpenPicker("character", "选择人物模板 · 全部"); }
        public void ExecuteCharacterSoldiers() { OpenPicker("character", "选择原版士兵"); FilterText = "士兵"; }
        public void ExecuteCharacterLords() { OpenPicker("character", "选择领主与英雄"); FilterText = "领主"; }
        public void ExecuteCharacterKings() { OpenPicker("character", "选择国王与国家领袖"); FilterText = "国王"; }
        public void ExecuteCharacterCopySelected()
        {
            var actor = _state == null ? null : _state.Actors.FirstOrDefault(a => a.Id == _actorId);
            if (actor == null) { CharacterHint("请先在场景中选择一个人物。"); return; }
            _ids["character"] = actor.CharacterId; _names["character"] = ActorName(actor); _characterDraftId = actor.CharacterId;
            _characterAppearance = actor.CharacterAppearance == null ? null : actor.CharacterAppearance.Copy();
            for (int i = 0; i < CharacterEquipmentKeys.Length; i++) { _ids[CharacterEquipmentKeys[i]] = actor.EquipmentIds == null || i >= actor.EquipmentIds.Length ? "" : actor.EquipmentIds[i]; _names.Remove(CharacterEquipmentKeys[i]); }
            RefreshControls(); CharacterHint("已复制选中人物的外观与装备；放置时创建独立人物。");
        }
        public void ExecuteCharacterAgeLess() { ChangeCharacterAge(-1); }
        public void ExecuteCharacterAgeMore() { ChangeCharacterAge(1); }
        private void ChangeCharacterAge(float amount) { if (_characterAppearance == null) { CharacterHint("请先选择人物模板。"); return; } CharacterAgeText = Math.Max(18, Math.Min(100, _characterAppearance.Age + amount)).ToString("0.#", CultureInfo.InvariantCulture); }
        public void ExecuteCharacterEditFace()
        {
            if (!RequireCharacterDraft()) return;
            try
            {
                string id = _characterDraftId;
                _characterPreview.IsTableauEnabled = false;
                _characterEditor.EditCharacterFace(id, CharacterEquipmentIds(), _characterAppearance.Copy(), result =>
                {
                    if (_characterUiFinalized || _characterDraftId != id) return;
                    if (result != null) _characterAppearance = result.Copy();
                    RefreshCharacterComposer(); CharacterHint(result == null ? "已取消捏脸；保留进入捏脸前的人物外观。" : "已保存捏脸结果；可继续调整年龄与装备。");
                });
            }
            catch (Exception error) { _characterPreview.IsTableauEnabled = true; CharacterHint("捏脸界面未能打开：" + error.Message); }
        }
        public void ExecuteCharacterPlace()
        {
            if (!RequireCharacterDraft()) return;
            float age;
            if (!float.TryParse(_characterAgeText, NumberStyles.Float, CultureInfo.InvariantCulture, out age) || !GameDirectorCommand.Finite(age) || age < 18 || age > 100) { CharacterHint("年龄请输入 18–100 岁。"); return; }
            _characterAppearance.Age = age;
            Send(new GameDirectorCommand { Op = "spawn_actor", CharacterId = _characterDraftId, EquipmentIds = CharacterEquipmentIds(), CharacterAppearance = _characterAppearance.Copy() });
            ExecuteCloseCharacterComposer();
        }
        private bool RequireCharacterDraft() { if (_characterEditor != null && _characterPreviewReady && _characterAppearance != null && _characterDraftId == Id("character")) return true; CharacterHint("请先选择人物模板并等待预览就绪。"); return false; }
        private string[] CharacterEquipmentIds() { return CharacterEquipmentKeys.Select(Id).ToArray(); }
        private void CharacterHint(string value) { _characterComposerHint = value; OnPropertyChanged("CharacterComposerHint"); }
        private void RefreshCharacterComposer()
        {
            if (!CharacterComposerVisible || _characterUiFinalized) return;
            CharacterEquipmentControls.Clear();
            for (int i = 0; i < CharacterEquipmentKeys.Length; i++) { string key = CharacterEquipmentKeys[i], label = CharacterEquipmentLabels[i]; CharacterEquipmentControls.Add(new GameDirectorUiChoiceVM(label + " · " + Name(key, "模板装备"), () => OpenPicker(key, "试穿装备 · " + label))); }
            OnPropertyChanged("CharacterTemplateName");
            string id = Id("character");
            if (_characterDraftId != id) { _characterDraftId = id; _characterAppearance = null; }
            if (_characterEditor == null || string.IsNullOrEmpty(id)) { SetCharacterPreview(null); return; }
            try
            {
                GameDirectorCharacterAppearance resolved;
                CharacterViewModel preview = _characterEditor.CreateCharacterPreview(id, CharacterEquipmentIds(), _characterAppearance, out resolved);
                _characterAppearance = resolved.Copy(); _characterAgeText = resolved.Age.ToString("0.#", CultureInfo.InvariantCulture); OnPropertyChanged("CharacterAgeText");
                SetCharacterPreview(preview); CharacterHint("拖动预览查看人物。捏脸仅修改工坊副本；装备在放置之前可以反复试穿。");
            }
            catch (Exception error) { SetCharacterPreview(null); CharacterHint("人物预览失败：" + error.Message); }
        }
        private void SetCharacterPreview(CharacterViewModel preview)
        {
            if (_characterPreview != null) { _characterPreview.IsTableauEnabled = false; _characterPreview.OnFinalize(); }
            _characterPreview = preview; _characterPreviewReady = preview != null;
            OnPropertyChanged("CharacterPreview"); OnPropertyChanged("CharacterPreviewReady");
        }
        public override void OnFinalize() { _characterUiFinalized = true; SetCharacterPreview(null); base.OnFinalize(); }
    }
}
