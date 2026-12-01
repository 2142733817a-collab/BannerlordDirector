using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

// A pure geometry contract for the XML. Size/margin/cap calculations follow
// Widget.OnMeasure and StackLayout.MeasureLinear in the installed 1.4.8 DLL.
// This deliberately does not initialize a native renderer or measure fonts.
// Visibility states are supplied explicitly: hidden tabs consume no native
// layout space, while visible modal underlays keep their allocation. Text is
// tested at both declared height bounds.
internal static class GameUiLayoutContracts
{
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
        // One representative item verifies each template's geometry. The real
        // list's changing item count is contained by its clipped scroll panel.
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
        const float epsilon = .05f;
        if (layout.Width < -epsilon || layout.Height < -epsilon) throw new Exception("negative extent: " + Label(layout.Node));
        if (layout.Node.Name == "ButtonWidget" && new[] { "Popup.Done.Button.NineGrid", "Popup.Cancel.Button.NineGrid" }.Contains((string)layout.Node.Attribute("Brush"))
            && layout.Width < 96 * scale - epsilon)
            throw new Exception("original popup button is narrower than its two preserved 48-unit border slices: " + Label(layout.Node));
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
        if ((string)layout.Node.Attribute("Id") == "ScenePickerDialog")
        {
            Layout sceneList = FindLayout(layout, "ScenesBody");
            XElement sceneRow = layout.Node.Descendants("ListPanel")
                .Single(e => (string)e.Attribute("DataSource") == "{Scenes}").Element("ItemTemplate").Elements().Single();
            float rowExtent = (Number(sceneRow, "SuggestedHeight") + Number(sceneRow, "MarginBottom")) * scale;
            if (sceneList == null || rowExtent <= 0 || Math.Abs(sceneList.Height - rowExtent * 6) > epsilon)
                throw new Exception("scene list must initially fit six whole two-line rows, without a cut-off last label");
        }
        if (new[] { "CharacterComposerDialog", "ResourcePickerDialog", "OutputDirectoryDialog", "ScenePickerDialog" }.Contains((string)layout.Node.Attribute("Id")) || ((string)layout.Node.Attribute("Sprite") == "order_popup_card_default_9" && ((string)layout.Node.Attribute("Id") ?? "").EndsWith("Dock", StringComparison.Ordinal)))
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
        return node.Name == "Widget" && node.Attribute("Sprite") != null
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
        Layout viewport = FindLayout(root, "SceneViewport");
        if (viewport == null || viewport.Width < 640 * scale - .1f || viewport.Height < .8f * root.Height - .1f)
            throw new Exception("editor scene viewport must retain 640 logical units of width and 80% height with both side panels open");
        Layout status = FindLayout(root, "DirectorStatusBar");
        if (status == null || Math.Abs(status.Height - 24 * scale) > .1f)
            throw new Exception("bottom UI must be exactly a compact 24-unit status bar");
        Layout sidebar = FindLayout(root, "EditorSidebar");
        if (sidebar != null && sidebar.Width > .4f * root.Width + .1f)
            throw new Exception("right sidebar consumes more than 40% of scene width");
        var windows = new List<Tuple<Layout, float, float>>();
        CollectWindows(root, 0, 0, windows);
        int expectedInspectors = scenario.Visibility.ContainsKey("EditorSidebarVisible") && scenario.Visibility["EditorSidebarVisible"]
            && scenario.Visibility["EditorInspectorTab"] ? 1 : 0;
        if (windows.Count != expectedInspectors) throw new Exception("only the selected right inspector may allocate a category panel");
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
        if (new[] { "CharacterDock", "BattleDock", "SceneDock", "CameraDock", "RouteDock", "RecordingDock" }.Contains((string)node.Node.Attribute("Id"))) windows.Add(Tuple.Create(node, x, y));
        foreach (var child in node.Children) CollectWindows(child, x, y, windows);
    }

    private static IEnumerable<Scenario> Scenarios(string file)
    {
        string[] pages = { "ScenePage", "CharacterPage", "BattlePage", "CameraPage", "RoutePage", "RecordingPage" };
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
                        scenario.Visibility["UsesMissionEnvironment"] = !standaloneBattle;
                        scenario.Visibility["ScenePlaying"] = !standaloneBattle;
                        scenario.Visibility["ScenePaused"] = standaloneBattle;
                        scenario.Visibility["CameraPreviewActive"] = view == "CameraPage";
                        scenario.Visibility["CameraListInInspector"] = left != "objects";
                        scenario.Visibility["NoStudioCameras"] = left == "hidden";
                        scenario.Visibility["HasSelectedCamera"] = left != "hidden";
                        scenario.Visibility["RoutePlanOpen"] = standaloneBattle;
                        scenario.Visibility["PreciseTransformOpen"] = standaloneBattle;
                        scenario.Visibility["CameraUsesActor"] = left == "objects";
                        scenario.Visibility["CameraUsesPath"] = left == "resources";
                        scenario.Visibility["RouteUsesTime"] = scenario.Visibility["RecordingUsesTime"] = left == "objects";
                        scenario.Visibility["RouteUsesProximity"] = scenario.Visibility["RecordingUsesProximity"] = left == "resources";
                        states.Add(scenario);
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
            states.Add(new Scenario { Name = "scene-browser" });
            states[0].Visibility["BrowserVisible"] = true;
            states[0].Visibility["OutputVisible"] = false;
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
            foreach (string binding in new[] { "WorkspaceVisible", "CharacterComposerVisible", "BrowserVisible", "PickerVisible", "OutputVisible" })
                if (!state.Visibility.ContainsKey(binding)) state.Visibility[binding] = false;
            state.Visibility["WorkspaceModalVisible"] = state.Visibility["CharacterComposerVisible"] || state.Visibility["PickerVisible"] || state.Visibility["OutputVisible"];
            state.Visibility["WorkspaceEnabled"] = !state.Visibility["WorkspaceModalVisible"];
            if (file == "BARGameDirector.xml" && !state.Visibility.ContainsKey("EditorSidebarVisible"))
            {
                state.Visibility["EditorSidebarVisible"] = true;
                state.Visibility["EditorInspectorTab"] = true;
                state.Visibility["EditorOutlinerVisible"] = true;
                state.Visibility["EditorObjectsTab"] = true;
                state.Visibility["EditorResourcesTab"] = false;
                foreach (string page in pages) state.Visibility[page] = page == "ScenePage";
                foreach (string menu in new[] { "File", "Window" }) state.Visibility[menu + "MenuVisible"] = false;
                state.Visibility["EditorMenuVisible"] = false;
            }
        }
        return states;
    }

    private static double Luminance(string color)
    {
        if (color == null || color.Length < 7 || color[0] != '#') throw new Exception("explicit RGB color required for contrast contract");
        double[] linear = new double[3];
        for (int i = 0; i < 3; i++)
        {
            double channel = int.Parse(color.Substring(1 + i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            linear[i] = channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
        }
        return .2126 * linear[0] + .7152 * linear[1] + .0722 * linear[2];
    }
    private static double TextContrast(string foreground, string background)
    {
        double a = Luminance(foreground), b = Luminance(background);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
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
            .Select(a => a.Name.LocalName + "=" + a.Value), StringComparer.Ordinal);
    }

    private static bool IsOpaqueNativeSurface(XElement node)
    {
        string color = (string)node.Attribute("Color");
        return (string)node.Attribute("Sprite") == "BlankWhiteSquare" && color != null
            && color.Length == 9 && color.StartsWith("#", StringComparison.Ordinal)
            && color.EndsWith("FF", StringComparison.OrdinalIgnoreCase);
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
        var nav = workspace.Descendants().Single(e => (string)e.Attribute("Id") == "EditorMenuBar");
        foreach (string page in new[] { "Scene", "Character", "Battle", "Route", "Camera", "Recording" })
            check(nav.Descendants("ButtonWidget").Count(e => (string)e.Attribute("Command.Click") == "Execute" + page + "Page") == 1,
                "one top-level navigation button for " + page);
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

    internal static void Verify(string sourceRoot, Action<bool, string> check)
    {
        VerifyNativeRules(check);
        int geometryCases = 0;
        int[,] sizes = { { 960, 540 }, { 1024, 576 }, { 1280, 720 }, { 1366, 768 }, { 1920, 1080 }, { 3440, 1440 } };
        float[] scales = { .75f, 1, 1.25f, 1.5f };
        foreach (string file in new[] { "BARGameDirector.xml", "BARScenePicker.xml" })
        {
            XDocument doc = XDocument.Load(Path.Combine(sourceRoot, "Source", "GUI", "Prefabs", file));
            XElement root = doc.Root.Element("Window").Elements().Single();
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
                    check(IsOpaqueNativeSurface(bar), "editor bar has a fully opaque native rectangular surface " + id);
                }
                XElement docks = doc.Descendants().Single(e => (string)e.Attribute("Id") == "DirectorDocks");
                check(Number(docks, "MarginTop") == 70 && Number(docks, "MarginBottom") == 24, "scene row excludes only top editor bars and bottom status");
                XElement sidebar = doc.Descendants().Single(e => (string)e.Attribute("Id") == "EditorSidebar");
                check((string)sidebar.Attribute("IsVisible") == "@EditorSidebarVisible" && Number(sidebar, "SuggestedWidth") == 340, "right properties has bounded native editor width");
                XElement outliner = doc.Descendants().Single(e => (string)e.Attribute("Id") == "EditorOutliner");
                check((string)outliner.Attribute("IsVisible") == "@EditorOutlinerVisible" && Number(outliner, "SuggestedWidth") == 240, "left outliner has independent visibility and bounded width");
                check(IsOpaqueNativeSurface(sidebar) && IsOpaqueNativeSurface(outliner), "side-panel surfaces cover their full logical bounds without transparent decorative side bands");
                check(DirectChildren(docks).Select(e => (string)e.Attribute("Id")).SequenceEqual(new[] { "EditorOutliner", "SceneViewport", "EditorSidebar" }), "outliner, viewport and properties allocate sibling columns in that order");
                XElement workspace = doc.Descendants().Single(e => (string)e.Attribute("Id") == "DirectorWorkspace");
                check((string)workspace.Attribute("IsEnabled") == "@WorkspaceEnabled", "modal workspace underlay remains visible but cannot accept input");
                XElement shade = doc.Descendants().Single(e => (string)e.Attribute("Id") == "DirectorModalShade");
                check((string)shade.Attribute("IsVisible") == "@WorkspaceModalVisible" && shade.Parent == workspace.Parent
                    && workspace.ElementsAfterSelf().Contains(shade) && shade.ElementsAfterSelf().Any(e => (string)e.Attribute("Id") == "CharacterComposerDialog")
                    && (string)shade.Attribute("WidthSizePolicy") == "StretchToParent" && (string)shade.Attribute("HeightSizePolicy") == "StretchToParent",
                    "full-screen modal blocker is layered after the retained workspace and before the dialogs");
                foreach (string id in new[] { "CharacterDock", "BattleDock", "SceneDock", "CameraDock", "RouteDock", "RecordingDock" })
                    check(doc.Descendants().Count(e => (string)e.Attribute("Id") == id) == 1, "exclusive right inspector " + id);
            }
            XElement[] panels = doc.Descendants("Widget").Where(e => new[] { "CharacterComposerDialog", "ResourcePickerDialog", "OutputDirectoryDialog", "ScenePickerDialog" }.Contains((string)e.Attribute("Id"))).ToArray();
            check(panels.Length >= 2 && !doc.Descendants().Attributes("Sprite").Any(a => new[] {
                "SPGeneral\\EscapeMenu\\escape_panel", "StdAssets\\Popup\\canvas", "flat_panel_9", "text_box_9", "frame_9", "StdAssets\\Popup\\divider" }.Contains(a.Value)),
                "UI never reuses poster backgrounds, ornamental frames or cramped input slices as editor surfaces");
            foreach (XElement panel in panels)
            {
                check(IsOpaqueNativeSurface(panel) && Number(panel, "MaxWidth") <= 1000 && Number(panel, "MaxHeight") <= 620, "compact opaque original material " + Label(panel));
                check((string)panel.Attribute("WidthSizePolicy") == "Fixed" && (string)panel.Attribute("HeightSizePolicy") == "Fixed"
                    && Number(panel, "SuggestedWidth") == Number(panel, "MaxWidth") && Number(panel, "SuggestedHeight") == Number(panel, "MaxHeight")
                    && Number(panel, "SuggestedWidth") > 0 && Number(panel, "SuggestedHeight") > 0,
                    "dialog has intentional content dimensions instead of expanding to parent bounds " + Label(panel));
                foreach (string side in new[] { "Left", "Right", "Top", "Bottom" })
                {
                    XElement edge = DirectChildren(panel).SingleOrDefault(c => (string)c.Attribute("Id") == "DialogBorder" + side);
                    bool vertical = side == "Left" || side == "Right";
                    check(edge != null && IsDecoration(edge) && IsOpaqueNativeSurface(edge)
                        && (string)edge.Attribute(vertical ? "WidthSizePolicy" : "HeightSizePolicy") == "Fixed"
                        && Number(edge, vertical ? "SuggestedWidth" : "SuggestedHeight") == 1
                        && (string)edge.Attribute(vertical ? "HeightSizePolicy" : "WidthSizePolicy") == "StretchToParent"
                        && (string)edge.Attribute(vertical ? "HorizontalAlignment" : "VerticalAlignment") == side,
                        "thin noninteractive native border follows the dialog without scaled end caps " + side + " " + Label(panel));
                }
                XElement divider = DirectChildren(panel).SingleOrDefault(c => (string)c.Attribute("Id") == "DialogTitleDivider");
                check(divider != null && IsDecoration(divider) && IsOpaqueNativeSurface(divider)
                    && (string)divider.Attribute("HeightSizePolicy") == "Fixed" && Number(divider, "SuggestedHeight") == 1,
                    "title uses a one-unit native rule instead of a stretched ornamental image " + Label(panel));
                check(panel.Descendants("ButtonWidget").All(b => (string)b.Attribute("Brush") == "ButtonSimpleBrush"),
                    "dialogs share the compact native button style of the editor workspace " + Label(panel));
                foreach (XElement content in DirectChildren(panel).Where(c => !IsDecoration(c)))
                    check(Number(content, "MarginLeft") >= 32 && Number(content, "MarginRight") >= 32, "dialog content retains consistent inset from its thin outline " + Label(content));
            }
            foreach (XElement button in doc.Descendants("ButtonWidget"))
                check(!((string)button.Attribute("Brush") == "ButtonSimpleBrush" && button.Attribute("IsSelected") != null), "native overexposed cyan selected style is never activated");
            foreach (XElement fill in doc.Descendants("Widget").Where(e => (string)e.Attribute("Id") == "SelectionFill"))
            {
                XElement button = fill.Parent.Parent;
                var labels = button.Descendants().Where(e => e.Name == "TextWidget" || e.Name == "ScrollingTextWidget");
                check((string)fill.Attribute("DoNotAcceptEvents") == "true" && labels.Any()
                    && labels.All(t => TextContrast((string)t.Attribute("Brush.FontColor"), (string)fill.Attribute("Color")) >= 4.5),
                    "selected button text retains at least 4.5:1 contrast against its actual declared background");
            }
            if (file == "BARGameDirector.xml")
            {
                XElement preview = doc.Descendants("Widget").Single(e => (string)e.Attribute("Id") == "CharacterPreviewPane");
                check(preview.Attribute("IsVisible") == null && preview.Descendants("CharacterTableauWidget").Single().Ancestors("Widget").Any(e => (string)e.Attribute("IsVisible") == "@CharacterPreviewReady"), "preview allocation remains stable and readiness is bound to the parent director context");
                check(doc.Descendants("TextWidget").Any(e => (string)e.Attribute("Text") == "@SelectedSceneActorSummary"), "selected actor identity is visible above every inspector category");
            }
            else
            {
                XDocument sceneBaseline = XDocument.Load(Path.Combine(sourceRoot, "Tests", "GameUi", "Baselines", "BARScenePicker.v0.8.6.xml"));
                check(InteractionSignature(sceneBaseline.Root).SetEquals(InteractionSignature(doc.Root)),
                    "scene browser and output chooser retain existing commands and data bindings through layout repairs");
                XElement columns = doc.Descendants("ListPanel").Single(e => (string)e.Attribute("Id") == "SceneBrowserColumns");
                check(DirectChildren(columns).Last().Attribute("Id").Value == "SelectedSceneSettingsBody", "selected-map settings occupy the right column");
                check(new[] { "ExecuteWallLevelOne", "ExecuteWallLevelTwo", "ExecuteWallLevelThree" }.All(command => doc.Descendants("ButtonWidget").Any(e => (string)e.Attribute("Command.Click") == command && (string)e.Attribute("IsVisible") == "@SelectedSceneHasWalls")), "three explicit wall-level choices are shown only for the selected settlement map");
            }
            foreach (XElement row in doc.Descendants("ListPanel").Where(e => (string)e.Attribute("StackLayout.LayoutMethod") == "HorizontalLeftToRight"))
                {
                    bool compactEditorRow = row.AncestorsAndSelf().Any(e => new[] { "EditorMenuBar", "EditorToolbar" }.Contains((string)e.Attribute("Id")));
                    check(DirectChildren(row).Where(e => e.Name == "ButtonWidget").All(e => (string)e.Attribute("WidthSizePolicy") == "StretchToParent"
                        || compactEditorRow && (string)e.Attribute("WidthSizePolicy") == "Fixed" && Number(e, "SuggestedWidth") > 0 && Number(e, "SuggestedWidth") <= 160), "equal-share buttons or explicitly bounded compact editor toolbar");
                }
            foreach (XElement text in doc.Descendants("ButtonWidget").SelectMany(e => e.Descendants("TextWidget")))
                check((string)text.Attribute("ClipContents") == "true" && (string)text.Attribute("CanBreakWords") == "true", "button label wraps inside its assigned cell");
            foreach (XElement text in doc.Descendants("ScrollingTextWidget"))
            {
                check((string)text.Attribute("IsAutoScrolling") == "false" && (string)text.Attribute("ScrollOnHoverWidget") == ".."
                    && text.Parent.Parent.Name == "ButtonWidget", "long single-line text uses native ellipsis with hover on its row");
                check((string)text.Attribute("ClipContents") == "true" && Number(text, "MarginLeft") >= 12 && Number(text, "MarginRight") >= 12,
                    "scrolling text remains inset and clipped inside the row");
            }
            foreach (XElement list in doc.Descendants("ListPanel").Where(e => new[] { "{Scenes}", "{Choices}" }.Contains((string)e.Attribute("DataSource"))))
            {
                XElement row = list.Element("ItemTemplate").Elements().Single();
                XElement title = row.Descendants("ScrollingTextWidget").Single(e => (string)e.Attribute("Text") == "@Name");
                XElement detail = row.Descendants("ScrollingTextWidget").Single(e => (string)e.Attribute("Text") == "@Detail");
                check((string)row.Attribute("Brush") == "ButtonSimpleBrush" && Number(row, "SuggestedHeight") == 52, "scene and resource lists use compact original two-line rows");
                check(Number(title, "MarginTop") + Number(title, "SuggestedHeight") <= Number(detail, "MarginTop"), "Chinese title and technical ID occupy separate nonoverlapping lines");
                if ((string)list.Attribute("DataSource") == "{Scenes}")
                    check(row.Attribute("IsSelected") == null && row.Descendants("Widget").Any(e => (string)e.Attribute("Id") == "SelectionFill" && (string)e.Attribute("IsVisible") == "@IsSelected"), "legible selected overlay binds to exact scene identity");
            }
            foreach (XElement input in doc.Descendants("EditableTextWidget"))
            {
                XElement wrapper = input.Parent.Parent;
                XElement surface = DirectChildren(wrapper).SingleOrDefault(e => (string)e.Attribute("Id") == "InputSurface");
                check(IsOpaqueNativeSurface(wrapper) && (string)wrapper.Attribute("ClipContents") == "true"
                    && surface != null && IsOpaqueNativeSurface(surface) && (string)surface.Attribute("DoNotAcceptEvents") == "true",
                    "editable field has an opaque native border and noninteractive full background");
                check(new[] { "Left", "Right", "Top", "Bottom" }.All(side => Number(surface, "Margin" + side) == 1)
                    && (string)surface.Attribute("WidthSizePolicy") == "StretchToParent" && (string)surface.Attribute("HeightSizePolicy") == "StretchToParent"
                    && surface.ElementsAfterSelf().Contains(input), "one-unit field border surrounds its fill and text is drawn above it");
                check((string)wrapper.Attribute("HeightSizePolicy") == "Fixed" && Number(wrapper, "SuggestedHeight") >= 40 && (string)input.Attribute("WidthSizePolicy") == "StretchToParent"
                    && (string)input.Attribute("HeightSizePolicy") == "StretchToParent" && Number(input, "MarginLeft") >= 12
                    && Number(input, "MarginRight") >= 12 && Number(input, "MarginTop") >= 6 && Number(input, "MarginBottom") >= 6
                    && Number(wrapper, "SuggestedHeight") - Number(input, "MarginTop") - Number(input, "MarginBottom") >= Number(input, "Brush.FontSize") + 8,
                    "editable text stays within inset input geometry");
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
                            try { var layout = Measure(root, sizes[i, 0], sizes[i, 1], scale, scenario); VerifyBounds(layout, scale); VerifyEditorWorkspace(layout, scale, scenario); }
                            catch (Exception ex) { throw new Exception("Layout geometry failed at " + label + ": " + ex.Message, ex); }
                            check(true, "XML geometry " + label);
                            geometryCases++;
                        }
        }
        Console.WriteLine("XML layout geometry passed: " + geometryCases + " visibility/window/scale/text-bound cases; 960x540 through 3440x1440; UI modifiers 0.75, 1, 1.25, 1.5. Font rendering and real game display remain unverified.");
    }
}
