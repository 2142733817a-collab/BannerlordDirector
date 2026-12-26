"""Build native Gauntlet prefabs. Run with --check to verify committed output.

Reads the preserved v0.7.3 source snapshot, never the already generated output.
Runtime ships the generated XML only; all artwork references original sprites.
"""
import argparse
import importlib.util
from pathlib import Path
from copy import deepcopy as cp
import xml.etree.ElementTree as E

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / 'Source/GUI/Prefabs'
OLD = ROOT / 'Releases/ui-source-v0.7.3'
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--check',action='store_true',help='Fail if the source prefabs need regeneration.')
parser.add_argument('--only',choices=('BARGameDirector.xml','BARScenePicker.xml'),help='Generate or check one prefab independently.')
args=parser.parse_args()

def elem(tag='Widget', **attrs):
    return E.Element(tag, {k: str(v) for k, v in attrs.items()})
def kids(e):
    c = e.find('Children')
    return c if c is not None else E.SubElement(e, 'Children')
def text(value, height=36, size=20, **attrs):
    return elem('TextWidget', WidthSizePolicy='StretchToParent', HeightSizePolicy='Fixed', SuggestedHeight=height,
        Brush='Popup.Description.Text', **{'Brush.FontSize': size, 'Brush.TextHorizontalAlignment':'Left'}, Text=value,
        CanBreakWords='true', ClipContents='true', **attrs)
def hover_text(identifier,value,height,size):
    # Native ScrollingTextWidget measures actual font advances and only scrolls
    # on hover. Give it an explicit hit target even outside a ButtonWidget.
    host=elem(Id=identifier,WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',SuggestedHeight=height,
        DoNotPassEventsToChildren='true',ClipContents='true')
    kids(host).append(elem('ScrollingTextWidget',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        Brush='Popup.Description.Text',Text=value,MarginLeft=12,MarginRight=12,ClipContents='true',
        IsAutoScrolling='false',ScrollOnHoverWidget='..',DefaultTextHorizontalAlignment='Left',DoNotAcceptEvents='true',
        **{'Brush.FontSize':size,'Brush.TextHorizontalAlignment':'Left','Brush.TextVerticalAlignment':'Center'}))
    return host
def button(label, command, selected=None):
    b = elem('ButtonWidget', WidthSizePolicy='StretchToParent', HeightSizePolicy='Fixed', SuggestedHeight=44,
        MarginBottom=6, Brush='FaceGen.Generic.Button', DoNotPassEventsToChildren='true',
        ClipContents='true', UpdateChildrenStates='true', **{'Command.Click':command})
    if selected: b.set('IsSelected', '@'+selected)
    t=text(label, 36, 18, MarginLeft=12, MarginRight=12, MarginTop=4)
    t.set('Brush','Popup.Button.Text'); t.set('Brush.TextHorizontalAlignment','Center')
    kids(b).append(t)
    return b
