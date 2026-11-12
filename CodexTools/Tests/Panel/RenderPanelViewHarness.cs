using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using BannerlordAnimationRender;

internal static class RenderPanelViewHarness
{
    [DataContract] private sealed class CheckResult
    {
        [DataMember] public string Name;
        [DataMember] public bool Passed;
        [DataMember] public string Detail;
    }
    [DataContract] private sealed class LayoutFinding
    {
        [DataMember] public string Control;
        [DataMember] public string Text;
        [DataMember] public string Bounds;
        [DataMember] public string ParentClient;
        [DataMember] public string Reason;
    }
    [DataContract] private sealed class Snapshot
    {
        [DataMember] public int ClientWidth;
        [DataMember] public int ClientHeight;
        [DataMember] public float Dpi;
        [DataMember] public string Image;
        [DataMember] public string ImageSha256;
        [DataMember] public List<LayoutFinding> BoundsFindings = new List<LayoutFinding>();
        [DataMember] public List<LayoutFinding> TextAdvisories = new List<LayoutFinding>();
    }
    [DataContract] private sealed class Report
    {
        [DataMember] public string Mode = "isolated_offscreen_form_bitmap_no_game_no_native";
        [DataMember] public string CreatedUtc = DateTimeOffset.UtcNow.ToString("O");
        [DataMember] public bool DisplayedWindow = false;
        [DataMember] public bool NativeOrGameAssemblyLoaded;
        [DataMember] public bool EngineRenderingVerified = false;
        [DataMember] public string CachePath;
        [DataMember] public long CacheFrames;
        [DataMember] public string ScenePath;
        [DataMember] public string SceneName;
        [DataMember] public int SavedCameraCount;
        [DataMember] public List<CheckResult> Checks = new List<CheckResult>();
        [DataMember] public List<Snapshot> Snapshots = new List<Snapshot>();
        [DataMember] public string[] Limitations = new[] {
            "Own hidden form HWND only; no existing window is read or controlled.",
            "DrawToBitmap is a local control rendering test, not editor UI validation.",
            "The harness removes OS window chrome only; requested dimensions are the production layout client area.",
            "No RenderPanelHost.Open, Form.Show or Application.Run is called.",
            "No Qt callback, native bridge, recording, replay or video export is exercised.",
            "Hidden WinForms WM_PRINT may omit single-line native input text; their bound values are validated separately.",
            "Text fitting checks are advisory; images require human visual review." };
    }

