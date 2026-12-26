"""Native Gauntlet workspace: independent outliner, viewport and inspector."""
from copy import deepcopy as cp
import xml.etree.ElementTree as E

def build(g, body, nodes, api):
    elem, kids, text, button, row, listpanel, data_clone, scroll_body, hover_text = api
    root = g.find('Window/Widget/Children')

    def surface(**attrs):
        # BannerBuilderScreen uses this exact nine-slice with a tiled stone overlay.
        return elem('BrushWidget', Brush='Panel.Background', ClipContents='true', **attrs)

    def label(value, height=28, size=16, **attrs):
        t = text(value, height, size, **attrs)
        t.set('DoNotAcceptEvents', 'true')
        return t

    def section(title):
        title_label=label(title,28,17,MarginLeft=8,MarginRight=8,MarginTop=6,MarginBottom=6,
                     **{'Brush.TextVerticalAlignment':'Center'})
        title_label.set('Brush','Popup.Tuple.Text')
        return title_label

    def divider():
        # A gap between groups does not need a texture.
        return elem(WidthSizePolicy='Fixed',SuggestedWidth=1,HeightSizePolicy='Fixed',SuggestedHeight=20,
            VerticalAlignment='Center',MarginLeft=4,DoNotAcceptEvents='true')

    def space():
        # Only blank space can expand between tool groups on an ultrawide monitor.
        return elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true')

    def compact(panel):
        short = {'ExecuteAddAttacker':'添加进攻方','ExecuteAddDefender':'添加防守方',
            'ExecuteDeployAttacker':'放置进攻方','ExecuteDeployDefender':'放置防守方',
            'ExecuteConfigureBattle':'生成双方','ExecuteClearRosters':'清空编组',
            'ExecuteStartBattle':'开始战斗','ExecuteStopBattle':'停止战斗','ExecuteClearBattle':'清除部队',
            'ExecuteAddWalkingStep':'添加行走','ExecuteAddStationaryStep':'添加动作',
            'ExecuteDurationLess':'时长 -0.5 秒','ExecuteDurationMore':'时长 +0.5 秒',
            'ExecutePercentLess':'终点 -5%','ExecutePercentMore':'终点 +5%',
            'ExecuteAssignStepAction':'绑定动作','ExecuteToggleStepLoop':'动作循环',
            'ExecuteStepUp':'上移','ExecuteStepDown':'下移','ExecuteDeleteStep':'删除',
            'ExecutePlaySound':'播放音频','ExecuteStopSound':'停止音频'}
        outliner=panel.get('Id') == 'EditorObjectsPanelBody'
        # Keep the object rows on a 36-unit grid. The scrollable inspector
        # has room for a taller hit target and a larger gap between actions.
        height,gap=(32,4) if outliner else (36,7)
        for b in panel.iter('ButtonWidget'):
            b.set('SuggestedHeight',str(height)); b.set('MarginBottom',str(gap))
            for t in b.iter('TextWidget'):
                if b.get('Command.Click') in short: t.set('Text',short[b.get('Command.Click')])
                t.set('HeightSizePolicy','StretchToParent'); t.attrib.pop('SuggestedHeight',None)
                t.set('MarginTop','0'); t.set('MarginBottom','0')
                t.set('MarginLeft','8'); t.set('MarginRight','8'); t.set('Brush.FontSize','16')
                t.set('DoNotAcceptEvents','true')
            for t in b.iter('ScrollingTextWidget'):
                t.set('Brush.FontSize','16')
                t.set('MarginLeft','14'); t.set('MarginRight','14')
                b.set('MarginRight','0')
        for p in panel.iter('ListPanel'):
            if p.get('StackLayout.LayoutMethod') == 'HorizontalLeftToRight':
                if p.get('HeightSizePolicy') == 'Fixed' and p.find('Children/ButtonWidget') is not None:
                    p.set('SuggestedHeight',str(height+gap))
            else:
                for b in p.findall('Children/ButtonWidget') + p.findall('ItemTemplate/ButtonWidget'):
                    b.attrib.update(MaxWidth='190' if outliner else '234',HorizontalAlignment='Center',MarginLeft='0',MarginRight='0')
        for t in panel.iter('TextWidget'):
            if t.get('HeightSizePolicy') == 'CoverChildren':
                t.set('Brush.FontSize','16');t.set('MinHeight','28');t.set('MaxHeight','144');t.set('MarginBottom','8')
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
        if icon:
            sprite,w,h=icon
            kids(b).insert(0,elem(WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',SuggestedWidth=w,SuggestedHeight=h,
                MarginLeft=7,VerticalAlignment='Center',Sprite=sprite,DoNotAcceptEvents='true'))
            for t in b.iter('TextWidget'): t.set('MarginLeft',str(w+13))
        hints={'ExecuteEditorNewActor':'EditorNewActorHint','ExecuteEditorCopyActor':'EditorCopyActorHint',
            'ExecuteEditorSave':'EditorSaveHint','ExecuteEditorLoad':'EditorLoadHint','ExecuteEditorPause':'EditorPauseHint',
            'ExecuteEditorResume':'EditorResumeHint'}
        if command in hints:
            kids(b).append(elem('HintWidget',DataSource='{'+hints[command]+'}',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
                **{'Command.HoverBegin':'ExecuteBeginHint','Command.HoverEnd':'ExecuteEndHint'}))
        return b

    def strip(identifier,y,h,children):
        panel=elem(Id=identifier,ClipContents='true',
            WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',SuggestedHeight=h,MarginTop=y)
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
    host=workspace
    workspace=elem(Id='ManualWorkspace',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        IsVisible='@EditorWorkspaceVisible',DoNotAcceptEvents='true')
    kids(host).append(workspace)
    def when(node, binding):
        if node.get('DataSource'):
            node = listpanel([node], DoNotAcceptEvents='true')
        node.set('IsVisible', '@'+binding)
        return node

    def available(node, binding):
        node.set('IsEnabled', '@'+binding)
        return node

    project_width=74
    nav = [small_button('项目','ExecuteFileMenu',project_width,'FileMenuVisible'),
           small_button('布局','ExecuteWindowMenu',72,'WindowMenuVisible'),
           when(small_button('素材库','ExecuteResourcesTab',82),'ShowResourceShortcut'),divider()]
    for key,title in [('Scene','环境'),('Character','放人物'),('Battle','布阵'),('Route','画路线'),('Camera','设镜头'),('Recording','录制')]:
        tab = small_button(title,'Execute'+key+'Page',86,key+'Page')
        nav.append(when(tab,'IsBattleScene') if key == 'Battle' else tab)
    nav.extend([divider(),when(available(small_button('返回预设','ExecutePresetWorkspace',105),'FilmCanEdit'),'HasFilmPreset'),
                space(),small_button('偏好设置','ExecutePreferences',104,'PreferencesPage'),
                small_button('关闭面板','ExecuteEditorReturn',100)])
    kids(workspace).append(strip('EditorMenuBar',0,36,nav))
    speed=label('@EditorSpeedText',28,15,VerticalAlignment='Center')
    speed.attrib.update(WidthSizePolicy='Fixed',SuggestedWidth='136')
    speed.set('Brush.TextHorizontalAlignment','Center')
    speed_holder=elem('BrushWidget',WidthSizePolicy='Fixed',SuggestedWidth=136,HeightSizePolicy='Fixed',
        SuggestedHeight=28,VerticalAlignment='Center',Brush='Mission.Objective.Description.Background',DoNotAcceptEvents='true')
    kids(speed_holder).append(speed)
    toolbar=[
        when(small_button('暂停场景','ExecuteEditorPause',110,icon=('Pause@2x',15,19)), 'ScenePlaying'),
        when(small_button('继续场景','ExecuteEditorResume',110,icon=('Play@2x',16,19)), 'ScenePaused'),
        divider(),when(small_button('选择 V','ExecuteCancelTool',78,'SelectToolActive'),'HasActorTools'),
        when(small_button('移动 T','ExecuteBeginMoveActor',78,'MoveToolActive'),'CanTransformSelectedActor'),
        when(small_button('旋转 R','ExecuteBeginRotateActor',78,'RotateToolActive'),'CanTransformSelectedActor'),
        when(small_button('聚焦 F','ExecuteFocusActor',78),'HasSceneActor'),
        when(small_button('@EditorAxesText','ExecuteToggleEditorAxes',96),'CanTransformSelectedActor'),
        small_button('@EditorHelpersText','ExecuteToggleEditorHelpers',108),divider(),
        when(small_button('撤销 Ctrl+Z','ExecuteUndoEdit',112),'HasActorEdits'),
        when(small_button('重做 Ctrl+Y','ExecuteRedoEdit',112),'HasActorEdits'),
        when(small_button('结束镜头预览','ExecuteExitCameraPreview',120), 'CameraPreviewActive'),
        space(),divider(),speed_holder]
    kids(workspace).append(strip('EditorToolbar',36,34,toolbar))

    columns=elem('ListPanel',Id='DirectorDocks',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginTop=70,MarginBottom=24,DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    viewport=elem(Id='SceneViewport',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true')
    outliner=surface(Id='EditorOutliner',WidthSizePolicy='Fixed',SuggestedWidth=240,HeightSizePolicy='StretchToParent',IsVisible='@EditorOutlinerVisible')
    sidebar=surface(Id='EditorSidebar',WidthSizePolicy='Fixed',SuggestedWidth=340,HeightSizePolicy='StretchToParent',IsVisible='@EditorSidebarVisible')
    area=elem(Id='EditorSidebarContent',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginBottom=18,DoNotAcceptEvents='true',ClipContents='true')
    kids(sidebar).append(area)

    def browser(identifier,visible,content):
        panel = scroll_body(body,identifier,content)
        for k,v in {'MarginTop':54,'MarginBottom':16,'MarginLeft':18,'MarginRight':12,'IsVisible':'@'+visible}.items():
            panel.set(k,str(v))
        return compact(panel)

    actors=data_clone(nodes[23],'SceneActors')
    actors.find('.//ButtonWidget').set('IsSelected','@IsSelected')
    cameras=cp(nodes[13])
    cameras.find('.//ButtonWidget').set('IsSelected','@IsSelected')
    # Keep the camera section reachable even when all 64 actor slots are in
    # use. Only the two lists scroll. The camera pane shows five complete rows
    # and leaves at least eight actor rows at the largest supported UI scale.
    objects=elem('ListPanel',Id='EditorObjectsPanelBody',IsVisible='@EditorObjectsTab',
        WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginTop=54,MarginBottom=16,MarginLeft=18,MarginRight=12,
        **{'StackLayout.LayoutMethod':'VerticalTopToBottom'})
    actor_list=scroll_body(body,'OutlinerActors',[actors],visible='HasScenePeople')
    shot_list=scroll_body(body,'OutlinerCameras',[cp(cameras)],visible='HasManualCameras')
    for block in (actor_list,shot_list):
        block.attrib.update(MarginTop='0',MarginBottom='0',MarginLeft='0',MarginRight='0')
    shot_list.attrib.update(HeightSizePolicy='Fixed',SuggestedHeight='180')
    kids(objects).extend([when(hover_text('SelectedSubject','@SelectedSceneActorSummary',40,17),'HasScenePeople'),actor_list,
                          when(section('手动镜头'),'HasManualCameras'),shot_list])
    resources=[
        section('动作与路线'),button('选择人物动作','ExecuteEditorBrowseActions'),
        button('选择场景内置路线','ExecuteEditorBrowsePaths'),
        section('声音试听'),data_clone(nodes[23],'AudioControls'),cp(nodes[37])]
    tabs=row([when(small_button('场景','ExecuteObjectsTab',selected='EditorObjectsTab'),'HasOutlinerItems'),
              small_button('素材','ExecuteResourcesTab',selected='EditorResourcesTab'),
              small_button('收起','ExecuteToggleOutliner',52)])
    for k,v in {'Id':'EditorOutlinerTabs','SuggestedHeight':'34','MarginLeft':'16','MarginRight':'16','MarginTop':'14'}.items():
        tabs.set(k,v)
    kids(outliner).extend([tabs,compact(objects),
                           browser('EditorResourcesPanel','EditorResourcesTab',resources)])

    def property_row(caption,field,width):
        # Fixed caption column, flexible value column. Triple coordinates and
        # long names retain the full-width editor in the stacked field template.
        line=row([caption,field])
        line.attrib.update(SuggestedHeight='60',DoNotAcceptEvents='true')
        caption.attrib.update(WidthSizePolicy='Fixed',SuggestedWidth=str(width),
            HeightSizePolicy='Fixed',SuggestedHeight='54',MarginBottom='0',DoNotAcceptEvents='true')
        caption.set('Brush.FontSize','16')
        caption.set('Brush.TextVerticalAlignment','Center')
        caption.attrib.pop('MaxHeight',None)
        caption.attrib.pop('MinHeight',None)
        field.set('MarginBottom','6')
        return line

    def fields(source):
        result=data_clone(nodes[14],source)
        if source in ('SceneFields','PreferenceFields','RecordingFields','CameraPathFields','CameraDistanceField','RecordingTimeField','RouteTimeField','TroopCountFields'):
            template=result.find('ItemTemplate')
            caption,field=template.find('ListPanel/Children')
            template.clear()
            template.append(property_row(caption,field,136))
        return result

    def controls(source):
        return data_clone(nodes[23],source)

    def disclosure(caption,action,binding,items):
        return [button(caption,action,binding),when(listpanel(items),binding)]

    scene=[section('当前场景'),cp(nodes[2]),
           when(listpanel([section('光照与季节'),data_clone(nodes[4],'EnvironmentControls'),fields('SceneFields'),
               button('应用环境','ExecuteApplyEnvironment')] +
               disclosure('更多场景选项','ExecuteToggleSceneDetails','SceneDetailsOpen',[
                    label('重载会清空本场编排，请先保存项目。',54,16),
                    button('重新加载场景','ExecuteReloadScenario')])),'IsStandaloneScenario'),
           when(label('本场沿用游戏中的时间与季节。',46,16),'UsesMissionEnvironment')]

    transform_contents=[]
    for title,binding in [('位置 X','ActorPositionX'),('位置 Y','ActorPositionY'),
                          ('高度 Z','ActorPositionZ'),('朝向（度）','ActorYaw')]:
        field=cp(nodes[40]); field.find('.//EditableTextWidget').set('RealText','@'+binding)
        caption=label(title)
        transform_contents.append(property_row(caption,field,92))
    transform_contents.append(button('应用位置与朝向','ExecuteApplyActorTransform'))
    play,stop=cp(nodes[25]).find('Children')
    character=[
        when(listpanel([section('人物与动作'),controls('ActorControls'),
            when(play,'CanPlayActorAction'),when(stop,'HasActorAction'),
            when(listpanel([button('精确调整位置与朝向','ExecuteTogglePreciseTransform','PreciseTransformOpen'),
                when(listpanel(transform_contents,Id='ActorTransformFields'),'PreciseTransformOpen')]),'CanTransformSelectedActor'),
            label('@ActorTransformHint',84,15),
            section('人物管理'),row([small_button('新建人物','ExecuteEditorNewActor'),small_button('复制所选人物','ExecuteEditorCopyActor')]),
            button('移除所选人物','ExecuteRemoveActor')]),'HasSceneActor'),
        when(button('另建一个人物','ExecuteEditorNewActor'),'CanAddAnotherActor')]
    add_attack,add_defend=cp(nodes[8]).find('Children')
    deploy_attack,deploy_defend=cp(nodes[9]).find('Children')
    configure,empty=cp(nodes[10]).find('Children')
    start,stop,clear=cp(nodes[11]).find('Children')
    battle=[
        when(label('@DeployedUnitsText',50,16),'HasBattleUnits'),
        when(stop,'BattleInProgress'),
        when(listpanel([when(start,'CanStartBattle'),
            when(listpanel([section('兵种与人数'),controls('BattleResourceControls'),fields('TroopCountFields'),
                when(add_attack,'HasAttackTroop'),when(add_defend,'HasDefendTroop')]),'HasTroopChoice'),
            when(listpanel([section('当前编组'),data_clone(nodes[4],'BattleStrategyControls')]),'HasRoster'),
            when(listpanel([section('双方位置'),row([deploy_attack,deploy_defend]),
                configure]),'DeploymentPositionsSet')] +
            disclosure('领主、坐标和朝向','ExecuteToggleBattleDetails','BattleDetailsOpen',[
                controls('BattleLeaderControls'),cp(nodes[7]),when(empty,'HasRoster'),when(clear,'HasBattleUnits')])),'CanSetDeployment')]

    def drawing_buttons(camera):
        target='Camera' if camera else 'Actor'
        start,more=('ExecuteDrawCameraRoute','ExecuteContinueCameraRoute') if camera else ('ExecuteDrawRoute','ExecuteContinueRoute')
        return [when(button('画镜头路线' if camera else '画人物路线',start),'CanDraw'+target+'Path'),
                when(button('从终点续画',more),'CanContinue'+target+'Path'),
                when(row([button('撤销末点','ExecuteUndoRoutePoint'),button('取消画线','ExecuteCancelRoute')]),'DrawingRoute')]

    camera=[
        when(listpanel([hover_text('SelectedShot','@RecordingTargetSummary',36,16),
             when(cp(cameras),'CameraListInInspector'),
             when(listpanel([button('预览所选镜头','ExecutePreviewCamera'),
                 button('按当前视角更新机位','ExecuteCaptureCameraView'),
                 button('另存为新机位','ExecuteAddCamera')]),'HasSelectedCamera')]),'HasManualCameras'),
        section('镜头类型'),data_clone(nodes[4],'ShotControls'),
        when(listpanel([label('@CameraActorSummary',48,16),
                       when(button('改为跟拍当前人物','ExecuteBindCameraActor'),'CanChangeCameraSubject')]),'CameraUsesActor'),
        when(fields('CameraDistanceField'),'CameraUsesDistance'),
        when(listpanel([label('@CameraRouteSummary',48,16)]+drawing_buttons(True)+[fields('CameraPathFields'),
            when(button('复制人物路线','ExecuteCopyActorRouteToCamera'),'CanCopyActorPath'),
            when(button('清空镜头路线','ExecuteClearCameraRoute'),'CanContinueCameraPath')]),'CameraUsesPath'),
        when(label('@CameraHelperHint',72,16),'HasManualCameras')] + disclosure('名称与精确机位','ExecuteToggleCameraDetails','CameraDetailsOpen',[
            fields('ShotFields'),when(button('保存镜头参数','ExecuteUpdateCamera'),'HasSelectedCamera'),
            section('编辑时的观察视角'),controls('CameraControls'),button('应用观察方式','ExecuteApplyCamera'),
            when(button('删除所选镜头','ExecuteRemoveCamera'),'HasSelectedCamera')])
    walk,pose=cp(nodes[28]).find('Children')
    route=[when(listpanel([section('人物与路线'),controls('RouteControls'),label('@RouteDrawingHint',78,16)]
            +drawing_buttons(False)+[
                when(listpanel([when(button('播放路线','ExecutePlayRoute'),'CanPlayRoute'),
                    when(button('停止行走','ExecuteStopRoute'),'ActorWalking')]),'HasRouteSteps')]
            +disclosure('编辑动作片段','ExecuteToggleRouteDetails','RouteDetailsOpen',
                [when(walk,'CanAppendWalk'),pose,when(listpanel([cp(nodes[i]) for i in range(29,35)]),'HasRouteSteps')])
            +[when(listpanel(disclosure('设置路线触发条件','ExecuteToggleRoutePlan','RoutePlanOpen',[
                data_clone(nodes[4],'RouteTriggerControls'),
                when(fields('RouteTimeField'),'RouteUsesTime'),
                when(listpanel([controls('RouteTriggerActorControls'),fields('RouteProximityFields')]),'RouteUsesProximity'),
                button('加入路线计划','ExecuteArmRoute')])),'HasRouteSteps')]),'HasSceneActor')]
    record=[
        when(listpanel([section('手动镜头'),hover_text('RecordingTarget','@RecordingTargetSummary',36,16),
            when(cp(cameras),'CameraListInInspector')]),'HasManualCameras'),
        when(listpanel([when(listpanel([button('立即录制所选镜头','ExecuteRecordManual'),
            button('@GameAudioCaption','ExecuteToggleGameAudio','RecordGameAudio'),
            label('@ManualVideoSummary',32,16)] +
            disclosure('画质与录制时长','ExecuteToggleVideoDetails','VideoDetailsOpen',[
                fields('RecordingFields'),button('保存镜头设置','ExecuteUpdateCamera')]) +
            disclosure('设置录制触发条件','ExecuteToggleRecordPlan','RecordPlanOpen',[
                data_clone(nodes[4],'TriggerControls'),when(fields('RecordingTimeField'),'RecordingUsesTime'),
                when(listpanel([controls('TriggerActorControls'),fields('RecordingProximityFields')]),'RecordingUsesProximity'),
                button('启动录制计划','ExecuteArmAll')])),'CanEditRecording')]),'HasSelectedCamera'),
        when(button('停止计划与录制','ExecuteStopAll'),'RecordingBusy'),
        when(cp(nodes[20]),'HasManualCameras'),
        section('保存位置'),hover_text('VideoDestination','@VideoFolder',36,16),
        when(button('更改保存位置','ExecuteEditorOutput'),'CanEditRecording')]
    preferences=[section('场景与日志'),controls('PreferenceSwitches'),
                 section('镜头、路线与快捷键'),fields('PreferenceFields'),
                 row([button('保存设置','ExecuteSavePreferences'),button('恢复默认','ExecuteResetPreferences')]),
                 label('打开导演可用 F1 至 F12，F9 用于停止录制。恢复默认后请点保存设置。',52,14),
                 section('视口操作'),label('Alt + 右键环绕选中人物，Alt + 中键平移，Alt + 滚轮推拉镜头。',58,14),
                 label('Ctrl + 滚轮调速，Ctrl + 中键重置速度。Alt + L 切换本地轴，Alt + W 切换世界轴。',58,14),
                 label('按住 G、N 或 P 拖动鼠标左键，可平移、垂直移动或贴地放置。',58,14)]
    inspector=elem(Id='EditorInspectorPanel',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        IsVisible='@EditorInspectorTab',DoNotAcceptEvents='true',ClipContents='true')
    for key,title,content in [('Scene','调整环境',scene),('Character','布置人物',character),('Battle','双方布阵',battle),
                              ('Camera','设置镜头',camera),('Route','编排路线',route),('Recording','手动录制',record),
                              ('Preferences','偏好设置',preferences)]:
        panel=elem('ListPanel',Id=key+'Dock',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
            IsVisible='@'+key+'Page',DoNotAcceptEvents='true',ClipContents='true',
            **{'StackLayout.LayoutMethod':'VerticalTopToBottom'})
        header=row([label(title,32,19),small_button('收起','ExecuteToggleSidebar',52)])
        header.attrib.update(Id=key+'Header',MarginLeft='24',MarginRight='22',MarginTop='16',SuggestedHeight='38')
        guidance=label('@WorkflowHint',60,17,MarginLeft=24,MarginRight=24,MarginTop=4,
            **{'Brush.TextVerticalAlignment':'Center'})
        next_step=small_button('@WorkflowActionText','ExecuteWorkflowNext',234,height=40)
        next_step.attrib.update(HorizontalAlignment='Center',MarginBottom='6')
        if key in ('Camera','Route'):
            finish=small_button('完成绘制','ExecuteFinishRoute',234,height=40)
            finish.attrib.update(HorizontalAlignment='Center',MarginBottom='6')
            next_step=listpanel([when(next_step,'StandardWorkflowAction'),when(finish,'FinishRouteIsNext')])
        forward=when(next_step,'HasWorkflowAction')
        scroller=scroll_body(body,key,content)
        for k,v in {'MarginTop':8,'MarginBottom':0,'MarginLeft':30,'MarginRight':14}.items():scroller.set(k,str(v))
        kids(panel).extend([header,guidance,forward,compact(scroller)])
        kids(inspector).append(panel)
    kids(area).append(inspector)
    kids(columns).extend([outliner,viewport,sidebar]);kids(workspace).append(columns)

    footer=elem(Id='DirectorStatusBar',WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',SuggestedHeight=24,VerticalAlignment='Bottom')
    status=elem('ListPanel',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',MarginLeft=8,MarginRight=8,
        DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    status.attrib.update(MaxWidth='940',HorizontalAlignment='Center')
    for identifier,value in [('DirectorMessage','@Status'),('ViewportHint','@SceneHint')]:
        item=hover_text(identifier,value,24,14)
        item.tag='BrushWidget'
        item.set('Brush','Mission.Objective.Description.Background')
        kids(status).append(item)
    kids(footer).append(status);kids(workspace).append(footer)
    # The project name is editable where save and load are invoked.
    menus=[('File',6,[label('项目名称',28,17),cp(nodes[40]),
        row([small_button('保存项目','ExecuteEditorSave',height=36),small_button('载入项目','ExecuteEditorLoad',height=36)]),
        small_button('更改保存位置','ExecuteEditorOutput',height=36),
        small_button('清空人物与路线','ExecuteEditorReset',height=36)]),
        ('Window',6+project_width+4,[small_button('人物和镜头列表','ExecuteToggleOutliner',selected='EditorOutlinerVisible',height=36),
                      small_button('右侧工具栏','ExecuteToggleSidebar',selected='EditorSidebarVisible',height=36),
                      small_button('恢复默认布局','ExecuteRestoreWindows',height=36),
                      small_button('偏好设置','ExecutePreferences',selected='PreferencesPage',height=36)])]
    for key,x,items in menus:
        panel=surface(Id=key+'Menu',WidthSizePolicy='Fixed',SuggestedWidth=264 if key=='File' else 228,HeightSizePolicy='CoverChildren',
            MarginTop=36,MarginLeft=x,IsVisible='@'+key+'MenuVisible')
        lst=listpanel(items,MarginLeft=18,MarginRight=18,MarginTop=18,MarginBottom=18)
        for item in items:
            item.set('MarginBottom','8' if item is not items[-1] else '0')
            if item.tag == 'ListPanel': item.set('SuggestedHeight','36')
        kids(panel).append(lst);kids(workspace).append(panel)

    # A film already owns actors and cameras. Its panel never displays the
    # empty manual lists, command menus or individual recording parameters.
    film_workspace=elem(Id='FilmWorkspace',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        IsVisible='@FilmWorkspaceVisible',DoNotAcceptEvents='true')
    kids(host).append(film_workspace)
    film=surface(Id='FilmPanel',WidthSizePolicy='Fixed',SuggestedWidth=394,HeightSizePolicy='StretchToParent',
        MaxHeight=760,HorizontalAlignment='Right',MarginRight=12,MarginTop=12,MarginBottom=12)
    kids(film_workspace).append(film)
    stack=elem('ListPanel',Id='FilmControls',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginLeft=24,MarginRight=24,MarginTop=22,MarginBottom=24,**{'StackLayout.LayoutMethod':'VerticalTopToBottom'})
    kids(film).append(stack)

    def film_text(value, height, size=17, accent=False, **kwargs):
        x=label(value,height,size,**kwargs)
        x.set('Brush.TextVerticalAlignment','Center')
        if accent: x.set('Brush','Popup.Tuple.Text')
        return x

    def main_action(caption,command,visible):
        b=when(small_button(caption,command,238,height=42),visible)
        b.attrib.update(HorizontalAlignment='Center',MarginTop='4',MarginBottom='8')
        b.find('.//TextWidget').set('Brush.FontSize','18')
        return b

    title=row([film_text('预设拍摄',34,19,True),small_button('关闭面板','ExecuteEditorReturn',104,height=32)])
    title.set('SuggestedHeight','40')
    name=hover_text('FilmTitle','@FilmName',44,23)
    name.find('.//ScrollingTextWidget').set('DefaultTextHorizontalAlignment','Center')
    name.find('.//ScrollingTextWidget').set('Brush.TextHorizontalAlignment','Center')
    kids(stack).extend([title,name,
        film_text('@FilmHeadline',38,20,True),film_text('@FilmProgress',54),
        when(film_text('@FilmNote',76,16),'HasFilmNote'),
        main_action('@RecordFilmCaption','ExecuteRecordFilm','CanRecordFilm'),
        main_action('重新布阵','ExecuteStageFilm','FilmNeedsReset')])

    shots=elem('ListPanel',Id='FilmShots',WidthSizePolicy='StretchToParent',HeightSizePolicy='CoverChildren',
        DataSource='{FilmShots}',**{'StackLayout.LayoutMethod':'VerticalTopToBottom'})
    times=film_text('@TimeRange',32,16,True)
    times.attrib.update(WidthSizePolicy='Fixed',SuggestedWidth='160')
    entry=row([times,film_text('@ShotName',32,17)])
    entry.set('SuggestedHeight','36')
    E.SubElement(shots,'ItemTemplate').append(entry)
    story=scroll_body(body,'FilmStory',[
        film_text('@FilmDescription',56,17),film_text('@FilmSchedule',52,16,True),
        shots,film_text('1080p   ·   30 帧/秒   ·   游戏声音',36,16)])
    story.attrib.update(MarginTop='8',MarginRight='0',MarginLeft='0',MarginBottom='10')
    kids(stack).append(story)
    save=row([film_text('保存位置',36,17,True),available(small_button('更改位置','ExecuteEditorOutput',114,height=34),'FilmCanEdit')])
    save.set('SuggestedHeight','40')
    modes=row([small_button('自由编辑','ExecuteFreeEditor',height=36),
               small_button('手动录制','ExecuteManualRecording',height=36)])
    modes.attrib.update(SuggestedHeight='42',MarginTop='8')
    kids(stack).extend([save,hover_text('FilmFolder','@VideoFolder',38,16),available(modes,'FilmCanEdit')])
