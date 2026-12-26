using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

// A pure geometry contract for the XML. Size/margin/cap calculations follow
// Widget.OnMeasure and StackLayout.MeasureLinear in the installed game DLL.
// The game font metadata checks do not initialize a native renderer.
// Visibility states are supplied explicitly: hidden tabs consume no native
// layout space, while visible modal underlays keep their allocation. Text is
// tested at both declared height bounds.
internal static partial class GameUiLayoutContracts
{
    private static readonly string[] Pages = { "Scene", "Character", "Battle", "Camera", "Route", "Recording", "Preferences" };
    // Simulate the scroll extent of true multi-item panels without rebuilding
    // identical XML nodes for every item of every scenario.
    private static readonly Dictionary<string, int> ListCounts = new Dictionary<string, int> {
        { "{Choices}", 128 }, { "{Scenes}", 48 }, { "{Steps}", 64 }, { "{SceneActors}", 64 },
        { "{StudioCameras}", 8 }, { "{CharacterEquipmentControls}", 9 }, { "{PreferenceFields}", 7 },
        { "{PreferenceSwitches}", 2 }, { "{SceneFields}", 2 }, { "{BattleFields}", 4 }, { "{TroopCountFields}", 1 }, { "{BattleLeaderControls}", 2 }, { "{FilmShots}", 8 }, { "{ShotFields}", 4 }, { "{CameraDistanceField}", 1 },
        { "{RecordingFields}", 3 }, { "{ActorControls}", 2 }, { "{RouteControls}", 4 }
    };
    private sealed class Scenario
    {
        internal string Name;
        internal bool MaximumTextHeight;
        internal float NativeBaseScale = 1;
        internal readonly Dictionary<string, bool> Visibility = new Dictionary<string, bool>(StringComparer.Ordinal);
        // Native Container.GetItemDescription can supply ratios from code. The
        // current plain ListPanels use the default 1; the regression fixture
        // exercises unequal ratios without inventing unsupported XML attributes.
        internal readonly Dictionary<string, float> StretchRatios = new Dictionary<string, float>(StringComparer.Ordinal);
    }
    private sealed class Layout
    {
        internal XElement Node;
        internal float Width, Height, X, Y;
        internal readonly List<Layout> Children = new List<Layout>();
    }

    private static float Number(XElement node, string name, float fallback = 0)
    {
        string value = (string)node.Attribute(name);
        // Projected geometry has its own clipping/scale tests. Use a single
        // numbered node here to verify its XML container without a game camera.
        if (value != null && value.StartsWith("@", StringComparison.Ordinal)
            && node.AncestorsAndSelf().Any(a => new[] { "{RouteOverlay}", "{CameraHelpers}", "{PreviewBars}", "{SelectedActorOverlay}", "{GizmoOverlay}" }.Contains((string)a.Attribute("DataSource"))))
        {
            if (value == "@Width" || value == "@Height") return 24;
            if (value == "@X" || value == "@Y") return 40;
            if (value == "@Rotation") return 0;
        }
        return value == null ? fallback : float.Parse(value, CultureInfo.InvariantCulture);
    }

    private static float WidgetScale(XElement node, float scale, Scenario scenario)
    {
        return scenario != null && ((string)node.Attribute("DoNotUseCustomScale") == "true"
            || node.AncestorsAndSelf().Any(e => (string)e.Attribute("DoNotUseCustomScaleAndChildren") == "true"))
            ? scenario.NativeBaseScale : scale;
    }

    private static float Margin(XElement node, string side, float scale, Scenario scenario = null)
    {
        return Number(node, "Margin" + side) * WidgetScale(node, scale, scenario);
    }

    private static float Bounded(XElement node, string axis, float size, float scale)
    {
        // Widget.ProcessSizeWithBoundaries only clamps a minimum when that
        // property was explicitly set. An implicit zero minimum would hide
        // negative stretch space caused by oversized margins or fixed rows.
        float result = size;
        if (node.Attribute("Min" + axis) != null && size < Number(node, "Min" + axis) * scale)
            result = Number(node, "Min" + axis) * scale;
        if (node.Attribute("Max" + axis) != null && size > Number(node, "Max" + axis) * scale)
            result = Number(node, "Max" + axis) * scale;
        return result;
    }

    private static float Dimension(XElement node, string axis, float available, float scale)
    {
        string policy = (string)node.Attribute(axis + "SizePolicy");
        float size = policy == "Fixed" ? Number(node, "Suggested" + axis) * scale : available;
        if (policy == "StretchToParent")
            size -= Margin(node, axis == "Width" ? "Left" : "Top", scale)
                + Margin(node, axis == "Width" ? "Right" : "Bottom", scale);
        return Bounded(node, axis, size, scale);
    }

    private static IEnumerable<XElement> DirectChildren(XElement node)
    {
        XElement container = node.Element("Children") ?? node.Element("ItemTemplate");
        // Measure a representative item once, then apply its list count below.
        return container == null ? Enumerable.Empty<XElement>() : container.Elements();
    }

    private static bool BindingBoolean(string value, Scenario scenario, bool fallback)
    {
        if (value == null) return fallback;
        bool flag;
        if (bool.TryParse(value, out flag)) return flag;
        if (value.StartsWith("@", StringComparison.Ordinal) && scenario.Visibility.TryGetValue(value.Substring(1), out flag)) return flag;
        return fallback;
    }

    private static bool Visible(XElement node, Scenario scenario)
    {
        return BindingBoolean((string)node.Attribute("IsVisible"), scenario, true)
            && !BindingBoolean((string)node.Attribute("IsHidden"), scenario, false);
    }

    private static float StretchRatio(XElement node, Scenario scenario)
    {
        float ratio;
        return scenario.StretchRatios.TryGetValue((string)node.Attribute("Id") ?? "", out ratio) ? ratio : 1;
    }

    private static Layout Measure(XElement node, float width, float height, float scale, Scenario scenario)
    {
        if (!Visible(node, scenario)) return new Layout { Node = node };
        float nodeScale = WidgetScale(node, scale, scenario);
        var result = new Layout { Node = node, Width = Dimension(node, "Width", width, nodeScale),
            Height = Dimension(node, "Height", height, nodeScale) };
        string method = (string)node.Attribute("StackLayout.LayoutMethod");
        bool horizontal = method == "HorizontalLeftToRight";
        bool vertical = method == "VerticalTopToBottom";
        XElement[] children = DirectChildren(node).Where(child => Visible(child, scenario)).ToArray();
        string stretchAxis = horizontal ? "Width" : "Height";
        float fixedTotal = 0;
        int stretchCount = 0;
        float totalRatio = 0;
        var measured = new Dictionary<XElement, Layout>();
        foreach (XElement child in children)
        {
            if ((horizontal || vertical) && (string)child.Attribute(stretchAxis + "SizePolicy") == "StretchToParent")
            {
                stretchCount++;
                totalRatio += StretchRatio(child, scenario);
            }
            else
            {
                Layout next = Measure(child, result.Width, result.Height, scale, scenario);
                measured.Add(child, next);
                if (horizontal) fixedTotal += next.Width + Margin(child, "Left", scale, scenario) + Margin(child, "Right", scale, scenario);
                if (vertical) fixedTotal += next.Height + Margin(child, "Top", scale, scenario) + Margin(child, "Bottom", scale, scenario);
            }
        }
        float originalRemaining = (horizontal ? result.Width : result.Height) - fixedTotal;
        float remaining = originalRemaining;
        int remainingStretchCount = stretchCount;
        float cursor = 0, childWidth = 0, childHeight = 0;
        foreach (XElement child in children)
        {
            Layout next;
            if (!measured.TryGetValue(child, out next))
            {
                float share = remaining <= 0 ? 0 : remainingStretchCount == 1 ? remaining : originalRemaining * StretchRatio(child, scenario) / totalRatio;
                next = Measure(child, horizontal ? share : result.Width, vertical ? share : result.Height, scale, scenario);
                remaining -= horizontal ? next.Width + Margin(child, "Left", scale, scenario) + Margin(child, "Right", scale, scenario)
                    : next.Height + Margin(child, "Top", scale, scenario) + Margin(child, "Bottom", scale, scenario);
                remainingStretchCount--;
            }
            result.Children.Add(next);
            float extentX = next.Width + Margin(child, "Left", scale, scenario) + Margin(child, "Right", scale, scenario);
            float extentY = next.Height + Margin(child, "Top", scale, scenario) + Margin(child, "Bottom", scale, scenario);
            if (horizontal) { next.X = cursor + Margin(child, "Left", scale, scenario); cursor += extentX; childWidth = cursor; childHeight = Math.Max(childHeight, extentY); }
            else if (vertical) { next.Y = cursor + Margin(child, "Top", scale, scenario); cursor += extentY; childHeight = cursor; childWidth = Math.Max(childWidth, extentX); }
            else { childWidth = Math.Max(childWidth, extentX); childHeight = Math.Max(childHeight, extentY); }
        }
        if ((string)node.Attribute("WidthSizePolicy") == "CoverChildren") result.Width = Bounded(node, "Width", childWidth, nodeScale);
        int count;
        if (vertical && node.Element("ItemTemplate") != null && ListCounts.TryGetValue((string)node.Attribute("DataSource") ?? "", out count))
            childHeight *= count;
        if ((string)node.Attribute("HeightSizePolicy") == "CoverChildren") result.Height = Bounded(node, "Height", childHeight, nodeScale);
        if (scenario.MaximumTextHeight && (node.Name == "TextWidget" || node.Name == "RichTextWidget")
            && (string)node.Attribute("HeightSizePolicy") == "CoverChildren" && node.Attribute("MaxHeight") != null)
            result.Height = Number(node, "MaxHeight") * nodeScale;
        foreach (Layout child in result.Children)
        {
            if (!horizontal) child.X = Offset(child.Node, "HorizontalAlignment", "Left", "Right", child.Width, result.Width,
                Margin(child.Node, "Left", scale, scenario), Margin(child.Node, "Right", scale, scenario));
            if (!vertical) child.Y = Offset(child.Node, "VerticalAlignment", "Top", "Bottom", child.Height, result.Height,
                Margin(child.Node, "Top", scale, scenario), Margin(child.Node, "Bottom", scale, scenario));
            child.X += Number(child.Node, "PositionXOffset") * WidgetScale(child.Node, scale, scenario);
            child.Y += Number(child.Node, "PositionYOffset") * WidgetScale(child.Node, scale, scenario);
        }
        return result;
    }

