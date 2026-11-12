using System.Linq;
using System.Xml;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;
using Bannerlord.UIExtenderEx.ViewModels;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu;

namespace BannerlordAnimationRender
{
    [ViewModelMixin("RefreshItems")]
    public sealed class GameDirectorEscapeMixin : BaseViewModelMixin<EscapeMenuVM>
    {
        public GameDirectorEscapeMixin(EscapeMenuVM vm) : base(vm) { }

        [DataSourceProperty]
        public bool GameDirectorEscAvailable
        {
            get
            {
                var source = ViewModel;
                return !GameNetwork.IsMultiplayer && Mission.Current != null && source != null &&
                    source.MenuItems != null && source.MenuItems.Any(item => item is GameDirectorEscapeMenuItem);
            }
        }

        [DataSourceProperty]
        public string GameDirectorEscHint
        {
            get { return "导演模式使用当前场景，返回后继续留在游戏中。"; }
        }

        public override void OnRefresh()
        {
            OnPropertyChanged(nameof(GameDirectorEscAvailable));
            OnPropertyChanged(nameof(GameDirectorEscHint));
        }
    }

    // Existing Esc movie receives one real bound hint. Never replace a game XML
    // file or the native MenuItems list; all original menu controls remain intact.
    [PrefabExtension("EscapeMenu", "/Prefab/Window/Widget/Children/Widget[@Id='EscapeMenu']/Children")]
    public sealed class GameDirectorEscapeHintPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type { get { return InsertType.Child; } }
        public override int Index { get { return 1; } }

        [PrefabExtensionXmlNode]
        public XmlNode GetContent()
        {
            var document = new XmlDocument();
            document.LoadXml("<TextWidget Id=\"BARDirectorEscHint\" WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"Fixed\" SuggestedHeight=\"45\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Bottom\" MarginBottom=\"30\" MarginLeft=\"45\" MarginRight=\"45\" Brush=\"GameTip.Text\" Text=\"@GameDirectorEscHint\" IsVisible=\"@GameDirectorEscAvailable\" />");
            return document.DocumentElement;
        }
    }
}
