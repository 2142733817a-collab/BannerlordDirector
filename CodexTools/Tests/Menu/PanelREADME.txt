v0.4.0 current panel is editor scene staging; use DirectorREADME.txt and Build-DirectorPanelTests.ps1. Old PanelBridgeTests/Build-PanelTests are historical v0.3.0 file-planning tests, not current panel validation.

Native Qt panel -- integration and test evidence

Build RenderPanelBridge.cpp with RenderMenuBridge.cpp into the same independent
BannerlordAnimationRender.Menu.dll, using the Qt5.11.2 SDK already documented in
Tests/Menu/README.txt. No moc, new SDK runtime DLL, Native.dll import/call/patch,
WinForms dependency, custom stylesheet, hardcoded color or production font.

Three new cdecl exports (six total with the menu exports):
 int BAR_PanelConfigure(BAR_PanelDataCallback callback);
 int BAR_PanelShow();
 void BAR_PanelShutdown();
 Callback: int(const wchar_t* requestJson,wchar_t* responseJson,int capacity).

Integration order: supported main bridge -> MenuInitialize accepted ->
PanelConfigure -> menu click invokes PanelShow. Configure accepts only menu
status1/2; Show accepts only configured + menu status2 and queues GUI work.
Internal bar_menu::VerifiedMainWindow() supplies the exact native menu owner
only on Qt's GUI thread; no public ABI allows substituting another window.

The QDialog is modeless, parented to that verified QEditWindow, and uses standard
Qt controls. WA_WindowPropagation preserves parent palette/font inheritance;
setStyle(owner->style()) reuses the host style without owning a new style.
Close hides it; repeated Show restores/raises the same dialog. Parent deletion
destroys it safely. Reconfigure/Shutdown revoke the old generation and queue
old-dialog deletion. Root delegates and the pinned Menu DLL remain resident.

Requests: list_caches,inspect_cache,refresh_scene,check_task,save_task.
Exact service DTO contract is Tests/Panel/ServiceProtocol.md (managed owner).
Every callback receives exactly262144 wchar response capacity including NUL.
Requests including NUL must fit65536 wchar. There is one call per action, no
capacity probe and no retry, including ambiguous save response failures.
return1 means complete JSON transport; business success is JSON.ok. Native
checks bounded response termination, valid object JSON, required file-only
flags native_loaded=false/rendered=false, DTO types/ranges/path identity,
camera vectors and indices, saved-scene hash syntax, and settings consistency.
Callbacks do synchronous file metadata/planning only and must not pump Qt or
invoke game/UI APIs. Shutdown waits for an in-flight callback to return.

Controls: cache dropdown/browse/refresh; saved-scene picker/read; saved-camera
dropdown and transform details; frame range/output FPS; resolution/output
directory; task check; save JSON. Start Render is always disabled, with a short
notice that video export is not connected. This panel cannot save the in-memory
editor scene, build REP, run engine rendering, or produce video.

File pickers appear only after user clicks. Each picker continuation and Safe
error handler uses QPointer + generation checks because a native Qt file dialog
can run a nested event loop during shutdown or parent destruction. The service
Call and InspectCache error continuation also guard against reentrant deletion.

PowerShell:
 & .\Tests\Menu\Build-PanelTests.ps1
 & .\Tests\Menu\Build-And-Test.ps1
 python .\Tests\Menu\VerifyMenuImage.py --menu <production Menu.dll>

Panel harness uses BAR_MENU_TESTING (never define for production), a private
C++ fake-picker adapter and mock JSON service. It opens no OS file picker and
never loads Native.dll. It covers protocol errors/no retries, incorrect cache
counts/camera vectors, settings validation, repeated show/close/reopen,
generation cancellation, reconfigure, all four shutdown-during-picker paths,
owner deletion, reentrant callback deletion, and parent palette/font/style.

Qt's Windows offscreen plugin initially had no fonts; test code alone registers
C:/Windows/Fonts/msyh.ttc to render its fixture. The production panel sets no
font. Its fixture PNG is under Research/phase6-panel/menu/qt-panel-offscreen.png,
with JSON and console evidence beside it. Actual editor theme, managed-to-native
integration and real user file dialogs remain unverified until user testing.
HISTORICAL SCHEMA1: the user redirected the project to editor resource preview.
Production RenderPanelBridge now uses schema2; run Build-DirectorPanelTests.ps1
and read DirectorREADME.txt. The material below describes the prior file-only
UI and is not a current production integration contract.