    private static float Offset(XElement node, string property, string first, string last, float size, float parent, float before, float after)
    {
        string alignment = (string)node.Attribute(property);
        if (alignment == last) return parent - after - size;
        if (alignment == "Center") return before + (parent - before - after - size) / 2;
        return before;
    }

    private static void VerifyBounds(Layout layout, float scale)
    {
        VerifyReadableText(layout, scale);
        const float epsilon = .05f;
        if (layout.Width < -epsilon || layout.Height < -epsilon) throw new Exception("negative extent: " + Label(layout.Node));
        if (layout.Node.Name == "ButtonWidget")
        {
            bool listRow = layout.Node.Parent.Name == "ItemTemplate";
            float limit = listRow ? 10.5f : 7f;
            if (layout.Height < 28 * scale - epsilon || layout.Width < 48 * scale - epsilon ||
                layout.Width > layout.Height * limit + epsilon)
                throw new Exception("unusable width/height ratio for " + Label(layout.Node) + " at " + layout.Width / scale + " x " + layout.Height / scale);
        }
        if (layout.Node.Name == "EditableTextWidget" && (layout.Width < 80 * scale - epsilon || layout.Width > 500 * scale + epsilon))
            throw new Exception("text field outside its tested width range: " + (string)layout.Node.Attribute("RealText"));
        if (layout.Node.Name == "ButtonWidget" && new[] { "Popup.Done.Button.NineGrid", "Popup.Cancel.Button.NineGrid" }.Contains((string)layout.Node.Attribute("Brush"))
            && layout.Width < 96 * scale - epsilon)
            throw new Exception("original popup button is narrower than its two preserved 48-unit border slices: " + Label(layout.Node));
        VerifyMaterialBounds(layout, scale);
        bool clip = (string)layout.Node.Attribute("ClipContents") == "true";
        foreach (Layout child in layout.Children)
        {
            bool scrollingContent = clip && (string)child.Node.Attribute("Id") == "InnerPanel";
            if (child.X < -epsilon || child.X + child.Width > layout.Width + epsilon
                || (!scrollingContent && (child.Y < -epsilon || child.Y + child.Height > layout.Height + epsilon)))
                throw new Exception("child outside parent: " + Label(child.Node) + " in " + Label(layout.Node));
            VerifyBounds(child, scale);
        }
        if (layout.Node.Descendants("ScrollablePanel").Any() && ((string)layout.Node.Attribute("Id") ?? "").EndsWith("Body", StringComparison.Ordinal)
            && layout.Height < 40 * scale)
            throw new Exception("scroll viewport cannot show one row: " + Label(layout.Node));
        string id = (string)layout.Node.Attribute("Id");
        if (id == "ScenePickerDialog" || id == "ResourcePickerDialog")
        {
            bool scenes = id == "ScenePickerDialog";
            Layout list = FindLayout(layout, scenes ? "ScenesBody" : "ChoicesBody");
            Layout search = FindLayout(layout, scenes ? "SceneSearch" : "ResourceSearch");
            XElement row = layout.Node.Descendants("ListPanel")
                .Single(e => (string)e.Attribute("DataSource") == (scenes ? "{Scenes}" : "{Choices}")).Element("ItemTemplate").Elements().Single();
            float rowExtent = (Number(row, "SuggestedHeight") + Number(row, "MarginBottom")) * scale;
            if (list == null || rowExtent <= 0 || Math.Abs(list.Height - rowExtent * (scenes ? 5 : 6)) > epsilon)
                throw new Exception("list must initially fit whole two-line rows, without a cut-off last label: " + id);
            if (search == null || search.Node.Ancestors("ScrollablePanel").Any() || search.Y + search.Height > list.Y + epsilon ||
                FindLayout(list, "InnerPanel").Height <= list.Height)
                throw new Exception("full list must scroll independently below pinned search: " + id);
        }
        if (id == "SelectedSceneSettingsBody" || id == "ComposerEquipmentBody")
        {
            if (FindLayout(layout, "InnerPanel").Height > layout.Height + epsilon)
                throw new Exception("primary options should fit without scrolling: " + id);
        }
        if (id != null && id.EndsWith("Dock", StringComparison.Ordinal) && Pages.Contains(id.Substring(0, id.Length - 4)))
        {
            string page = id.Substring(0, id.Length - 4);
            Layout header = FindLayout(layout, page + "Header"), body = FindLayout(layout, page + "Body");
            if (header == null || body == null || header.Y + header.Height > body.Y + epsilon ||
                header.Node.Ancestors("ScrollablePanel").Any())
                throw new Exception("inspector header must stay above its scroll body: " + page);
        }
        if (new[] { "CharacterComposerDialog", "ResourcePickerDialog", "OutputDirectoryDialog", "SceneStartDialog", "ScenePickerDialog" }.Contains((string)layout.Node.Attribute("Id")) || ((string)layout.Node.Attribute("Sprite") == "order_popup_card_default_9" && ((string)layout.Node.Attribute("Id") ?? "").EndsWith("Dock", StringComparison.Ordinal)))
        {
            foreach (Layout body in layout.Children.Where(c => c.Node.Descendants("ScrollablePanel").Any()))
                foreach (Layout pinned in layout.Children.Where(c => c != body && !IsDecoration(c.Node)))
                    if (body.X < pinned.X + pinned.Width - epsilon && pinned.X < body.X + body.Width - epsilon
                        && body.Y < pinned.Y + pinned.Height - epsilon && pinned.Y < body.Y + body.Height - epsilon)
                        throw new Exception("pinned title/footer overlaps body: " + Label(layout.Node));
        }
    }

    private static bool IsDecoration(XElement node)
    {
        return ((node.Name == "Widget" && node.Attribute("Sprite") != null) || (string)node.Attribute("Id") == "DialogCanvas")
            && (string)node.Attribute("DoNotAcceptEvents") == "true" && (string)node.Attribute("IsEnabled") == "false";
    }

    private static string Label(XElement node)
    {
        return (string)node.Attribute("Id") ?? (string)node.Attribute("Command.Click") ?? (string)node.Attribute("Text") ?? node.Name.LocalName;
    }

