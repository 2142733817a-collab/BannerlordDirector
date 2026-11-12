using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BannerlordAnimationRender
{
    // This window owns only local task preparation. It never touches engine
    // objects or calls the native bridge from its separate STA message loop.
    internal sealed class RenderPanelForm : Form
    {
        private static readonly Color Canvas = Color.FromArgb(31, 33, 36);
        private static readonly Color Card = Color.FromArgb(40, 43, 47);
        private static readonly Color Input = Color.FromArgb(29, 31, 34);
        private static readonly Color Ink = Color.FromArgb(231, 232, 235);
        private static readonly Color Muted = Color.FromArgb(171, 177, 185);
        private static readonly Color Accent = Color.FromArgb(203, 171, 112);
        private readonly string _gameRoot;
        private readonly string _runtimeSummary;
        private readonly Action<string> _log;
        private readonly ComboBox _cacheChoices = Choice();
        private readonly TextBox _cachePath = Field(true);
        private readonly TextBox _scenePath = Field(true);
        private readonly ComboBox _cameraChoices = Choice();
        private readonly Label _cacheSummary = Caption("尚未选择缓存");
        private readonly Label _cameraSummary = Caption("选择已保存场景中的摄像机");
        private readonly Label _timeSummary = Caption("首次验证建议使用短片段。");
        private readonly NumericUpDown _start = Number(0, 100000000, 1);
        private readonly NumericUpDown _end = Number(0, 100000000, 120);
        private readonly NumericUpDown _fps = Number(1, 240, 60, 2);
        private readonly TextBox _output = Field(false);
        private readonly ComboBox _resolution = Choice();
        private readonly TextBox _inspection = Field(true);
        private readonly Label _status = Caption("正在读取任务列表…");
        private readonly Button _save = Button("保存任务设置", true);
        private readonly Button _render = Button("开始渲染", false);
        private readonly ToolTip _tooltips = new ToolTip();
        private ReplayCacheInfo _cache;
        private RecordingSessionInfo _session;
        private SavedSceneInfo _scene;
        private long _inspectionGeneration;
        private bool _loading;
        private readonly List<string> _notices = new List<string>();

        internal RenderPanelForm(string gameRoot, string runtimeSummary, Action<string> log)
        {
            _gameRoot = gameRoot;
            _runtimeSummary = runtimeSummary;
            _log = log ?? delegate { };
            Text = "动画渲染 · Bannerlord";
            BackColor = Canvas;
            ForeColor = Ink;
            Font = new Font("Microsoft YaHei UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1040, 780);
            MinimumSize = SizeFromClientSize(new Size(980, 760));
            StartPosition = FormStartPosition.CenterScreen;
            ShowIcon = false;
            BuildLayout();
            _output.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Mount and Blade II Bannerlord", "Recordings", "Render", "AnimationRender");
            _resolution.Items.AddRange(new object[] { "1920 × 1080", "1280 × 720", "3840 × 2160" });
            _resolution.SelectedIndex = 0;
            _cacheChoices.DisplayMember = "Name";
            _cacheChoices.SelectedIndexChanged += delegate
            {
                var choice = _cacheChoices.SelectedItem as ReplayCacheChoice;
                if (choice != null) BeginInspect(choice.Path);
            };
            _cameraChoices.SelectedIndexChanged += delegate { UpdateCamera(); UpdateReadiness(); };
            _start.ValueChanged += delegate { UpdateReadiness(); };
            _end.ValueChanged += delegate { UpdateReadiness(); };
            _fps.ValueChanged += delegate { UpdateReadiness(); };
            _output.TextChanged += delegate { UpdateReadiness(); };
            _save.Click += delegate { SaveSettings(); };
            _render.Enabled = false;
            _tooltips.SetToolTip(_render, "逐帧导出尚未接通。当前可检查缓存、选择镜头并保存任务设置。");
            Shown += delegate { RefreshCaches(); };
            FormClosed += delegate { ++_inspectionGeneration; };
            UpdateReadiness();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(21), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            Controls.Add(root);
            var heading = new Panel { Dock = DockStyle.Fill };
            heading.Controls.Add(new Label { Text = "动画渲染", ForeColor = Ink, Font = new Font(Font.FontFamily, 20f, FontStyle.Bold), AutoSize = true, Location = new Point(0, 0) });
            heading.Controls.Add(new Label { Text = "选择场景镜头，准备逐帧导出任务", ForeColor = Muted, AutoSize = true, Location = new Point(2, 35) });
            root.Controls.Add(heading, 0, 0);
            var banner = Caption("任务准备模式 · 可检查缓存和保存设置。逐帧渲染导出尚未接通。\n" + _runtimeSummary);
            banner.BackColor = Color.FromArgb(54, 49, 40);
            banner.ForeColor = Color.FromArgb(224, 204, 169);
            banner.Padding = new Padding(10, 6, 10, 6);
            root.Controls.Add(banner, 0, 1);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 12, 0, 0), Margin = Padding.Empty };
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            root.Controls.Add(body, 0, 2);
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new Padding(0, 0, 14, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 131));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 174));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 98));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.Controls.Add(left, 0, 0);

            var cache = Section("01  场景缓存", 3);
            SetRows(cache, 32, 32);
            var refresh = Button("刷新", false);
            refresh.Click += delegate { RefreshCaches(); };
            cache.Controls.Add(PathRow(_cacheChoices, refresh), 0, 0);
            var browseCache = Button("浏览…", false);
            browseCache.Click += delegate { BrowseCache(); };
            cache.Controls.Add(PathRow(_cachePath, browseCache), 0, 1);
            cache.Controls.Add(_cacheSummary, 0, 2);
            left.Controls.Add(cache.Parent, 0, 0);

            var scene = Section("02  场景与镜头", 4);
            SetRows(scene, 32, 32, 44);
            var browseScene = Button("场景…", false);
            browseScene.Click += delegate { BrowseScene(); };
            scene.Controls.Add(PathRow(_scenePath, browseScene), 0, 0);
            scene.Controls.Add(_cameraChoices, 0, 1);
            scene.Controls.Add(_cameraSummary, 0, 2);
            scene.Controls.Add(Caption("镜头来自已保存场景；尚未验证实际构图。"), 0, 3);
            left.Controls.Add(scene.Parent, 0, 1);

            var range = Section("03  时间范围", 2);
            SetRows(range, 32);
            var numbers = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            numbers.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; ++i) numbers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            numbers.Controls.Add(NamedNumber("开始帧", _start), 0, 0);
            numbers.Controls.Add(NamedNumber("结束帧", _end), 1, 0);
            numbers.Controls.Add(NamedNumber("输出 FPS", _fps), 2, 0);
            range.Controls.Add(numbers, 0, 0);
            range.Controls.Add(_timeSummary, 0, 1);
            left.Controls.Add(range.Parent, 0, 2);

            var output = Section("04  输出设置", 3);
            SetRows(output, 32, 32);
            var browseOutput = Button("目录…", false);
            browseOutput.Click += delegate { BrowseOutput(); };
            output.Controls.Add(PathRow(_output, browseOutput), 0, 0);
            var dimensions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            dimensions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dimensions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
            dimensions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dimensions.Controls.Add(Caption("计划分辨率"), 0, 0);
            dimensions.Controls.Add(_resolution, 1, 0);
            output.Controls.Add(dimensions, 0, 1);
            output.Controls.Add(Caption("保存任务设置不会开始渲染或生成视频。"), 0, 2);
            left.Controls.Add(output.Parent, 0, 3);

            var check = Section("任务检查", 1);
            _inspection.Multiline = true;
            _inspection.ScrollBars = ScrollBars.Vertical;
            _inspection.BorderStyle = BorderStyle.None;
            _inspection.BackColor = Card;
            _inspection.ForeColor = Muted;
            check.Controls.Add(_inspection, 0, 0);
            body.Controls.Add(check.Parent, 1, 0);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Padding = new Padding(0, 8, 0, 0), Margin = Padding.Empty };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            _status.Padding = new Padding(0, 2, 10, 0);
            footer.Controls.Add(_status, 0, 0);
            footer.Controls.Add(_save, 1, 0);
            footer.Controls.Add(_render, 2, 0);
            root.Controls.Add(footer, 0, 3);
        }

        private static TableLayoutPanel Section(string title, int rows)
        {
            var box = new GroupBox { Text = title, Dock = DockStyle.Fill, BackColor = Card, ForeColor = Accent, Padding = new Padding(12, 6, 12, 8), Margin = new Padding(0, 0, 0, 10) };
            var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows, BackColor = Card, Margin = Padding.Empty };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < rows; ++i) content.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));
            box.Controls.Add(content);
            return content;
        }

        private static void SetRows(TableLayoutPanel panel, params int[] heights)
        {
            panel.RowStyles.Clear();
            foreach (int height in heights) panel.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        }

        private static TableLayoutPanel PathRow(Control field, Button browse)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
            row.Controls.Add(field, 0, 0);
            row.Controls.Add(browse, 1, 0);
            return row;
        }

        private static TableLayoutPanel NamedNumber(string name, NumericUpDown number)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, name.Length > 3 ? 76 : 58));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.Controls.Add(Caption(name), 0, 0);
            row.Controls.Add(number, 1, 0);
            return row;
        }

        private static Label Caption(string text)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = new Padding(0, 2, 0, 2) };
        }

        private static TextBox Field(bool readOnly)
        {
            return new TextBox { ReadOnly = readOnly, Dock = DockStyle.Fill, BackColor = Input, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 3, 7, 3) };
        }

        private static ComboBox Choice()
        {
            return new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Input, ForeColor = Ink, Margin = new Padding(0, 3, 7, 3) };
        }

        private static NumericUpDown Number(decimal min, decimal max, decimal value, int places = 0)
        {
            return new NumericUpDown { Dock = DockStyle.Fill, Minimum = min, Maximum = max, Value = value, DecimalPlaces = places, BackColor = Input, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 3, 9, 3) };
        }

        private static Button Button(string text, bool primary)
        {
            var button = new Button { Text = text, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = primary ? Accent : Color.FromArgb(55, 59, 64), ForeColor = primary ? Canvas : Ink, Margin = new Padding(0, 1, 6, 3), UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        private void RefreshCaches()
        {
            try
            {
                var choices = RenderPanelData.EnumerateCaches().OrderByDescending(c => Directory.GetLastWriteTimeUtc(c.Path)).ToList();
                string previous = _cachePath.Text;
                _cacheChoices.DataSource = new List<ReplayCacheChoice>(choices);
                var match = choices.FirstOrDefault(c => string.Equals(c.Path, previous, StringComparison.OrdinalIgnoreCase));
                if (match != null) _cacheChoices.SelectedItem = match;
                if (choices.Count == 0)
                {
                    _status.Text = "尚未找到缓存，可点击“浏览”选择。";
                    _inspection.Text = "缓存目录：\r\n" + RenderPanelData.DefaultCacheRoot + "\r\n\r\n选择已有缓存，或先完成一次场景录制。";
                }
            }
            catch (Exception ex) { SetError("读取缓存列表", ex); }
        }

        private void BrowseCache()
        {
            using (var dialog = new FolderBrowserDialog { Description = "选择含 header_data.bin 和 ipo_data.bin 的帧缓存文件夹", SelectedPath = Directory.Exists(_cachePath.Text) ? _cachePath.Text : RenderPanelData.DefaultCacheRoot })
                if (dialog.ShowDialog(this) == DialogResult.OK) BeginInspect(dialog.SelectedPath);
        }

        private sealed class InspectionBundle
        {
            internal ReplayCacheInfo Cache;
            internal RecordingSessionInfo Session;
            internal SavedSceneInfo Scene;
            internal readonly List<string> Notices = new List<string>();
        }

        private InspectionBundle ReadBundle(string path)
        {
            var result = new InspectionBundle { Cache = RenderPanelData.ReadCache(path) };
            try { result.Session = RenderPanelData.FindMatchingSession(path); }
            catch (Exception ex) { result.Notices.Add("会话关联未完成：" + ex.Message); }
            if (result.Session != null)
            {
                string name = result.Session.SceneName;
                if (!string.IsNullOrEmpty(name) && name == Path.GetFileName(name) && name != "." && name != "..")
                {
                    string scenePath = Path.Combine(_gameRoot, "Modules", "Native", "SceneObj", name, "scene.xscene");
                    if (File.Exists(scenePath))
                    {
                        try { result.Scene = RenderPanelData.ReadSavedScene(scenePath); }
                        catch (Exception ex) { result.Notices.Add("读取关联场景失败：" + ex.Message); }
                    }
                    else result.Notices.Add("关联场景不在 Native 场景目录，请手动选择保存的场景文件。");
                }
                else result.Notices.Add("会话场景名称不可用于自动定位，请手动选择场景。");
            }
            else result.Notices.Add("没有唯一匹配的录制会话，请手动选择场景并核对来源。");
            return result;
        }

        private async void BeginInspect(string path)
        {
            long generation = ++_inspectionGeneration;
            _loading = true;
            _cache = null;
            _session = null;
            _scene = null;
            _notices.Clear();
            _cachePath.Text = path;
            _scenePath.Clear();
            _cameraChoices.DataSource = null;
            _cacheSummary.Text = "正在检查缓存头部与数据边界…";
            _cameraSummary.Text = "等待场景信息";
            _status.Text = "正在检查所选缓存…";
            UpdateReadiness();
            try
            {
                InspectionBundle result = await Task.Run(() => ReadBundle(path));
                if (IsDisposed || generation != _inspectionGeneration) return;
                ApplyBundle(result);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && generation == _inspectionGeneration) SetError("检查缓存", ex);
            }
            finally
            {
                if (!IsDisposed && generation == _inspectionGeneration) { _loading = false; UpdateReadiness(); }
            }
        }

        private void ApplyBundle(InspectionBundle bundle)
        {
            _cache = bundle.Cache;
            _session = bundle.Session;
            _notices.Clear();
            _notices.AddRange(bundle.Notices);
            _cachePath.Text = _cache.Path;
            _cacheSummary.Text = _cache.FrameCount.ToString("N0") + " 个数据帧 · 头部与 IPO 边界检查通过";
            decimal last = Math.Min(_start.Maximum, Math.Max(0, _cache.FrameCount - 1));
            _start.Value = Math.Min(1, last);
            _end.Value = Math.Min(120, last);
            _timeSummary.Text = _cache.NonUniformSceneTimes || _cache.RepeatedTimeCount > 0
                ? "缓存时间不均匀；输出 FPS 不代表原动画采样速度。"
                : "实际内容 FPS 尚未测定；首次验证建议使用短片段。";
            if (bundle.Scene != null) ApplyScene(bundle.Scene);
            _status.Text = "缓存检查完成，请核对场景与镜头。";
        }

        private void BrowseScene()
        {
            if (_loading) return;
            using (var dialog = new OpenFileDialog { Title = "选择已保存的场景", Filter = "Bannerlord 场景|*.xscene", CheckFileExists = true, InitialDirectory = Path.Combine(_gameRoot, "Modules", "Native", "SceneObj") })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    ApplyScene(RenderPanelData.ReadSavedScene(dialog.FileName));
                    _status.Text = "已选择保存的场景，请核对它与缓存属于同一次录制。";
                    UpdateReadiness();
                }
                catch (Exception ex) { SetError("读取场景", ex); }
            }
        }

        private sealed class CameraChoice
        {
            internal SavedCameraInfo Camera;
            public override string ToString() { return Camera.Name + "  ·  #" + Camera.Index; }
        }

        private void ApplyScene(SavedSceneInfo scene)
        {
            _scene = scene;
            _scenePath.Text = scene.Path;
            _cameraChoices.DataSource = scene.Cameras.Where(c => c.IsTopLevel).Select(c => new CameraChoice { Camera = c }).ToList();
            if (_cameraChoices.Items.Count == 0) _cameraSummary.Text = "没有可用的顶层摄像机，请在场景中添加并保存。";
            UpdateCamera();
        }

        private void UpdateCamera()
        {
            var choice = _cameraChoices.SelectedItem as CameraChoice;
            if (choice == null) return;
            SavedCameraInfo camera = choice.Camera;
            _cameraSummary.Text = "位置  " + Vector(camera.Position) + "\n旋转  " + Vector(camera.RotationEuler) + "  rad";
        }

        private static string Vector(double[] value)
        {
            return string.Join("  /  ", value.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)));
        }

        private void BrowseOutput()
        {
            using (var dialog = new FolderBrowserDialog { Description = "选择未来渲染结果的输出目录", SelectedPath = Directory.Exists(_output.Text) ? _output.Text : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
                if (dialog.ShowDialog(this) == DialogResult.OK) _output.Text = dialog.SelectedPath;
        }

        internal RenderJobSettings CollectSettings()
        {
            var choice = _cameraChoices.SelectedItem as CameraChoice;
            int width = _resolution.SelectedIndex == 1 ? 1280 : _resolution.SelectedIndex == 2 ? 3840 : 1920;
            return new RenderJobSettings
            {
                CachePath = _cachePath.Text,
                SavedScenePath = _scenePath.Text,
                CameraIndex = choice == null ? -1 : choice.Camera.Index,
                StartFrame = (long)_start.Value,
                EndFrame = (long)_end.Value,
                OutputFps = (double)_fps.Value,
                OutputDirectory = _output.Text,
                Width = width,
                Height = width == 1280 ? 720 : width == 3840 ? 2160 : 1080
            };
        }

        private void UpdateReadiness()
        {
            _render.Enabled = false;
            _save.Enabled = !_loading && _cache != null && _scene != null && _cameraChoices.SelectedItem != null && _end.Value >= _start.Value;
            var lines = new List<string> { "当前能力", "检查缓存与保存任务设置", "逐帧渲染 / 视频导出：待接通", "", "回放初始化", "当前仍需保持 Show Replay Editor 打开。", "" };
            if (_cache != null)
            {
                lines.Add("缓存检查");
                lines.Add(_cache.FrameCount.ToString("N0") + " 个数据帧");
                lines.Add("sceneTime  " + _cache.FirstSceneTime.ToString("0.###", CultureInfo.InvariantCulture) + " → " + _cache.LastSceneTime.ToString("0.###", CultureInfo.InvariantCulture) + " 秒");
                lines.Add("重复时间  " + _cache.RepeatedTimeCount);
                lines.Add("只验证头部与物理边界；未验证全部资源或实际回放。");
                lines.AddRange(_cache.Warnings);
                lines.Add("");
            }
            if (_session != null) { lines.Add("匹配录制会话"); lines.Add(_session.SceneName); lines.Add(""); }
            if (_scene != null) { lines.Add("已保存场景"); lines.Add(_scene.Name); lines.Add("实际构图与缓存匹配仍需验证。"); lines.Add(""); }
            lines.AddRange(_notices);
            lines.Add("");
            lines.Add("开始渲染将在时间推进、连续编号与保存确认接通后启用。");
            _inspection.Text = string.Join("\r\n", lines);
        }

        private void SaveSettings()
        {
            try
            {
                RenderJobSettings settings = CollectSettings();
                var errors = RenderPanelData.ValidateSettings(settings);
                if (errors.Count != 0) { _status.Text = errors[0]; _inspection.Text = string.Join("\r\n", errors); return; }
                string planRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mount and Blade II Bannerlord", "Recordings", "RenderPlans");
                Directory.CreateDirectory(planRoot);
                using (var dialog = new SaveFileDialog { Title = "保存新的渲染任务设置", Filter = "渲染任务设置|*.json", InitialDirectory = planRoot, FileName = "render-task-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json", AddExtension = true, OverwritePrompt = false })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    string saved = RenderPanelData.SavePlan(settings, dialog.FileName);
                    _status.Text = "任务设置已保存：" + saved;
                    _log("Render task plan saved; no native rendering requested; path=" + saved);
                }
            }
            catch (Exception ex) { SetError("保存任务设置", ex); }
        }

        private void SetError(string operation, Exception ex)
        {
            _status.Text = operation + "失败：" + ex.Message;
            _notices.Add(_status.Text);
            _log("Render panel " + operation + " failed: " + ex.GetType().Name + ": " + ex.Message);
            UpdateReadiness();
        }

        // Test-only callers compile this source into an isolated harness. This
        // prepares data and renders an offscreen bitmap without loading Native.
        internal void PrepareOfflinePreview(string cachePath, string scenePath)
        {
            var bundle = new InspectionBundle { Cache = RenderPanelData.ReadCache(cachePath), Scene = RenderPanelData.ReadSavedScene(scenePath) };
            ApplyBundle(bundle);
            UpdateReadiness();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tooltips.Dispose();
            base.Dispose(disposing);
        }
    }
}