def row(buttons):
    r=elem('ListPanel', WidthSizePolicy='StretchToParent', HeightSizePolicy='Fixed', SuggestedHeight=50,
        **{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    for i,b in enumerate(buttons):
        b.set('MarginRight', '6' if i < len(buttons)-1 else '0'); kids(r).append(b)
    return r
def listpanel(nodes, **attrs):
    p=elem('ListPanel', WidthSizePolicy='StretchToParent', HeightSizePolicy='CoverChildren',
        **{'StackLayout.LayoutMethod':'VerticalTopToBottom'}, **attrs)
    kids(p).extend(nodes); return p
def data_clone(node, source):
    x=cp(node); x.set('DataSource','{'+source+'}'); x.attrib.pop('IsVisible',None); return x
def prepare_template(tree):
    # Inquiries/MultiSelectionQueryPopup uses this solid black mask. It
    # belongs to the input blocker and contains no frame or decorative art.
    for p in tree.iter('Widget'):
        if p.get('Sprite') in ('BlankWhiteSquare','BlankWhiteSquare_9'):
            if p.get('Color','').startswith('#000000'):
                p.attrib.update(Sprite='BlankWhiteSquare_9',Color='#000000FF',AlphaFactor='0.7')
            else:
                p.attrib.pop('Sprite',None); p.attrib.pop('Color',None)
    for t in tree.iter('TextWidget'):
        if t.get('HeightSizePolicy') == 'CoverChildren': t.set('Brush.TextHorizontalAlignment','Left')
def scroll_body(template, name, content, visible=None):
    b=cp(template); b.set('Id', name+'Body')
    b.set('MarginTop','168'); b.set('MarginBottom','148'); b.set('MarginLeft','32'); b.set('MarginRight','32')
    if visible: b.set('IsVisible','@'+visible)
    scroll=b.find('.//ScrollablePanel'); scroll.set('Id',name+'Scroll'); scroll.set('VerticalScrollbar','..\\'+name+'Scrollbar')
    sb=b.find('Children/ScrollbarWidget'); sb.set('Id',name+'Scrollbar')
    inner=scroll.find('.//ListPanel[@Id="InnerPanel"]/Children'); inner.clear(); inner.extend(content)
    return b
def native_action(b):
    """Match the original widgets to their native sizes and states."""
    action=b.get('Command.Click')
    is_row=b.find('Children/ScrollingTextWidget[@Text="@Detail"]') is not None
    if is_row:
        # Exactly MultiSelectionQueryPopup's inquiry tuple, including its gap.
        b.attrib.update(WidthSizePolicy='Fixed',SuggestedWidth='447',SuggestedHeight='65',
            HorizontalAlignment='Center',MarginBottom='5',Brush='Popup.SelectionElement.Tuple')
    elif action in ('ExecuteEnter','ExecuteCharacterPlace','ExecuteConfirmOutput','ExecuteRecordFilm',
                    'ExecuteStageFilm','ExecuteWorkflowNext','ExecuteRecordManual','ExecuteApplyEnvironment','ExecuteApplyActorTransform'):
        b.set('Brush','Popup.Done.Button.NineGrid')
    elif action in ('ExecuteClose','ExecutePickerBack','ExecuteClosePicker','ExecuteCloseOutput','ExecuteCloseCharacterComposer',
                    'ExecutePreviousPage','ExecuteNextPage','ExecuteEditorReset','ExecuteReloadScenario',
                    'ExecuteClearBattle','ExecuteRemoveActor','ExecuteRemoveCamera'):
        b.set('Brush','Popup.Cancel.Button.NineGrid')
    elif b.get('IsSelected'):
        b.set('Brush','OrderOfBattle.Hero.Card')
    else:
        # Same button + label pair as CharacterCreationNarrativeStage.
        b.set('Brush','FaceGen.Generic.Button')
    b.set('UpdateChildrenStates','true')
    for t in kids(b):
        if t.tag not in ('TextWidget','ScrollingTextWidget'):continue
        if is_row:
            t.set('Brush','Popup.Tuple.Text' if t.get('Text')=='@Name' else 'Popup.Description.Text')
        else:
            t.set('Brush','Generic.Button.Text' if b.get('Brush')=='FaceGen.Generic.Button' else 'Popup.Button.Text')
            t.set('Brush.TextVerticalAlignment','Center')
    # A flexible inspector list can include very long identifiers. Its
    # original scrolling label handles those without widening its background.
    if action=='ExecuteSelect' and not is_row:
        if not b.get('MaxWidth'): b.set('MaxWidth','244' if b.get('SuggestedHeight')=='36' else '212')
        b.set('HorizontalAlignment','Center')

def scrollbars(tree):
    # Standard.ScrollablePanel. Both sprites reserve 10 + 10 horizontal units.
    for scroll in tree.iter('ScrollablePanel'):
        scroll.attrib.update(MarginRight='24',AutoAdjustScrollbarHandleSize='true',
            OnlyAcceptScrollEventIfCanScroll='true')
    for bar in tree.iter('ScrollbarWidget'):
        bar.attrib.update(SuggestedWidth='20',Sprite='scrollbar_9')
        bar.attrib.pop('Brush.Color',None)
        handle=bar.find('Children/Widget[@Id="ScrollbarHandle"]')
        handle.attrib.update(SuggestedWidth='20',SuggestedHeight='40',MinHeight='32',Sprite='scroll_button_9')
        handle.attrib.pop('Color',None)

def dialog_chrome(panel):
    children=kids(panel)
    for child in list(children):
        if child.get('Sprite') in ('frame_9','StdAssets\\Popup\\divider'):
            children.remove(child)
    panel.attrib.pop('Color',None);panel.attrib.pop('Sprite',None)
    # The two photographic canvases only belong on aspect-matched dialogs.
    # The other window shapes use BannerBuilder's tiled stone surface.
    art={'ScenePickerDialog':r'StdAssets\Popup\order_popup_canvas',
         'ResourcePickerDialog':r'StdAssets\Popup\canvas'}.get(panel.get('Id'))
    if art:
        panel.set('Sprite',art)
    else:
        children.insert(0,elem('BrushWidget',Id='DialogCanvas',WidthSizePolicy='StretchToParent',
            HeightSizePolicy='StretchToParent',Brush='Panel.Background',DoNotAcceptEvents='true',IsEnabled='false'))
    children.append(elem(Id='DialogTitleDivider',WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',
        SuggestedWidth=521,SuggestedHeight=23,HorizontalAlignment='Center',MarginTop=40,
        Sprite=r'StdAssets\Popup\divider',DoNotAcceptEvents='true',IsEnabled='false'))
    children.append(elem(Id='DialogFrame',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        Sprite='frame_9',DoNotAcceptEvents='true',IsEnabled='false'))

def prepare_output(out):
    # Keep the only path field wide. Browse sits beside it, and confirm stays
    # reachable in the footer even when a validation message needs scrolling.
    out.attrib.update(MaxWidth='600',MaxHeight='312')
    body=out.find('.//Widget[@Id="OutputDirectoryBody"]')
    body.attrib.update(MarginTop='72',MarginBottom='82')
    content=body.find('.//ListPanel[@Id="InnerPanel"]/Children')
    description,path,actions,status=content
    browse,confirm=actions.find('Children')
    browse.attrib.update(WidthSizePolicy='Fixed',SuggestedWidth='120')
    path.attrib.update(MarginBottom='4')
    description.set('Text','录制完成后，MP4 保存在这个文件夹。')
    for paragraph in (description,status):
        paragraph.attrib.update(MarginTop='0',MinHeight='24',MaxHeight='52',MarginBottom='6')
    content.clear()
    content.extend([description,row([path,browse]),status])
    footer=out.find('Children/ListPanel[@VerticalAlignment="Bottom"]/Children')
    close=footer.find('ButtonWidget')
    close.set('Command.Click','ExecuteCloseOutput')
    close.set('MarginRight','8')
    footer.append(confirm)

def prepare_resources(panel):
    # Search stays reachable when browsing a page of 128 entries. The list
    # viewport is exactly 6 * (65 + 5) high at every native scale.
    panel.attrib.update(MaxWidth='536',MaxHeight='644')
    body=panel.find('.//Widget[@Id="ChoicesBody"]')
    body.attrib.update(MarginTop='116',MarginBottom='108',Sprite='scrollable_field_9')
    content=body.find('.//ListPanel[@Id="InnerPanel"]/Children')
    search=content.find('Widget')
    content.remove(search)
    search.attrib.update(Id='ResourceSearch',MarginTop='66',MarginBottom='0')
    kids(panel).insert(1,search)

def style_dialog(panel):
    panel.attrib.update(WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',
        SuggestedWidth=panel.get('MaxWidth'),SuggestedHeight=panel.get('MaxHeight'))
    for child in kids(panel):
        child.attrib.update(MarginLeft='32',MarginRight='32')
        if child.tag=='ListPanel' and child.get('VerticalAlignment')=='Bottom':
            count=len(child.findall('Children/ButtonWidget'))
            child.attrib.update(MarginBottom='24',HorizontalAlignment='Center',
                MaxWidth='412' if panel.get('Id')=='CharacterComposerDialog' else str(count*176))
        if child.get('Text')=='@PageText':
            child.attrib.update(MarginBottom='74',SuggestedHeight='22')
            child.set('Brush.FontSize','15')
    dialog_chrome(panel)
    for b in panel.iter('ButtonWidget'):
        # Two-line choices need room for both name and ID. An equipment slot
        # has only a single line, despite sharing the ExecuteSelect command.
        two_lines=b.find('Children/ScrollingTextWidget[@Text="@Detail"]') is not None
        equipment=b.get('Command.Click')=='ExecuteSelect' and not two_lines
        b.attrib.update(SuggestedHeight='65' if two_lines else '36' if equipment else '40',MarginBottom='4')
        for t in list(b.iter('TextWidget'))+list(b.iter('ScrollingTextWidget')):
            t.set('Brush.FontSize','16')
            t.attrib.update(MarginLeft='12',MarginRight='12',MarginBottom='0')
            if two_lines:
                detail=t.get('Text')=='@Detail'
                t.attrib.update(HeightSizePolicy='Fixed',MarginTop='35' if detail else '7',
                    SuggestedHeight='22' if detail else '26')
                t.set('Brush.FontSize','15' if detail else '19')
            else:
                t.attrib.update(HeightSizePolicy='StretchToParent',MarginTop='0')
                t.attrib.pop('SuggestedHeight',None)
    for p in panel.iter('ListPanel'):
        if p.get('StackLayout.LayoutMethod')=='HorizontalLeftToRight' and p.get('HeightSizePolicy')=='Fixed':
            p.set('SuggestedHeight','58' if p.get('Id')=='AgeControls' else '44')
    for t in panel.iter('TextWidget'):
        if t.get('HeightSizePolicy')=='CoverChildren': t.set('Brush.FontSize','15')
    title=next(x for x in kids(panel) if x.tag=='TextWidget' and x.get('VerticalAlignment')!='Bottom')
    title.attrib.update(MarginTop='10',SuggestedHeight='32',Brush='Popup.Title.Text')
    title.set('Brush.FontSize','24')
    title.set('Brush.FontColor','#F3F5F8FF')
    title.set('Brush.TextHorizontalAlignment','Center')

def save(tree,name):
    if args.only and args.only != name: return
    out=tree.find('.//Widget[@Id="OutputDirectoryDialog"]')
    if out is not None: prepare_output(out)
    resource=tree.find('.//Widget[@Id="ResourcePickerDialog"]')
    if resource is not None: prepare_resources(resource)
    for identifier in ('CharacterComposerDialog','ResourcePickerDialog','OutputDirectoryDialog','SceneStartDialog','ScenePickerDialog'):
        panel=tree.find('.//Widget[@Id="'+identifier+'"]')
        if panel is not None: style_dialog(panel)
    for b in tree.iter('ButtonWidget'):
        native_action(b)
    scrollbars(tree)
    # Use the game's text field at its native dimensions where it fits.
    # Numeric controls use the original nine-slice instead of narrowing artwork.
    for wrapper in tree.iter('Widget'):
        edit=wrapper.find('Children/EditableTextWidget')
        if edit is None: continue
        wrapper.attrib.pop('Color',None)
        # text_box_9 has transparent top and bottom margins. At an outer
        # height of 40 the visible well is only about 18 units high.
        wrapper.attrib.update(Sprite='text_box_9',HeightSizePolicy='Fixed',SuggestedHeight='54',
            ClipContents='true',DoNotAcceptEvents='true')
        full=wrapper.get('Id') in ('SceneSearch','ResourceSearch') or edit.get('RealText')=='@OutputDirectory'
        if full:
            wrapper.attrib.update(WidthSizePolicy='Fixed',SuggestedWidth='370',SuggestedHeight='40',HorizontalAlignment='Center',
                Sprite=r'StdAssets\Popup\text_input')
        inset='6' if full else '11'
        edit.attrib.update(MarginLeft='16',MarginRight='16',MarginTop=inset,MarginBottom=inset)
        edit.set('Brush.FontSize','17')
        edit.set('Brush.TextVerticalAlignment','Center')
    for node in tree.iter():
        # Keep native fonts and their default, hover, selected and disabled
        # colours. Projected axis labels still inherit their live axis colour.
        if node.get('Brush.FontColor') != '@Color': node.attrib.pop('Brush.FontColor',None)
    E.indent(tree,space='  ')
    # The repository intentionally preserves the Windows XML line endings.
    data=E.tostring(tree.getroot(),encoding='utf-8',xml_declaration=True).replace(b'\n',b'\r\n')
    if args.check:
        if (SRC/name).read_bytes()!=data:
            raise SystemExit(f'{name} has changed. Run Build-WorkspaceUi.py to regenerate it.')
    else:
        (SRC/name).write_bytes(data)


g=E.parse(OLD/'BARGameDirector.xml')
prepare_template(g)
rootchildren=g.find('Window/Widget/Children')
side=rootchildren.find('Widget[@Id="DirectorSidebar"]')
rootchildren.remove(side)
body=side.find('.//Widget[@Id="DirectorBody"]')
nodes=list(body.find('.//ListPanel[@Id="InnerPanel"]/Children'))
# Only the current two-dock workspace and its dialogs are emitted.
editor_spec=importlib.util.spec_from_file_location('editor_ui',ROOT/'Scripts/Build-EditorUi.py')
editor=importlib.util.module_from_spec(editor_spec)
editor_spec.loader.exec_module(editor)
editor.build(g,body,nodes,(elem,kids,text,button,row,listpanel,data_clone,scroll_body,hover_text))
shade=elem(Id='DirectorModalShade',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    Sprite='BlankWhiteSquare_9',Color='#000000FF',AlphaFactor='0.7',IsVisible='@WorkspaceModalVisible')
workspace=g.find('.//Widget[@Id="DirectorWorkspace"]')
modal_index=list(rootchildren).index(workspace)+1
rootchildren.insert(modal_index,shade)
composer=elem(Id='CharacterComposerDialog',MaxWidth=864,MaxHeight=638,MarginLeft=24,MarginRight=24,MarginTop=24,MarginBottom=24,
    HorizontalAlignment='Center',VerticalAlignment='Center',ClipContents='true',IsVisible='@CharacterComposerVisible')
cc=kids(composer)
cc.append(text('@CharacterComposerTitle',32,22,MarginLeft=24,MarginRight=24,MarginTop=18))
steps=row([button('1 · 人物模板','ExecuteCharacterTemplateStep','CharacterTemplateStep'),
    button('2 · 捏脸与年龄','ExecuteCharacterAppearanceStep','CharacterAppearanceStep'),
    button('3 · 装备','ExecuteCharacterEquipmentStep','CharacterEquipmentStep')])
steps.attrib.update(MarginTop='66',MaxWidth='588')
cc.append(steps)
columns=elem('ListPanel',Id='CharacterComposerBody',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    MarginLeft=24,MarginRight=24,MarginTop=114,MarginBottom=114,**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
options=elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',MarginRight=16)
for key,visible,content in [
    ('Template','CharacterTemplateStep',[text('当前模板',32,18),hover_text('TemplateName','@CharacterTemplateName',44,17),
        row([button('全部人物','ExecuteCharacterChooseTemplate'),button('复制所选人物','ExecuteCharacterCopySelected')]),
        text('按身份查找',36,17,MarginTop=12),
        row([button('士兵','ExecuteCharacterSoldiers'),button('领主贵族','ExecuteCharacterLords'),button('势力领袖','ExecuteCharacterKings')]),
        text('选择模板后，可切换到外观或装备页继续调整。修改只应用于新建演员。',80,16,MarginTop=10)]),
    ('Appearance','CharacterAppearanceStep',[text('外观',36,18),button('打开原版捏脸界面','ExecuteCharacterEditFace'),
        text('年龄（18 至 100 岁）',36,17,MarginTop=12)]),
    ('Equipment','CharacterEquipmentStep',[text('选择部位试穿装备',36,18),data_clone(nodes[23],'CharacterEquipmentControls')])]:
    if key=='Appearance':
        age=cp(nodes[40]); edit=age.find('.//EditableTextWidget');edit.set('RealText','@CharacterAgeText');edit.set('MaxLength','5')
        age.set('MarginBottom','4')
        content[1].set('MaxWidth','212')
        age_controls=row([button('年龄 -','ExecuteCharacterAgeLess'),age,button('年龄 +','ExecuteCharacterAgeMore')])
        age_controls.set('Id','AgeControls')
        for b in age_controls.iter('ButtonWidget'): b.set('MarginTop','7')
        content.append(age_controls)
    page=scroll_body(body,'Composer'+key,content,visible)
    for attr in ('MarginTop','MarginBottom','MarginLeft','MarginRight'):page.set(attr,'0')
    kids(options).append(page)
preview=elem(Id='CharacterPreviewPane',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',ClipContents='true',DoNotAcceptEvents='true',Sprite='scrollable_field_9')
placeholder=text('选择左侧人物模板\n在这里预览外观与装备',86,17,VerticalAlignment='Center',IsVisible='@CharacterPreviewPlaceholder')
placeholder.set('Brush.TextHorizontalAlignment','Center')
kids(preview).append(placeholder)
tableauHost=elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',MarginBottom=38,IsVisible='@CharacterPreviewReady')
tableau=elem('CharacterTableauWidget',DataSource='{CharacterPreview}',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    IsEquipmentAnimActive='true',IsBannerShownInBackground='false',DoNotUseCustomScale='true')
for attr in ('BannerCodeText','CharStringId','EquipmentCode','BodyProperties','IsFemale','MountCreationKey','StanceIndex','ArmorColor1','ArmorColor2','Race','IsTableauEnabled'):
    tableau.set(attr,'@'+attr)
kids(tableauHost).append(tableau)
caption=text('人物预览',32,16,VerticalAlignment='Bottom')
caption.set('Brush.TextHorizontalAlignment','Center')
kids(preview).extend([tableauHost,caption]);kids(columns).extend([options,preview]);cc.append(columns)
hint=hover_text('ComposerHint','@CharacterComposerHint',34,15)
hint.attrib.update(VerticalAlignment='Bottom',MarginBottom='74')
cc.append(hint)
actions=row([button('返回场景','ExecuteCloseCharacterComposer'),button('到场景放置','ExecuteCharacterPlace')])
actions.set('MarginLeft','24');actions.set('MarginRight','24');actions.set('VerticalAlignment','Bottom');actions.set('MarginBottom','14');cc.append(actions)
rootchildren.insert(modal_index+1,composer)
save(g,'BARGameDirector.xml')

s=E.parse(OLD/'BARScenePicker.xml'); prepare_template(s)
s.find('Window/Widget').attrib.update(Sprite='BlankWhiteSquare_9',Color='#000000FF',AlphaFactor='0.7')
panel=s.find('.//Widget[@Id="ScenePickerDialog"]'); panel.set('MaxWidth','1104');panel.set('MaxHeight','620'); panel.set('IsVisible','@BrowserVisible')
pc=panel.find('Children'); template=panel.find('.//Widget[@Id="ScenesBody"]')
old=list(template.find('.//ListPanel[@Id="InnerPanel"]/Children'))
pc.remove(template)
area=elem('ListPanel',Id='SceneBrowserColumns',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    MarginLeft=32,MarginRight=32,MarginTop=76,MarginBottom=140,**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
nav=scroll_body(template,'SceneCategories',[text('1   场景类型',40,18),
    button('野外战场','ExecuteBattleScenes','BattleFilter'),button('全部非战斗','ExecuteNonBattleScenes','NonBattleFilter'),
    button('城镇','ExecuteTownScenes','TownFilter'),button('城堡','ExecuteCastleScenes','CastleFilter'),
    button('村庄','ExecuteVillageScenes','VillageFilter'),button('其他场景','ExecuteOtherScenes','OtherFilter')])
nav.set('WidthSizePolicy','Fixed');nav.set('SuggestedWidth','200');nav.set('MarginRight','12')
for k in ('MarginTop','MarginBottom','MarginLeft'):nav.set(k,'0')
right=elem(Id='SceneListArea',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent')
search=cp(old[4])
search.set('Id','SceneSearch')
search.find('.//EditableTextWidget').set('DefaultSearchText','2   搜索地图名称或资源 ID')
kids(right).append(search)
lst=scroll_body(template,'Scenes',[cp(old[5])]);lst.set('MarginTop','54');lst.set('MarginBottom','0');lst.set('MarginLeft','0');lst.set('MarginRight','0')
lst.attrib.update(Sprite='scrollable_field_9',MaxWidth='485',HorizontalAlignment='Center')
kids(right).append(lst)
wall_levels=row([button('1 级','ExecuteWallLevelOne','WallLevelOne'),button('2 级','ExecuteWallLevelTwo','WallLevelTwo'),
                 button('3 级','ExecuteWallLevelThree','WallLevelThree')])
wall_levels.set('IsVisible','@SelectedSceneHasWalls')
settings=scroll_body(template,'SelectedSceneSettings',[
    text('3   确认地图',40,18),hover_text('SelectedSceneTitle','@SelectedSceneName',32,17),
    hover_text('SelectedSceneId','@SelectedSceneDetail',26,14),
    text('@SceneStep',54,16,MarginTop=4),
    text('@VariantText',30,16,MarginTop=8,IsVisible='@SelectedSceneHasWalls'),
    button('切换日常 / 攻城','ExecuteToggleSiege'),text('@WallLevelText',30,16,MarginTop=6,IsVisible='@SelectedSceneHasWalls'),
    wall_levels,button('更改视频目录','ExecuteChangeOutput')])
settings.set('WidthSizePolicy','Fixed');settings.set('SuggestedWidth','296')
for k in ('MarginTop','MarginBottom','MarginRight'):settings.set(k,'0')
settings.set('MarginLeft','12')
for b in settings.iter('ButtonWidget'):
    if b.get('Command.Click')!='ExecuteChangeOutput': b.set('IsVisible','@SelectedSceneHasWalls')
    else: b.set('MarginTop','14')
kids(area).extend([nav,right,settings]);pc.insert(1,area)
# Stable two-line status below the list, separate from paging and action footer.
status=hover_text('SceneStatus','@Status',24,15)
status.attrib.update(VerticalAlignment='Bottom',MarginBottom='103')
pc.append(status)
pc.find('TextWidget').set('Text','自由选景')
for b in pc.find('ListPanel[@VerticalAlignment="Bottom"]').iter('ButtonWidget'):
    if b.get('Command.Click')=='ExecuteClose': b.set('Command.Click','ExecutePickerBack')
    if b.get('Command.Click')=='ExecuteEnter': b.set('IsEnabled','@CanEnterScene')

# Keep automated takes and manual scene selection in separate native dialogs.
# They share a single scene model, so changing the video folder never loses a choice.
start=elem(Id='SceneStartDialog',MaxWidth=720,MaxHeight=396,HorizontalAlignment='Center',
    VerticalAlignment='Center',ClipContents='true',IsVisible='@StartVisible')
sc=kids(start)
sc.append(text('@StartTitle',32,24))
choices=[]
for label,command,explanation in [
        ('海寇入侵斯特吉亚','ExecuteSeaRaid','拍一段 30 秒短片。自动布阵、切镜和收音。'),
        ('自由选景','ExecuteFreeScene','自己选地图、放人物、安排动作和镜头。'),
        ('导入预设','ExecuteImportPreset','从本机的 JSON 文件载入一套短片设置。')]:
    action=button(label,command)
    info=text(explanation,40,17,MarginLeft=16)
    info.attrib.update(WidthSizePolicy='Fixed',SuggestedWidth='420')
    info.set('Brush.TextVerticalAlignment','Center')
    line=row([action,info]);line.set('MarginBottom','20')
    choices.append(line)
sc.append(listpanel(choices,Id='SceneStartChoices',MarginTop=88,IsVisible='@StartChoicesVisible'))
summary=text('@PresetSummary',174,19,MarginTop=76,IsVisible='@HasFilmPreset')
summary.set('Brush.TextHorizontalAlignment','Center')
summary.set('Brush.TextVerticalAlignment','Center')
sc.append(summary)
note=hover_text('SceneStartStatus','@Status',34,16)
note.attrib.update(VerticalAlignment='Bottom',MarginBottom='86')
sc.append(note)
home=row([button('返回主菜单','ExecuteClose'),button('更改视频目录','ExecuteChangeOutput')])
home.attrib.update(VerticalAlignment='Bottom',IsVisible='@StartChoicesVisible')
sc.append(home)
confirm=row([button('返回','ExecutePickerBack'),button('改为自由编辑','ExecuteClearFilmPreset'),button('进入拍摄','ExecuteEnter')])
confirm.attrib.update(VerticalAlignment='Bottom',IsVisible='@HasFilmPreset')
sc.append(confirm)
s.find('Window/Widget/Children').insert(0,start)
save(s,'BARScenePicker.xml')
print('Native editor prefabs are current.' if args.check else 'Native editor prefabs generated.')