    private static void VerifyEditorWorkspace(Layout root, float scale, Scenario scenario)
    {
        Layout workspace = FindLayout(root, "DirectorWorkspace");
        if (workspace == null) return;
        bool preset = scenario.Visibility["FilmWorkspaceVisible"];
        if ((FindLayout(workspace, "ManualWorkspace") == null) != preset ||
            (FindLayout(workspace, "FilmWorkspace") != null) != preset)
            throw new Exception("preset and manual editing must never share the viewport");
        if (preset)
        {
            var film = FindLayout(root, "FilmPanel");
            var story = FindLayout(root, "FilmStoryBody");
            if (film == null || film.Width > .4f * root.Width || story == null || story.Height < 145 * scale ||
                FindLayout(story, "FilmShots") == null || FindLayout(root, "FilmFolder") == null ||
                FindLayout(root, "EditorOutliner") != null || FindLayout(root, "RecordingDock") != null)
                throw new Exception("film keeps its story, output and action visible while protecting the scene");
            int buttons = FindLayout(root, "FilmControls").Children.Count(c => c.Node.Name == "ButtonWidget");
            if (buttons != ((scenario.Visibility["CanRecordFilm"] || scenario.Visibility["FilmNeedsReset"]) ? 1 : 0))
                throw new Exception("only the current preset operation may be offered");
            return;
        }
        Layout viewport = FindLayout(root, "SceneViewport");
        if (viewport == null || viewport.Width < 640 * scale - .1f || viewport.Height < .8f * root.Height - .1f)
            throw new Exception("editor scene viewport must retain 640 logical units of width and 80% height with both side panels open");
        Layout status = FindLayout(root, "DirectorStatusBar");
        if (status == null || Math.Abs(status.Height - 24 * scale) > .1f)
            throw new Exception("bottom UI must be exactly a compact 24-unit status bar");
        Layout sidebar = FindLayout(root, "EditorSidebar");
        if (sidebar != null && sidebar.Width > .4f * root.Width + .1f)
            throw new Exception("right sidebar consumes more than 40% of scene width");
        if (scenario.Visibility["EditorOutlinerVisible"] && scenario.Visibility["EditorObjectsTab"])
        {
            Layout objects = FindLayout(root, "EditorObjectsPanelBody");
            Layout actors = FindLayout(objects, "OutlinerActorsBody"), cameras = FindLayout(objects, "OutlinerCamerasBody");
            bool people = !scenario.Visibility.ContainsKey("HasScenePeople") || scenario.Visibility["HasScenePeople"];
            bool shots = !scenario.Visibility.ContainsKey("HasManualCameras") || scenario.Visibility["HasManualCameras"];
            if (!people && !shots || (actors != null) != people || (cameras != null) != shots ||
                people && (actors.Height + .1f < 8 * 36 * scale || actors.Node.Ancestors("ScrollablePanel").Any()) ||
                shots && (Math.Abs(cameras.Height - 5 * 36 * scale) > .1f || cameras.Node.Ancestors("ScrollablePanel").Any()) ||
                people && shots && actors.Y + actors.Height >= cameras.Y)
                throw new Exception("only populated lists take space and each scrolls independently with full rows");
        }
        var windows = new List<Tuple<Layout, float, float>>();
        CollectWindows(root, 0, 0, windows);
        int expectedInspectors = scenario.Visibility.ContainsKey("EditorSidebarVisible") && scenario.Visibility["EditorSidebarVisible"]
            && scenario.Visibility["EditorInspectorTab"] ? 1 : 0;
        if (windows.Count != expectedInspectors) throw new Exception("only the selected right inspector may allocate a category panel");
        foreach (var selected in windows)
        {
            Layout inspector = selected.Item1;
            Layout header = inspector.Children.First();
            Layout body = inspector.Children.Last();
            if (header.X < 20 * scale || header.Y < 14 * scale || header.X + header.Width > inspector.Width - 18 * scale ||
                body.X < 24 * scale || body.X + body.Width > inspector.Width - 12 * scale)
                throw new Exception("inspector commands must avoid the panel border: " + Label(inspector.Node));
            var workflow = inspector.Children.SingleOrDefault(c => (string)c.Node.Attribute("Text") == "@WorkflowHint");
            if (workflow == null || workflow.X < 20 * scale || workflow.Height < 54 * scale || workflow.Y < header.Y + header.Height - .1f)
                throw new Exception("task guidance must have two readable lines above the editor scroll region");
        }
        foreach (string menuId in new[] { "FileMenu", "WindowMenu" })
        {
            var menu = FindLayout(root, menuId);
            if (menu == null) continue;
            var contents = menu.Children.Single();
            if (contents.X < 17 * scale || contents.Y < 17 * scale || contents.X + contents.Width > menu.Width - 17 * scale ||
                contents.Y + contents.Height > menu.Height - 17 * scale)
                throw new Exception("popup menu content must keep padding beyond all four corners: " + menuId);
            for (int i = 1; i < contents.Children.Count; ++i)
                if (contents.Children[i - 1].Y + contents.Children[i - 1].Height + 7 * scale > contents.Children[i].Y)
                    throw new Exception("popup commands require readable row spacing: " + menuId);
        }
        var positions = new Dictionary<string, Tuple<Layout, float, float>>(StringComparer.Ordinal);
        CollectEditorPositions(root, 0, 0, positions);
        var view = positions["SceneViewport"];
        if (Math.Abs(view.Item3 - 70 * scale) > .1f || Math.Abs(view.Item3 + view.Item1.Height - (root.Height - 24 * scale)) > .1f)
            throw new Exception("scene viewport runs between the compact top bars and bottom status");
        var statusPosition = positions["DirectorStatusBar"];
        if (Math.Abs(statusPosition.Item3 + statusPosition.Item1.Height - root.Height) > .1f)
            throw new Exception("compact status remains pinned to bottom");
        foreach (string id in new[] { "EditorOutliner", "EditorSidebar" })
        {
            Tuple<Layout, float, float> side;
            if (positions.TryGetValue(id, out side)
                && view.Item2 < side.Item2 + side.Item1.Width - .1f && side.Item2 < view.Item2 + view.Item1.Width - .1f
                && view.Item3 < side.Item3 + side.Item1.Height - .1f && side.Item3 < view.Item3 + view.Item1.Height - .1f)
                throw new Exception(id + " must not cover the scene viewport");
        }
    }
    private static void CollectEditorPositions(Layout node, float x, float y, Dictionary<string, Tuple<Layout, float, float>> positions)
    {
        x += node.X; y += node.Y;
        string id = (string)node.Node.Attribute("Id");
        if (id != null && new[] { "SceneViewport", "EditorOutliner", "EditorSidebar", "DirectorStatusBar" }.Contains(id)) positions.Add(id, Tuple.Create(node, x, y));
        foreach (Layout child in node.Children) CollectEditorPositions(child, x, y, positions);
    }
    private static Layout FindLayout(Layout node, string id)
    {
        if ((string)node.Node.Attribute("Id") == id) return node;
        foreach (var child in node.Children) { var result = FindLayout(child, id); if (result != null) return result; }
        return null;
    }
    private static void CollectWindows(Layout node, float x, float y, List<Tuple<Layout, float, float>> windows)
    {
        x += node.X; y += node.Y;
        string id = (string)node.Node.Attribute("Id");
        if (id != null && id.EndsWith("Dock", StringComparison.Ordinal) && Pages.Contains(id.Substring(0, id.Length - 4)))
            windows.Add(Tuple.Create(node, x, y));
        foreach (var child in node.Children) CollectWindows(child, x, y, windows);
    }

