using System;
using System.Collections.Generic;
using System.Linq;
using BannerlordAnimationRender;

// These checks drive the actual Gauntlet callbacks in sequence. The session
// only substitutes for the game thread and never opens a native window.
internal static class GameUiWorkflowContracts
{
    private sealed class Session : IGameDirectorUiSession
    {
        internal readonly GameDirectorState State = new GameDirectorState {
            Actors = new GameDirectorActorInfo[0], TimeScale = 1, CatalogState = "ready",
            IsStandaloneScenario = true
        };
        internal readonly List<GameDirectorCommand> Sent = new List<GameDirectorCommand>();
        public GameDirectorState ReadState() { return State.Copy(); }
        public GameDirectorResourcePage ReadResources(string kind, int offset, int limit, string search, int actorId)
        {
            return new GameDirectorResourcePage { State = "ready", Items = new DirectorResourceInfo[0] };
        }
        public string Enqueue(GameDirectorCommand command) { Sent.Add(command.Copy()); return "queued"; }
    }
    internal static void Verify(Action<bool, string> check)
    {
        int closes = 0; string entered = "";
        var chooser = new GameDirectorScenePickerVM(new[] { "sturgia_castle_siege_001", "village_a" },
            s => entered = s, () => closes++);
        check(chooser.StartVisible && chooser.StartChoicesVisible && !chooser.BrowserVisible &&
            !chooser.CanEnterScene, "confirmed folder opens the simple task chooser");
        chooser.ExecuteSeaRaid();
        check(chooser.StartVisible && !chooser.StartChoicesVisible && !chooser.BrowserVisible &&
            chooser.CanEnterScene && chooser.HasFilmPreset && entered == "", "one choice previews the preset before scene load");
        chooser.ExecuteChangeOutput();
        check(!chooser.StartVisible && !chooser.BrowserVisible && chooser.OutputVisible,
            "changing the video folder cannot expose a second popup");
        chooser.ExecutePickerBack();
        check(chooser.StartVisible && chooser.HasFilmPreset && chooser.SelectedOptions.WallLevel == 1,
            "cancel folder preserves selected take and wall");
        chooser.ExecutePickerBack();
        check(chooser.StartChoicesVisible && !chooser.HasFilmPreset && closes == 0,
            "back at confirmation returns to the task chooser");
        chooser.ExecuteFreeScene();
        check(!chooser.StartVisible && chooser.BrowserVisible && !chooser.SelectedOptions.IsSiege,
            "free scene selection drops all cinematic overrides");
        chooser.ExecuteVillageScenes();
        check(!chooser.CanEnterScene && !chooser.SelectedSceneHasWalls, "changing category requires a fresh selection");
        chooser.Scenes.Single().ExecuteSelect(); chooser.ExecuteEnter();
        check(entered == "village_a" && chooser.CanEnterScene, "selected free scene enters by its real identifier");
        chooser.ExecutePickerBack(); chooser.ExecutePickerBack();
        check(closes == 1, "back from browser returns home and only a second back closes the modal");

        var session = new Session();
        var vm = new GameDirectorUiVM(session, null);
        check(vm.CharacterPage && vm.WorkflowActionText == "新建人物", "empty independent scene has a concrete first action");
        vm.ExecuteWorkflowNext();
        check(vm.CharacterComposerVisible && !vm.WorkspaceEnabled, "new actor guidance opens the native composer");
        int n = session.Sent.Count;
        vm.ExecuteWorkflowNext();
        check(session.Sent.Count == n, "modal backdrop blocks the next-action command");
        vm.ExecuteCloseCharacterComposer();
        session.State.SceneTool = GameDirectorSceneTool.PlaceActor;
        session.State.PendingPlacement = true; vm.Tick(.5f);
        check(!vm.HasWorkflowAction && vm.WorkflowHint.Contains("地面"), "pending actor placement prompts for a ground click");
        session.State.SceneTool = GameDirectorSceneTool.Select;
        session.State.PendingPlacement = false; vm.Tick(.5f);
        vm.ExecuteDrawRoute();
        check(vm.RoutePage && !vm.HasWorkflowAction, "drawing enters its own page with no premature commit");
        for (int i = 0; i < 4; i++) vm.AddGroundPoint(new float[] { 60 + 20 * i, 90, 1 });
        check(vm.WorkflowActionText == "完成绘制", "valid line has a finish action");
        vm.ExecuteWorkflowNext();
        check(!vm.DrawingRoute && vm.RoutePointCount == 4 && vm.WorkflowActionText == "新建人物" &&
            vm.WorkflowHint.Contains("保留"), "an unassigned four-point path is retained and explained");
        vm.RefreshRouteOverlay(p => p, 800, 600, 1);
        check(vm.RouteOverlay.Count == 7, "on the route page all four nodes and three legs show");
        vm.ExecuteCharacterPage(); vm.RefreshRouteOverlay(p => p, 800, 600, 1);
        check(vm.RouteOverlay.Count == 0 && vm.RoutePointCount == 4, "unrelated inspector hides the overlay without losing work");
        session.State.Actors = new[] { new GameDirectorActorInfo { Id = 1, Name = "演员" } };
        session.State.SelectedActorId = 1; vm.Tick(.5f);
        vm.ExecuteWorkflowNext();
        check(vm.RoutePage && vm.RoutePointCount == 4 && vm.WorkflowActionText == "添加行走",
            "selecting an actor continues the stored path without drawing again");
        vm.ExecuteWorkflowNext();
        check(vm.Steps.Count == 1 && vm.WorkflowActionText == "去设镜头", "walking step advances guidance to camera");
        vm.ExecuteRecordingPage(); vm.ExecuteWorkflowNext();
        check(vm.CameraPage && !vm.HasSelectedCamera && vm.WorkflowActionText == "保存当前机位",
            "manual recording with no camera offers a direct route to saving the first view");
        vm.ExecuteWorkflowNext();
        check(session.Sent.Last().Op == "studio_camera_add", "camera action actually saves the draft");
        session.State.RecordingActive = true; vm.Tick(.5f);
        check(!vm.HasWorkflowAction, "recording does not invite editing");
        session.State.ManualPhase = "waiting"; session.State.WaitingCameraId = 7; vm.Tick(.5f);
        vm.ExecuteWorkflowNext();
        check(vm.RecordingPage && vm.WorkflowActionText == "现在开始录制", "waiting manual trigger remains reachable when the recording controls lock");
        vm.ExecuteWorkflowNext();
        check(session.Sent.Last().Op == "studio_record_manual" && session.Sent.Last().CameraId == 7 &&
            session.Sent.Last().StudioPayload == null, "trigger uses the original armed slot and preserves its settings");
        session.State.WaitingCameraId = 0; vm.Tick(.5f);
        check(!vm.HasWorkflowAction, "timed trigger does not offer a conflicting manual action");
        session.State.ManualPhase = "finishing"; vm.Tick(.5f);
        check(!vm.HasWorkflowAction && vm.WorkflowHint.Contains("保存") && !vm.WorkflowHint.Contains("F9"),
            "encoding cannot be stopped with a capture shortcut");
        session.State.RecordingActive = false; vm.Tick(.5f);
        var battle = new Session();
        battle.State.ScenarioPayload = GameDirectorProjectStorage.Serialize(
            new GameDirectorScenarioOptions { SceneName = "battle_terrain_a", Kind = "battle" });
        var b = new GameDirectorUiVM(battle, null);
        b.ExecuteBattlePage();
        check(b.IsBattleScene && b.WorkflowActionText == "选进攻方兵种", "manual deployment starts with the first missing roster");
        battle.State.PendingSpawnCount = 5; b.Tick(.5f);
        check(!b.HasWorkflowAction && b.WorkflowHint.Contains("5"), "deployment reports the number still to spawn");
        battle.State.PendingSpawnCount = 0; battle.State.BattleReady = true;
        battle.State.AttackerCount = 12; battle.State.DefenderCount = 16; b.Tick(.5f);
        check(b.WorkflowHint.Contains("12 对 16") && b.WorkflowActionText == "去设镜头",
            "spawned sides can be filmed without starting a rehearsal");
        battle.State.BattleRunning = true; b.Tick(.5f);
        check(!b.HasWorkflowAction && b.WorkflowHint.Contains("停止"), "running battle offers no setup action");
    }
}

