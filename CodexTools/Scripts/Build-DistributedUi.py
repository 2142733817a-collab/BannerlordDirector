"""Distributed in-mission tool windows; consumes the native prefab builder API."""
from copy import deepcopy as cp
import xml.etree.ElementTree as E


def build(g, body, nodes, api):
    elem, kids, text, button, row, listpanel, data_clone, scroll_body = api
    root = g.find('Window/Widget/Children')
    root.remove(root[0])  # v0.8.0 exclusive sidebar and its empty column
    overlay = elem(Id='DirectorRouteOverlay',DataSource='{RouteOverlay}',WidthSizePolicy='StretchToParent',
        HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true',ClipContents='true')
    item = elem(WidthSizePolicy='Fixed',HeightSizePolicy='Fixed',SuggestedWidth='@Width',SuggestedHeight='@Height',
        PositionXOffset='@X',PositionYOffset='@Y',Rotation='@Rotation',PivotX=0,PivotY=0,DoNotAcceptEvents='true')
    kids(item).extend([
        elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',Sprite='BlankWhiteSquare',Color='#28DDEBFF',IsVisible='@IsLine',DoNotAcceptEvents='true'),
        elem(WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',Sprite='BlankWhiteSquare',Color='#362B1FEF',IsVisible='@IsPoint',DoNotAcceptEvents='true'),
        elem('TextWidget',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',Brush='Popup.Button.Text',
            Text='@Label',IsVisible='@IsPoint',DoNotAcceptEvents='true',**{'Brush.FontSize':'15','Brush.TextHorizontalAlignment':'Center','Brush.TextVerticalAlignment':'Center'})])
    E.SubElement(overlay,'ItemTemplate').append(item)
    root.insert(0,overlay)

    def compact(panel):
        labels = {'ExecuteAddAttacker':'添加进攻方','ExecuteAddDefender':'添加防守方',
            'ExecuteDeployAttacker':'放置进攻方','ExecuteDeployDefender':'放置防守方',
            'ExecuteConfigureBattle':'生成双方','ExecuteClearRosters':'清空配置','ExecuteStartBattle':'开战',
            'ExecuteStopBattle':'停战','ExecuteClearBattle':'清除', 'ExecuteAddCamera':'添加当前镜头',
            'ExecuteUpdateCamera':'更新镜头','ExecutePreviewCamera':'预览镜头','ExecuteRemoveCamera':'删除镜头'}
        for b in panel.iter('ButtonWidget'):
            b.set('Brush', 'OrderOfBattle.Hero.Card')
            b.set('SuggestedHeight', '36'); b.set('MarginBottom', '4')
            for t in b.iter('TextWidget'):
                if b.get('Command.Click') in labels: t.set('Text',labels[b.get('Command.Click')])
                t.set('SuggestedHeight', '32'); t.set('MarginTop', '2')
                t.set('Brush.FontSize', '15'); t.set('MarginLeft', '12'); t.set('MarginRight', '12')
            for t in b.iter('ScrollingTextWidget'): t.set('Brush.FontSize', '16')
        for p in panel.iter('ListPanel'):
            if p.get('StackLayout.LayoutMethod') == 'HorizontalLeftToRight' and p.get('HeightSizePolicy') == 'Fixed':
                p.set('SuggestedHeight', '40')
        for p in panel.iter('Widget'):
            if p.get('Sprite') == 'General\\CharacterCreation\\name_input_area':
                p.set('SuggestedHeight', '44')
                for t in p.iter('EditableTextWidget'):
                    t.set('MarginTop', '6'); t.set('MarginBottom', '6'); t.set('Brush.FontSize', '18')
        for t in panel.iter('TextWidget'):
            if t.get('Text') == '@Label': t.set('Brush.FontSize', '16')
        return panel

    def dock(name, title, content):
        panel = elem(Id=name+'Dock', WidthSizePolicy='StretchToParent', HeightSizePolicy='StretchToParent',
            Sprite='order_popup_card_default_9', ClipContents='true', IsVisible='@'+name+'Page')
        header = text(title, 30, 19, MarginLeft=18, MarginRight=58, MarginTop=8)
        close = button('×', 'Execute'+name+'Page')
        close.set('WidthSizePolicy', 'Fixed'); close.set('SuggestedWidth', '40')
        close.set('HorizontalAlignment', 'Right'); close.set('MarginRight', '10'); close.set('MarginTop', '5')
        viewport = scroll_body(body, name, content)
        for k,v in {'MarginTop':48,'MarginBottom':12,'MarginLeft':16,'MarginRight':16}.items(): viewport.set(k,str(v))
        kids(panel).extend([header, close, viewport])
        return compact(panel)

    scene_fields = cp(nodes[3]); scene_fields.set('IsEnabled','@IsStandaloneScenario')
    apply_environment = button('应用环境','ExecuteApplyEnvironment'); apply_environment.set('IsEnabled','@IsStandaloneScenario')
    reload_scene = button('重载场景','ExecuteReloadScenario'); reload_scene.set('IsVisible','@IsStandaloneScenario')
    scene = [data_clone(nodes[4], 'EnvironmentControls'), scene_fields,
        row([apply_environment,reload_scene]),text('独立场景可调整环境；战役场景保持原版时间与季节。',50,16),cp(nodes[2])]
    actors = data_clone(nodes[23], 'SceneActors')
    actors.find('.//ButtonWidget').set('IsSelected','@IsSelected')
    character = [button('新建人物 · 外观与装备','ExecuteOpenCharacterComposer'),
        data_clone(nodes[23],'ActorControls'), cp(nodes[25]), button('移除所选人物','ExecuteRemoveActor'),
        text('导演人物 · 可点击场景人物加入',48,16), actors]
    battle = [text('独立战场：配置双方后点地面布阵。',48,17),data_clone(nodes[4],'BattleStrategyControls'),
        data_clone(nodes[23],'BattleResourceControls')] + [cp(nodes[i]) for i in range(7,12)]
    camera = [data_clone(nodes[23],'CameraControls'), button('应用观察方式','ExecuteApplyCamera'), cp(nodes[13]),
        data_clone(nodes[4],'ShotControls'),data_clone(nodes[14],'ShotFields'),cp(nodes[15]),cp(nodes[16])]
    route = [text('@RouteDrawingHint',48,16),
        row([button('新建路线','ExecuteDrawRoute'),button('续画','ExecuteContinueRoute'),button('完成画线','ExecuteFinishRoute')]),
        row([button('撤销末点','ExecuteUndoRoutePoint'),button('取消画线','ExecuteCancelRoute'),button('停止行走','ExecuteStopRoute')]),
        data_clone(nodes[23],'RouteControls')] + [cp(nodes[i]) for i in range(28,35)]
    route.extend([button('播放路线','ExecutePlayRoute'),data_clone(nodes[4],'RouteTriggerControls'),
        data_clone(nodes[14],'TriggerFields'),button('准备人物路线触发','ExecuteArmRoute')])
    record = [cp(nodes[17]),cp(nodes[13]),data_clone(nodes[4],'TriggerControls'),data_clone(nodes[23],'TriggerActorControls'),
        data_clone(nodes[14],'RecordingFields'),button('保存镜头录制设置','ExecuteUpdateCamera'),button('录制所选镜头','ExecuteRecordManual'),
        cp(nodes[19]),cp(nodes[20]),text('音频与项目',30,18),data_clone(nodes[23],'AudioControls'),cp(nodes[37])] + [cp(nodes[i]) for i in range(39,43)]

    workspace = elem(Id='DirectorWorkspace',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        IsVisible='@WorkspaceVisible',DoNotAcceptEvents='true')
    root.insert(1,workspace)
    toolbar = row([button('人物','ExecuteCharacterPage','CharacterPage'),button('环境','ExecuteScenePage','ScenePage'),
        button('布阵','ExecuteBattlePage','BattlePage'),button('镜头','ExecuteCameraPage','CameraPage'),
        button('路线','ExecuteRoutePage','RoutePage'),button('录制','ExecuteRecordingPage','RecordingPage'),
        button('暂停','ExecutePause'),button('继续','ExecuteResume'),button('还原窗口','ExecuteRestoreWindows'),button('返回游戏','ExecuteClose')])
    for k,v in {'Id':'DirectorToolbar','MarginTop':6,'MarginLeft':10,'MarginRight':10}.items(): toolbar.set(k,str(v))
    kids(workspace).append(compact(toolbar))
    columns = elem('ListPanel',Id='DirectorDocks',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',
        MarginTop=54,MarginBottom=282,MarginLeft=10,MarginRight=10,DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    left = listpanel([],Id='LeftDock',IsVisible='@LeftDockVisible',DoNotAcceptEvents='true')
    right = listpanel([],Id='RightDock',IsVisible='@RightDockVisible',DoNotAcceptEvents='true')
    for p,w in [(left,320),(right,350)]:
        p.set('HeightSizePolicy','StretchToParent');p.set('WidthSizePolicy','Fixed');p.set('SuggestedWidth',str(w))
    for parent,items in [(left,[('Character','场景人物',character),('Battle','部队与布阵',battle)]),
                         (right,[('Scene','环境属性',scene),('Camera','镜头属性',camera)])]:
        for i,(key,title,content) in enumerate(items):
            window = dock(key,title,content)
            if i == 0: window.set('MarginBottom','8')
            kids(parent).append(window)
    kids(columns).extend([left,elem(Id='SceneViewport',WidthSizePolicy='StretchToParent',HeightSizePolicy='StretchToParent',DoNotAcceptEvents='true'),right])
    kids(workspace).append(columns)
    bottom = elem('ListPanel',Id='BottomDock',WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',SuggestedHeight=238,
        MarginLeft=10,MarginRight=10,MarginBottom=36,VerticalAlignment='Bottom',IsVisible='@BottomDockVisible',DoNotAcceptEvents='true',
        **{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    route_panel = dock('Route','人物路线与动作时序',route);route_panel.set('MarginRight','8')
    kids(bottom).extend([route_panel,dock('Recording','录制与项目',record)]);kids(workspace).append(bottom)
    footer = elem('ListPanel',Id='DirectorStatusBar',WidthSizePolicy='StretchToParent',HeightSizePolicy='Fixed',SuggestedHeight=30,
        VerticalAlignment='Bottom',MarginLeft=12,MarginRight=12,DoNotAcceptEvents='true',**{'StackLayout.LayoutMethod':'HorizontalLeftToRight'})
    kids(footer).extend([text('@Status',28,15),text('@SceneHint',28,14)]);kids(workspace).append(footer)