    private static IEnumerable<Scenario> Scenarios(string file)
    {
        string[] pages = Pages.Select(p => p + "Page").ToArray();
        string[] composerSteps = { "CharacterTemplateStep", "CharacterAppearanceStep", "CharacterEquipmentStep" };
        var states = new List<Scenario>();
        if (file == "BARGameDirector.xml")
        {
            foreach (string left in new[] { "hidden", "objects", "resources" })
            foreach (string view in new[] { "hidden" }.Concat(pages))
                foreach (bool standaloneBattle in new[] { true, false })
                    foreach (string menu in new[] { "none", "File", "Window" })
                    {
                        var scenario = new Scenario { Name = "editor/" + left + "/" + view + "/" + menu + (standaloneBattle ? "/standalone-battle" : "/existing-civilian") };
                        bool inspector = pages.Contains(view);
                        foreach (string page in pages) scenario.Visibility[page] = inspector ? page == view : page == "ScenePage";
                        scenario.Visibility["EditorSidebarVisible"] = view != "hidden";
                        scenario.Visibility["EditorOutlinerVisible"] = left != "hidden";
                        scenario.Visibility["EditorObjectsTab"] = left != "resources";
                        scenario.Visibility["EditorResourcesTab"] = left == "resources";
                        scenario.Visibility["EditorInspectorTab"] = inspector;
                        scenario.Visibility["LeftDockVisible"] = left != "hidden";
                        scenario.Visibility["RightDockVisible"] = view != "hidden";
                        scenario.Visibility["BottomDockVisible"] = false;
                        foreach (string item in new[] { "File", "Window" }) scenario.Visibility[item + "MenuVisible"] = item == menu;
                        scenario.Visibility["EditorMenuVisible"] = menu != "none";
                        scenario.Visibility["WorkspaceVisible"] = true;
                        scenario.Visibility["PickerVisible"] = false;
                        scenario.Visibility["OutputVisible"] = false;
                        scenario.Visibility["IsStandaloneScenario"] = standaloneBattle;
                        scenario.Visibility["IsBattleScene"] = standaloneBattle;
                        scenario.Visibility["HasFilmPreset"] = standaloneBattle;
                        scenario.Visibility["UsesMissionEnvironment"] = !standaloneBattle;
                        scenario.Visibility["ScenePlaying"] = !standaloneBattle;
                        scenario.Visibility["ScenePaused"] = standaloneBattle;
                        scenario.Visibility["CameraPreviewActive"] = view == "CameraPage";
                        scenario.Visibility["CameraListInInspector"] = left != "objects";
                        scenario.Visibility["NoStudioCameras"] = left == "hidden";
                        scenario.Visibility["HasSelectedCamera"] = left != "hidden";
                        scenario.Visibility["HasManualCameras"] = left != "hidden";
                        scenario.Visibility["HasSceneActor"] = left != "hidden";
                        scenario.Visibility["HasScenePeople"] = left != "hidden";
                        scenario.Visibility["ShowResourceShortcut"] = left == "hidden";
                        scenario.Visibility["HasOutlinerItems"] = left != "hidden";
                        scenario.Visibility["CanAddAnotherActor"] = false;
                        scenario.Visibility["NoSceneActors"] = left == "hidden";
                        scenario.Visibility["HasActorTools"] = left != "hidden";
                        scenario.Visibility["HasActorEdits"] = left != "hidden";
                        scenario.Visibility["HasRouteSteps"] = left != "hidden";
                        scenario.Visibility["ActorWalking"] = left == "resources";
                        scenario.Visibility["CanPlayRoute"] = left == "objects";
                        scenario.Visibility["RecordingBusy"] = menu == "File";
                        scenario.Visibility["CanEditRecording"] = menu != "File";
                        scenario.Visibility["HasWorkflowAction"] = menu != "File";
                        scenario.Visibility["FinishRouteIsNext"] = (view == "CameraPage" || view == "RoutePage") && menu == "Window";
                        scenario.Visibility["StandardWorkflowAction"] = !scenario.Visibility["FinishRouteIsNext"];
                        scenario.Visibility["DrawingRoute"] = scenario.Visibility["FinishRouteIsNext"];
                        scenario.Visibility["BattleInProgress"] = standaloneBattle && menu == "File";
                        scenario.Visibility["CanSetDeployment"] = standaloneBattle && menu != "File";
                        foreach (string toggle in new[] { "SceneDetailsOpen", "CameraDetailsOpen", "BattleDetailsOpen",
                            "RouteDetailsOpen", "VideoDetailsOpen", "RecordPlanOpen" })
                            scenario.Visibility[toggle] = standaloneBattle;
                        scenario.Visibility["RoutePlanOpen"] = standaloneBattle;
                        scenario.Visibility["PreciseTransformOpen"] = standaloneBattle;
                        scenario.Visibility["CameraUsesActor"] = left == "objects";
                        scenario.Visibility["CameraUsesDistance"] = left == "objects" && standaloneBattle;
                        scenario.Visibility["CameraUsesPath"] = left == "resources";
                        scenario.Visibility["RouteUsesTime"] = scenario.Visibility["RecordingUsesTime"] = left == "objects";
                        scenario.Visibility["RouteUsesProximity"] = scenario.Visibility["RecordingUsesProximity"] = left == "resources";
                        states.Add(scenario);
                    }
            foreach (string contents in new[] { "empty", "actors", "cameras" })
            {
                var single = new Scenario { Name = "editor/lists/" + contents };
                single.Visibility["WorkspaceVisible"] = true;
                single.Visibility["HasScenePeople"] = single.Visibility["CanAddAnotherActor"] = contents == "actors";
                single.Visibility["NoSceneActors"] = contents != "actors";
                single.Visibility["HasSceneActor"] = false;
                single.Visibility["HasManualCameras"] = contents == "cameras";
                single.Visibility["NoStudioCameras"] = contents != "cameras";
                single.Visibility["HasOutlinerItems"] = contents != "empty";
                states.Add(single);
            }
            foreach (string phase in new[] { "ready", "staging", "recording", "encoding", "complete", "error", "blocked", "output" })
            {
                var film = new Scenario { Name = "film/" + phase };
                film.Visibility["WorkspaceVisible"] = film.Visibility["HasFilmPreset"] = true;
                film.Visibility["HasFilmNote"] = phase == "complete" || phase == "error" || phase == "blocked";
                film.Visibility["CanRecordFilm"] = phase == "ready" || phase == "output";
                film.Visibility["FilmNeedsReset"] = phase == "complete" || phase == "error";
                film.Visibility["OutputVisible"] = phase == "output";
                states.Add(film);
            }
            states.Add(new Scenario { Name = "resource-picker" });
            states[states.Count - 1].Visibility["WorkspaceVisible"] = true;
            states[states.Count - 1].Visibility["PickerVisible"] = true;
            states[states.Count - 1].Visibility["OutputVisible"] = false;
            foreach (string step in composerSteps)
                foreach (bool previewReady in new[] { false, true })
                    foreach (bool pickerVisible in new[] { false, true })
                    {
                        var composer = new Scenario { Name = step + (previewReady ? "/preview" : "/no-preview") + (pickerVisible ? "/resource-overlay" : "") };
                        composer.Visibility["WorkspaceVisible"] = true;
                        composer.Visibility["CharacterComposerVisible"] = true;
                        composer.Visibility["CharacterPreviewReady"] = previewReady;
                        composer.Visibility["CharacterPreviewPlaceholder"] = !previewReady;
                        composer.Visibility["PickerVisible"] = pickerVisible;
                        composer.Visibility["OutputVisible"] = false;
                        foreach (string other in composerSteps) composer.Visibility[other] = step == other;
                        states.Add(composer);
                    }
        }
        else
        {
            foreach (bool selected in new[] { true, false })
            {
                var start = new Scenario { Name = selected ? "scene-start/confirm" : "scene-start/choices" };
                start.Visibility["StartVisible"] = true;
                start.Visibility["HasFilmPreset"] = selected;
                start.Visibility["StartChoicesVisible"] = !selected;
                states.Add(start);
            }
            foreach (bool walls in new[] { true, false })
            {
                var browser = new Scenario { Name = "scene-browser/" + (walls ? "settlement" : "open-field") };
                browser.Visibility["BrowserVisible"] = true;
                browser.Visibility["OutputVisible"] = false;
                browser.Visibility["SelectedSceneHasWalls"] = walls;
                browser.Visibility["HasFilmPreset"] = !walls;
                states.Add(browser);
            }
        }
        var output = new Scenario { Name = "output-directory" };
        output.Visibility["WorkspaceVisible"] = file == "BARGameDirector.xml";
        output.Visibility["BrowserVisible"] = false;
        output.Visibility["PickerVisible"] = false;
        output.Visibility["OutputVisible"] = true;
        states.Add(output);
        // Closing the workspace also releases its entire layout allocation.
        states.Add(new Scenario { Name = "all-panels-hidden" });
        foreach (Scenario state in states)
        {
            state.Visibility["FilmWorkspaceVisible"] = state.Name.StartsWith("film/", StringComparison.Ordinal);
            state.Visibility["EditorWorkspaceVisible"] = !state.Visibility["FilmWorkspaceVisible"];
            foreach (string binding in new[] { "StartVisible", "StartChoicesVisible", "WorkspaceVisible", "CharacterComposerVisible", "BrowserVisible", "PickerVisible", "OutputVisible" })
                if (!state.Visibility.ContainsKey(binding)) state.Visibility[binding] = false;
            state.Visibility["WorkspaceModalVisible"] = state.Visibility["CharacterComposerVisible"] || state.Visibility["PickerVisible"] || state.Visibility["OutputVisible"];
            state.Visibility["WorkspaceEnabled"] = !state.Visibility["WorkspaceModalVisible"];
            if (file == "BARGameDirector.xml" && !state.Visibility.ContainsKey("EditorSidebarVisible"))
            {
                state.Visibility["EditorSidebarVisible"] = true;
                state.Visibility["ShowResourceShortcut"] = false;
                state.Visibility["FinishRouteIsNext"] = false;
                state.Visibility["EditorInspectorTab"] = true;
                state.Visibility["EditorOutlinerVisible"] = true;
                state.Visibility["EditorObjectsTab"] = true;
                state.Visibility["EditorResourcesTab"] = false;
                state.Visibility["ScenePlaying"] = true;
                state.Visibility["ScenePaused"] = false;
                state.Visibility["CameraPreviewActive"] = false;
                bool lists = state.Name.StartsWith("editor/lists/", StringComparison.Ordinal);
                if (lists)
                {
                    state.Visibility["EditorOutlinerVisible"] = state.Visibility["HasOutlinerItems"];
                    state.Visibility["ShowResourceShortcut"] = !state.Visibility["HasOutlinerItems"];
                }
                foreach (string page in pages) state.Visibility[page] = page == (lists ? "CharacterPage" : "ScenePage");
                foreach (string menu in new[] { "File", "Window" }) state.Visibility[menu + "MenuVisible"] = false;
                state.Visibility["EditorMenuVisible"] = false;
            }
        }
        return states;
    }

    private sealed class Art
    {
        internal string Name;
        internal float MinWidth, MinHeight, Aspect;
    }
    private static readonly Dictionary<XElement, List<Art>> Materials = new Dictionary<XElement, List<Art>>();

    private static void VerifySkin(XElement root, string gameRoot, Action<bool, string> check)
    {
        string gui = Path.Combine(gameRoot, "Modules", "Native", "GUI");
        var atlas = XDocument.Load(Path.Combine(gui, "NativeSpriteData.xml"));
        var parts = atlas.Descendants("SpritePart").ToDictionary(e => (string)e.Element("Name"));
        var sprites = atlas.Descendants().Where(e => e.Name == "GenericSprite" || e.Name == "NineRegionSprite")
            .ToDictionary(e => (string)e.Element("Name"));
        var brushes = Directory.EnumerateFiles(Path.Combine(gui, "Brushes"), "*.xml")
            .SelectMany(f => XDocument.Load(f).Descendants("Brush")).GroupBy(b => (string)b.Attribute("Name"))
            .ToDictionary(b => b.Key, b => b.First());
        Materials.Clear();
        foreach (var node in root.DescendantsAndSelf())
        {
            var visuals = new HashSet<string>(node.Attributes("Sprite").Select(a => a.Value));
            string brushName = (string)node.Attribute("Brush");
            if (brushName != null)
            {
                var brush = brushes[brushName];
                // A derived brush replaces inherited layers by name. Inspect
                // all states, including hover and pressed, of the chosen art.
                var layers = new HashSet<string>();
                while (brush != null)
                {
                    var declared = brush.Element("Layers");
                    if (declared != null) foreach (var layer in declared.Elements("BrushLayer"))
                        if (layers.Add((string)layer.Attribute("Name")) && layer.Attribute("Sprite") != null)
                            visuals.Add((string)layer.Attribute("Sprite"));
                    foreach (var state in brush.Descendants("Style").Descendants("BrushLayer").Attributes("Sprite")) visuals.Add(state.Value);
                    brush = brush.Attribute("BaseBrush") == null ? null : brushes[(string)brush.Attribute("BaseBrush")];
                }
            }
            foreach (string name in visuals)
            {
                if (name == "BlankWhiteSquare" || name == "BlankWhiteSquare_9")
                {
                    bool viewport = node.AncestorsAndSelf().Any(n => new[] { "{RouteOverlay}", "{SelectedActorOverlay}", "{CameraHelpers}",
                        "{PreviewBars}", "{GizmoOverlay}" }.Contains((string)n.Attribute("DataSource")));
                    bool dimmer = name == "BlankWhiteSquare_9" && (string)node.Attribute("Color") == "#000000FF"
                        && Number(node,"AlphaFactor") == .7f && (string)node.Attribute("WidthSizePolicy") == "StretchToParent"
                        && (string)node.Attribute("HeightSizePolicy") == "StretchToParent";
                    check(viewport || dimmer,"only native modal dimmers or projected viewport geometry use a solid primitive");
                    continue;
                }
                var sprite = sprites[name];
                var part = parts[(string)sprite.Element("SpritePartName")];
                var art = new Art { Name = name };
                if (sprite.Name == "NineRegionSprite")
                {
                    art.MinWidth = (float)sprite.Element("LeftWidth") + (float)sprite.Element("RightWidth");
                    art.MinHeight = (float)sprite.Element("TopHeight") + (float)sprite.Element("BottomHeight");
                }
                else
                {
                    art.Aspect = (float)part.Element("Width") / (float)part.Element("Height");
                    check((string)node.Attribute("WidthSizePolicy") == "Fixed" && (string)node.Attribute("HeightSizePolicy") == "Fixed",
                        "regular artwork has a fixed aspect-bounded host " + name);
                }
                if (!Materials.ContainsKey(node)) Materials.Add(node,new List<Art>());
                Materials[node].Add(art);
            }
        }
        check(!root.DescendantsAndSelf().Any(n => n.Attribute("Brush.GlobalColor") != null || n.Attribute("Brush.Color") != null ||
                (string)n.Attribute("Brush") == "ButtonSimpleBrush" || new[] { "SelectionFill","SelectionStripe","InputSurface","ActionAccent" }.Contains((string)n.Attribute("Id"))),
            "no repainted buttons, handcrafted selection stripes, field edges or action accents");
        check(root.Descendants("ButtonWidget").All(b => b.Attribute("Brush") != null && (string)b.Attribute("UpdateChildrenStates") == "true"),
            "every button uses the original brush's interaction states");
        var tiled = brushes["Panel.Background"].Descendants("BrushLayer").Single(l => l.Attribute("OverlaySprite") != null);
        check((string)tiled.Attribute("OverlayMethod") == "CoverWithTexture" && (string)tiled.Attribute("OverlaySprite") == "stone_texture_continuous",
            "BannerBuilder's original background covers its nine-slice with the native repeating texture");
    }

