"""Native Gauntlet workspace: independent outliner, viewport and inspector."""
from copy import deepcopy as cp
import xml.etree.ElementTree as E

def build(g, body, nodes, api):
    elem, kids, text, button, row, listpanel, data_clone, scroll_body = api
    root = g.find('Window/Widget/Children')
    root.remove(root[0])

    def surface(**attrs):
        return elem(Sprite='BlankWhiteSquare', Color='#24272CFF', ClipContents='true', **attrs)

    def label(value, height=28, size=16, **attrs):
        t = text(value, height, size, **attrs)
        t.set('DoNotAcceptEvents', 'true'); t.set('Brush.FontColor', '#EBD3A8FF' if size >= 17 else '#DADDE1FF')
        return t

    def compact(panel):
        short = {'ExecuteAddAttacker':'添加进攻方','ExecuteAddDefender':'添加防守方',
            'ExecuteDeployAttacker':'放置进攻方','ExecuteDeployDefender':'放置防守方',
            'ExecuteConfigureBattle':'生成双方','ExecuteClearRosters':'清空编组',
            'ExecuteStartBattle':'开始战斗','ExecuteStopBattle':'停止战斗','ExecuteClearBattle':'清除部队',
            'ExecuteAddWalkingStep':'添加行走','ExecuteAddStationaryStep':'添加动作',
            'ExecuteDurationLess':'时长 −','ExecuteDurationMore':'时长 +',
            'ExecutePercentLess':'终点 −','ExecutePercentMore':'终点 +',
            'ExecuteAssignStepAction':'绑定动作','ExecuteToggleStepLoop':'动作循环',
            'ExecuteStepUp':'上移','ExecuteStepDown':'下移','ExecuteDeleteStep':'删除',
            'ExecutePlaySound':'播放音频','ExecuteStopSound':'停止音频'}
        for b in panel.iter('ButtonWidget'):
            b.set('Brush','ButtonSimpleBrush'); b.set('Brush.Color','#616771FF')
            b.set('SuggestedHeight','32'); b.set('MarginBottom','4')
            for t in b.iter('TextWidget'):
                if b.get('Command.Click') in short: t.set('Text',short[b.get('Command.Click')])
                t.set('SuggestedHeight','28'); t.set('MarginTop','2')
                t.set('MarginLeft','8'); t.set('MarginRight','8'); t.set('Brush.FontSize','14')
                t.set('Brush.FontColor','#E3E5E8FF'); t.set('DoNotAcceptEvents','true')
            for t in b.iter('ScrollingTextWidget'):
                t.set('Brush.FontSize','15'); t.set('Brush.FontColor','#E3E5E8FF')
        for p in panel.iter('ListPanel'):
            if p.get('StackLayout.LayoutMethod') == 'HorizontalLeftToRight' and p.get('HeightSizePolicy') == 'Fixed':
                p.set('SuggestedHeight','36')
        for p in panel.iter('Widget'):
            if p.get('Sprite') == 'General\\CharacterCreation\\name_input_area':
                p.set('SuggestedHeight','40')
                for t in p.iter('EditableTextWidget'):
                    t.set('MarginTop','4'); t.set('MarginBottom','4')
                    t.set('Brush.FontSize','16'); t.set('Brush.FontColor','#F0F1F3FF')
        for t in panel.iter('TextWidget'):
            if t.get('Brush.FontColor') is None: t.set('Brush.FontColor','#DADDE1FF')
            if t.get('Text') == '@Label': t.set('Brush.FontSize','15')
            if t.get('HeightSizePolicy') == 'CoverChildren':
                t.set('Brush.FontSize','14');t.set('MinHeight','24');t.set('MaxHeight','120');t.set('MarginBottom','6')
        return panel

    def small_button(title, command, width=None, selected=None, icon=None, height=28):
        b=compact(button(title,command,selected))
        b.set('SuggestedHeight',str(height)); b.set('MarginBottom','0')
        b.set('VerticalAlignment','Center')
        if width is not None: b.set('WidthSizePolicy','Fixed'); b.set('SuggestedWidth',str(width))
        enabled={'ExecuteUndoEdit':'CanUndoEdit','ExecuteRedoEdit':'CanRedoEdit','ExecuteFocusActor':'HasSceneActor',
            'ExecuteEditorCopyActor':'HasSceneActor',
            'ExecuteBeginMoveActor':'CanTransformSelectedActor','ExecuteBeginRotateActor':'CanTransformSelectedActor'}
        if command in enabled: b.set('IsEnabled','@'+enabled[command])
        for t in b.iter('TextWidget'):
            t.set('HeightSizePolicy','StretchToParent'); t.attrib.pop('SuggestedHeight',None)
            t.set('MarginTop','0'); t.set('MarginBottom','0'); t.set('Brush.FontSize','14')
        if icon:
            sprite,w,h,color=icon
            kids(b).insert(0,elem(WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',SuggestedWidth=w,SuggestedHeight=h,
                MarginLeft=7,VerticalAlignment='Center',Sprite=sprite,Color=color,DoNotAcceptEvents='true'))
            for t in b.iter('TextWidget'): t.set('MarginLeft',str(w+13))
        hints={'ExecuteEditorNewActor':'EditorNewActorHint','ExecuteEditorCopyActor':'EditorCopyActorHint',
            'ExecuteEditorSave':'EditorSaveHint','ExecuteEditorLoad':'EditorLoadHint','ExecuteEditorPause':'EditorPauseHint',
            'ExecuteEditorResume':'EditorResumeHint'}
        if command in hints:
            kids(b).append(elem('HintWidget',DataSource='{'+hints[command]+'}',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
                **{'Command.HoverBegin':'ExecuteBeginHint','Command.HoverEnd':'ExecuteEndHint'}))
        return b

    def strip(identifier,y,h,children):
        panel=surface(Id=identifier,WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',SuggestedHeight=h,MarginTop=y)
        line=elem('ListPanel',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',MarginLeft=6,MarginRight=6,
            DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
        for child in children: child.set('MarginRight','4');kids(line).append(child)
        kids(panel).append(line)
        return panel

    overlay=elem(Id='DirectorRouteOverlay',DataSource='{RouteOverlay}',WidthSizePolicy='StretchToParent',
        HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true',ClipContents='true')
    item=elem(WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',SuggestedWidth='@Width',SuggestedHeight='@Height',
        PositionXOffset='@X',PositionYOffset='@Y',Rotation='@Rotation',PivotX=0,PivotY=0,DoNotAcceptEvents='true')
    kids(item).extend([
        elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',Sprite='BlankWhiteSquare',Color='#28DDEBFF',IsVisible='@IsLine',DoNotAcceptEvents='true'),
        elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',Sprite='BlankWhiteSquare',Color='#362B1FEF',IsVisible='@IsPoint',DoNotAcceptEvents='true'),
        label('@Label',24,15,IsVisible='@IsPoint')])
    point=kids(item)[-1];point.set('HeightSizePolicy','StretchToParent');point.attrib.pop('SuggestedHeight',None);point.set('Brush.TextHorizontalAlignment','Center')
    E.SubElement(overlay,'ItemTemplate').append(item);root.insert(0,overlay)
    camera_overlay=cp(overlay);camera_overlay.set('Id','DirectorCameraHelpers');camera_overlay.set('DataSource','{CameraHelpers}')
    for visual in camera_overlay.iter('Widget'):
        if visual.get('IsVisible')=='@IsLine': visual.set('Color','#DDA85EFF')
        if visual.get('IsVisible')=='@IsPoint': visual.set('Color','#30281DF2')
    for caption in camera_overlay.iter('TextWidget'):
        caption.set('Brush.FontColor','#FFE6B8FF');caption.set('Brush.FontSize','13')
    root.insert(1,camera_overlay)
    selection=cp(overlay);selection.set('Id','DirectorSelectedActor');selection.set('DataSource','{SelectedActorOverlay}')
    for visual in selection.iter('Widget'):
        if visual.get('IsVisible')=='@IsLine': visual.set('Color','#E4BD76FF')
    root.insert(2,selection)

    preview=elem(Id='DirectorPreviewBars',DataSource='{PreviewBars}',WidthSizePolicy='StretchToParent',
        HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true',ClipContents='true')
    E.SubElement(preview,'ItemTemplate').append(elem(WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',
        SuggestedWidth='@Width',SuggestedHeight='@Height',PositionXOffset='@X',PositionYOffset='@Y',
        Sprite='BlankWhiteSquare',Color='#000000FF',DoNotAcceptEvents='true'))
    root.insert(3,preview)

    gizmo=elem(Id='DirectorGizmoOverlay',DataSource='{GizmoOverlay}',WidthSizePolicy='StretchToParent',
        HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true',ClipContents='true')
    gizmo_item=elem(WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',SuggestedWidth='@Width',SuggestedHeight='@Height',
        PositionXOffset='@X',PositionYOffset='@Y',Rotation='@Rotation',PivotX=0,PivotY=0,DoNotAcceptEvents='true')
    kids(gizmo_item).append(elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        Sprite='BlankWhiteSquare',Color='@Color',IsVisible='@IsLine',DoNotAcceptEvents='true'))
    gizmo_label=label('@Label',22,15,IsVisible='@IsLabel')
    gizmo_label.set('Brush.FontColor','@Color');gizmo_label.set('HeightSizePolicy','StretchToParent')
    gizmo_label.attrib.pop('SuggestedHeight',None)
    gizmo_label.set('Brush.TextHorizontalAlignment','Center')
    kids(gizmo_item).append(gizmo_label)
    E.SubElement(gizmo,'ItemTemplate').append(gizmo_item);root.insert(4,gizmo)

    workspace=elem(Id='DirectorWorkspace',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        IsVisible='@WorkspaceVisible',IsEnabled='@WorkspaceEnabled',DoNotAcceptEvents='true')
    root.insert(5,workspace)
    def when(node, binding):
        if node.get('DataSource'):
            node = listpanel([node], DoNotAcceptEvents='true')
        node.set('IsVisible', '@'+binding)
        return node

    def available(node, binding):
        node.set('IsEnabled', '@'+binding)
        return node

    nav = [small_button('项目','ExecuteFileMenu',72,'FileMenuVisible'),
           small_button('布局','ExecuteWindowMenu',72,'WindowMenuVisible')]
    for key,title in [('Scene','环境'),('Character','人物'),('Battle','布阵'),('Route','路线'),('Camera','镜头'),('Recording','录制')]:
        tab = small_button(title, 'Execute'+key+'Page', 76, key+'Page')
        nav.append(when(tab,'IsBattleScene') if key == 'Battle' else tab)
    nav.append(small_button('返回游戏','ExecuteEditorReturn',100))
    kids(workspace).append(strip('EditorMenuBar',0,36,nav))
    white='#DCE0E6FF'
    toolbar=[
        when(small_button('暂停场景','ExecuteEditorPause',102,icon=('Pause@2x',15,19,white)), 'ScenePlaying'),
        when(small_button('继续场景','ExecuteEditorResume',102,icon=('Play@2x',16,19,white)), 'ScenePaused'),
        small_button('选择','ExecuteCancelTool',68,'SelectToolActive'),small_button('移动 W','ExecuteBeginMoveActor',84,'MoveToolActive'),
        small_button('旋转 E','ExecuteBeginRotateActor',84,'RotateToolActive'),small_button('聚焦 F','ExecuteFocusActor',84),
        small_button('撤销变换','ExecuteUndoEdit',90),small_button('重做变换','ExecuteRedoEdit',90),
        when(small_button('结束镜头预览','ExecuteExitCameraPreview',120), 'CameraPreviewActive')]
    kids(workspace).append(strip('EditorToolbar',36,34,toolbar))

    columns=elem('ListPanel',Id='DirectorDocks',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginTop=70,MarginBottom=24,DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    viewport=elem(Id='SceneViewport',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true')
    outliner=surface(Id='EditorOutliner',WidthSizePolicy='Fixed',SuggestedWidth=240,HeightSizePolicy='StretchToParent',IsVisible='@EditorOutlinerVisible')
    sidebar=surface(Id='EditorSidebar',WidthSizePolicy='Fixed',SuggestedWidth=340,HeightSizePolicy='StretchToParent',IsVisible='@EditorSidebarVisible')
    kids(sidebar).append(elem(WidthSizePolicy='Fixed',SuggestedWidth=1,HeightSizePolicy='StretchToParent',
        Sprite='BlankWhiteSquare',Color='#565A61FF',DoNotAcceptEvents='true'))
    area=elem(Id='EditorSidebarContent',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginLeft=1,MarginBottom=8,DoNotAcceptEvents='true',ClipContents='true')
    kids(sidebar).append(area)

    def browser(identifier,visible,content):
        panel = scroll_body(body,identifier,content)
        for k,v in {'MarginTop':42,'MarginBottom':8,'MarginLeft':12,'MarginRight':10,'IsVisible':'@'+visible}.items():
            panel.set(k,str(v))
        return compact(panel)

    actors=data_clone(nodes[23],'SceneActors')
    actors.find('.//ButtonWidget').set('IsSelected','@IsSelected')
    cameras=cp(nodes[13])
    cameras.find('.//ButtonWidget').set('IsSelected','@IsSelected')
    objects=[label('场景人物',28,17), actors, label('点击场景人物可将其加入列表',36,13),
             label('已存镜头',28,17),cp(cameras),when(label('还没有保存的镜头',34,14),'NoStudioCameras')]
    resources=[label('人物素材',28,17),button('新建人物','ExecuteEditorNewActor'),
        available(button('复制所选人物','ExecuteEditorCopyActor'),'HasSceneActor'),
        label('动作与路线',28,17),button('选择人物动作','ExecuteEditorBrowseActions'),
        button('选择场景内置路线','ExecuteEditorBrowsePaths'),
        label('声音试听',28,17),data_clone(nodes[23],'AudioControls'),cp(nodes[37])]
    tabs=row([small_button('场景对象','ExecuteObjectsTab',selected='EditorObjectsTab'),
              small_button('资源库','ExecuteResourcesTab',selected='EditorResourcesTab')])
    for k,v in {'Id':'EditorOutlinerTabs','SuggestedHeight':'34','MarginLeft':'8','MarginRight':'8','MarginTop':'4'}.items():
        tabs.set(k,v)
    kids(outliner).extend([tabs,browser('EditorObjectsPanel','EditorObjectsTab',objects),
                           browser('EditorResourcesPanel','EditorResourcesTab',resources)])

    def fields(source):
        return data_clone(nodes[14],source)

    def controls(source):
        return data_clone(nodes[23],source)

    scene=[label('场景信息',30,18),cp(nodes[2]),
           when(listpanel([label('环境设置',30,17),data_clone(nodes[4],'EnvironmentControls'),cp(nodes[3]),
               button('应用环境','ExecuteApplyEnvironment'),
               button('重载场景（清除本场编排）','ExecuteReloadScenario')]),'IsStandaloneScenario'),
           when(label('此场景的时间与季节随原游戏。',46,14),'UsesMissionEnvironment')]

    transform_contents=[]
    for title,binding in [('位置 X','ActorPositionX'),('位置 Y','ActorPositionY'),('高度 Z','ActorPositionZ'),('朝向（度）','ActorYaw')]:
        field=cp(nodes[40]); field.find('.//EditableTextWidget').set('RealText','@'+binding)
        transform_contents.extend([label(title,24,14),field])
    transform_contents.append(button('应用位置与朝向','ExecuteApplyActorTransform'))
    character=[label('场景人物',30,18),
        row([small_button('新建人物','ExecuteEditorNewActor'),small_button('复制所选人物','ExecuteEditorCopyActor')]),
        label('@SelectedSceneActorSummary',42,16),
        controls('ActorControls'),available(cp(nodes[25]),'HasSceneActor'),
        when(listpanel([button('精确调整位置与朝向','ExecuteTogglePreciseTransform','PreciseTransformOpen'),
            when(listpanel(transform_contents,Id='ActorTransformFields'),'PreciseTransformOpen')]),'CanTransformSelectedActor'),
        when(label('@ActorTransformHint',58,14),'HasSceneActor'),
        when(button('移除所选人物','ExecuteRemoveActor'),'HasSceneActor')]
    battle=[label('部队编组',30,18),data_clone(nodes[4],'BattleStrategyControls'),controls('BattleResourceControls'),
            cp(nodes[7]),cp(nodes[8]),label('部署与开战',30,17)]+[cp(nodes[i]) for i in range(9,12)]

    def drawing_buttons(camera):
        create=['画镜头路线','ExecuteDrawCameraRoute','ExecuteContinueCameraRoute'] if camera else ['画人物路线','ExecuteDrawRoute','ExecuteContinueRoute']
        return [row([button(create[0],create[1]),button('续画',create[2])]),
                when(row([button('撤销末点','ExecuteUndoRoutePoint'),button('完成画线','ExecuteFinishRoute'),
                          button('取消画线','ExecuteCancelRoute')]),'DrawingRoute')]

    camera=[label('录像镜头',30,18),label('@RecordingTargetSummary',46,16),button('添加镜头','ExecuteAddCamera'),
        when(cp(cameras),'CameraListInInspector'),
        available(row([button('预览已存镜头','ExecutePreviewCamera'),button('更新所选','ExecuteUpdateCamera')]),'HasSelectedCamera'),
        data_clone(nodes[4],'ShotControls'),
        when(listpanel([label('@CameraActorSummary',36,14),
                       available(button('绑定当前人物','ExecuteBindCameraActor'),'HasSceneActor')]),'CameraUsesActor'),
        fields('ShotFields'),
        when(listpanel([label('@CameraRouteSummary',36,14)]+drawing_buttons(True)+[fields('CameraPathFields'),
            button('复制人物路线到镜头','ExecuteCopyActorRouteToCamera'),button('清空镜头路线','ExecuteClearCameraRoute')]),'CameraUsesPath'),
        when(button('用当前视角更新所选镜头','ExecuteCaptureCameraView'),'HasSelectedCamera'),
        when(button('删除所选镜头','ExecuteRemoveCamera'),'HasSelectedCamera'),label('@CameraHelperHint',52,14),
        label('编辑时的观察视角',30,17),controls('CameraControls'),button('应用观察方式','ExecuteApplyCamera')]
    route=[label('人物路线',30,18),controls('RouteControls'),label('@RouteDrawingHint',54,14)]+drawing_buttons(False)
    route.extend([label('动作片段',30,17)]+[cp(nodes[i]) for i in range(28,35)]+[
        row([button('播放路线','ExecutePlayRoute'),button('停止行走','ExecuteStopRoute')]),
        button('路线触发设置','ExecuteToggleRoutePlan','RoutePlanOpen'),
        when(listpanel([data_clone(nodes[4],'RouteTriggerControls'),
            when(fields('RouteTimeField'),'RouteUsesTime'),
            when(listpanel([controls('RouteTriggerActorControls'),fields('RouteProximityFields')]),'RouteUsesProximity'),
            button('将人物路线加入触发计划','ExecuteArmRoute')]),'RoutePlanOpen')])
    record=[label('录制目标',30,18),label('@RecordingTargetSummary',46,16),when(cp(cameras),'CameraListInInspector'),
        when(button('去创建镜头','ExecuteCameraPage'),'NoStudioCameras'),
        when(listpanel([button('立即录制所选镜头','ExecuteRecordManual'),label('录制会应用当前参数。F9 或 Esc 停止。',42,14),fields('RecordingFields'),
             label('按条件录制',30,17),data_clone(nodes[4],'TriggerControls'),
             when(fields('RecordingTimeField'),'RecordingUsesTime'),
             when(listpanel([controls('TriggerActorControls'),fields('RecordingProximityFields')]),'RecordingUsesProximity'),
             button('启动所选镜头计划','ExecuteArmAll'),button('保存镜头设置','ExecuteUpdateCamera')]),'HasSelectedCamera'),
        button('停止计划与录制','ExecuteStopAll'),button('更改视频目录','ExecuteEditorOutput'),cp(nodes[20])]
    inspector=elem(Id='EditorInspectorPanel',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        IsVisible='@EditorInspectorTab',DoNotAcceptEvents='true',ClipContents='true')
    for key,content in [('Scene',scene),('Character',character),('Battle',battle),('Camera',camera),('Route',route),('Recording',record)]:
        panel=elem(Id=key+'Dock',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
            MarginTop=6,IsVisible='@'+key+'Page',DoNotAcceptEvents='true',ClipContents='true')
        scroller=scroll_body(body,key,content)
        for k,v in {'MarginTop':0,'MarginBottom':8,'MarginLeft':12,'MarginRight':10}.items():scroller.set(k,str(v))
        kids(panel).append(scroller);kids(inspector).append(compact(panel))
    kids(area).append(inspector)
    kids(columns).extend([outliner,viewport,sidebar]);kids(workspace).append(columns)

    footer=surface(Id='DirectorStatusBar',WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',SuggestedHeight=24,VerticalAlignment='Bottom')
    status=elem('ListPanel',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',MarginLeft=8,MarginRight=8,
        DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    kids(status).extend([label('@Status',24,13),label('@SceneHint',24,12)])
    kids(footer).append(status);kids(workspace).append(footer)
    # The project name is editable where save and load are invoked.
    menus=[('File',6,[label('项目名称',28,16),cp(nodes[40]),
        row([small_button('保存项目','ExecuteEditorSave'),small_button('载入项目','ExecuteEditorLoad')]),
        small_button('更改视频目录','ExecuteEditorOutput'),
        small_button('清空本场人物与路线草稿','ExecuteEditorReset')]),
        ('Window',82,[small_button('场景对象栏','ExecuteToggleOutliner',selected='EditorOutlinerVisible'),
                      small_button('属性栏','ExecuteToggleSidebar',selected='EditorSidebarVisible'),
                      small_button('还原布局','ExecuteRestoreWindows')])]
    for key,x,items in menus:
        panel=surface(Id=key+'Menu',WidthSizePolicy='Fixed',SuggestedWidth=258,HeightSizePolicy='CoverChildren',
            MarginTop=36,MarginLeft=x,IsVisible='@'+key+'MenuVisible')
        lst=listpanel(items,MarginLeft=8,MarginRight=8,MarginTop=6,MarginBottom=6)
        for item in items:
            item.set('MarginBottom','4')
            if item.tag == 'ListPanel': item.set('SuggestedHeight','32')
        kids(panel).append(lst);kids(workspace).append(panel)
