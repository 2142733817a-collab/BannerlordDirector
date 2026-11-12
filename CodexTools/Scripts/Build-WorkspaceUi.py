"""Migrate v0.7.3 prefabs into the categorized native workspace.

Reads the preserved v0.7.3 source snapshot, never the already generated output.
Runtime ships the generated XML only; all artwork references original sprites.
"""
from pathlib import Path
from copy import deepcopy as cp
import xml.etree.ElementTree as E

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / 'Source/GUI/Prefabs'
OLD = ROOT / 'Releases/ui-source-v0.7.3'
OLD.mkdir(parents=True, exist_ok=True)
for name in ('BARGameDirector.xml', 'BARScenePicker.xml'):
    if not (OLD / name).exists():
        (OLD / name).write_bytes((SRC / name).read_bytes())

def elem(tag='Widget', **attrs):
    return E.Element(tag, {k: str(v) for k, v in attrs.items()})
def kids(e):
    c = e.find('Children')
    return c if c is not None else E.SubElement(e, 'Children')
def text(value, height=36, size=20, **attrs):
    return elem('TextWidget', WidthSizePolicy='StretchToParent', HeightSizePolicy='Fixed', SuggestedHeight=height,
        Brush='Popup.Description.Text', **{'Brush.FontSize': size, 'Brush.TextHorizontalAlignment':'Left'}, Text=value,
        CanBreakWords='true', ClipContents='true', **attrs)
