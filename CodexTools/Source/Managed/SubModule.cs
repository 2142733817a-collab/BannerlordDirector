using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    public sealed class SubModule : MBSubModuleBase
    {
        private const string NativeFileName = "BannerlordAnimationRender.Native.dll";
        private const string MenuFileName = "BannerlordAnimationRender.Menu.dll";
        internal const string FeatureBoundary = "editor_preview=scene_script; camera=world_translation; cg_export=paused; recording=experimental_scene_cache; cache_output=requires_native_confirmation; video_export=unverified";
        internal const string RecordingStartInstruction = "请先打开 Show Replay Editor（显示回放编辑器），保持窗口打开，再按 Alt+5 选择录制任务。";
        private static readonly object LogLock = new object();
        private static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Mount and Blade II Bannerlord", "Logs", "BannerlordAnimationRender.log");

        // Native patches may still be reachable during engine teardown. Keep both the
        // library handle and delegates rooted for the process lifetime; never unload it.
        private static IntPtr _nativeHandle;
        private static IntPtr _menuHandle;
        private static MenuInitializeDelegate _menuInitialize;
        private static MenuShutdownDelegate _menuShutdown;
        private static MenuStatusDelegate _menuStatus;
        private static PanelConfigureDelegate _panelConfigure;
        private static PanelShowDelegate _panelShow;
        private static PanelShutdownDelegate _panelShutdown;
        // The native Qt action can outlive a managed module-unload callback.
        // Keep these delegates rooted; shutdown revokes callbacks first.
        private static readonly MenuLogDelegate MenuLog = OnMenuLog;
        private static readonly OpenPanelDelegate MenuOpenPanel = OnRenderPanelRequested;
        private static readonly PanelDataDelegate PanelData = OnPanelDataRequested;
        private static string _gameRoot;
        private static volatile bool _panelAccepting;
        private static volatile bool _panelConfigured;
        private static InitializeDelegate _initialize;
        private static GetStatusDelegate _getStatus;
        private static BindRecordingOwnerDelegate _bindRecordingOwner;
        private static GetStatusDelegate _getRecordingResult;
        private static CheckRecordingReadyDelegate _checkRecordingReady;
        private static PrepareRecordingDelegate _prepareRecording;
        private static RecordingPreviewGuardReadyDelegate _recordingPreviewGuardReady;
        private static ReadEditorCameraDelegate _readEditorCamera;
        internal const float RecordingFps = 60f;
        private static bool _isEditorHost;
        private static bool _nativeActive;
        private static bool _recordingPreviewGuardActive;
        private static bool _loadAttempted;
        private static string _status = "not_loaded";
        private bool _announced;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate int InitializeDelegate([MarshalAs(UnmanagedType.LPWStr)] string logPath);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate int GetStatusDelegate([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder output, int capacity);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int BindRecordingOwnerDelegate(IntPtr mission);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate int CheckRecordingReadyDelegate([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder reason, int capacity);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate int PrepareRecordingDelegate(float fps,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder reason, int capacity);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int RecordingPreviewGuardReadyDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ReadEditorCameraDelegate(UIntPtr sceneView, [Out, MarshalAs(UnmanagedType.LPArray, SizeConst = 6)] float[] camera);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate void MenuLogDelegate([MarshalAs(UnmanagedType.LPWStr)] string message);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void OpenPanelDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int MenuInitializeDelegate(UIntPtr nativeBase, MenuLogDelegate log, OpenPanelDelegate openPanel);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void MenuShutdownDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int MenuStatusDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate int PanelDataDelegate([MarshalAs(UnmanagedType.LPWStr)] string request, IntPtr output, int capacity);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int PanelConfigureDelegate(PanelDataDelegate callback);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int PanelShowDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void PanelShutdownDelegate();

        internal static bool IsEditorHost { get { return _isEditorHost; } }
        internal static bool CanUseEditorActors { get { return _isEditorHost && _nativeActive; } }
        internal static bool TryReadEditorCamera(UIntPtr sceneView, float[] output)
        {
            return CanUseEditorActors && _readEditorCamera != null && output != null && output.Length == 6 && _readEditorCamera(sceneView, output) == 1;
        }

        internal static bool CanStartRecording
        {
            get { return _isEditorHost && _nativeActive && _recordingPreviewGuardActive && _bindRecordingOwner != null
                    && _getRecordingResult != null && _checkRecordingReady != null && _prepareRecording != null; }
        }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            if (_loadAttempted) return;
            _loadAttempted = true;
            try
            {
                string hostDirectory = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                _isEditorHost = IntPtr.Size == 8 && string.Equals(
                    new DirectoryInfo(hostDirectory).Name, "Win64_Shipping_wEditor", StringComparison.OrdinalIgnoreCase);
                if (!_isEditorHost)
                {
                    _status = "disabled: editor host required";
                    Log("v0.5.1 " + _status + "; " + FeatureBoundary);
                    return;
                }
                _gameRoot = Directory.GetParent(hostDirectory).Parent.FullName;
                _panelAccepting = true;

                string nativePath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), NativeFileName);
                if (!File.Exists(nativePath)) throw new FileNotFoundException("Native bridge is missing.", nativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                Log("v0.5.1 editor bootstrap; native=" + nativePath + "; " + FeatureBoundary);

                // Search only this absolute DLL's directory and normal system locations.
                // Do not change the process DLL search directory or load a second Qt.
                _nativeHandle = LoadLibraryEx(nativePath, IntPtr.Zero, 0x00000100u | 0x00001000u);
                if (_nativeHandle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                _initialize = Resolve<InitializeDelegate>("BAR_Initialize");
                _getStatus = Resolve<GetStatusDelegate>("BAR_GetStatus");
                _readEditorCamera = ResolveOptional<ReadEditorCameraDelegate>("BAR_ReadEditorCamera");
                int result = _initialize(LogPath);
                _nativeActive = result == 1;
                // Older native bridges can still provide the replay editor guards.
                // Recording additionally requires the active v0.2.4 preview guard;
                // a v0.2.3 bridge has the same preparation ABI but is unsafe here.
                _bindRecordingOwner = ResolveOptional<BindRecordingOwnerDelegate>("BAR_BindRecordingOwner");
                _getRecordingResult = ResolveOptional<GetStatusDelegate>("BAR_GetRecordingResult");
                _checkRecordingReady = ResolveOptional<CheckRecordingReadyDelegate>("BAR_CheckRecordingReady");
                _prepareRecording = ResolveOptional<PrepareRecordingDelegate>("BAR_PrepareRecording");
                _recordingPreviewGuardReady = ResolveOptional<RecordingPreviewGuardReadyDelegate>("BAR_RecordingPreviewGuardReady");
                _recordingPreviewGuardActive = _nativeActive && _recordingPreviewGuardReady != null
                    && _recordingPreviewGuardReady() == 1;
                _status = (_nativeActive ? "native_active" : "native_inactive") + "; init_result=" + result + "; " + ReadNativeStatus();
                Log(_status + "; recording_bridge=" + CanStartRecording
                    + "; recording_preview_guard=" + _recordingPreviewGuardActive + "; " + FeatureBoundary);
                Log("Editor staging uses EditorDirectorScript; legacy recording mission=" + AnimationRenderMissions.MenuName + "; CG export work is paused.");
                TryInitializeRenderMenu();
            }
            catch (Exception ex)
            {
                _nativeActive = false;
                _recordingPreviewGuardActive = false;
                _status = "native_unavailable: " + ex.GetType().Name + ": " + ex.Message;
                Log(_status + "; " + FeatureBoundary);
            }
            if (_isEditorHost) EditorRecordingMissionTester.TryInstall();
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            if (!_isEditorHost || !_panelAccepting) return;
            try { EditorDirectorBootstrap.Tick(); }
            catch (Exception ex) { Log("Scene bootstrap callback refused: " + ex.GetType().Name + ": " + ex.Message); }
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (!_isEditorHost) return;
            // This later callback also covers a tester installed by another module
            // after our initial load. TryInstall never wraps our own wrapper again.
            EditorRecordingMissionTester.TryInstall();
            // Some editor boot paths construct QApplication after module load.
            // Retry once at this existing later lifecycle boundary if needed.
            TryInitializeRenderMenu();
            if (_announced) return;
            _announced = true;
            try
            {
                string message = "动画编排 Mod v0.5.1："
                    + (ReadMenuStatus() == "2" ? "帮助后的“动画编排”入口已就绪。" : "菜单尚未就绪，可用 animation_render.retry_menu 重试。")
                    + "给场景空实体添加 EditorDirectorScript，可预览模型、动画、音频和镜头平移。";
                InformationManager.DisplayMessage(new InformationMessage(message));
            }
            catch (Exception ex)
            {
                Log("Status announcement unavailable: " + ex.Message);
            }
        }

        protected override void OnSubModuleUnloaded()
        {
            _panelAccepting = false;
            _panelConfigured = false;
            EditorDirectorRuntime.Shutdown();
            try { if (_panelShutdown != null) _panelShutdown(); }
            catch (Exception ex) { Log("Render panel shutdown failed: " + ex.Message); }
            try { if (_menuShutdown != null) _menuShutdown(); }
            catch (Exception ex) { Log("Render menu shutdown failed: " + ex.Message); }
            Log("Submodule unloaded; native bridge remains resident; " + FeatureBoundary);
            base.OnSubModuleUnloaded();
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("status", "animation_render")]
        public static string StatusCommand(System.Collections.Generic.List<string> arguments)
        {
            string current = _status;
            if (_isEditorHost && _getStatus != null)
            {
                try { current += "; current_native=" + ReadNativeStatus(); }
                catch (Exception ex) { current += "; native_status_error=" + ex.Message; }
            }
            string result = "BannerlordAnimationRender v0.5.1; " + current + "; recording_bridge=" + CanStartRecording
                + "; recording_preview_guard=" + _recordingPreviewGuardActive
                + "; editor_start_guard=" + EditorRecordingMissionTester.IsInstalled
                + "; recording_result=" + ReadRecordingResult() + "; render_panel_menu=" + ReadMenuStatus() + "; render_panel_configured=" + _panelConfigured
                + "; render_panel_ready=" + (ReadMenuStatus() == "2")
                + "; " + FeatureBoundary + "; menu=" + AnimationRenderMissions.MenuName + "; log=" + LogPath;
            Log("status command: " + result);
            return result;
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("panel", "animation_render")]
        public static string PanelCommand(System.Collections.Generic.List<string> arguments)
        {
            return RequestRenderPanel()
                ? "已请求打开 Qt 动画编排面板。"
                : "动画编排面板未就绪；可运行 animation_render.retry_menu，再查看模块日志与 render_panel_menu 状态。";
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("retry_menu", "animation_render")]
        public static string RetryMenuCommand(System.Collections.Generic.List<string> arguments)
        {
            TryInitializeRenderMenu();
            return "菜单状态=" + ReadMenuStatus() + "（1=等待，2=已安装，负数=失败）；详情见模块日志。";
        }

        private static void OnMenuLog(string message)
        {
            // Logging is file-only and may be called from the Qt GUI thread.
            Log("[RenderMenu] " + message);
        }

        private static void OnRenderPanelRequested()
        {
            RequestRenderPanel();
        }

        private static bool RequestRenderPanel()
        {
            if (!_isEditorHost || !_panelAccepting || !_panelConfigured || _panelShow == null) return false;
            EditorDirectorBootstrap.Request();
            try { return _panelShow() == 1; }
            catch (Exception ex) { Log("Render panel request failed: " + ex.GetType().Name + ": " + ex.Message); return false; }
        }

        private static int OnPanelDataRequested(string request, IntPtr output, int capacity)
        {
            if (!_panelAccepting) return 0;
            return PanelDataTransport.Dispatch(request, output, capacity,
                value => PanelServiceRouter.Handle(value, _gameRoot));
        }

        private static void TryInitializeRenderMenu()
        {
            try
            {
                int currentStatus = _menuStatus == null ? 0 : _menuStatus();
                if (!MenuRetryPolicy.ShouldInitialize(_isEditorHost, _nativeActive,
                    _panelAccepting, _panelConfigured, currentStatus)) return;
                // Only the editor's already-loaded Qt is used. Keep the ordinary
                // Native bridge free of static Qt imports for its host gate.
                foreach (string name in new[] { "Qt5Core.dll", "Qt5Gui.dll", "Qt5Widgets.dll" })
                    if (GetModuleHandle(name) == IntPtr.Zero) throw new InvalidOperationException("Host Qt module is not loaded: " + name);
                string path = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), MenuFileName);
                if (!File.Exists(path)) throw new FileNotFoundException("Render menu bridge is missing.", path);
                if (_menuHandle == IntPtr.Zero)
                    _menuHandle = LoadLibraryEx(path, IntPtr.Zero, 0x00000100u | 0x00001000u);
                if (_menuHandle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                _menuInitialize = ResolveFrom<MenuInitializeDelegate>(_menuHandle, "BAR_MenuInitialize");
                _menuShutdown = ResolveFrom<MenuShutdownDelegate>(_menuHandle, "BAR_MenuShutdown");
                _menuStatus = ResolveFrom<MenuStatusDelegate>(_menuHandle, "BAR_MenuGetStatus");
                _panelConfigure = ResolveFrom<PanelConfigureDelegate>(_menuHandle, "BAR_PanelConfigure");
                _panelShow = ResolveFrom<PanelShowDelegate>(_menuHandle, "BAR_PanelShow");
                _panelShutdown = ResolveFrom<PanelShutdownDelegate>(_menuHandle, "BAR_PanelShutdown");
                IntPtr native = GetModuleHandle("TaleWorlds.Native.dll");
                if (native == IntPtr.Zero) throw new InvalidOperationException("Editor Native module is not loaded.");
                int accepted = _menuInitialize(new UIntPtr(unchecked((ulong)native.ToInt64())), MenuLog, MenuOpenPanel);
                if (accepted != 1 || _panelConfigure(PanelData) != 1)
                    throw new InvalidOperationException("Qt render menu/panel configuration was refused.");
                _panelConfigured = true;
                Log("Render menu installation request=" + accepted + "; status=" + ReadMenuStatus());
            }
            catch (Exception ex)
            {
                // A menu problem must never disable the existing recording fix.
                Log("Render menu unavailable: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static string ReadMenuStatus()
        {
            if (_menuStatus == null) return "unavailable";
            try { return _menuStatus().ToString(System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception ex) { return "query_failed: " + ex.Message; }
        }

        private static T ResolveFrom<T>(IntPtr module, string name) where T : class
        {
            IntPtr address = GetProcAddress(module, name);
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        private static string ReadNativeStatus()
        {
            return ReadNativeText(_getStatus);
        }

        internal static bool CheckRecordingReady(out string reason)
        {
            reason = "native recording bridge or required v0.2.4 BAR_RecordingPreviewGuardReady capability is unavailable";
            if (!CanStartRecording) return false;
            try
            {
                // Native guarantees an in-bounds NUL-terminated reason. This API
                // returns ready/refused, not a required buffer length.
                var output = new StringBuilder(2048);
                int result = _checkRecordingReady(output, output.Capacity);
                reason = output.ToString();
                if (result != 0 && result != 1)
                {
                    reason = "invalid native recording readiness result: " + result;
                    return false;
                }
                if (string.IsNullOrEmpty(reason)) reason = result == 1 ? "ready" : "native preflight refused";
                return result == 1;
            }
            catch (Exception ex)
            {
                reason = "recording readiness check failed: " + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        internal static bool PrepareRecording(out string reason)
        {
            // Keep status/readiness queries read-only. Only the two explicit
            // custom-mission start paths may configure the idle native sampler.
            if (!CheckRecordingReady(out reason)) return false;
            try
            {
                var output = new StringBuilder(2048);
                int result = _prepareRecording(RecordingFps, output, output.Capacity);
                reason = output.ToString();
                if (result != 0 && result != 1)
                {
                    reason = "invalid native sampling preparation result: " + result;
                    return false;
                }
                if (string.IsNullOrEmpty(reason)) reason = result == 1 ? "native sampling configured" : "native sampling preparation refused";
                Log("Native recording preparation; configured_sampler_fps=" + RecordingFps
                    + "; result=" + result + "; reason=" + reason);
                return result == 1;
            }
            catch (Exception ex)
            {
                reason = "native sampling preparation failed: " + ex.GetType().Name + ": " + ex.Message;
                Log(reason);
                return false;
            }
        }

        internal static void ShowRecordingRefusal(string reason, bool previewFallback)
        {
            Log("Recording refused; reason=" + reason + "; preview_fallback=" + previewFallback);
            if (!_isEditorHost) return;
            try
            {
                string message = RecordingRefusalText.Build(reason, RecordingStartInstruction, previewFallback);
                IntPtr owner = IntPtr.Zero;
                try
                {
                    using (Process process = Process.GetCurrentProcess()) owner = process.MainWindowHandle;
                }
                catch (Exception ex) { Log("Recording refusal window owner unavailable; using no owner: " + ex.Message); }
                // User-initiated editor refusal needs a visible Unicode OS notice;
                // the in-game InformationManager overlay is not reliable in Qt.
                int result = MessageBox(owner, message, "Bannerlord Animation Render", 0x00000030u | 0x00010000u);
                if (result == 0) Log("Recording refusal MessageBoxW failed; Win32 error=" + Marshal.GetLastWin32Error());
            }
            catch (Exception ex) { Log("Recording refusal announcement unavailable: " + ex.Message); }
        }

        internal static bool TryBindRecordingOwner(UIntPtr mission)
        {
            if (!CanStartRecording || mission == UIntPtr.Zero) return false;
            try
            {
                int result = _bindRecordingOwner(new IntPtr(unchecked((long)mission.ToUInt64())));
                Log("BAR_BindRecordingOwner result=" + result + "; mission=0x" + mission.ToUInt64().ToString("X"));
                return result == 1;
            }
            catch (Exception ex)
            {
                Log("Recording owner bind failed: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        internal static string ReadRecordingResult()
        {
            if (!_isEditorHost || _getRecordingResult == null) return "unavailable";
            try { return ReadNativeText(_getRecordingResult); }
            catch (Exception ex) { return "query_failed: " + ex.GetType().Name + ": " + ex.Message; }
        }

        private static string ReadNativeText(GetStatusDelegate query)
        {
            if (query == null) return "unavailable";
            var output = new StringBuilder(2048);
            int required = query(output, output.Capacity);
            if (required <= 0 || required > 16384)
                throw new InvalidOperationException("Native text length is outside the supported range: " + required);
            if (required > output.Capacity)
            {
                output = new StringBuilder(required);
                int retryRequired = query(output, output.Capacity);
                if (retryRequired <= 0 || retryRequired > output.Capacity)
                    throw new InvalidOperationException("Native text changed beyond the allocated buffer: " + retryRequired);
            }
            return output.ToString();
        }

        private static T Resolve<T>(string name) where T : class
        {
            IntPtr address = GetProcAddress(_nativeHandle, name);
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        private static T ResolveOptional<T>(string name) where T : class
        {
            IntPtr address = GetProcAddress(_nativeHandle, name);
            return address == IntPtr.Zero ? null : (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        internal static void Log(string text)
        {
            try
            {
                lock (LogLock)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                    byte[] bytes = new UTF8Encoding(false).GetBytes(DateTimeOffset.Now.ToString("O") + " [Managed] " + text + Environment.NewLine);
                    using (var stream = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                        stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch { /* Logging must never abort engine startup or teardown. */ }
        }

        [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
    }
}