    private static void VerifyMaterialBounds(Layout layout, float scale)
    {
        List<Art> artwork;
        if (!Materials.TryGetValue(layout.Node, out artwork)) return;
        foreach (var art in artwork)
        {
            float width = layout.Width / scale, height = layout.Height / scale;
            if (width + .01f < art.MinWidth || height + .01f < art.MinHeight)
                throw new Exception(art.Name + " has overlapping corner slices on " + Label(layout.Node) + " at " + width + " x " + height);
            if (art.Aspect == 0) continue;
            double factor = (width / height) / art.Aspect;
            double limit = art.Name.EndsWith("canvas", StringComparison.Ordinal) ? 1.08 : 1.025;
            if (!(factor >= 1 / limit && factor <= limit))
                throw new Exception(art.Name + " exceeds native aspect tolerance on " + Label(layout.Node) + " at " + width + " x " + height);
        }
    }

    private sealed class CaptionMetrics
    {
        private readonly Dictionary<int, float> _advance;
        private readonly float _lineHeight;
        private readonly HashSet<XElement> _verified = new HashSet<XElement>();

        internal CaptionMetrics(string gameRoot)
        {
            var font = XDocument.Load(Path.Combine(gameRoot, "GUI", "GauntletUI", "Fonts", "simkai", "simkai.fnt")).Root;
            float size = (float)font.Element("info").Attribute("size") / (float)font.Element("info").Attribute("customScale");
            _advance = font.Descendants("char").ToDictionary(c => (int)c.Attribute("id"), c => ((float)c.Attribute("xadvance") + .5f) / size);
            _lineHeight = (float)font.Element("common").Attribute("lineHeight") / size;
        }

        // Check the fixed-height text slots as well as the button labels. The
        // values exercise wide Chinese captions, hard line breaks, the reported
        // capture failure and imported clips with fractional timing. Paths and
        // arbitrary user names have scrolling controls instead of fixed labels.
        private readonly Dictionary<string, string[]> _examples = new Dictionary<string, string[]> {
            { "@WorkflowHint", new[] { "已有行走片段，请补上地面路线。", "跟拍前，先把机位绑定到选中的人物。",
                "正在保存视频。保存完成后可以继续编辑。", "确认时长和声音，点录制。F9 提前结束。",
                "镜头 8 已就绪，等待手动开始。", "两处位置已选好。点生成双方，再开始战斗。" } },
            { "@FilmHeadline", new[] { "双方已就位", "视频已保存 · 无声", "有声视频已保存" } },
            { "@FilmProgress", new[] { "点击录制即可开拍。按 F9 或 Esc 可提前结束。",
                "重新布阵会恢复预设中的双方和开场镜头。" } },
            { "@FilmDescription", new[] { "1 级城墙 · 右侧破损\n海寇 16 人   ·   斯特吉亚守军 16 人" } },
            { "@FilmSchedule", new[] { "第 179.99 秒自动开战，全程自动切镜。" } },
            { "@FilmNote", new[] { "双方已交战，记录到 128 次有效命中。", "未检测到双方接近。请重新布阵后再拍。",
                "游戏窗口采集数据不完整。\nBARC error: target PID is not a Bannerlord game process" } },
            { "@TimeRange", new[] { "179.98–179.99 秒" } },
            { "@ShotName", new[] { "跟拍 · 进攻方", "近景 · 交战" } },
            { "@CameraHelperHint", new[] { "线框按镜头比例显示，长 10 米，不表示遮挡或可见距离。按 H 隐藏。" } },
            { "@CameraRouteSummary", new[] { "独立镜头路线：64 / 64 个点" } },
            { "@CameraActorSummary", new[] { "未绑定跟随人物" } },
            { "@ManualVideoSummary", new[] { "1920x1080    30 帧/秒    30 秒", "3840x2160    60 帧/秒    180 秒" } }
        };
        private readonly HashSet<string> _verifiedBindings = new HashSet<string>();

        private void VerifyExamples(string binding, Layout layout, float scale)
        {
            string[] examples;
            if (string.IsNullOrEmpty(binding) || !_examples.TryGetValue(binding, out examples)) return;
            _verifiedBindings.Add(binding);
            float size = Number(layout.Node, "Brush.FontSize");
            float width = layout.Width / scale, height = layout.Height / scale;
            foreach (string text in examples)
            {
                int lines = 1;
                float used = 0;
                foreach (char c in text)
                {
                    if (c == '\n') { lines++; used = 0; continue; }
                    float advance;
                    if (!_advance.TryGetValue(c, out advance)) throw new Exception("missing SimKai glyph in " + binding + ": " + c);
                    if (used + advance * size > width + .01f) { lines++; used = 0; }
                    used += advance * size;
                }
                if (lines * _lineHeight * size > height + .01f)
                    throw new Exception(binding + " needs " + lines + " lines in " + width + " x " + height + " for " + text);
            }
        }

        internal void Verify(Layout layout, float scale, Scenario scenario)
        {
            // Measure in local UI units so custom scale and the base-scale
            // exceptions used by native widgets are both respected.
            if (layout.Node.Name == "TextWidget")
            {
                float localScale = WidgetScale(layout.Node, scale, scenario);
                string title = (string)layout.Node.Attribute("Text");
                VerifyExamples(title, layout, localScale);
                if (layout.Node.Parent.Parent.Name == "ButtonWidget")
                {
                    _verified.Add(layout.Node);
                    if (title == "@WorkflowActionText") title = "给人物画一条行走路线";
                    if (title == "@RecordFilmCaption") title = "录制 179.99 秒";
                    if (title == "@GameAudioCaption") title = "游戏声音 · 关闭";
                    if (title == "@EditorAxesText") title = "世界轴";
                    if (title == "@EditorHelpersText") title = "隐藏辅助 H";
                    float size = Number(layout.Node, "Brush.FontSize");
                    if (title.StartsWith("@", StringComparison.Ordinal) || title.Any(c => !_advance.ContainsKey(c)))
                        throw new Exception("unverified static command glyph or binding: " + title);
                    float width = title.Sum(c => _advance[c]) * size;
                    if (layout.Width / localScale + .01f < width || layout.Height / localScale + .01f < _lineHeight * size)
                        throw new Exception("button caption would require shrinking: " + title + " needs " + width + " in " + layout.Width / localScale);
                }
            }
            foreach (Layout child in layout.Children) Verify(child, scale, scenario);
        }

        internal void VerifyCoverage(XElement root, Action<bool, string> check)
        {
            if (root.Descendants().Any(w => (string)w.Attribute("Id") == "FilmPanel"))
            {
                string[] missing = _examples.Keys.Except(_verifiedBindings).ToArray();
                check(missing.Length == 0, "dynamic director captions were measured in the geometry matrix: " + string.Join(", ", missing));
            }
            string[] notCovered = root.Descendants("ButtonWidget").SelectMany(b => b.Descendants("TextWidget"))
                .Where(x => !_verified.Contains(x)).Select(x => (string)x.Parent.Parent.Attribute("Command.Click") + " in " +
                    x.Ancestors().Select(a => (string)a.Attribute("Id")).FirstOrDefault(id => id != null)).ToArray();
            check(notCovered.Length == 0, "every static command caption is reachable in the layout matrix and fits in one line with the installed Chinese metrics. Missing " +
                string.Join(", ", notCovered));
        }
    }

    private static float NativeScale(float width, float height, float modifier)
    {
        // TwoDimensionEnginePlatform reference = 1920x1080; UIContext.UpdateScale
        // corrects narrower aspect ratios before applying ScaleModifier.
        float scale = height / 1080f;
        float ratio = width / height;
        float referenceRatio = 1920f / 1080f;
        if (ratio < referenceRatio * .98f) scale *= ratio / (referenceRatio * .98f);
        return scale * modifier;
    }