    private static readonly Report Result = new Report();
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);
    private static void Check(string name, bool passed, string detail)
    {
        Result.Checks.Add(new CheckResult { Name = name, Passed = passed, Detail = detail });
        Console.WriteLine((passed ? "PASS " : "FAIL ") + name + ": " + detail);
    }
    private static T Field<T>(object instance, string name)
    {
        return (T)instance.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(instance);
    }
    private static string Hash(string path)
    {
        using (var stream = File.OpenRead(path))
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }
    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (Control nested in Descendants(child)) yield return nested;
        }
    }
    private static string ControlPath(Control control)
    {
        var parts = new List<string>();
        while (control != null)
        {
            parts.Add(control.GetType().Name + (control.Parent == null ? "" : "[" + control.Parent.Controls.IndexOf(control) + "]"));
            control = control.Parent;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }
    private static LayoutFinding Finding(Control control, string reason)
    {
        return new LayoutFinding { Control = ControlPath(control), Text = control.Text,
            Bounds = control.Bounds.ToString(), ParentClient = control.Parent.ClientRectangle.ToString(), Reason = reason };
    }
    private static void LayoutTree(Control parent)
    {
        parent.PerformLayout();
        foreach (Control child in parent.Controls) LayoutTree(child);
    }
    private static void PaintHiddenChildren(Control parent, Graphics graphics, Point origin, Rectangle clip)
    {
        // A hidden parent makes Visible false for descendants; Form WM_PRINT
        // may omit them. Ask each own control to draw and composite within its
        // parent's client clip instead of displaying or changing visibility.
        foreach (Control child in parent.Controls)
        {
            if (child.Width <= 0 || child.Height <= 0) continue;
            var rectangle = new Rectangle(origin.X + child.Left, origin.Y + child.Top, child.Width, child.Height);
            Rectangle childClip = Rectangle.Intersect(clip, rectangle);
            if (childClip.Width <= 0 || childClip.Height <= 0) continue;
            using (var bitmap = new Bitmap(child.Width, child.Height, PixelFormat.Format32bppArgb))
            {
                child.DrawToBitmap(bitmap, new Rectangle(Point.Empty, child.Size));
                var saved = graphics.Save();
                graphics.SetClip(childClip);
                graphics.DrawImageUnscaled(bitmap, rectangle.Location);
                graphics.Restore(saved);
            }
            PaintHiddenChildren(child, graphics, rectangle.Location, childClip);
        }
    }
    private static Snapshot Draw(RenderPanelForm form, int width, int height, string reportDirectory)
    {
        // OS non-client chrome is not part of the requested layout. Keeping the
        // hidden harness form borderless avoids WM_PRINT implementations that
        // disagree on including non-client pixels in their returned bitmap.
        form.FormBorderStyle = FormBorderStyle.None;
        form.ClientSize = new Size(width, height);
        LayoutTree(form);
        form.CreateControl();
        IntPtr ownHiddenHandle = form.Handle;
        foreach (Control child in Descendants(form)) child.CreateControl();
        LayoutTree(form);
        var snapshot = new Snapshot { ClientWidth = form.ClientSize.Width, ClientHeight = form.ClientSize.Height,
            Image = Path.Combine(reportDirectory, "panel-" + width + "x" + height + ".png") };
        using (Graphics graphics = form.CreateGraphics()) snapshot.Dpi = graphics.DpiX;
        foreach (Control child in Descendants(form))
        {
            Rectangle bounds = child.Bounds, parent = child.Parent.ClientRectangle;
            if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.Left < parent.Left || bounds.Top < parent.Top
                || bounds.Right > parent.Right || bounds.Bottom > parent.Bottom)
                snapshot.BoundsFindings.Add(Finding(child, "zero size or bounds outside parent client"));
            var label = child as Label;
            if (label != null && !label.AutoSize && label.Text.Length > 0)
            {
                Size preferred = label.GetPreferredSize(new Size(Math.Max(1, label.ClientSize.Width), 0));
                if (preferred.Height > label.ClientSize.Height)
                    snapshot.TextAdvisories.Add(Finding(child, "preferred text height=" + preferred.Height + "; label client height=" + label.ClientSize.Height));
            }
        }
        // WM_PRINT/DrawToBitmap asks this process's own hidden controls to draw.
        // No desktop pixels or other HWND are captured. Crop its client area only.
        Point clientOrigin = form.PointToScreen(Point.Empty);
        Point windowOrigin = form.Bounds.Location;
        Rectangle crop = new Rectangle(clientOrigin.X - windowOrigin.X, clientOrigin.Y - windowOrigin.Y,
            form.ClientSize.Width, form.ClientSize.Height);
        using (var whole = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppArgb))
        {
            form.DrawToBitmap(whole, new Rectangle(Point.Empty, form.Size));
            using (Bitmap client = whole.Clone(crop, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(client)) PaintHiddenChildren(form, graphics, Point.Empty, new Rectangle(Point.Empty, form.ClientSize));
                client.Save(snapshot.Image, ImageFormat.Png);
            }
        }
        snapshot.ImageSha256 = Hash(snapshot.Image);
        Check("client_size_" + width + "x" + height, form.ClientSize == new Size(width, height), form.ClientSize.ToString());
        Check("hidden_form_" + width + "x" + height, !form.Visible && !IsWindowVisible(ownHiddenHandle), "Handle=" + ownHiddenHandle + "; managedVisible=" + form.Visible + "; actual HWND visible=" + IsWindowVisible(ownHiddenHandle));
        Check("layout_bounds_" + width + "x" + height, snapshot.BoundsFindings.Count == 0, snapshot.BoundsFindings.Count + " outside-parent/zero-size controls");
        Result.Snapshots.Add(snapshot);
        return snapshot;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 4) { Console.Error.WriteLine("Usage: harness <report-dir> <cache-dir> <scene.xscene> <game-root>"); return 2; }
        string reportDirectory = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(reportDirectory);
        try
        {
            Check("STA_thread", Thread.CurrentThread.GetApartmentState() == ApartmentState.STA, Thread.CurrentThread.GetApartmentState().ToString());
            Result.CachePath = Path.GetFullPath(args[1]);
            Result.ScenePath = Path.GetFullPath(args[2]);
            var inputHashes = new Dictionary<string, string>();
            foreach (string path in new[] { Path.Combine(Result.CachePath, "header_data.bin"), Path.Combine(Result.CachePath, "ipo_data.bin"), Result.ScenePath }) inputHashes.Add(path, Hash(path));
            ReplayCacheInfo cache = RenderPanelData.ReadCache(Result.CachePath);
            SavedSceneInfo scene = RenderPanelData.ReadSavedScene(Result.ScenePath);
            Result.CacheFrames = cache.FrameCount;
            Result.SceneName = scene.Name;
            Result.SavedCameraCount = scene.Cameras.Length;
            Check("cache_read", cache.FrameCount >= 2, cache.FrameCount + " physical frames; header/boundary check only");
            Check("saved_camera_read", scene.Cameras.Any(c => c.IsTopLevel), scene.Cameras.Length + " saved cameras");
            using (var form = new RenderPanelForm(args[3], "离屏验证 · Native 未加载", Console.WriteLine))
            {
                Size chrome = new Size(form.Width - form.ClientSize.Width, form.Height - form.ClientSize.Height);
                Check("minimum_client_area", form.MinimumSize.Width - chrome.Width >= 980
                    && form.MinimumSize.Height - chrome.Height >= 760,
                    "minimum outer=" + form.MinimumSize + "; chrome=" + chrome);
                form.FormBorderStyle = FormBorderStyle.None;
                form.MinimumSize = new Size(980, 760); // Same client minimum after removing OS chrome.
                Check("initial_render_disabled", !Field<Button>(form, "_render").Enabled, "render is not connected");
                Check("initial_save_disabled", !Field<Button>(form, "_save").Enabled, "no source selection");
                form.CreateControl();
                IntPtr ownHiddenHandle = form.Handle;
                form.PrepareOfflinePreview(Result.CachePath, Result.ScenePath);
                Check("selected_cache_display", Field<Label>(form, "_cacheSummary").Text.Contains(cache.FrameCount.ToString("N0")), Field<Label>(form, "_cacheSummary").Text);
                Check("camera_selected", Field<ComboBox>(form, "_cameraChoices").SelectedItem != null, Field<Label>(form, "_cameraSummary").Text);
                Check("prepared_render_disabled", !Field<Button>(form, "_render").Enabled, "preparing local metadata does not enable rendering");
                Check("prepared_save_enabled", Field<Button>(form, "_save").Enabled, "valid local metadata enables task-save action");
                RenderJobSettings settings = form.CollectSettings();
                Check("collected_source_paths", settings.CachePath == cache.Path && settings.SavedScenePath == scene.Path, settings.SavedScenePath);
                Check("collected_camera", settings.CameraIndex >= 0 && settings.CameraIndex < scene.Cameras.Length && scene.Cameras[settings.CameraIndex].IsTopLevel, "camera index=" + settings.CameraIndex);
                Check("collected_default_output", settings.OutputFps == 60 && settings.Width == 1920 && settings.Height == 1080, settings.Width + "x" + settings.Height + " @ " + settings.OutputFps);
                IReadOnlyList<string> validation = RenderPanelData.ValidateSettings(settings);
                Check("collected_settings_valid", validation.Count == 0, string.Join(" | ", validation));
                NumericUpDown end = Field<NumericUpDown>(form, "_end");
                decimal originalEnd = end.Value;
                end.Value = cache.FrameCount;
                Check("out_of_bounds_selection_rejected", RenderPanelData.ValidateSettings(form.CollectSettings()).Count != 0, "end=frameCount is outside inclusive physical indices");
                end.Value = originalEnd;
                Draw(form, 1040, 780, reportDirectory);
                Draw(form, 980, 760, reportDirectory);
                Check("still_not_visible", !form.Visible, "DrawToBitmap did not show the form");
            }
            foreach (var pair in inputHashes) Check("input_unchanged_" + Path.GetFileName(pair.Key), Hash(pair.Key) == pair.Value, pair.Key);
            FieldInfo hostThread = typeof(RenderPanelHost).GetField("_thread", BindingFlags.NonPublic | BindingFlags.Static);
            Check("panel_host_not_started", hostThread.GetValue(null) == null, "RenderPanelHost.Open was never called");
            Result.NativeOrGameAssemblyLoaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name.StartsWith("TaleWorlds", StringComparison.OrdinalIgnoreCase)
                || a.GetName().Name.StartsWith("SandBox", StringComparison.OrdinalIgnoreCase));
            Check("no_game_assembly_loaded", !Result.NativeOrGameAssemblyLoaded, "isolated exe references only .NET framework assemblies");
        }
        catch (Exception ex) { Check("unexpected_exception", false, ex.ToString()); }
        string reportPath = Path.Combine(reportDirectory, "panel-view-validation.json");
        using (var stream = new FileStream(reportPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            new DataContractJsonSerializer(typeof(Report)).WriteObject(stream, Result);
        Console.WriteLine("Report: " + reportPath);
        Console.WriteLine("Checks: " + Result.Checks.Count(c => c.Passed) + "/" + Result.Checks.Count);
        return Result.Checks.All(c => c.Passed) ? 0 : 1;
    }
}