def button(label, command, selected=None):
    b = elem('ButtonWidget', WidthSizePolicy='StretchToParent', HeightSizePolicy='Fixed', SuggestedHeight=44,
        MarginBottom=6, Brush='OrderOfBattle.Hero.Card', DoNotPassEventsToChildren='true',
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
def flat_panels(tree):
    for p in tree.iter('Widget'):
        if p.get('Sprite') == 'StdAssets\\Popup\\canvas':
            p.set('Sprite','BlankWhiteSquare');p.set('Color','#22262BFF')
    for t in tree.iter('TextWidget'):
        if t.get('HeightSizePolicy') == 'CoverChildren': t.set('Brush.TextHorizontalAlignment','Left')
    for b in tree.iter('ButtonWidget'):
        if b.get('Brush') == 'Popup.SelectionElement.Tuple': b.set('Brush','OrderOfBattle.Hero.Card')
def scroll_body(template, name, content, visible=None):
    b=cp(template); b.set('Id', name+'Body')
    b.set('MarginTop','168'); b.set('MarginBottom','148'); b.set('MarginLeft','32'); b.set('MarginRight','32')
    if visible: b.set('IsVisible','@'+visible)
    scroll=b.find('.//ScrollablePanel'); scroll.set('Id',name+'Scroll'); scroll.set('VerticalScrollbar','..\\'+name+'Scrollbar')
    sb=b.find('Children/ScrollbarWidget'); sb.set('Id',name+'Scrollbar')
    inner=scroll.find('.//ListPanel[@Id="InnerPanel"]/Children'); inner.clear(); inner.extend(content)
    return b
def safe_button_selection(button):
    # Native ButtonSimpleBrush.Selected multiplies saturated blue by 2.0.
    # Keep native hover/press behavior and render the selection on a separate,
    # noninteractive native sprite, with enough contrast for light labels.
    selected=button.attrib.pop('IsSelected',None)
    if selected:
        background=elem(Id='SelectionFill',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
            Sprite='BlankWhiteSquare',Color='#655038FF',IsVisible=selected,DoNotAcceptEvents='true')
        stripe=elem(Id='SelectionStripe',WidthSizePolicy='Fixed',SuggestedWidth=3,HeightSizePolicy='StretchToParent',
            Sprite='BlankWhiteSquare',Color='#D5AA67FF',IsVisible=selected,DoNotAcceptEvents='true')
        kids(button).insert(0,background);kids(button).insert(1,stripe)
    button.set('Brush','ButtonSimpleBrush');button.set('Brush.Color','#626871FF')

def native_action(button):
    """Use the same native compact controls inside dialogs and the workspace."""
    safe_button_selection(button)
    button.attrib.pop('MaxWidth',None)

def dialog_chrome(panel):
    """A one-unit native outline has no ornamental caps to distort or clip."""
    children=kids(panel)
    for child in list(children):
        if child.get('Sprite') in ('frame_9','StdAssets\\Popup\\divider'):
            children.remove(child)
    for side in ('Left','Right','Top','Bottom'):
        vertical=side in ('Left','Right')
        edge=elem(Id='DialogBorder'+side,
            WidthSizePolicy='Fixed' if vertical else 'StretchToParent',
            HeightSizePolicy='StretchToParent' if vertical else 'Fixed',
            Sprite='BlankWhiteSquare',Color='#626970FF',DoNotAcceptEvents='true',IsEnabled='false')
        edge.set('SuggestedWidth' if vertical else 'SuggestedHeight','1')
        edge.set('HorizontalAlignment' if vertical else 'VerticalAlignment',side)
        children.append(edge)
    children.append(elem(Id='DialogTitleDivider',WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',
        SuggestedHeight=1,MarginLeft=32,MarginRight=32,MarginTop=54,
        Sprite='BlankWhiteSquare',Color='#464D55FF',DoNotAcceptEvents='true',IsEnabled='false'))

def save(tree,name):
    for t in tree.iter('TextWidget'):
        if t.get('Text') == '每个镜头输出独立 MP4；选择有足够空间的本地目录。':
            t.set('Text','所选镜头输出 MP4；一次录制一个，停止后恢复编辑界面。')
    for b in tree.iter('ButtonWidget'):
        if b.get('Command.Click') == 'ExecuteArmAll':
            for t in b.iter('TextWidget'): t.set('Text','启动所选镜头计划')

    for identifier in ('CharacterComposerDialog','ResourcePickerDialog','OutputDirectoryDialog','ScenePickerDialog'):
        panel=tree.find('.//Widget[@Id="'+identifier+'"]')
        if panel is None: continue
        # The decorative 65-unit wings of flat_panel_9 are not a content border.
        panel.set('Sprite','BlankWhiteSquare');panel.set('Color','#22262BFF')
        for child in kids(panel):
            if child.get('Sprite') in ('frame_9','StdAssets\\Popup\\divider'): continue
            child.set('MarginLeft','32');child.set('MarginRight','32')
        dialog_chrome(panel)
        for b in panel.iter('ButtonWidget'):
            native_action(b)
            is_resource=b.get('Command.Click')=='ExecuteSelect'
            b.set('SuggestedHeight','52' if is_resource else '40');b.set('MarginBottom','4')
            for t in list(b.iter('TextWidget'))+list(b.iter('ScrollingTextWidget')):
                t.set('Brush.FontColor','#F0E9DAFF');t.set('Brush.FontSize','15')
                t.set('MarginLeft','12');t.set('MarginRight','12')
                if is_resource:
                    detail=t.get('Text')=='@Detail'
                    t.set('MarginTop','27' if detail else '3');t.set('SuggestedHeight','20' if detail else '24')
                    t.set('Brush.FontSize','13' if detail else '16')
                else:
                    t.set('HeightSizePolicy','StretchToParent');t.attrib.pop('SuggestedHeight',None)
                    t.set('MarginTop','0');t.set('MarginBottom','0')
        for p in panel.iter('ListPanel'):
            if p.get('StackLayout.LayoutMethod')=='HorizontalLeftToRight' and p.get('HeightSizePolicy')=='Fixed': p.set('SuggestedHeight','44')
        for p in panel.iter('Widget'):
            if p.get('Sprite')=='General\\CharacterCreation\\name_input_area':
                p.set('Sprite','text_box_9');p.attrib.pop('Color',None);p.set('SuggestedHeight','38')
                for edit in p.iter('EditableTextWidget'):
                    edit.set('Brush.FontSize','16');edit.set('MarginTop','4');edit.set('MarginBottom','4')
        for t in panel.iter('TextWidget'):
            t.set('Brush.FontColor','#E3DED3FF')
            if t.get('HeightSizePolicy')=='CoverChildren':
                t.set('Brush.FontSize','15');t.set('MinHeight','24');t.set('MaxHeight','64');t.set('MarginBottom','6')
        title=next((x for x in kids(panel) if x.tag=='TextWidget' and x.get('VerticalAlignment')!='Bottom'),None)
        if title is not None: title.set('MarginTop','16');title.set('SuggestedHeight','30');title.set('Brush.FontSize','22')
    out=tree.find('.//Widget[@Id="OutputDirectoryDialog"]')
    if out is not None:
        out.set('MaxWidth','620');out.set('MaxHeight','300')
        out.find('.//Widget[@Id="OutputDirectoryBody"]').set('MarginTop','68')
        out.find('.//Widget[@Id="OutputDirectoryBody"]').set('MarginBottom','64')
        for item in out.find('.//ListPanel[@Id="InnerPanel"]/Children'):
            if item.tag=='TextWidget':
                item.set('MarginTop','0' if item.get('Text')!='@Status' else '6')
                item.set('MinHeight','22');item.set('MaxHeight','40');item.set('MarginBottom','4')
        close=out.find('.//ButtonWidget[@Command.Click="ExecuteClose"]')
        if close is not None: close.set('Command.Click','ExecuteCloseOutput')
    resource=tree.find('.//Widget[@Id="ResourcePickerDialog"]')
    if resource is not None:
        resource.set('MaxWidth','740');resource.set('MaxHeight','600')
        resource.find('.//Widget[@Id="ChoicesBody"]').set('MarginTop','68')
        resource.find('.//Widget[@Id="ChoicesBody"]').set('MarginBottom','88')
    # Compact original modal footers without stretching one button across the dialog.
    for panel in tree.iter('Widget'):
        if panel.get('Id') not in ('ResourcePickerDialog','OutputDirectoryDialog','ScenePickerDialog'):continue
        for child in kids(panel):
            if child.tag=='ListPanel' and child.get('VerticalAlignment')=='Bottom':
                count=len(child.findall('Children/ButtonWidget'))
                child.set('SuggestedHeight','44');child.set('MarginBottom','14');child.set('MaxWidth',str(min(680,max(1,count)*160)));child.set('HorizontalAlignment','Center')
            if child.get('Text')=='@PageText':child.set('MarginBottom','62' if panel.get('Id')=='ScenePickerDialog' else '55');child.set('SuggestedHeight','22');child.set('Brush.FontSize','14')
    for b in tree.iter('ButtonWidget'):
        if b.get('IsSelected') is not None: safe_button_selection(b)
    # Fixed content size at the game's shared UI scale, independent scrolling.
    for identifier in ('CharacterComposerDialog','ResourcePickerDialog','OutputDirectoryDialog','ScenePickerDialog'):
        panel=tree.find('.//Widget[@Id="'+identifier+'"]')
        if panel is not None:
            for axis in ('Width','Height'):
                panel.set(axis+'SizePolicy','Fixed');panel.set('Suggested'+axis,panel.get('Max'+axis))
    # Native solid sprites provide a fully painted compact input rather than
    # the two ornamental strokes produced by text_box_9 at this height.
    for wrapper in tree.iter('Widget'):
        edit=wrapper.find('Children/EditableTextWidget')
        if edit is None: continue
        wrapper.set('Sprite','BlankWhiteSquare');wrapper.set('Color','#626B75FF')
        wrapper.set('HeightSizePolicy','Fixed');wrapper.set('SuggestedHeight','40')
        wrapper.set('ClipContents','true');wrapper.set('DoNotAcceptEvents','true')
        fill=elem(Id='InputSurface',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
            MarginLeft=1,MarginRight=1,MarginTop=1,MarginBottom=1,Sprite='BlankWhiteSquare',Color='#30353CFF',DoNotAcceptEvents='true')
        kids(wrapper).insert(0,fill)
        edit.set('MarginLeft','12');edit.set('MarginRight','12');edit.set('MarginTop','6');edit.set('MarginBottom','6')
        edit.set('Brush.FontSize','16');edit.set('Brush.FontColor','#F0F1F3FF')
    E.indent(tree,space='  '); tree.write(SRC/name,encoding='utf-8',xml_declaration=True)


g=E.parse(OLD/'BARGameDirector.xml'); flat_panels(g)
side=g.find('.//Widget[@Id="DirectorSidebar"]'); side.set('IsVisible','@WorkspaceVisible')
side.set('MaxWidth','620'); side.set('MarginRight','0')
# Native horizontal layout allocates half the viewport to the inspector at small
# resolutions; the width cap prevents it consuming ultra-wide scene space.
rootchildren=g.find('Window/Widget/Children'); rootchildren.remove(side)
cols=elem('ListPanel',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true',
    **{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
kids(cols).append(side); kids(cols).append(elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true'))
rootchildren.insert(0,cols)
sc=side.find('Children'); body=side.find('.//Widget[@Id="DirectorBody"]')
nodes=list(body.find('.//ListPanel[@Id="InnerPanel"]/Children'))
decor=[cp(x) for x in sc if x.get('Sprite')=='frame_9']
close=cp(next(x for x in sc if x.tag=='ListPanel' and x.find('.//ButtonWidget[@Command.Click="ExecuteClose"]') is not None))
sc.clear()
title=text('@Title',36,25,MarginTop=22,MarginLeft=32,MarginRight=32); title.set('Brush','Popup.Title.Text'); sc.append(title)
tabs=listpanel([
    row([button('环境','ExecuteScenePage','ScenePage'),button('人物','ExecuteCharacterPage','CharacterPage'),button('布阵','ExecuteBattlePage','BattlePage')]),
    row([button('镜头','ExecuteCameraPage','CameraPage'),button('路线','ExecuteRoutePage','RoutePage'),button('录制','ExecuteRecordingPage','RecordingPage')])],MarginTop=64,MarginLeft=32,MarginRight=32)
sc.append(tabs)
scene=[cp(nodes[i]) for i in (2,3)]+[data_clone(nodes[4],'EnvironmentControls'),cp(nodes[5])]
scene.extend([text('场景播放',36,21), cp(nodes[38])])
character=[text('场景人物',38,22),text('先配置外观和装备，再放置到场景；也可直接选择已有的人物。',68,18),
    row([button('新建／配置人物','ExecuteOpenCharacterComposer')]),data_clone(nodes[23],'ActorControls'),
    cp(nodes[25]),row([button('移除所选人物','ExecuteRemoveActor')])]
battle=[text('双方部队与自由布阵',38,22),text('仅独立战场或攻城场景可生成双方部队。',56,18),
    data_clone(nodes[4],'BattleStrategyControls'),data_clone(nodes[23],'BattleResourceControls')]+[cp(nodes[i]) for i in range(7,12)]
camera=[text('观察视角与录像镜头',38,22),data_clone(nodes[23],'CameraControls'),row([button('应用观察方式','ExecuteApplyCamera')]),
    cp(nodes[13]),data_clone(nodes[4],'ShotControls'),data_clone(nodes[14],'ShotFields'),cp(nodes[15]),cp(nodes[16])]
route=[text('人物路线与动作片段',38,22),data_clone(nodes[23],'RouteControls')]+[cp(nodes[i]) for i in range(27,35)]
route.extend([row([button('播放路线','ExecutePlayRoute')]),data_clone(nodes[4],'RouteTriggerControls'),data_clone(nodes[14],'TriggerFields'),row([button('准备人物路线触发','ExecuteArmRoute')])])
record=[text('所选镜头录制',38,22),cp(nodes[13]),data_clone(nodes[4],'TriggerControls'),data_clone(nodes[23],'TriggerActorControls'),data_clone(nodes[14],'RecordingFields'),row([button('保存所选镜头的录制设置','ExecuteUpdateCamera')]),
    cp(nodes[17]),row([button('录制所选镜头','ExecuteRecordManual')]),cp(nodes[19]),cp(nodes[20]),
    text('音频与项目',38,22),data_clone(nodes[23],'AudioControls'),cp(nodes[37])]+[cp(nodes[i]) for i in range(39,43)]
for name,contents in [('Scene',scene),('Character',character),('Battle',battle),('Camera',camera),('Route',route),('Recording',record)]:
    sc.append(scroll_body(body,name,contents,name+'Page'))
status=text('@Status',48,17,MarginLeft=32,MarginRight=32,VerticalAlignment='Bottom',MarginBottom=96); sc.append(status)
hint=text('@SceneHint',30,13,MarginLeft=32,MarginRight=32,VerticalAlignment='Bottom',MarginBottom=62); sc.append(hint)
close.set('MarginLeft','32');close.set('MarginRight','32');close.set('MarginBottom','14');close.set('SuggestedHeight','48')
for b in close.iter('ButtonWidget'): b.set('SuggestedHeight','44'); b.set('MarginBottom','0')
sc.append(close);sc.extend(decor)
# All modal lists retain their native scroll/selection bindings.
import importlib.util
distributed_spec = importlib.util.spec_from_file_location('distributed_ui', ROOT / 'Scripts/Build-EditorUi.py')
distributed = importlib.util.module_from_spec(distributed_spec)
distributed_spec.loader.exec_module(distributed)
distributed.build(g, body, nodes, (elem, kids, text, button, row, listpanel, data_clone, scroll_body))
shade=elem(Id='DirectorModalShade',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    Sprite='BlankWhiteSquare',Color='#00000088',IsVisible='@WorkspaceModalVisible')
workspace=g.find('.//Widget[@Id="DirectorWorkspace"]')
modal_index=list(rootchildren).index(workspace)+1
rootchildren.insert(modal_index,shade)
composer=elem(Id='CharacterComposerDialog',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    MaxWidth=920,MaxHeight=620,MarginLeft=24,MarginRight=24,MarginTop=24,MarginBottom=24,
    HorizontalAlignment='Center',VerticalAlignment='Center',Sprite='flat_panel_9',ClipContents='true',IsVisible='@CharacterComposerVisible')
cc=kids(composer)
cc.append(text('@CharacterComposerTitle',32,22,MarginLeft=24,MarginRight=24,MarginTop=18))
steps=row([button('1 · 人物模板','ExecuteCharacterTemplateStep','CharacterTemplateStep'),
    button('2 · 捏脸与年龄','ExecuteCharacterAppearanceStep','CharacterAppearanceStep'),
    button('3 · 装备','ExecuteCharacterEquipmentStep','CharacterEquipmentStep')])
steps.set('MarginTop','58');steps.set('MarginLeft','24');steps.set('MarginRight','24');cc.append(steps)
columns=elem('ListPanel',Id='CharacterComposerBody',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    MarginLeft=24,MarginRight=24,MarginTop=110,MarginBottom=100,**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
options=elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',MarginRight=16)
for key,visible,content in [
    ('Template','CharacterTemplateStep',[text('调用原版人物',36,22),text('@CharacterTemplateName',64,19),
        button('复制所选场景人物','ExecuteCharacterCopySelected'),button('全部人物','ExecuteCharacterChooseTemplate'),button('原版士兵','ExecuteCharacterSoldiers'),
        button('领主与贵族','ExecuteCharacterLords'),button('国王与势力领袖','ExecuteCharacterKings'),
        text('选定模板后继续捏脸、调整年龄和装备。原人物资料会保留。',90,18)]),
    ('Appearance','CharacterAppearanceStep',[text('外观与年龄',36,22),button('打开原版捏脸界面','ExecuteCharacterEditFace'),
        text('年龄',32,18)]),
    ('Equipment','CharacterEquipmentStep',[text('装备搭配',36,22),data_clone(nodes[23],'CharacterEquipmentControls')])]:
    if key=='Appearance':
        age=cp(nodes[40]); edit=age.find('.//EditableTextWidget');edit.set('RealText','@CharacterAgeText');edit.set('MaxLength','5')
        content.extend([age,row([button('年龄 −','ExecuteCharacterAgeLess'),button('年龄 +','ExecuteCharacterAgeMore')])])
    page=scroll_body(body,'Composer'+key,content,visible)
    for attr in ('MarginTop','MarginBottom','MarginLeft','MarginRight'):page.set(attr,'0')
    kids(options).append(page)
preview=elem(Id='CharacterPreviewPane',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',ClipContents='true',DoNotAcceptEvents='true',Sprite='BlankWhiteSquare',Color='#1B1D21FF')
kids(preview).append(text('选择左侧人物模板\n在这里预览外观与装备',100,18,VerticalAlignment='Center',IsVisible='@CharacterPreviewPlaceholder'))
tableauHost=elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',MarginBottom=38,IsVisible='@CharacterPreviewReady')
tableau=elem('CharacterTableauWidget',DataSource='{CharacterPreview}',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    IsEquipmentAnimActive='true',IsBannerShownInBackground='false',DoNotUseCustomScale='true')
for attr in ('BannerCodeText','CharStringId','EquipmentCode','BodyProperties','IsFemale','MountCreationKey','StanceIndex','ArmorColor1','ArmorColor2','Race','IsTableauEnabled'):
    tableau.set(attr,'@'+attr)
kids(tableauHost).append(tableau)
kids(preview).extend([tableauHost,text('人物预览',32,18,VerticalAlignment='Bottom')]);kids(columns).extend([options,preview]);cc.append(columns)
cc.append(text('@CharacterComposerHint',34,15,MarginLeft=24,MarginRight=24,VerticalAlignment='Bottom',MarginBottom=62))
actions=row([button('返回场景','ExecuteCloseCharacterComposer'),button('配置完成 · 放置人物','ExecuteCharacterPlace')])
actions.set('MarginLeft','24');actions.set('MarginRight','24');actions.set('VerticalAlignment','Bottom');actions.set('MarginBottom','14');cc.append(actions)
cc.extend(cp(decor))
rootchildren.insert(modal_index+1,composer)
save(g,'BARGameDirector.xml')

s=E.parse(OLD/'BARScenePicker.xml'); flat_panels(s)
s.find('Window/Widget').set('Color','#00000070')
panel=s.find('.//Widget[@Id="ScenePickerDialog"]'); panel.set('MaxWidth','1000');panel.set('MaxHeight','582'); panel.set('IsVisible','@BrowserVisible')
pc=panel.find('Children'); template=panel.find('.//Widget[@Id="ScenesBody"]')
old=list(template.find('.//ListPanel[@Id="InnerPanel"]/Children'))
pc.remove(template)
area=elem('ListPanel',Id='SceneBrowserColumns',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
    MarginLeft=32,MarginRight=32,MarginTop=76,MarginBottom=116,**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
nav=scroll_body(template,'SceneCategories',[text('场景类型',36,22),
    button('野外战场','ExecuteBattleScenes','BattleFilter'),button('全部非战斗','ExecuteNonBattleScenes','NonBattleFilter'),
    button('城镇','ExecuteTownScenes','TownFilter'),button('城堡','ExecuteCastleScenes','CastleFilter'),
    button('村庄','ExecuteVillageScenes','VillageFilter'),button('其他场景','ExecuteOtherScenes','OtherFilter')])
nav.set('WidthSizePolicy','Fixed');nav.set('SuggestedWidth','160');nav.set('MarginRight','12')
for k in ('MarginTop','MarginBottom','MarginLeft'):nav.set(k,'0')
right=elem(Id='SceneListArea',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent')
search=cp(old[4]);kids(right).append(search)
lst=scroll_body(template,'Scenes',[cp(old[5])]);lst.set('MarginTop','54');lst.set('MarginBottom','0');lst.set('MarginLeft','0');lst.set('MarginRight','0')
kids(right).append(lst)
settings=scroll_body(template,'SelectedSceneSettings',[
    text('所选场景',28,18),text('@SelectedSceneName',58,17),text('@SelectedSceneDetail',64,14),
    text('进入设置',28,17,IsVisible='@SelectedSceneHasWalls'),
    button('日常 / 攻城','ExecuteToggleSiege'),text('@WallLevelText',32,15,IsVisible='@SelectedSceneHasWalls'),
    row([button('1 级','ExecuteWallLevelOne','WallLevelOne'),button('2 级','ExecuteWallLevelTwo','WallLevelTwo'),button('3 级','ExecuteWallLevelThree','WallLevelThree')]),text('@VariantText',64,14,IsVisible='@SelectedSceneHasWalls'),
    text('输出目录已记住，可随时更改。',50,14),button('更改视频目录','ExecuteChangeOutput')])
settings.set('WidthSizePolicy','Fixed');settings.set('SuggestedWidth','220')
for k in ('MarginTop','MarginBottom','MarginRight'):settings.set(k,'0')
settings.set('MarginLeft','12')
for b in settings.iter('ButtonWidget'):
    if b.get('Command.Click')!='ExecuteChangeOutput': b.set('IsVisible','@SelectedSceneHasWalls')
kids(area).extend([nav,right,settings]);pc.insert(1,area)
# Stable two-line status below the list, separate from paging and action footer.
pg=next(x for x in pc if x.get('Text')=='@PageText');pg.set('SuggestedHeight','24');pg.set('MarginBottom','62');pg.set('Brush.FontSize','16')
status=text('@Status',22,14,MarginLeft=24,MarginRight=24,VerticalAlignment='Bottom',MarginBottom=90);pc.append(status)
save(s,'BARScenePicker.xml')
print('Native categorized workspace prefabs generated.')