    private static void VerifyNativeRules(Action<bool, string> check)
    {
        var scenario = new Scenario();
        var row = XElement.Parse("<ListPanel WidthSizePolicy='StretchToParent' HeightSizePolicy='Fixed' SuggestedHeight='30' StackLayout.LayoutMethod='HorizontalLeftToRight'><Children><Widget Id='hidden' IsVisible='false' WidthSizePolicy='Fixed' HeightSizePolicy='Fixed' SuggestedWidth='200' SuggestedHeight='30'/><Widget Id='capped' WidthSizePolicy='StretchToParent' HeightSizePolicy='Fixed' MaxWidth='60' SuggestedHeight='30'/><Widget Id='remaining' WidthSizePolicy='StretchToParent' HeightSizePolicy='Fixed' SuggestedHeight='30'/></Children></ListPanel>");
        Layout layout = Measure(row, 300, 30, 1, scenario);
        check(layout.Children.Count == 2 && layout.Children[0].Width == 60 && layout.Children[1].Width == 240,
            "native hidden children consume no space and final stretch receives capped remainder");
        row.Descendants().Single(e => (string)e.Attribute("Id") == "capped").Attribute("MaxWidth").Remove();
        scenario.StretchRatios["capped"] = 3;
        layout = Measure(row, 300, 30, 1, scenario);
        check(layout.Children[0].Width == 225 && layout.Children[1].Width == 75, "native proportional stretch follows ContainerItemDescription ratios");
        row.Descendants().Single(e => (string)e.Attribute("Id") == "hidden").SetAttributeValue("IsVisible", "@ShowHidden");
        scenario.Visibility["ShowHidden"] = false;
        check(Measure(row, 300, 30, 1, scenario).Children.Count == 2, "data-bound hidden child is excluded from layout");
        scenario.Visibility["ShowHidden"] = true;
        check(Measure(row, 300, 30, 1, scenario).Children.Count == 3, "data-bound visible child participates in layout");
        check(NativeScale(960, 540, 1) == .5f && NativeScale(1920, 1080, 1) == 1,
            "native reference resolution scales low-resolution geometry instead of treating UI modifier as pixels");
        var tableau = XElement.Parse("<Widget WidthSizePolicy='Fixed' HeightSizePolicy='Fixed' SuggestedWidth='100' SuggestedHeight='50' DoNotUseCustomScale='true'/>");
        check(Measure(tableau, 1000, 1000, 2, scenario).Width == 100,
            "native tableau scale opt-out uses base scale rather than custom UI multiplier");
        var dialog = XElement.Parse("<Widget WidthSizePolicy='StretchToParent' HeightSizePolicy='StretchToParent' MaxWidth='660' MaxHeight='310' MarginLeft='24' MarginRight='24' MarginTop='24' MarginBottom='24'/>");
        Layout smallDialog = Measure(dialog, 500, 300, 1, scenario);
        Layout largeDialog = Measure(dialog, 1920, 1080, 1, scenario);
        check(smallDialog.Width == 452 && smallDialog.Height == 252 && largeDialog.Width == 660 && largeDialog.Height == 310,
            "native capped stretch dialog shrinks inside available margins and stops growing at design size");
        dialog.SetAttributeValue("WidthSizePolicy", "Fixed"); dialog.SetAttributeValue("SuggestedWidth", "660");
        check(Measure(dialog, 500, 300, 1, scenario).Width == 660,
            "native Fixed plus constant MaxWidth does not shrink to the available parent width");
        var overflow = XElement.Parse("<Widget WidthSizePolicy='StretchToParent' HeightSizePolicy='Fixed' SuggestedHeight='30' MarginLeft='40' MarginRight='40'/>");
        check(Measure(overflow, 60, 30, 1, scenario).Width == -20,
            "native unset minimum must expose negative remaining geometry rather than silently clipping it to zero");
    }

    private static HashSet<string> InteractionSignature(XElement node)
    {
        // Preserve behavior while permitting intentionally corrected geometry and
        // materials. A deep layout snapshot had locked in v0.8.6's visual defects.
        return new HashSet<string>(node.DescendantsAndSelf().Attributes().Where(a =>
            a.Name.LocalName.StartsWith("Command.", StringComparison.Ordinal)
            || a.Name.LocalName == "DataSource" || a.Name.LocalName == "RealText"
            || (new[] { "Text", "IsVisible", "IsEnabled", "IsSelected" }.Contains(a.Name.LocalName)
                && a.Value.StartsWith("@", StringComparison.Ordinal)))
            // Historic snapshots showed a separate selected layer. Native
            // button brushes bind the very same state on IsSelected.
            .Select(a => (a.Name == "IsSelected" ? "IsVisible" : a.Name.LocalName) + "=" + a.Value), StringComparer.Ordinal);
    }

    private static void VerifyPreservedWorkspace(string sourceRoot, XDocument current, Action<bool, string> check)
    {
        string baselinePath = Path.Combine(sourceRoot, "Tests", "GameUi", "Baselines", "BARGameDirector.v0.8.6.xml");
        check(File.Exists(baselinePath), "retained v0.8.6 snapshot provides the existing interaction contract");
        XDocument baseline = XDocument.Load(baselinePath);
        XElement original = baseline.Descendants().Single(e => (string)e.Attribute("Id") == "DirectorWorkspace");
        XElement workspace = current.Descendants().Single(e => (string)e.Attribute("Id") == "DirectorWorkspace");
        // The new navigation replaces duplicate menu commands. Keep every other
        // original interaction reachable while allowing conditional controls.
        var retained = InteractionSignature(original);
        retained.ExceptWith(new[] {
            "Command.Click=ExecuteCreateMenu", "Command.Click=ExecuteSceneMenu", "Command.Click=ExecuteCameraMenu",
            "IsVisible=@CreateMenuVisible", "IsVisible=@SceneMenuVisible", "IsVisible=@CameraMenuVisible",
            "Command.Click=ExecuteInspectorTab", "Command.Click=ExecuteEditorRecord", "Command.Click=ExecuteEditorStopRecord",
            "Command.Click=ExecuteSave", "Command.Click=ExecuteLoad", "Command.Click=ExecuteChangeOutput", "Command.Click=ExecuteReset",
            "DataSource={EditorRecordHint}", "DataSource={EditorStopRecordHint}", "DataSource={TriggerFields}", "IsEnabled=@IsStandaloneScenario"
        });
        check(retained.IsSubsetOf(InteractionSignature(workspace)), "existing editor actions and data remain reachable through task navigation");
        var film = workspace.Descendants().Single(e => (string)e.Attribute("Id") == "FilmWorkspace");
        var manual = workspace.Descendants().Single(e => (string)e.Attribute("Id") == "ManualWorkspace");
        check(film.Parent == manual.Parent && (string)film.Attribute("IsVisible") == "@FilmWorkspaceVisible" &&
            (string)manual.Attribute("IsVisible") == "@EditorWorkspaceVisible" &&
            new[] { "ExecuteRecordFilm", "ExecuteStageFilm", "ExecuteEditorOutput", "ExecuteManualRecording", "ExecuteFreeEditor" }
                .All(cmd => film.Descendants("ButtonWidget").Count(e => (string)e.Attribute("Command.Click") == cmd) == 1) &&
            !film.Descendants().Any(e => new[] { "{SceneActors}", "{StudioCameras}" }.Contains((string)e.Attribute("DataSource")) ||
                new[] { "@RecordingTargetSummary", "@Status", "@StudioStatus" }.Contains((string)e.Attribute("Text"))),
            "film owns its action, storyboard and mode switches without manual drafts or raw status strings");
        foreach (string page in Pages)
        {
            var dock = manual.Descendants().Single(e => (string)e.Attribute("Id") == page + "Dock");
            check(dock.Descendants().Count(e => (string)e.Attribute("Text") == "@WorkflowHint") == 1 &&
                dock.Descendants("ButtonWidget").Count(e => (string)e.Attribute("Command.Click") == "ExecuteWorkflowNext") == 1,
                "exactly one workflow prompt per inspector " + page);
        }
        var nav = workspace.Descendants().Single(e => (string)e.Attribute("Id") == "EditorMenuBar");
        foreach (string page in new[] { "Scene", "Character", "Battle", "Route", "Camera", "Recording" })
            check(nav.Descendants("ButtonWidget").Count(e => (string)e.Attribute("Command.Click") == "Execute" + page + "Page") == 1,
                "one top-level navigation button for " + page);
        var toolbar = workspace.Descendants().Single(e => (string)e.Attribute("Id") == "EditorToolbar");
        foreach (var pair in new Dictionary<string, string> {
            { "ExecuteCancelTool", "选择 V" }, { "ExecuteBeginMoveActor", "移动 T" },
            { "ExecuteBeginRotateActor", "旋转 R" }, { "ExecuteFocusActor", "聚焦 F" },
            { "ExecuteToggleEditorAxes", "@EditorAxesText" }, { "ExecuteToggleEditorHelpers", "@EditorHelpersText" } })
            check(toolbar.Descendants("ButtonWidget").Single(e => (string)e.Attribute("Command.Click") == pair.Key)
                .Descendants("TextWidget").Any(t => (string)t.Attribute("Text") == pair.Value), "scene editor tool label " + pair.Key);
        check(toolbar.Descendants("TextWidget").Any(t => (string)t.Attribute("Text") == "@EditorSpeedText"), "navigation speed is visible beside the tools");
        var preferences = workspace.Descendants().Single(e => (string)e.Attribute("Id") == "PreferencesDock");
        check((string)preferences.Attribute("IsVisible") == "@PreferencesPage"
            && nav.Descendants("ButtonWidget").Any(e => (string)e.Attribute("Command.Click") == "ExecutePreferences")
            && new[] { "{PreferenceFields}", "{PreferenceSwitches}" }.All(binding =>
                preferences.Descendants("ListPanel").Any(e => (string)e.Attribute("DataSource") == binding))
            && new[] { "ExecuteSavePreferences", "ExecuteResetPreferences" }.All(command =>
                preferences.Descendants("ButtonWidget").Any(e => (string)e.Attribute("Command.Click") == command)),
            "standalone preferences expose their values, switches, save and reset commands");
        var projectMenu = workspace.Descendants().Single(e => (string)e.Attribute("Id") == "FileMenu");
        check(projectMenu.Descendants("EditableTextWidget").Any(e => (string)e.Attribute("RealText") == "@PlanName")
            && new[] { "ExecuteEditorSave", "ExecuteEditorLoad", "ExecuteEditorReset" }.All(cmd =>
                projectMenu.Descendants("ButtonWidget").Any(e => (string)e.Attribute("Command.Click") == cmd)),
            "name, save, load and reset are available together in the project menu");
        var record = workspace.Descendants().Single(e => (string)e.Attribute("Id") == "RecordingDock");
        check(new[] { "ExecuteArmAll", "ExecuteRecordManual" }.All(cmd => record.Descendants("ButtonWidget")
            .Single(e => (string)e.Attribute("Command.Click") == cmd).Ancestors().Any(e => (string)e.Attribute("IsVisible") == "@HasSelectedCamera")),
            "both recording entry points require a selected camera");
        foreach (string id in new[] { "CharacterComposerDialog", "ResourcePickerDialog", "OutputDirectoryDialog" })
            check(InteractionSignature(baseline.Descendants().Single(e => (string)e.Attribute("Id") == id))
                .SetEquals(InteractionSignature(current.Descendants().Single(e => (string)e.Attribute("Id") == id))),
                "surface and layout repairs preserve dialog commands and data bindings " + id);
        XElement gizmo = current.Descendants().Single(e => (string)e.Attribute("DataSource") == "{GizmoOverlay}");
        check(gizmo.Parent == workspace.Parent && !gizmo.Ancestors().Contains(workspace),
            "gizmo overlay is separate from the preserved workspace allocation");
        check(gizmo.DescendantsAndSelf().Where(e => e.Name.LocalName.EndsWith("Widget", StringComparison.Ordinal))
            .All(e => (string)e.Attribute("DoNotAcceptEvents") == "true"),
            "every gizmo visual is noninteractive so only scene input code owns drag capture");
        check(!gizmo.DescendantsAndSelf().Any(e => e.Name == "ButtonWidget" || e.Attributes().Any(a => a.Name.LocalName.StartsWith("Command.", StringComparison.Ordinal))),
            "gizmo visuals have no Gauntlet click commands that could double-dispatch input");
    }

