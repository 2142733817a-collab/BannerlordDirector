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
        t.set('DoNotAcceptEvents', 'true'); t.set('Brush.FontColor', '#DADDE1FF')
        return t

    def compact(panel):
        short = {'ExecuteAddAttacker':'添加进攻方','ExecuteAddDefender':'添加防守方',
            'ExecuteDeployAttacker':'放置进攻方','ExecuteDeployDefender':'放置防守方',
            'ExecuteConfigureBattle':'生成双方','ExecuteClearRosters':'清空编组',
            'ExecuteStartBattle':'开始战斗','ExecuteStopBattle':'停止战斗','ExecuteClearBattle':'清除部队',
            'ExecuteAddCamera':'添加当前镜头','ExecuteUpdateCamera':'更新镜头',
            'ExecutePreviewCamera':'预览镜头','ExecuteRemoveCamera':'删除镜头',
            'ExecuteAddWalkingStep':'添加行走','ExecuteAddStationaryStep':'添加动作',
            'ExecuteDurationLess':'时长 −','ExecuteDurationMore':'时长 +',
            'ExecutePercentLess':'终点 −','ExecutePercentMore':'终点 +',
            'ExecuteAssignStepAction':'绑定动作','ExecuteToggleStepLoop':'动作循环',
            'ExecuteStepUp':'上移','ExecuteStepDown':'下移','ExecuteDeleteStep':'删除',
            'ExecuteArmAll':'启动触发计划','ExecuteStopAll':'停止并编码',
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
            t.set('Brush.FontColor','#DADDE1FF')
            if t.get('Text') == '@Label': t.set('Brush.FontSize','15')
            if t.get('HeightSizePolicy') == 'CoverChildren':
                t.set('Brush.FontSize','14');t.set('MinHeight','24');t.set('MaxHeight','120');t.set('MarginBottom','6')
        return panel

    def small_button(title, command, width=None, selected=None, icon=None, height=28):
        b=compact(button(title,command,selected))
        b.set('SuggestedHeight',str(height)); b.set('MarginBottom','0')
        b.set('VerticalAlignment','Center')
        if width is not None: b.set('WidthSizePolicy','Fixed'); b.set('SuggestedWidth',str(width))
        enabled={'ExecuteUndoEdit':'CanUndoEdit','ExecuteRedoEdit':'CanRedoEdit',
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
            'ExecuteEditorResume':'EditorResumeHint','ExecuteEditorRecord':'EditorRecordHint','ExecuteEditorStopRecord':'EditorStopRecordHint'}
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
    menus=[small_button(title,'Execute'+key+'Menu',66,key+'MenuVisible',height=24)
        for key,title in [('File','文件'),('Create','创建'),('Scene','场景'),('Camera','镜头'),('Window','窗口')]]
    menus.append(elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true'))
    menus.append(small_button('返回游戏','ExecuteEditorReturn',90,height=24))
    kids(workspace).append(strip('EditorMenuBar',0,28,menus))
    white='#DCE0E6FF'
    toolbar=[
        small_button('人物','ExecuteEditorNewActor',82,icon=('General\\Icons\\add_icon',20,20,white)),
        small_button('复制','ExecuteEditorCopyActor',76,icon=('General\\Icons\\copy_item_icon',18,20,white)),
        small_button('保存','ExecuteEditorSave',60),small_button('载入','ExecuteEditorLoad',60),
        small_button('暂停','ExecuteEditorPause',76,icon=('Pause@2x',15,19,white)),
        small_button('继续','ExecuteEditorResume',76,icon=('Play@2x',16,19,white)),
        small_button('聚焦','ExecuteFocusActor',60),small_button('撤销','ExecuteUndoEdit',60),
        small_button('重做','ExecuteRedoEdit',60),small_button('镜头','ExecuteCameraPage',64),
        small_button('录制所选','ExecuteRecordManual',100,icon=('BlankWhiteCircle',12,12,'#F04F4FFF')),
        small_button('停止录制','ExecuteEditorStopRecord',90)]
    kids(workspace).append(strip('EditorToolbar',28,36,toolbar))
    viewbar=strip('EditorViewportBar',64,32,[small_button('对象列表','ExecuteToggleOutliner',92,'EditorOutlinerVisible'),
        small_button('资源库','ExecuteResourcesTab',76),small_button('属性','ExecuteToggleSidebar',64,'EditorSidebarVisible'),
        small_button('选择','ExecuteCancelTool',60),small_button('移动人物','ExecuteBeginMoveActor',92),
        small_button('人物路线','ExecuteRoutePage',92),small_button('结束预览','ExecuteExitCameraPreview',92),
        small_button('触发计划','ExecuteEditorRecord',92)])
    kids(workspace).append(viewbar)

    columns=elem('ListPanel',Id='DirectorDocks',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginTop=96,MarginBottom=24,DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    viewport=elem(Id='SceneViewport',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true')
    outliner=surface(Id='EditorOutliner',WidthSizePolicy='Fixed',SuggestedWidth=240,HeightSizePolicy='StretchToParent',IsVisible='@EditorOutlinerVisible')
    sidebar=surface(Id='EditorSidebar',WidthSizePolicy='Fixed',SuggestedWidth=340,HeightSizePolicy='StretchToParent',IsVisible='@EditorSidebarVisible')
    kids(sidebar).append(elem(WidthSizePolicy='Fixed',SuggestedWidth=1,HeightSizePolicy='StretchToParent',
        Sprite='BlankWhiteSquare',Color='#565A61FF',DoNotAcceptEvents='true'))
    area=elem(Id='EditorSidebarContent',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginLeft=1,MarginBottom=8,DoNotAcceptEvents='true',ClipContents='true')
    kids(sidebar).append(area)

    def browser(identifier,title,visible,content):
        panel=elem(Id=identifier,WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
            IsVisible='@'+visible,ClipContents='true',DoNotAcceptEvents='true')
        kids(panel).append(label(title,30,17,MarginLeft=12,MarginRight=42,MarginTop=4))
        scroller=scroll_body(body,identifier,content)
        for k,v in {'MarginTop':38,'MarginBottom':8,'MarginLeft':12,'MarginRight':10}.items():scroller.set(k,str(v))
        kids(panel).append(scroller)
        return compact(panel)

    actors=data_clone(nodes[23],'SceneActors');actors.find('.//ButtonWidget').set('IsSelected','@IsSelected')
    objects=[label('人物',30,16),actors,label('点击视口中的人物可加入导演列表。',54,14),label('录像镜头',30,16),
        cp(nodes[13]),button('镜头属性与管理','ExecuteCameraPage'),label('场景',30,16),
        button('环境属性','ExecuteScenePage'),button('双方部队与布阵','ExecuteBattlePage'),
        label('路线',30,16),label('@RouteDrawingHint',54,14),button('编辑人物路线','ExecuteRoutePage')]
    resources=[label('人物与装备',30,16),button('新建人物 · 模板 / 捏脸 / 装备','ExecuteEditorNewActor'),
        button('复制选中人物','ExecuteEditorCopyActor'),label('动作与路线',30,16),
        button('浏览动作资源','ExecuteEditorBrowseActions'),button('浏览原版路线','ExecuteEditorBrowsePaths'),
        label('音频',30,16),data_clone(nodes[23],'AudioControls'),cp(nodes[37]),
        label('动作需要先选中人物，以匹配当前骨骼。',58,14)]
    kids(outliner).extend([browser('EditorObjectsPanel','场景对象','EditorObjectsTab',objects),
        browser('EditorResourcesPanel','资源库','EditorResourcesTab',resources)])
    for panel in kids(outliner): panel.set('MarginBottom','38')
    tabs=row([small_button('对象','ExecuteObjectsTab',selected='EditorObjectsTab'),
        small_button('资源','ExecuteResourcesTab',selected='EditorResourcesTab')])
    for k,v in {'Id':'EditorOutlinerTabs','VerticalAlignment':'Bottom','SuggestedHeight':'32','MarginLeft':'8','MarginRight':'8','MarginBottom':'4'}.items():tabs.set(k,v)
    kids(outliner).append(tabs)

    fields=cp(nodes[3]);fields.set('IsEnabled','@IsStandaloneScenario')
    apply=button('应用环境','ExecuteApplyEnvironment');apply.set('IsEnabled','@IsStandaloneScenario')
    reload=button('重载场景','ExecuteReloadScenario');reload.set('IsVisible','@IsStandaloneScenario')
    scene=[label('环境',30,17),data_clone(nodes[4],'EnvironmentControls'),fields,row([apply,reload]),
        label('独立场景可调整环境；战役场景保持原版时间与季节。',58,14),cp(nodes[2])]
    transforms=elem(Id='ActorTransformFields',WidthSizePolicy='StretchToParent',HeightSizePolicy='CoverChildren',IsEnabled='@CanTransformSelectedActor')
    transform_contents=[row([button('移动轴（W）','ExecuteBeginMoveActor'),button('旋转环（E）','ExecuteBeginRotateActor')]),label('@ActorTransformHint',54,14)]
    for title,binding in [('位置 X','ActorPositionX'),('位置 Y','ActorPositionY'),('位置 Z（高度）','ActorPositionZ'),('朝向（度）','ActorYaw')]:
        field=cp(nodes[40]); field.find('.//EditableTextWidget').set('RealText','@'+binding)
        transform_contents.extend([label(title,24,14),field])
    transform_contents.append(button('应用位置与朝向','ExecuteApplyActorTransform'))
    kids(transforms).append(listpanel(transform_contents))
    character=[label('@SelectedSceneActorSummary',48,16),button('新建人物 · 外观与装备','ExecuteEditorNewActor'),
        transforms,label('仅导演新建演员支持变换；场景原有人物保持原任务控制。',54,14),
        data_clone(nodes[23],'ActorControls'),cp(nodes[25]),button('移除所选人物','ExecuteRemoveActor')]
    battle=[label('部队与布阵',30,17),label('独立战场：配置双方后点地面布阵。',50,14),
        data_clone(nodes[4],'BattleStrategyControls'),data_clone(nodes[23],'BattleResourceControls')]+[cp(nodes[i]) for i in range(7,12)]
    camera=[label('观察方式',30,17),data_clone(nodes[23],'CameraControls'),button('应用观察方式','ExecuteApplyCamera'),
        label('录像镜头',30,17),label('@CameraHelperHint',50,14),cp(nodes[13]),data_clone(nodes[4],'ShotControls'),
        label('@CameraActorSummary',42,14),button('绑定当前选中人物','ExecuteBindCameraActor'),
        data_clone(nodes[14],'ShotFields'),cp(nodes[15]),cp(nodes[16]),
        button('用当前视角更新镜头','ExecuteCaptureCameraView'),button('结束镜头预览','ExecuteExitCameraPreview'),
        label('@CameraRouteSummary',42,14),row([button('画镜头路线','ExecuteDrawCameraRoute'),button('续画','ExecuteContinueCameraRoute')]),
        row([button('完成路线','ExecuteFinishRoute'),button('取消画线','ExecuteCancelRoute')]),
        button('复制人物路线到镜头','ExecuteCopyActorRouteToCamera'),button('清空镜头路线','ExecuteClearCameraRoute')]
    route=[label('路线与动作片段',30,17),label('@RouteDrawingHint',54,14),
        row([button('新建路线','ExecuteDrawRoute'),button('续画','ExecuteContinueRoute'),button('完成','ExecuteFinishRoute')]),
        row([button('撤销末点','ExecuteUndoRoutePoint'),button('取消','ExecuteCancelRoute'),button('停止行走','ExecuteStopRoute')]),
        data_clone(nodes[23],'RouteControls')]+[cp(nodes[i]) for i in range(28,35)]
    route.extend([button('播放路线','ExecutePlayRoute'),data_clone(nodes[4],'RouteTriggerControls'),
        data_clone(nodes[14],'TriggerFields'),button('准备人物路线触发','ExecuteArmRoute')])
    record=[label('录制与触发',30,17),cp(nodes[17]),cp(nodes[13]),data_clone(nodes[4],'TriggerControls'),
        data_clone(nodes[23],'TriggerActorControls'),data_clone(nodes[14],'RecordingFields'),
        button('保存镜头录制设置','ExecuteUpdateCamera'),button('录制所选镜头','ExecuteRecordManual'),
        cp(nodes[19]),cp(nodes[20]),label('项目',30,17)]+[cp(nodes[i]) for i in range(39,43)]
    inspector=elem(Id='EditorInspectorPanel',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        IsVisible='@EditorInspectorTab',DoNotAcceptEvents='true',ClipContents='true')
    categories=listpanel([row([small_button(title,'Execute'+key+'Page',selected=key+'Page') for key,title in group])
        for group in [[('Scene','环境'),('Character','人物'),('Battle','布阵')],[('Camera','镜头'),('Route','路线'),('Recording','录制')]]])
    categories.set('Id','EditorPropertyTabs');categories.set('MarginTop','8');categories.set('MarginLeft','12');categories.set('MarginRight','12')
    kids(inspector).append(categories)
    for key,content in [('Scene',scene),('Character',character),('Battle',battle),('Camera',camera),('Route',route),('Recording',record)]:
        panel=elem(Id=key+'Dock',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
            MarginTop=88,IsVisible='@'+key+'Page',DoNotAcceptEvents='true',ClipContents='true')
        scroller=scroll_body(body,key,content)
        for k,v in {'MarginTop':0,'MarginBottom':8,'MarginLeft':12,'MarginRight':10}.items():scroller.set(k,str(v))
        kids(panel).append(scroller);kids(inspector).append(compact(panel))
    kids(area).append(inspector)
    close=elem('ButtonWidget',Id='EditorSidebarClose',WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',SuggestedWidth=24,SuggestedHeight=24,
        HorizontalAlignment='Right',MarginRight=3,MarginTop=3,Brush='ButtonSimpleBrush',ClipContents='true',
        DoNotPassEventsToChildren='true',**{'Brush.Color':'#616771FF','Command.Click':'ExecuteToggleSidebar'})
    kids(close).append(elem(WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',SuggestedWidth=16,SuggestedHeight=16,
        HorizontalAlignment='Center',VerticalAlignment='Center',Sprite='StdAssets\\close_button_flat',DoNotAcceptEvents='true'))
    close.set('IsVisible','false')
    kids(sidebar).append(close);kids(columns).extend([outliner,viewport,sidebar]);kids(workspace).append(columns)

    footer=surface(Id='DirectorStatusBar',WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',SuggestedHeight=24,VerticalAlignment='Bottom')
    status=elem('ListPanel',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',MarginLeft=8,MarginRight=8,
        DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    kids(status).extend([label('@Status',24,13),label('@SceneHint',24,12)])
    kids(footer).append(status);kids(workspace).append(footer)
    menus=[
        ('File',0,[('项目与输出设置','ExecuteRecordingPage'),('保存项目','ExecuteEditorSave'),('载入项目','ExecuteEditorLoad'),('更改视频目录','ExecuteEditorOutput'),('返回游戏','ExecuteEditorReturn')]),
        ('Create',70,[('新建人物','ExecuteEditorNewActor'),('复制选中人物','ExecuteEditorCopyActor'),('人物路线','ExecuteRoutePage'),('部队与布阵','ExecuteBattlePage')]),
        ('Scene',140,[('环境属性','ExecuteScenePage'),('暂停场景','ExecuteEditorPause'),('继续场景','ExecuteEditorResume'),('场景对象','ExecuteObjectsTab')]),
        ('Camera',210,[('观察与录像镜头','ExecuteCameraPage'),('结束镜头预览','ExecuteExitCameraPreview'),('录制所选镜头','ExecuteRecordManual'),('启动触发计划','ExecuteEditorRecord'),('停止并编码','ExecuteEditorStopRecord')]),
        ('Window',280,[('场景对象','ExecuteObjectsTab'),('资源库','ExecuteResourcesTab'),('属性检查器','ExecuteInspectorTab'),('显示 / 隐藏对象列表','ExecuteToggleOutliner'),('显示 / 隐藏属性','ExecuteToggleSidebar'),('还原布局','ExecuteRestoreWindows')])]
    for key,x,items in menus:
        panel=surface(Id=key+'Menu',WidthSizePolicy='Fixed',SuggestedWidth=244,HeightSizePolicy='Fixed',SuggestedHeight=8+len(items)*34,
            MarginTop=28,MarginLeft=x+6,IsVisible='@'+key+'MenuVisible')
        lst=listpanel([],MarginLeft=4,MarginRight=4,MarginTop=4)
        for title,command in items:
            b=small_button(title,command,height=32);b.set('MarginBottom','2');kids(lst).append(b)
        kids(panel).append(lst);kids(workspace).append(panel)