// Measure the text carried by the panels, including prose, status and
// workflow bindings. Native ellipsis widgets are deliberately not rewrapped.
// Use the installed font metrics; an XML rectangle alone does not prove fit.
internal static partial class GameUiLayoutContracts
{
    private static Dictionary<int, float> _textFitAdvances;
    private static float _textFitHeight;
    private static readonly Dictionary<System.Xml.Linq.XElement, HashSet<long>> _textFitSeen =
        new Dictionary<System.Xml.Linq.XElement, HashSet<long>>();
    private static Dictionary<string, string[]> _textFitExamples;
    private static void LoadTextFitRules(string gameRoot)
    {
        _textFitSeen.Clear();
        _textFitAdvances = null;
        if (string.IsNullOrEmpty(gameRoot)) return;
        var font = System.Xml.Linq.XDocument.Load(System.IO.Path.Combine(gameRoot, "GUI", "GauntletUI",
            "Fonts", "simkai", "simkai.fnt")).Root;
        float size = (float)font.Element("info").Attribute("size") / (float)font.Element("info").Attribute("customScale");
        _textFitAdvances = font.Descendants("char").ToDictionary(c => (int)c.Attribute("id"),
            c => ((float)c.Attribute("xadvance") + .5f) / size);
        _textFitHeight = (float)font.Element("common").Attribute("lineHeight") / size;
        _textFitExamples = new Dictionary<string, string[]> {
            { "@StartTitle", new[] { "导演模式", "确认短片" } },
            { "@PresetSummary", new[] { GameDirectorFilmPreset.SeaRaid().Summary } },
            { "@SceneStep", new[] { "进场后可放置人物，也可以直接设镜头。", "拍城内日常，或切换到攻城模式。" } },
            { "@VariantText", new[] { "当前为攻城场景" } },
            { "@WallLevelText", new[] { "城墙等级：默认（3 级）" } },
            { "@WorkflowHint", new[] { "已画的路线会保留。先给它选一个演员。", "调整光照和时间后，点应用。",
                "部队在布阵页管理。这里可单独放演员。", "T 移动，R 旋转。站着不动可直接设镜头。",
                "确认时长和声音，点录制。F9 提前结束。", "继续加点，或按空格完成。Esc 取消。",
                "先选人物模板，再左键点地面放置。", "跟拍前，先把机位绑定到选中的人物。" } },
            { "@WorkflowActionText", new[] { "保存当前机位", "选进攻方兵种", "继续编排路线" } },
            { "@CameraActorSummary", new[] { "未绑定跟随人物", "跟随人物 128" } },
            { "@CameraRouteSummary", new[] { "独立镜头路线：64 / 64 个点" } },
            { "@CameraHelperHint", new[] { "线框按镜头比例显示，长 10 米，不表示遮挡或可见距离。按 H 隐藏。" } },
            { "@RouteDrawingHint", new[] { "人物路线 64/64 · 左键加点 · Ctrl+Z 或 Backspace 撤点 · 空格或 Enter 完成 · Esc 取消" } },
            { "@ActorTransformHint", new[] { "T 移动 / R 旋转 · 按住 G 平移、N 升降或 P 贴地拖动 · Ctrl 吸附 0.1 米或 15° · 松手应用 · Esc 取消" } },
            { "@DeployedUnitsText", new[] { "场上    进攻方 128 人    防守方 128 人" } },
            { "@FilmHeadline", new[] { "有声视频已保存", "正在布置双方", "视频已保存 · 无声" } },
            { "@FilmDescription", new[] { "1 级城墙 · 右侧破损\n海寇 16 人   ·   斯特吉亚守军 16 人" } },
            { "@FilmProgress", new[] { "想再拍一次，请先恢复双方的初始位置。", "点击录制即可开拍。按 F9 或 Esc 可提前结束。" } },
            { "@FilmSchedule", new[] { "第 8 秒自动开战，全程自动切镜。", "第 120.75 秒自动开战，全程自动切镜。" } },
            { "@FilmNote", new[] { "本次未检测到双方接触，请重新布阵后再拍。" } },
            { "@ShotName", new[] { "跟拍 · 进攻方" } },
            { "@TimeRange", new[] { "120.75–179.99 秒" } },
            { "@StepSettings", new[] { "正在调整第 64 个片段" } },
            { "@EditorSpeedText", new[] { "速度 ×0.06" } },
            { "@RecordFilmCaption", new[] { "录制 179.99 秒" } },
            { "@ManualVideoSummary", new[] { "1920x1080    30 帧/秒    30 秒" } },
            { "@PageText", new[] { "10001–10128 / 100000" } }
        };
    }
    private static void VerifyReadableText(Layout layout, float scale)
    {
        if (_textFitAdvances == null || layout.Node.Name != "TextWidget") return;
        string label = (string)layout.Node.Attribute("Text");
        if (string.IsNullOrWhiteSpace(label)) return;
        var parent = layout.Node.Parent.Parent;
        bool action = parent.Name == "ButtonWidget";
        bool ornament = action && ((string)parent.Attribute("Brush") ?? "").EndsWith(".Button.NineGrid",StringComparison.Ordinal);
        if (action && !ornament) return;
        float width = layout.Width / scale;
        float height = layout.Height / scale;
        // Native Done/Cancel has arrow tips in the outer artwork. A wide
        // text rectangle must not be used to justify writing over both ends.
        if (ornament) width -= Math.Max(0, 64 - Number(layout.Node,"MarginLeft") - Number(layout.Node,"MarginRight"));
        if ((string)layout.Node.Attribute("HeightSizePolicy") == "CoverChildren")
            height = Number(layout.Node, "MaxHeight", height);
        HashSet<long> sizes;
        if (!_textFitSeen.TryGetValue(layout.Node, out sizes)) _textFitSeen.Add(layout.Node, sizes = new HashSet<long>());
        if (!sizes.Add(((long)Math.Round(width * 4) << 32) + (long)Math.Round(height * 4))) return;
        string[] examples;
        if (label.StartsWith("@", StringComparison.Ordinal)) {
            if (!_textFitExamples.TryGetValue(label, out examples)) return;
        } else examples = new[] { label };
        float fontSize = Number(layout.Node, "Brush.FontSize");
        if (fontSize <= 0) return;
        foreach (var value in examples)
        {
            int lines = 1;
            float advance = 0;
            foreach (char c in value)
            {
                if (c == '\n') { lines++; advance = 0; continue; }
                float glyph;
                if (!_textFitAdvances.TryGetValue(c, out glyph)) throw new Exception("Missing SimKai glyph " + c + " in " + label);
                glyph *= fontSize;
                if (advance + glyph > width + .01f) { lines++; advance = 0; }
                advance += glyph;
            }
            if ((action && lines != 1) || _textFitHeight * fontSize * lines > height + .01f)
                throw new Exception("Text outside readable area: " + label + " [" + value + "] " + width +
                    " x " + height + " requires " + lines + " lines at " + fontSize);
        }
    }
}