    internal static void Verify(string sourceRoot, Action<bool, string> check, string gameRoot = null)
    {
        LoadTextFitRules(gameRoot);
        VerifyNativeRules(check);
        var metrics = string.IsNullOrEmpty(gameRoot) ? null : new CaptionMetrics(gameRoot);
        int geometryCases = 0;
        int[,] sizes = { { 1920, 1080 }, { 960, 540 }, { 1024, 576 }, { 1024, 768 }, { 1280, 720 }, { 1280, 1024 },
            { 1366, 768 }, { 2560, 1440 }, { 3440, 1440 }, { 3840, 2160 } };
        float[] scales = { 1, .75f, 1.25f, 1.5f };
        foreach (string file in new[] { "BARGameDirector.xml", "BARScenePicker.xml" })
        {
            XDocument doc = XDocument.Load(Path.Combine(sourceRoot, "Source", "GUI", "Prefabs", file));
            XElement root = doc.Root.Element("Window").Elements().Single();
            if (metrics != null) VerifySkin(root, gameRoot, check);
            if (file == "BARGameDirector.xml")
            {
                VerifyPreservedWorkspace(sourceRoot, doc, check);
                check(doc.Descendants().Count(e => (string)e.Attribute("Id") == "EditorSidebar") == 1
                    && doc.Descendants().Count(e => (string)e.Attribute("Id") == "EditorOutliner") == 1, "independent left outliner and right properties");
                check(!doc.Descendants().Any(e => (string)e.Attribute("Id") == "BottomDock"), "no bottom timeline or large bottom tool window");
                foreach (string id in new[] { "EditorMenuBar", "EditorToolbar", "DirectorStatusBar" })
                {
                    XElement bar = doc.Descendants().Single(e => (string)e.Attribute("Id") == id);
                    check((string)bar.Attribute("HeightSizePolicy") == "Fixed" && Number(bar, "SuggestedHeight") >= 24 && Number(bar, "SuggestedHeight") <= 36, "compact fixed-height editor bar " + id);
                    check(bar.Attribute("Sprite") == null && bar.Attribute("Brush") == null, "wide bar lays out separate native widgets without stretching any background " + id);
                }
                XElement docks = doc.Descendants().Single(e => (string)e.Attribute("Id") == "DirectorDocks");
                check(Number(docks, "MarginTop") == 70 && Number(docks, "MarginBottom") == 24, "scene row excludes only top editor bars and bottom status");
                XElement sidebar = doc.Descendants().Single(e => (string)e.Attribute("Id") == "EditorSidebar");
                check((string)sidebar.Attribute("IsVisible") == "@EditorSidebarVisible" && Number(sidebar, "SuggestedWidth") == 340, "right properties has bounded native editor width");
                XElement outliner = doc.Descendants().Single(e => (string)e.Attribute("Id") == "EditorOutliner");
                check((string)outliner.Attribute("IsVisible") == "@EditorOutlinerVisible" && Number(outliner, "SuggestedWidth") == 240, "left outliner has independent visibility and bounded width");
                check((string)sidebar.Attribute("Brush") == "Panel.Background" && (string)outliner.Attribute("Brush") == "Panel.Background", "both side panels use the native BannerBuilder background");
                check(DirectChildren(docks).Select(e => (string)e.Attribute("Id")).SequenceEqual(new[] { "EditorOutliner", "SceneViewport", "EditorSidebar" }), "outliner, viewport and properties allocate sibling columns in that order");
                XElement workspace = doc.Descendants().Single(e => (string)e.Attribute("Id") == "DirectorWorkspace");
                check((string)workspace.Attribute("IsEnabled") == "@WorkspaceEnabled", "modal workspace underlay remains visible but cannot accept input");
                XElement shade = doc.Descendants().Single(e => (string)e.Attribute("Id") == "DirectorModalShade");
                check((string)shade.Attribute("IsVisible") == "@WorkspaceModalVisible" && shade.Parent == workspace.Parent
                    && workspace.ElementsAfterSelf().Contains(shade) && shade.ElementsAfterSelf().Any(e => (string)e.Attribute("Id") == "CharacterComposerDialog")
                    && (string)shade.Attribute("WidthSizePolicy") == "StretchToParent" && (string)shade.Attribute("HeightSizePolicy") == "StretchToParent",
                    "full-screen modal blocker is layered after the retained workspace and before the dialogs");
                foreach (string page in Pages)
                    check(doc.Descendants().Count(e => (string)e.Attribute("Id") == page + "Dock") == 1, "exclusive right inspector " + page);
            }
            XElement[] panels = doc.Descendants("Widget").Where(e => new[] { "CharacterComposerDialog", "ResourcePickerDialog", "OutputDirectoryDialog", "SceneStartDialog", "ScenePickerDialog" }.Contains((string)e.Attribute("Id"))).ToArray();
            check(panels.Length >= 2, "native popup hosts are present");
            foreach (XElement panel in panels)
            {
                var canvas = DirectChildren(panel).FirstOrDefault(n => (string)n.Attribute("Id") == "DialogCanvas");
                check(new[] { @"StdAssets\Popup\order_popup_canvas", @"StdAssets\Popup\canvas" }.Contains((string)panel.Attribute("Sprite"))
                    || canvas != null && (string)canvas.Attribute("Brush") == "Panel.Background", "original popup or BannerBuilder backdrop " + Label(panel));
                check(Number(panel, "MaxWidth") <= 1104 && Number(panel, "MaxHeight") <= 644 &&
                    (string)panel.Attribute("WidthSizePolicy") == "Fixed" && (string)panel.Attribute("HeightSizePolicy") == "Fixed"
                    && Number(panel, "SuggestedWidth") == Number(panel, "MaxWidth") && Number(panel, "SuggestedHeight") == Number(panel, "MaxHeight")
                    && Number(panel, "SuggestedWidth") > 0 && Number(panel, "SuggestedHeight") > 0,
                    "dialog has bounded content dimensions " + Label(panel));
                XElement frame = DirectChildren(panel).Single(c => (string)c.Attribute("Id") == "DialogFrame");
                XElement divider = DirectChildren(panel).Single(c => (string)c.Attribute("Id") == "DialogTitleDivider");
                check(IsDecoration(frame) && (string)frame.Attribute("Sprite") == "frame_9"
                    && IsDecoration(divider) && (string)divider.Attribute("Sprite") == @"StdAssets\Popup\divider"
                    && Number(divider,"SuggestedWidth") == 521 && Number(divider,"SuggestedHeight") == 23,
                    "dialog retains the exact original title ornament and nine-grid frame " + Label(panel));
                foreach (XElement content in DirectChildren(panel).Where(c => !IsDecoration(c)))
                    check(Number(content, "MarginLeft") >= 32 && Number(content, "MarginRight") >= 32, "dialog content stays clear of its 27-unit corners " + Label(content));
            }
            if (file == "BARGameDirector.xml")
            {
                XElement preview = doc.Descendants("Widget").Single(e => (string)e.Attribute("Id") == "CharacterPreviewPane");
                check(preview.Attribute("IsVisible") == null && preview.Descendants("CharacterTableauWidget").Single().Ancestors("Widget").Any(e => (string)e.Attribute("IsVisible") == "@CharacterPreviewReady"), "preview allocation remains stable and readiness is bound to the parent director context");
                check(doc.Descendants("ScrollingTextWidget").Any(e => (string)e.Attribute("Text") == "@SelectedSceneActorSummary"),
                    "long selected actor names can be read without widening the inspector");
            }
            else
            {
                XDocument sceneBaseline = XDocument.Load(Path.Combine(sourceRoot, "Tests", "GameUi", "Baselines", "BARScenePicker.v0.8.6.xml"));
                check(InteractionSignature(sceneBaseline.Root).IsSubsetOf(InteractionSignature(doc.Root)) && new[] { "ExecuteSeaRaid", "ExecuteImportPreset", "ExecuteClearFilmPreset" }.All(c => doc.Descendants("ButtonWidget").Any(e => (string)e.Attribute("Command.Click") == c)),
                    "scene browser and output chooser retain existing commands and data bindings through layout repairs");
                XElement columns = doc.Descendants("ListPanel").Single(e => (string)e.Attribute("Id") == "SceneBrowserColumns");
                check(DirectChildren(columns).Last().Attribute("Id").Value == "SelectedSceneSettingsBody", "selected-map settings occupy the right column");
                check(new[] { "ExecuteWallLevelOne", "ExecuteWallLevelTwo", "ExecuteWallLevelThree" }.All(command => doc.Descendants("ButtonWidget").Any(e => (string)e.Attribute("Command.Click") == command && (string)e.Attribute("IsVisible") == "@SelectedSceneHasWalls")), "three explicit wall-level choices are shown only for the selected settlement map");
            }
            foreach (XElement row in doc.Descendants("ListPanel").Where(e => (string)e.Attribute("StackLayout.LayoutMethod") == "HorizontalLeftToRight"))
            {
                bool toolbar = row.AncestorsAndSelf().Any(e => new[] { "EditorMenuBar", "EditorToolbar" }.Contains((string)e.Attribute("Id")));
                check(DirectChildren(row).Where(e => e.Name == "ButtonWidget").All(e =>
                    !toolbar && (string)e.Attribute("WidthSizePolicy") == "StretchToParent"
                    || (string)e.Attribute("WidthSizePolicy") == "Fixed" && Number(e, "SuggestedWidth") >= 48 && Number(e, "SuggestedWidth") <= 160),
                    "toolbar actions are fixed and compact, with bounded fixed or shared controls in the docks");
            }
            foreach (XElement rail in doc.Descendants("ScrollbarWidget"))
            {
                var grip = DirectChildren(rail).Single(e => (string)e.Attribute("Id") == (string)rail.Attribute("Handle"));
                var scroll = DirectChildren(rail.Parent.Parent).Single(e => e.Name == "ScrollablePanel");
                check((string)rail.Attribute("Sprite") == "scrollbar_9" && (string)grip.Attribute("Sprite") == "scroll_button_9"
                    && Number(grip,"SuggestedWidth") == Number(rail,"SuggestedWidth") && Number(rail,"SuggestedWidth") == 20
                    && Number(grip,"MinHeight") >= 28 && Number(scroll,"MarginRight") >= Number(rail,"SuggestedWidth") + 4
                    && (string)scroll.Attribute("AutoAdjustScrollbarHandleSize") == "true"
                    && (string)scroll.Attribute("OnlyAcceptScrollEventIfCanScroll") == "true",
                    "standard proportional scroll grip clears the content and releases the wheel for an empty nested list");
            }
            foreach (XElement text in doc.Descendants("ButtonWidget").SelectMany(e => e.Descendants("TextWidget")))
                check((string)text.Attribute("ClipContents") == "true" && (string)text.Attribute("CanBreakWords") == "true", "button label wraps inside its assigned cell");
            foreach (XElement text in doc.Descendants("ScrollingTextWidget"))
            {
                var host = text.Parent.Parent;
                check((string)text.Attribute("IsAutoScrolling") == "false" && (string)text.Attribute("ScrollOnHoverWidget") == ".."
                    && (host.Name == "ButtonWidget" || (host.Name == "Widget" || host.Name == "BrushWidget") && host.Attribute("Id") != null)
                    && (string)host.Attribute("DoNotPassEventsToChildren") == "true" && (string)host.Attribute("DoNotAcceptEvents") != "true",
                    "long single-line text uses native ellipsis with hover on its own row");
                check((string)text.Attribute("ClipContents") == "true" && Number(text, "MarginLeft") >= 12 && Number(text, "MarginRight") >= 12,
                    "scrolling text remains inset and clipped inside the row");
            }
            foreach (XElement list in doc.Descendants("ListPanel").Where(e => new[] { "{Scenes}", "{Choices}" }.Contains((string)e.Attribute("DataSource"))))
            {
                XElement row = list.Element("ItemTemplate").Elements().Single();
                XElement title = row.Descendants("ScrollingTextWidget").Single(e => (string)e.Attribute("Text") == "@Name");
                XElement detail = row.Descendants("ScrollingTextWidget").Single(e => (string)e.Attribute("Text") == "@Detail");
                check((string)row.Attribute("Brush") == "Popup.SelectionElement.Tuple" && Number(row, "SuggestedWidth") == 447 && Number(row, "SuggestedHeight") == 65, "scene and resource lists use compact original two-line rows");
                check(Number(title, "MarginTop") + Number(title, "SuggestedHeight") <= Number(detail, "MarginTop"), "Chinese title and technical ID occupy separate nonoverlapping lines");
                if ((string)list.Attribute("DataSource") == "{Scenes}")
                    check((string)row.Attribute("IsSelected") == "@IsSelected", "original selected brush state binds to exact scene identity");
            }
            foreach (XElement input in doc.Descendants("EditableTextWidget"))
            {
                XElement wrapper = input.Parent.Parent;
                check(new[] { "text_box_9", @"StdAssets\Popup\text_input" }.Contains((string)wrapper.Attribute("Sprite"))
                    && (string)wrapper.Attribute("ClipContents") == "true" && (string)wrapper.Attribute("DoNotAcceptEvents") == "true",
                    "field uses a native text box or the untouched original input artwork");
                check((string)wrapper.Attribute("HeightSizePolicy") == "Fixed" && Number(wrapper, "SuggestedHeight") >= 40 && (string)input.Attribute("WidthSizePolicy") == "StretchToParent"
                    && (string)input.Attribute("HeightSizePolicy") == "StretchToParent" && Number(input, "MarginLeft") >= 12
                    && Number(input, "MarginRight") >= 12 && Number(input, "MarginTop") >= 6 && Number(input, "MarginBottom") >= 6
                    && Number(wrapper, "SuggestedHeight") - Number(input, "MarginTop") - Number(input, "MarginBottom") >= Number(input, "Brush.FontSize") + 8,
                    "editable text stays within inset input geometry");
                if ((string)wrapper.Attribute("Sprite") == "text_box_9")
                    check(Number(wrapper, "SuggestedHeight") >= 54 && Number(input, "MarginTop") >= 11 &&
                        Number(input, "MarginBottom") >= 11 && Number(input, "Brush.FontSize") >= 17 &&
                        Number(wrapper, "SuggestedHeight") - Number(input, "MarginTop") - Number(input, "MarginBottom") >= 32,
                        "transparent native nine-grid edges leave a full-height, readable input");
                check((string)input.Attribute("Brush") == "Review.NameInput.Text" && ((string)input.Attribute("RealText") ?? "").StartsWith("@", StringComparison.Ordinal),
                    "native editable field binds the actual unmasked value");
            }
            foreach (XElement paragraph in doc.Descendants().Where(e => (e.Name == "TextWidget" || e.Name == "RichTextWidget") && (string)e.Attribute("HeightSizePolicy") == "CoverChildren"))
                check(Number(paragraph, "MinHeight") > 0 && Number(paragraph, "MaxHeight") >= Number(paragraph, "MinHeight"),
                    "variable-height paragraph has explicit finite geometry bounds");
            for (int i = 0; i < sizes.GetLength(0); i++)
                foreach (float modifier in scales)
                    foreach (Scenario scenario in Scenarios(file))
                        foreach (bool maximumText in new[] { false, true })
                        {
                            float scale = NativeScale(sizes[i, 0], sizes[i, 1], modifier);
                            scenario.NativeBaseScale = NativeScale(sizes[i, 0], sizes[i, 1], 1);
                            scenario.MaximumTextHeight = maximumText;
                            string label = file + " " + sizes[i, 0] + "x" + sizes[i, 1] + " UI modifier " + modifier.ToString(CultureInfo.InvariantCulture)
                                + " " + scenario.Name + (maximumText ? " max-text" : " min-text");
                            try
                            {
                                var layout = Measure(root, sizes[i, 0], sizes[i, 1], scale, scenario);
                                VerifyBounds(layout, scale);
                                VerifyEditorWorkspace(layout, scale, scenario);
                                if (metrics != null) metrics.Verify(layout, scale, scenario);
                            }
                            catch (Exception ex) { throw new Exception("Layout geometry failed at " + label + ": " + ex.Message, ex); }
                            check(true, "XML geometry " + label);
                            geometryCases++;
                        }
            if (metrics != null) metrics.VerifyCoverage(root, check);
        }
        Console.WriteLine("XML layout geometry passed: " + geometryCases + " visibility/window/scale/text-bound cases; 960x540 through 3840x2160 incl. 5:4, 4:3 and ultrawide; UI modifiers 0.75, 1, 1.25, 1.5. Font rendering and real game display remain unverified.");
    }
}
